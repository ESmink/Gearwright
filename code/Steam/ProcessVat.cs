using System;
using System.Text;
using Gearwright.Hydraulics;
using Gearwright.Mechanics;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace Gearwright.Steam;

public sealed class ProcessVat : BlockEntity, IHydraulicNetworkNode
{
    internal VatBatch Batch { get; private set; } = new();
    private ITreeAttribute? frozen;
    private string status = "load";
    private readonly MechanicalLoadTerminal load;
    private ProcessVatRenderer? renderer;
    internal bool Writable => frozen == null;
    internal BlockFacing Front => ((BlockProcessVat)Block).Front;
    internal BlockFacing SteamFace => Front.GetCCW();
    internal BlockPos DrivePos => Pos.UpCopy().Add(Front.Opposite);
    public BlockPos Position => Pos;
    public ProcessVat() => load = new(this, .06f);
    public bool CanConnect(BlockFacing face) => Writable && face == SteamFace && Accessible(Pos.AddCopy(face));
    public void SetNetworkState(AssetLocation? code, double pressure, string state, BlockFacing? flow) { }
    private bool Accessible(BlockPos at) => Api.World.BlockAccessor.GetChunkAtBlockPos(at) != null &&
        SteamWorkshopSystem.SameClaim(Api.World, Pos, at);
    private bool Assembled() => Accessible(Pos.UpCopy()) && Api.World.BlockAccessor.GetBlock(Pos.UpCopy()) is BlockMultiblock part &&
        part.GetControlBlockPos(Pos.UpCopy()).Equals(Pos);
    internal BEBehaviorMPBase? Shaft()
    {
        var at = DrivePos;
        return Accessible(at) && Api.World.BlockAccessor.GetBlock(at) is BlockAxle axle && axle.IsOrientedTo(Front) ?
            Api.World.BlockAccessor.GetBlockEntity(at)?.GetBehavior<BEBehaviorMPBase>() : null;
    }
    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);
        if (api is ICoreClientAPI client)
        {
            renderer = new(this, client);
            client.Event.RegisterRenderer(renderer, EnumRenderStage.Opaque, "gearwright-process-vat");
        }
        else RegisterGameTickListener(Tick, 250);
    }
    private void Status(string value)
    {
        if (status == value) return;
        status = value;
        MarkDirty();
    }
    private void Idle(string value) { load.LeaveNetwork(); Status(value); }
    internal void Tick(float seconds)
    {
        if (!Writable || !Assembled()) { Idle("frame"); return; }
        if (Batch.Remaining > 0) { Idle("ready"); return; }
        double now = Api.World.Calendar.TotalHours;
        if (!double.IsFinite(now) || now < 0) return;
        if (Batch.RestUntil >= 0)
        {
            Batch.FinishRest(now);
            Idle(Batch.Remaining > 0 ? "ready" : "rest");
            return;
        }
        if (Batch.Recipe is not { } recipe || Batch.Count < recipe.Ingredients) { Idle("load"); return; }
        if (!Batch.Full) { Idle("water"); return; }
        var shaft = Shaft();
        if (shaft?.Network is not { Valid: true, fullyLoaded: true } net ||
            !net.nodes.TryGetValue(DrivePos, out var node) || !ReferenceEquals(shaft, node) ||
            !float.IsFinite(net.Speed) || !float.IsFinite(shaft.GearedRatio) || !float.IsFinite(seconds) ||
            !load.Attach(net)) { Idle("axle"); return; }
        load.GearedRatio = Math.Abs(shaft.GearedRatio);
        double turns = Math.Min(recipe.Turns - Batch.Turns,
            Math.Abs((double)net.Speed * shaft.GearedRatio) * 5 / Math.Tau * Math.Clamp(seconds, 0, .25f));
        if (turns <= 0) { Status("axle"); return; }
        if (recipe.Heated)
        {
            var pos = Pos.AddCopy(SteamFace);
            var pipe = Accessible(pos) ? Api.World.BlockAccessor.GetBlockEntity(pos) as BlockEntityFluidPipe : null;
            if (pipe is not { CanWriteState: true } || !pipe.CanConnect(SteamFace.Opposite)) { Idle("steam"); return; }
            turns = SteamMachine.Take(pipe, HydraulicCodes.Steam, turns, SteamFace.Opposite);
            if (turns <= 0) { Idle("steam"); return; }
        }
        Batch.Stir(turns, now);
        if (Batch.Locked) Idle(Batch.Remaining > 0 ? "ready" : "rest");
        else Status("stir");
        MarkDirty();
    }

    private ItemStack? IngredientStack()
    {
        if (Batch.Count == 0) return null;
        var stack = new ItemStack(Api.World.GetItem(new AssetLocation(Batch.Ingredient)), Batch.Count);
        stack.Attributes = Batch.Attributes.Clone();
        return stack;
    }
    internal bool Interact(IPlayer player)
    {
        if (!Writable || !Assembled()) return false;
        var hand = player.InventoryManager.ActiveHotbarSlot;
        if (hand.Itemstack?.Collectible is BlockLiquidContainerBase container && container.AllowHeldLiquidTransfer)
        {
            if (Api.Side == EnumAppSide.Server)
                container.SplitStackAndPerformAction(player.Entity, hand, stack => TransferLiquid(container, stack));
            return true;
        }
        if (hand.Empty)
        {
            if (Batch.Recipe == null || Batch.RestUntil >= 0 || (Batch.Remaining > 0 && Batch.Recipe.Liquid)) return false;
            if (Api.Side == EnumAppSide.Server)
            {
                if (Batch.Remaining > 0)
                {
                    hand.Itemstack = new ItemStack(Api.World.GetItem(new AssetLocation(Batch.Recipe.Product)), Batch.Remaining);
                    Batch.TakeProduct(Batch.Remaining);
                }
                else { hand.Itemstack = IngredientStack(); Batch.RemoveIngredients(Batch.Count); }
                hand.MarkDirty(); MarkDirty(true);
            }
            return true;
        }
        string code = hand.Itemstack!.Collectible.Code.ToString();
        var recipe = VatRecipe.For(code);
        if (Batch.Locked || recipe == null || Api.World.GetItem(new AssetLocation(recipe.Product)) == null ||
            (Batch.Count > 0 && Batch.Ingredient != code) || Batch.Count >= recipe.Ingredients || Batch.Water > recipe.Water) return false;
        if (Api.Side == EnumAppSide.Server)
        {
            var target = new DummySlot(IngredientStack());
            if (hand.TryPutInto(Api.World, target, recipe.Ingredients - Batch.Count) > 0 && target.Itemstack != null)
            {
                Batch.Store(target.Itemstack, recipe);
                MarkDirty(true);
            }
        }
        return true;
    }
    internal int TransferLiquid(BlockLiquidContainerBase vessel, ItemStack held)
    {
        var recipe = Batch.Recipe;
        var content = vessel.GetContent(held);
        if (Batch.Remaining > 0 && recipe is { Liquid: true })
        {
            var product = new ItemStack(Api.World.GetItem(new AssetLocation(recipe.Product)), Batch.Remaining);
            int moved = vessel.TryPutLiquid(held, product, Batch.Remaining / 100f);
            if (moved > 0) { Batch.TakeProduct(moved); MarkDirty(true); }
            return moved;
        }
        if (Batch.Locked) return 0;
        if (recipe != null && content?.Collectible.Code.ToString() == HydraulicCodes.FreshWater && Batch.Water < recipe.Water)
        {
            var taken = vessel.TryTakeContent(held, recipe.Water - Batch.Water);
            if (taken == null) return 0;
            Batch.ChangeWater(taken.StackSize); MarkDirty(true);
            return taken.StackSize;
        }
        if (Batch.Water > 0 && (content == null || recipe == null))
        {
            var water = new ItemStack(Api.World.GetItem(new AssetLocation(HydraulicCodes.FreshWater)), Batch.Water);
            int moved = vessel.TryPutLiquid(held, water, Batch.Water / 100f);
            if (moved > 0) { Batch.ChangeWater(-moved); MarkDirty(true); }
            return moved;
        }
        return 0;
    }
    public override void GetBlockInfo(IPlayer player, StringBuilder text)
    {
        text.AppendLine(Lang.Get("gearwright:vat-status-" + (Writable ? status : "readonly")));
        var recipe = Batch.Recipe;
        if (recipe == null)
        {
            if (Batch.Water > 0) text.AppendLine(Lang.Get("gearwright:vat-water-left", Batch.Water / 100d));
            return;
        }
        if (Batch.Remaining > 0)
        {
            var item = Api.World.GetItem(new AssetLocation(recipe.Product));
            text.AppendLine(Lang.Get(recipe.Liquid ? "gearwright:vat-liquid-ready" : "gearwright:vat-solid-ready",
                recipe.Liquid ? Batch.Remaining / 100d : Batch.Remaining, new ItemStack(item).GetName()));
            return;
        }
        text.AppendLine(Lang.Get("gearwright:vat-ingredients", Batch.Count, recipe.Ingredients, IngredientStack()!.GetName()));
        if (recipe.Water > 0) text.AppendLine(Lang.Get("gearwright:vat-water-level", Batch.Water / 100d, recipe.Water / 100d));
        if (Batch.RestUntil >= 0) text.AppendLine(Lang.Get("gearwright:vat-hours", Math.Max(0, Math.Ceiling(Batch.RestUntil - Api.World.Calendar.TotalHours))));
        else if (Batch.Full) text.AppendLine(Lang.Get("gearwright:vat-turns", (int)Batch.Turns, recipe.Turns));
    }
    public override void OnBlockPlaced(ItemStack? byItemStack = null)
    {
        base.OnBlockPlaced(byItemStack);
        if (byItemStack?.Attributes[VatBatch.Key] != null && VatBatch.Read(byItemStack.Attributes[VatBatch.Key], Api.World) is { } batch)
        { Batch = batch; MarkDirty(true); }
    }
    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world)
    {
        var batch = VatBatch.Read(tree[VatBatch.Key], world);
        if (batch == null)
        {
            frozen = tree.Clone();
            world.Logger.Error("[Gearwright] Unrecognized or damaged process vat at {0}. Its batch is read-only.", Pos);
            return;
        }
        var previous = (Batch.Recipe?.Surface, Batch.FillFraction);
        frozen = null;
        base.FromTreeAttributes(tree, world);
        Batch = batch;
        status = tree.GetString("vatStatus", "load");
        if (Api is ICoreClientAPI && previous != (batch.Recipe?.Surface, batch.FillFraction)) Api.World.BlockAccessor.MarkBlockDirty(Pos);
    }
    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        if (frozen != null) { foreach (var pair in frozen) tree[pair.Key] = pair.Value.Clone(); return; }
        base.ToTreeAttributes(tree);
        tree[VatBatch.Key] = Batch.Write();
        tree.SetString("vatStatus", status);
    }
    public override bool OnTesselation(ITerrainMeshPool pool, ITesselatorAPI tess)
    {
        if (Api is not ICoreClientAPI client || renderer == null) return false;
        if (Batch.Recipe is { } recipe)
        {
            var surface = Shape.TryGet(client, $"gearwright:shapes/block/process-vat-surface-{recipe.Surface}.json");
            tess.TesselateShape(Block, surface, out var mesh, new Vec3f());
            mesh.Translate(0, (float)((Batch.FillFraction - 1) * 9.5 / 16), 0);
            mesh.Rotate(new Vec3f(.5f,.5f,.5f), 0, -Front.Index*GameMath.PIHALF, 0);
            pool.AddMeshData(mesh);
        }
        return true;
    }
    private void Release() { load.LeaveNetwork(); renderer?.Dispose(); renderer = null; }
    public override void OnBlockRemoved() { Release(); base.OnBlockRemoved(); }
    public override void OnBlockUnloaded() { Release(); base.OnBlockUnloaded(); }
}
