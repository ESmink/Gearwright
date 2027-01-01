using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Gearwright.Audio;
using Gearwright.Steam;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Gearwright.Foundry;

public sealed class CrucibleFurnace : FoundryEntity
{
    internal override string Key => "gearwrightCrucibleFurnace";
    internal const int Capacity = 2400;
    private readonly List<ItemStack> charge = [];
    private Item? metal;
    private int units, temperature = 20, fuelTemperature;
    private double burnSeconds, settleSeconds;
    private bool tapOpen;
    private long retryPour;
    private WorkshopCue tap;
    private LocalMachineLoop? fire;
    private FurnaceRenderer? renderer;
    internal bool Open => tapOpen;
    internal bool Burning => burnSeconds>0;
    internal int SpoutTemperature => Writable && Open && Burning ? temperature : 20;
    internal BlockFacing Spout => Front.GetCW();
    private string status = "empty";

    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);
        if (api.Side == EnumAppSide.Server) RegisterGameTickListener(Tick, 1000);
        else if (api is ICoreClientAPI client)
        {
            fire = new(client, Pos, "hearth");
            renderer = new(this,client);
            client.Event.RegisterRenderer(renderer,EnumRenderStage.Opaque,"gearwright-crucible");
            RegisterGameTickListener(dt => fire.Update(dt, Writable && burnSeconds > 0 ? 1 : 0), 100);
        }
    }
    public override void OnBlockUnloaded() { fire?.Dispose(); renderer?.Dispose(); base.OnBlockUnloaded(); }
    public override void OnBlockRemoved()
    {
        if (Writable && Api?.Side==EnumAppSide.Server) CastingMetal.Refund(Api.World,Pos,ref metal,ref units);
        fire?.Dispose();
        renderer?.Dispose();
        base.OnBlockRemoved();
    }

    internal override ITreeAttribute PackDrop()
    {
        var doc=Pack();
        if (metal!=null && (units<5 || CastingMetal.RefundItem(Api.World,metal)!=null))
        {
            doc.SetInt("units",0);
            doc.SetString("metal","");
        }
        return doc;
    }

    internal static int MetalUnits(ItemStack stack)
    {
        var props = stack.Collectible.CombustibleProps;
        if (stack.Item == null || props?.SmeltedStack?.ResolvedItemstack?.Item?.Code.Path.StartsWith("ingot-", StringComparison.Ordinal) != true ||
            props.MeltingPoint < 1 || props.SmeltedStack.StackSize != 1) return 0;
        // The same ratios are used by vanilla nuggets, metal bits and remeltable ingots.
        return props.SmeltedRatio switch { 20 => 5, 1 => 100, _ => 0 };
    }
    private bool Feed(ItemSlot slot, bool fuel, bool commit)
    {
        if (slot.Empty || !slot.CanTake()) return false;
        var stack = slot.Itemstack;
        var props = stack.Collectible.CombustibleProps;
        if (fuel)
        {
            if (burnSeconds > 0 || props is not { BurnTemperature: > 20 and <= 10000, BurnDuration: > 0 and <= 86400 } ||
                !float.IsFinite(props.BurnDuration)) return false;
            if (commit)
            {
                fuelTemperature = props.BurnTemperature;
                burnSeconds = props.BurnDuration;
                slot.TakeOut(1);
            }
        }
        else
        {
            int each = MetalUnits(stack);
            if (each == 0) return false;
            var existing = charge.FirstOrDefault(c => c.Equals(Api.World, stack, GlobalConstants.IgnoredStackAttributes) &&
                c.StackSize < c.Collectible.MaxStackSize);
            if (existing == null && charge.Count >= 4) return false;
            int room = Capacity - units - charge.Sum(c => MetalUnits(c) * c.StackSize);
            int take = Math.Min(Math.Min(stack.StackSize, room / each), stack.Collectible.MaxStackSize - (existing?.StackSize ?? 0));
            if (take <= 0) return false;
            if (commit)
            {
                var accepted = slot.TakeOut(take);
                if (existing == null) charge.Add(accepted);
                else existing.StackSize += take;
                settleSeconds = 5;
            }
        }
        if (commit) { slot.MarkDirty(); MarkDirty(true); }
        return true;
    }
    private void Pull(BlockPos pos, BlockFacing target, bool fuel)
    {
        var world = Api.World;
        if (world.BlockAccessor.GetChunkAtBlockPos(pos) == null || !SteamWorkshopSystem.SameClaim(world, Pos, pos) ||
            world.BlockAccessor.GetBlockEntity(pos) is not BlockEntityItemFlow flow || flow.Inventory.TakeLocked ||
            flow.PushFaces?.Contains(target) != true) return;
        foreach (var slot in flow.Inventory)
            if (Feed(slot, fuel, true)) { flow.MarkDirty(); return; }
    }

    internal void Tick(float dt)
    {
        var world = Api.World;
        var roof = Pos.UpCopy();
        if (!Writable || world.BlockAccessor.GetChunkAtBlockPos(roof) == null ||
            !SteamWorkshopSystem.SameClaim(world, Pos, roof) || world.BlockAccessor.GetBlock(roof) is not BlockMultiblock part ||
            !part.GetControlBlockPos(roof).Equals(Pos) || !float.IsFinite(dt) || dt <= 0) return;
        double seconds = Math.Clamp(dt, 0, 1);
        Pull(Pos.UpCopy(2), BlockFacing.DOWN, false);
        int demand = charge.Count > 0 ? charge.Max(c => c.Collectible.CombustibleProps.MeltingPoint) : 0;
        var product = charge.Count>0 && settleSeconds<=seconds ? ResolveMetal() : null;
        if (product!=null) demand=Math.Max(demand,product.CombustibleProps.MeltingPoint);
        int meltAt=demand;
        if (tapOpen && metal != null) demand = Math.Max(demand, metal.CombustibleProps.MeltingPoint);
        if (burnSeconds <= 0 && demand>0 && temperature-2 < demand)
            Pull(Pos.AddCopy(Front.GetCCW()), Front.GetCW(), true);
        var before = (temperature, burnSeconds, settleSeconds, units, status);
        bool wasBurning = burnSeconds > 0;
        temperature = Heat(temperature, fuelTemperature, Math.Min(seconds, burnSeconds), seconds);
        burnSeconds = Math.Max(0, burnSeconds - seconds);
        settleSeconds = Math.Max(0, settleSeconds - seconds);
        status = "empty";
        if (charge.Count > 0)
        {
            status = "heating";
            if (settleSeconds <= 0)
            {
                if (product == null || CastingMetal.RefundItem(world,product)==null) status = "mixture";
                else if (metal != null && metal != product) status = "drain";
                else if (temperature >= meltAt)
                {
                    units += charge.Sum(c => c.StackSize * MetalUnits(c));
                    metal = product;
                    charge.Clear();
                }
            }
        }
        if (metal != null && units > 0)
        {
            if (temperature < metal.CombustibleProps.MeltingPoint)
            {
                CastingMetal.Refund(world,Pos,ref metal,ref units);
                status = units==0 ? "cooled" : "reheat";
            }
            else if (!tapOpen) { if (charge.Count == 0) status = "held"; }
            else if (world.ElapsedMilliseconds >= retryPour)
            {
                int moved = CastingChannel.Pour(world, Pos, Spout, new ItemStack(metal), units, temperature);
                units -= moved;
                status = moved > 0 ? "pouring" : "outlet";
                retryPour = world.ElapsedMilliseconds + (moved > 0 ? 0 : 1000);
                if (units == 0) metal = null;
            }
            else status = "outlet";
        }
        if (before != (temperature, burnSeconds, settleSeconds, units, status))
            MarkDirty(wasBurning != Burning || before.status=="pouring" || status=="pouring");
    }
    internal static int Heat(int temperature, int fuel, double burning, double seconds)
    {
        double active = burning > 0 ? Math.Clamp(fuel - temperature, -2 * burning, 32 * burning) : 0;
        return (int)Math.Max(20, Math.Round(temperature + active - 2 * (seconds - burning)));
    }
    private Item? ResolveMetal()
    {
        var ingredients = charge.ToArray();
        var single = BlockSmeltingContainer.GetSingleSmeltableStack(ingredients)?.output?.Item;
        var product = single ?? Api.GetMetalAlloys()?.FirstOrDefault(recipe => recipe.Enabled && recipe.Matches(ingredients, true))?.Output.ResolvedItemstack?.Item;
        return product?.Code.Path.StartsWith("ingot-", StringComparison.Ordinal) == true && product.CombustibleProps?.MeltingPoint > 0 ? product : null;
    }
    internal override bool Interact(IPlayer player, BlockSelection selection)
    {
        var slot = player.InventoryManager.ActiveHotbarSlot;
        bool server = Api.Side == EnumAppSide.Server;
        if (!slot.Empty) return Feed(slot, MetalUnits(slot.Itemstack) == 0, server);
        if (player.Entity.Controls.ShiftKey)
        {
            if (charge.Count == 0) return false;
            if (server)
            {
                slot.Itemstack = charge[^1];
                charge.RemoveAt(charge.Count - 1);
                settleSeconds = charge.Count > 0 ? 5 : 0;
                slot.MarkDirty();
                MarkDirty(true);
            }
        }
        else if (server)
        {
            tapOpen = !tapOpen;
            retryPour = Api.World.ElapsedMilliseconds + (tapOpen ? 400 : 0);
            if (!tapOpen && status=="pouring") status=units>0 ? "held" : "empty";
            MarkDirty(true);
            tap.Play(Api.World, Pos, "cast-gate");
        }
        return true;
    }
    internal override void Write(ITreeAttribute doc)
    {
        doc.SetInt("temperature", temperature);
        doc.SetInt("fuelTemperature", fuelTemperature);
        doc.SetDouble("burnSeconds", burnSeconds);
        doc.SetDouble("settleSeconds", settleSeconds);
        doc.SetBool("tapOpen", tapOpen);
        doc.SetString("metal", metal?.Code.ToString() ?? "");
        doc.SetInt("units", units);
        doc.SetInt("chargeCount", charge.Count);
        for (int i = 0; i < 4; i++)
        {
            string key = "lot" + i;
            if (i >= charge.Count) { doc.RemoveAttribute(key); continue; }
            var lot = doc.GetTreeAttribute(key)?.Clone() ?? new TreeAttribute();
            lot.SetString("code", charge[i].Collectible.Code.ToString());
            lot.SetInt("count", charge[i].StackSize);
            lot["attributes"] = charge[i].Attributes.Clone();
            doc[key] = lot;
        }
    }
    internal override bool Read(ITreeAttribute doc, IWorldAccessor world)
    {
        if (doc["temperature"] is not IntAttribute { value: >= 20 and <= 10000 } temp ||
            doc["fuelTemperature"] is not IntAttribute { value: >= 0 and <= 10000 } fuel ||
            doc["burnSeconds"] is not DoubleAttribute burn || !double.IsFinite(burn.value) || burn.value is < 0 or > 86400 ||
            burn.value > 0 && fuel.value <= 20 ||
            doc["settleSeconds"] is not DoubleAttribute settle || !double.IsFinite(settle.value) || settle.value is < 0 or > 5 ||
            doc["metal"] is not StringAttribute metalName || metalName.value == null ||
            doc["tapOpen"] is not BoolAttribute tap || doc["units"] is not IntAttribute { value: >= 0 and <= Capacity } amount ||
            doc["chargeCount"] is not IntAttribute { value: >= 0 and <= 4 } lots) return false;
        Item? bath = metalName.value.Length == 0 ? null : world.GetItem(new AssetLocation(metalName.value));
        if (amount.value == 0 ? metalName.value.Length != 0 : bath?.Code.Path.StartsWith("ingot-", StringComparison.Ordinal) != true ||
            bath.CombustibleProps?.MeltingPoint is null or <= 0) return false;
        var inputs = new List<ItemStack>();
        int total = amount.value;
        for (int i = 0; i < lots.value; i++)
        {
            if (doc["lot"+i] is not ITreeAttribute lot || lot["code"] is not StringAttribute name || string.IsNullOrEmpty(name.value) ||
                world.GetItem(new AssetLocation(name.value)) is not { } item || lot["count"] is not IntAttribute { value: > 0 } count ||
                count.value > item.MaxStackSize || lot["attributes"] is not ITreeAttribute attributes) return false;
            var stack = new ItemStack(item, count.value) { Attributes = attributes.Clone() };
            int each = MetalUnits(stack);
            if (each == 0 || count.value > (Capacity-total)/each) return false;
            total += each * count.value;
            inputs.Add(stack);
        }
        charge.Clear();
        charge.AddRange(inputs);
        metal = bath;
        units = amount.value;
        temperature = temp.value;
        fuelTemperature = fuel.value;
        burnSeconds = burn.value;
        settleSeconds = settle.value;
        tapOpen = tap.value;
        return true;
    }
    protected override void ReadDisplay(ITreeAttribute tree, IWorldAccessor world) => status = tree.GetString("foundryStatus", "empty");
    protected override void WriteDisplay(ITreeAttribute tree) => tree.SetString("foundryStatus", status);
    public override bool OnTesselation(ITerrainMeshPool pool, ITesselatorAPI tess)
    {
        if (renderer==null || Api is not ICoreClientAPI client) return false;
        if (tapOpen && status=="pouring") Mesh(client, Block, pool, tess, "open-tap", Front);
        return true;
    }
    public override void GetBlockInfo(IPlayer player, StringBuilder text)
    {
        if (!Writable) { text.AppendLine(Lang.Get("gearwright:foundry-readonly")); return; }
        text.AppendLine(Lang.Get("gearwright:foundry-temperature", temperature, (int)Math.Ceiling(burnSeconds)));
        text.AppendLine(Lang.Get(tapOpen ? "gearwright:tap-open" : "gearwright:tap-closed"));
        foreach (var stack in charge) text.AppendLine(Lang.Get("gearwright:foundry-charge", stack.StackSize, stack.GetName()));
        if (metal != null) text.AppendLine(Lang.Get("gearwright:foundry-bath", units, new ItemStack(metal).GetName()));
        text.AppendLine(Lang.Get("gearwright:foundry-" + status));
    }
}
