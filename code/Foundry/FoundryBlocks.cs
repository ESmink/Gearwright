using System;
using System.Linq;
using Gearwright.Pneumatics;
using Gearwright.Steam;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Gearwright.Foundry;

public sealed class FoundrySystem : ModSystem
{
    public override void Start(ICoreAPI api)
    {
        api.RegisterBlockClass("GearwrightCrucibleFurnace", typeof(BlockCrucibleFurnace));
        api.RegisterBlockEntityClass("GearwrightCrucibleFurnace", typeof(CrucibleFurnace));
        api.RegisterBlockClass("GearwrightOpeningBloomery", typeof(BlockOpeningBloomery));
        api.RegisterBlockEntityClass("GearwrightOpeningBloomery", typeof(OpeningBloomery));
        api.RegisterBlockClass("GearwrightCastingChannel", typeof(BlockCastingChannel));
        api.RegisterBlockEntityClass("GearwrightCastingChannel", typeof(CastingChannel));
        api.RegisterBlockBehaviorClass("GearwrightFurnaceFootprint", typeof(ProcessVatFootprint));
        api.RegisterBlockBehaviorClass("GearwrightMoldSeat", typeof(MoldSeat));
        api.RegisterBlockEntityBehaviorClass("GearwrightMoldHopper", typeof(MoldHopper));
    }
}

public abstract class FoundryEntity : BlockEntity
{
    internal abstract string Key { get; }
    internal abstract bool Read(ITreeAttribute doc, IWorldAccessor world);
    internal abstract void Write(ITreeAttribute doc);
    internal abstract bool Interact(IPlayer player, BlockSelection selection);
    protected virtual void ReadDisplay(ITreeAttribute tree, IWorldAccessor world) { }
    protected virtual void WriteDisplay(ITreeAttribute tree) { }
    protected ITreeAttribute Template { get; private set; } = new TreeAttribute();
    internal virtual bool PackOnDrop => true;
    private ITreeAttribute? frozen;
    internal bool Writable => frozen == null;
    internal BlockFacing Front => BlockFacing.FromCode(Block.Variant["facing"]);
    internal ITreeAttribute Pack()
    {
        var doc = Template.Clone();
        doc.SetInt("schemaVersion", 1);
        Write(doc);
        return doc;
    }
    internal bool Load(IAttribute? source, IWorldAccessor world)
    {
        if (source == null) return true;
        if (source is not ITreeAttribute doc || doc["schemaVersion"] is not IntAttribute { value: 1 } || !Read(doc, world)) return false;
        Template = doc.Clone();
        return true;
    }
    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world)
    {
        if (!Load(tree[Key], world))
        {
            frozen = tree.Clone();
            world.Logger.Error("[Gearwright] Unrecognized or damaged {0} at {1}. Its saved state is read-only.", Key, Pos);
            return;
        }
        frozen = null;
        base.FromTreeAttributes(tree, world);
        ReadDisplay(tree, world);
    }
    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        if (frozen != null) { foreach (var pair in frozen) tree[pair.Key] = pair.Value.Clone(); return; }
        base.ToTreeAttributes(tree);
        tree[Key] = Pack();
        WriteDisplay(tree);
    }
    public override void OnBlockPlaced(ItemStack? stack = null)
    {
        base.OnBlockPlaced(stack);
        if (stack?.Attributes[Key] != null) Load(stack.Attributes[Key], Api.World);
    }
    internal static void Mesh(ICoreClientAPI api, Block block, ITerrainMeshPool pool, ITesselatorAPI tess, string part, BlockFacing facing)
    {
        var shape = Shape.TryGet(api, "gearwright:shapes/block/foundry/" + part + ".json");
        if (shape == null) return;
        tess.TesselateShape(block, shape, out var mesh, new Vec3f());
        mesh.Rotate(new Vec3f(.5f,.5f,.5f), 0, -facing.Index * GameMath.PIHALF, 0);
        pool.AddMeshData(mesh);
    }
}

