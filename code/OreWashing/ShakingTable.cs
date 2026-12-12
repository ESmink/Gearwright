using System;
using System.Text;
using Gearwright.Hydraulics;
using Gearwright.Mechanics;
using Gearwright.Steam;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace Gearwright.OreWashing;

public sealed class ShakingTable : BlockEntityContainer
{
    private const int ChuteSeat = 1, CrusherApron = 2;
    private readonly WashInventory slots;
    private readonly MechanicalLoadTerminal load;
    private WashState state = new();
    private string status = "feed";
    private int fitting;
    private ITreeAttribute? frozen;
    private ITreeAttribute? inventoryTemplate;
    private ShakingTableRenderer? renderer;
    private long nextPickup;
    public ShakingTable()
    {
        slots = new WashInventory(this);
        load = new MechanicalLoadTerminal(this, .055f);
    }
    public override InventoryBase Inventory => slots;
    public override string InventoryClassName => "gearwrightwash";
    internal bool Writable => state.Writable && frozen == null;
    internal bool Washing => status == "wash";
    internal BlockShakingTable Table => (BlockShakingTable)Block;
    internal BlockPos Tail => Pos.AddCopy(Table.Tail);
    internal bool Mirrored => state.Mirrored;
    internal BlockFacing SupplySide => Mirrored ? Table.Aisle : Table.Aisle.Opposite;

    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);
        slots.SlotModified += Changed;
        if (api is ICoreClientAPI client)
        {
            renderer = new ShakingTableRenderer(this, client);
            client.Event.RegisterRenderer(renderer, EnumRenderStage.Opaque, "gearwright-shaking-table");
        }
        else RegisterGameTickListener(Tick, 125);
    }

    private void Changed(int slot) => MarkDirty();
    internal bool Accessible(BlockPos pos) => Api.World.BlockAccessor.GetChunkAtBlockPos(pos) != null &&
        SteamWorkshopSystem.SameClaim(Api.World, Pos, pos);
    internal bool HasTail() => Accessible(Tail) && Api.World.BlockAccessor.GetBlock(Tail) is BlockMultiblock part &&
        part.GetControlBlockPos(Tail).Equals(Pos);

    private bool HasAxle(BlockFacing side) => BlockShakingTable.HasAxle(Api.World, Pos, side);

    internal BEBehaviorMPBase? Shaft() => HasAxle(SupplySide) ?
        Api.World.BlockAccessor.GetBlockEntity(Pos.AddCopy(SupplySide))?.GetBehavior<BEBehaviorMPBase>() : null;

    private void RedrawPipeEnds()
    {
        foreach (var side in new[] { Table.Aisle, Table.Aisle.Opposite })
        {
            var pos = Tail.AddCopy(side);
            if (Accessible(pos)) Api.World.BlockAccessor.MarkBlockDirty(pos);
        }
    }

    internal void Tick(float seconds)
    {
        if (!Writable) { load.LeaveNetwork(); return; }
        if (!HasTail()) { Stop("frame"); return; }
        if (!HasAxle(SupplySide) && HasAxle(SupplySide.Opposite))
        {
            load.LeaveNetwork();
            state.Mirrored = !Mirrored;
            RedrawPipeEnds();
            MarkDirty(true);
        }
        var world = Api.World;
        var above = Pos.UpCopy();
        var crusher = Pos.AddCopy(Table.Tail.Opposite).Up();
        int nextFitting = Accessible(above) && world.BlockAccessor.GetBlockEntity(above) is BlockEntityItemFlow flow &&
            Array.IndexOf(flow.PushFaces ?? [], BlockFacing.DOWN) >= 0 ? ChuteSeat : 0;
        if (Accessible(crusher) && world.BlockAccessor.GetBlock(crusher).Code is { Domain: "game" } code &&
            code.Path == "pulverizerframe-" + Table.Aisle.Code) nextFitting |= CrusherApron;
        if (fitting != nextFitting) { fitting = nextFitting; MarkDirty(true); }
        if ((fitting & CrusherApron) != 0 && world.ElapsedMilliseconds >= nextPickup)
        {
            nextPickup = world.ElapsedMilliseconds + 1000;
            CatchFeed();
        }
        var feed = slots[0].Itemstack;
        string? mineral = OreWashingSystem.NuggetMineral(feed?.Collectible);
        if (feed == null || feed.StackSize < 1 || mineral == null) { Stop("feed"); return; }
        var nugget = world.GetItem(new AssetLocation("game", "nugget-" + mineral));
        bool legacyFeed = feed.Collectible is ItemWashFeed;
        int yield = legacyFeed ? state.NuggetYield(mineral) : 1;
        if (nugget == null || !Room(slots[1], nugget, yield))
        { Stop("drawers"); return; }
        var side = SupplySide;
        var port = Tail.AddCopy(side);
        if (!Accessible(port) || world.BlockAccessor.GetBlockEntity(port) is not BlockEntityFluidPipe { CanWriteState: true } pipe ||
            !pipe.CanConnect(side.Opposite) || pipe.CurrentContentCode?.ToString() != HydraulicCodes.FreshWater ||
            pipe.ContentAmountLitres < WashState.WaterPerPortion) { Stop("water"); return; }
        var shaft = Shaft();
        if (shaft?.Network is not { Valid: true, fullyLoaded: true } net ||
            !net.nodes.TryGetValue(Pos.AddCopy(side), out var node) || !ReferenceEquals(node, shaft) ||
            !float.IsFinite(shaft.GearedRatio) || !float.IsFinite(net.Speed) || !load.Attach(net))
        { Stop("shaft"); return; }
        load.GearedRatio = Math.Abs(shaft.GearedRatio);
        double turns = Math.Abs((double)net.Speed * shaft.GearedRatio) * 5 / Math.Tau;
        if (turns < .001) { SetStatus("shaft"); return; }
        SetStatus("wash");
        if (!float.IsFinite(seconds)) return;
        state.Work = Math.Min(WashState.MaxSavedTurns, state.Work + turns * Math.Clamp(seconds, 0, .125));
        if (state.Work >= WashState.TurnsPerPortion)
        {
            SteamMachine.Take(pipe, HydraulicCodes.FreshWater, WashState.WaterPerPortion, side.Opposite);
            slots[0].TakeOut(1);
            Add(slots[1], nugget, yield);
            if (legacyFeed) state.RecordPortion(mineral);
            state.Work -= WashState.TurnsPerPortion;
            slots[1].MarkDirty();
        }
        MarkDirty();
    }

    internal static bool Room(ItemSlot slot, Item item, int amount) =>
        (slot.Empty || slot.Itemstack.Collectible == item) && slot.StackSize <= item.MaxStackSize-amount;
    private static void Add(ItemSlot slot, Item item, int amount)
    {
        if (slot.Empty) slot.Itemstack = new ItemStack(item, amount);
        else slot.Itemstack.StackSize += amount;
    }

    private void CatchFeed()
    {
        var stored = slots[0].Itemstack;
        if (stored != null && stored.StackSize >= stored.Collectible.MaxStackSize) return;
        var center = Pos.ToVec3d().Add(.5, 1.02, .5);
        var item = Api.World.GetNearestEntity(center, .64f, .23f, e =>
            e is EntityItem drop && drop.Alive && drop.Pos.Dimension == Pos.dimension &&
            Math.Abs(drop.Pos.X-center.X) < .47 && Math.Abs(drop.Pos.Z-center.Z) < .47 &&
            drop.Itemstack != null && OreWashingSystem.NuggetMineral(drop.Itemstack.Collectible) != null &&
            (stored == null || stored.Collectible == drop.Itemstack.Collectible)) as EntityItem;
        if (item == null) return;
        // Transfer the whole entity or leave it available to the next tick.
        if (item.Itemstack.StackSize > item.Itemstack.Collectible.MaxStackSize-slots[0].StackSize) return;
        var source = new DummySlot(item.Itemstack.Clone());
        if (source.TryPutInto(Api.World, slots[0], source.StackSize) > 0)
        {
            if (source.Empty) item.Die();
            else item.Itemstack = source.Itemstack;
        }
    }

    private void SetStatus(string value)
    {
        if (status == value) return;
        status = value;
        MarkDirty(true);
    }
    private void Stop(string value) { load.LeaveNetwork(); SetStatus(value); }

    internal bool Interact(IPlayer player)
    {
        if (!Writable || !HasTail()) return false;
        var hand = player.InventoryManager.ActiveHotbarSlot;
        if (OreWashingSystem.NuggetMineral(hand.Itemstack?.Collectible) != null)
        {
            if (Api.Side == EnumAppSide.Server) hand.TryPutInto(Api.World, slots[0], hand.StackSize);
            return true;
        }
        if (!hand.Empty) return false;
        var source = slots[1];
        if (source.Empty) source = slots[0];
        if (source.Empty) return false;
        if (Api.Side == EnumAppSide.Server) source.TryPutInto(Api.World, hand, source.StackSize);
        return true;
    }

    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world)
    {
        bool oldSide = Mirrored;
        state = WashState.Read(tree[WashState.Key]);
        var inventory = tree["inventory"];
        frozen = state.Writable && ValidInventory(inventory, state.SourceVersion) ? null : tree.Clone();
        if (!Writable)
        {
            world.Logger.Error("[Gearwright] Malformed or newer shaking table at {0}. Its state and inventory are read-only.", Pos);
            return;
        }
        inventoryTemplate = (inventory as ITreeAttribute)?.Clone();
        base.FromTreeAttributes(tree, world);
        status = tree.GetString("washStatus", "feed");
        fitting = tree.GetInt("washFitting");
        if (Api?.Side == EnumAppSide.Client && Block is BlockShakingTable && oldSide != Mirrored)
            RedrawPipeEnds();
    }
    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        if (frozen != null)
        {
            foreach (var pair in frozen) tree[pair.Key] = pair.Value.Clone();
            return;
        }
        base.ToTreeAttributes(tree);
        if (inventoryTemplate != null && tree.GetTreeAttribute("inventory") is { } current)
        {
            var merged = inventoryTemplate.Clone();
            var oldSlots = merged.GetTreeAttribute("slots");
            var newSlots = current.GetTreeAttribute("slots");
            for (int i = 0; i < slots.Count; i++)
            {
                string key = i.ToString();
                if (newSlots[key] is { } stack) oldSlots[key] = stack;
                else oldSlots.RemoveAttribute(key);
            }
            foreach (var pair in current)
                if (pair.Key != "slots") merged[pair.Key] = pair.Value;
            tree["inventory"] = merged;
        }
        tree[WashState.Key] = state.Write();
        tree.SetString("washStatus", status);
        tree.SetInt("washFitting", fitting);
    }

    private static bool ValidInventory(IAttribute? attribute, int version)
    {
        if (attribute == null) return true;
        int count = version == 1 ? 3 : 2;
        if (attribute is not ITreeAttribute doc || doc["qslots"] is not IntAttribute slotCount || slotCount.value != count ||
            doc["slots"] is not ITreeAttribute items) return false;
        for (int i = 0; i < count; i++)
        {
            string key = i.ToString();
            if (items.HasAttribute(key) && (items[key] is not ItemstackAttribute || items.GetItemstack(key)?.StackSize is not > 0))
                return false;
        }
        return true;
    }

    public override void GetBlockInfo(IPlayer player, StringBuilder text)
    {
        text.AppendLine(Lang.Get("gearwright:wash-status-"+(Writable ? status : "readonly")));
        foreach (var slot in slots) if (!slot.Empty) text.AppendLine($"{slot.StackSize} × {slot.Itemstack.GetName()}");
    }
    public override bool OnTesselation(ITerrainMeshPool pool, ITesselatorAPI tess)
    {
        if (Api is not ICoreClientAPI client || renderer == null) return false;
        void Attach(string name)
        {
            var shape = Shape.TryGet(client, $"gearwright:shapes/block/shaking-table-{name}.json");
            tess.TesselateShape(Block, shape, out var mesh, new Vec3f());
            mesh.Rotate(new Vec3f(.5f,.5f,.5f), 0, -Table.Aisle.Index*GameMath.PIHALF, 0);
            pool.AddMeshData(mesh);
        }
        if ((fitting & ChuteSeat) != 0) Attach("chute-seat");
        if ((fitting & CrusherApron) != 0) Attach("crusher-apron");
        return true;
    }
    private void Release() { slots.SlotModified -= Changed; load.LeaveNetwork(); renderer?.Dispose(); renderer = null; }
    public override void OnBlockRemoved() { Release(); base.OnBlockRemoved(); }
    public override void OnBlockUnloaded() { Release(); base.OnBlockUnloaded(); }

    private sealed class WashInventory(ShakingTable table) : InventoryGeneric(2, null!, null!)
    {
        public override bool CanContain(ItemSlot sink, ItemSlot source) =>
            table.Writable && sink == this[0] && OreWashingSystem.NuggetMineral(source.Itemstack?.Collectible) != null && base.CanContain(sink, source);
        public override ItemSlot GetAutoPushIntoSlot(BlockFacing at, ItemSlot source) =>
            table.Writable && at == BlockFacing.UP && OreWashingSystem.NuggetMineral(source.Itemstack?.Collectible) != null &&
            table.HasTail() && table.Accessible(table.Pos.AddCopy(at)) ? this[0] : null!;
        public override ItemSlot GetAutoPullFromSlot(BlockFacing at) =>
            table.Writable && at == BlockFacing.DOWN && table.HasTail() && table.Accessible(table.Pos.AddCopy(at)) ? this[1] : null!;
    }
}