public abstract class FoundryBlock : Block
{
    protected abstract FoundryEntity NewState();
    protected virtual bool Permitted(IWorldAccessor world, IPlayer player, BlockPos pos, EnumBlockAccessFlags access) =>
        player == null || world.Claims.TryAccess(player, pos, access);
    public override bool TryPlaceBlock(IWorldAccessor world, IPlayer player, ItemStack stack, BlockSelection selection, ref string failureCode)
    {
        var state = NewState();
        if (!state.Load(stack.Attributes[state.Key], world)) { failureCode = "gearwright-foundry-readonly"; return false; }
        double x = player.Entity.Pos.X - selection.Position.X - .5, z = player.Entity.Pos.Z - selection.Position.Z - .5;
        string front = Math.Abs(x) > Math.Abs(z) ? (x > 0 ? "east" : "west") : (z > 0 ? "south" : "north");
        return world.GetBlock(CodeWithVariant("facing", front)) is FoundryBlock block &&
            block.CanPlaceBlock(world, player, selection, ref failureCode) && block.DoPlaceBlock(world, player, selection, stack);
    }
    public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer player, BlockSelection selection) =>
        world.BlockAccessor.GetBlockEntity(selection.Position) is FoundryEntity { Writable: true } entity &&
        PneumaticPlacement.InReach(player, selection.Position) && Permitted(world, player, selection.Position, EnumBlockAccessFlags.Use) &&
        entity.Interact(player, selection);
    public override ItemStack[] GetDrops(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float multiplier = 1)
    {
        var drops = base.GetDrops(world, pos, byPlayer, multiplier) ?? [];
        if (world.BlockAccessor.GetBlockEntity(pos) is FoundryEntity { Writable: true, PackOnDrop: true } state &&
            drops.FirstOrDefault(s => s.Collectible is FoundryBlock) is { } drop)
        {
            var packed = drop.Clone();
            packed.StackSize = 1;
            packed.Attributes[state.Key] = state.Pack();
            if (--drop.StackSize == 0) return drops.Select(s => s == drop ? packed : s).ToArray();
            return [.. drops, packed];
        }
        return drops;
    }
    public override void OnBlockBroken(IWorldAccessor world, BlockPos pos, IPlayer player, float multiplier = 1)
    {
        if (world.BlockAccessor.GetBlockEntity(pos) is FoundryEntity { Writable: true } &&
            Permitted(world, player, pos, EnumBlockAccessFlags.BuildOrBreak)) base.OnBlockBroken(world, pos, player, multiplier);
    }
}

public sealed class BlockCastingChannel : FoundryBlock
{
    protected override FoundryEntity NewState() => new CastingChannel();
    public override void OnNeighbourBlockChange(IWorldAccessor world, BlockPos pos, BlockPos neighbor)
    {
        base.OnNeighbourBlockChange(world, pos, neighbor);
        world.BlockAccessor.MarkBlockDirty(pos);
    }
}

public sealed class BlockCrucibleFurnace : FoundryTower, IBlockItemFlow
{
    public bool HasItemFlowConnectorAt(BlockFacing face) => face == BlockFacing.FromCode(Variant["facing"]).GetCCW();
    protected override FoundryEntity NewState() => new CrucibleFurnace();
    protected override Cuboidf[] UpperBox() => [new(.04f, 0, .04f, .96f, .49f, .96f), new(.15f,.49f,.15f,.85f,1,.85f)];
}

public sealed class BlockOpeningBloomery : FoundryTower, IBlockItemFlow
{
    public bool HasItemFlowConnectorAt(BlockFacing face) => face == BlockFacing.UP ||
        face == BlockFacing.FromCode(Variant["facing"]).Opposite;
    protected override FoundryEntity NewState() => new OpeningBloomery();
    protected override Cuboidf[] UpperBox() => [new(.02f,0,.02f,.98f,.84f,.98f),new(.17f,.84f,.17f,.83f,1,.83f)];
}

public abstract class FoundryTower : FoundryBlock, IMultiBlockColSelBoxes
{
    protected abstract Cuboidf[] UpperBox();
    public Cuboidf[] MBGetSelectionBoxes(IBlockAccessor accessor, BlockPos pos, Vec3i offset) => UpperBox();
    public Cuboidf[] MBGetCollisionBoxes(IBlockAccessor accessor, BlockPos pos, Vec3i offset) => UpperBox();
    protected override bool Permitted(IWorldAccessor world, IPlayer player, BlockPos pos, EnumBlockAccessFlags access) =>
        world.BlockAccessor.GetChunkAtBlockPos(pos.UpCopy()) != null && base.Permitted(world, player, pos, access) &&
        base.Permitted(world, player, pos.UpCopy(), access) && SteamWorkshopSystem.SameClaim(world, pos, pos.UpCopy());
    public override bool CanPlaceBlock(IWorldAccessor world, IPlayer player, BlockSelection selection, ref string failureCode)
    {
        var top = selection.Position.UpCopy();
        if (!world.BlockAccessor.IsValidPos(top) || world.BlockAccessor.GetChunkAtBlockPos(top) == null ||
            !world.BlockAccessor.GetBlock(top).IsReplacableBy(this)) { failureCode = "notenoughspace"; return false; }
        if (!Permitted(world, player, selection.Position, EnumBlockAccessFlags.BuildOrBreak)) { failureCode = "claimed"; return false; }
        if (world.GetIntersectingEntities(top, UpperBox(), entity => entity.IsInteractable).Length > 0) { failureCode = "entityintersecting"; return false; }
        return base.CanPlaceBlock(world, player, selection, ref failureCode);
    }
}
