using System;
using System.Linq;
using System.Collections.Generic;
using Gearwright.Hydraulics;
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
        api.RegisterBlockEntityBehaviorClass("GearwrightCastingRecovery", typeof(CastingRecovery));
    }
}

public abstract class FoundryEntity : BlockEntity
{
    internal abstract string Key { get; }
    protected virtual int SchemaVersion => 1;
    protected virtual bool Migrate(ITreeAttribute doc) => false;
    internal abstract bool Read(ITreeAttribute doc, IWorldAccessor world);
    internal abstract void Write(ITreeAttribute doc);
    internal abstract bool Interact(IPlayer player, BlockSelection selection);
    protected virtual void ReadDisplay(ITreeAttribute tree, IWorldAccessor world) { }
    protected virtual void WriteDisplay(ITreeAttribute tree) { }
    protected ITreeAttribute Template { get; private set; } = new TreeAttribute();
    internal virtual bool PackOnDrop => true;
    internal virtual ITreeAttribute PackDrop() => Pack();
    private ITreeAttribute? frozen;
    internal bool Writable => frozen == null;
    internal BlockFacing Front => BlockFacing.FromCode(Block.Variant["facing"]);
    internal ITreeAttribute Pack()
    {
        var doc = Template.Clone();
        doc.SetInt("schemaVersion", SchemaVersion);
        Write(doc);
        return doc;
    }
    internal bool Load(IAttribute? source, IWorldAccessor world)
    {
        if (source == null) return true;
        if (source is not ITreeAttribute original || original["schemaVersion"] is not IntAttribute version ||
            version.value < 1 || version.value > SchemaVersion) return false;
        var doc = original.Clone();
        if (version.value < SchemaVersion && !Migrate(doc)) return false;
        if (doc.GetInt("schemaVersion") != SchemaVersion || !Read(doc, world)) return false;
        Template = doc;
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
        // CodeWithVariant drops the second word of a dashed base name.
        // Only the final segment is the facing, including on styled channels.
        var oriented = new AssetLocation(Code.Domain, Code.Path[..(Code.Path.LastIndexOf('-') + 1)] + front);
        return world.GetBlock(oriented) is FoundryBlock block &&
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
            packed.Attributes[state.Key] = state.PackDrop();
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
    public override void OnLoaded(ICoreAPI api)
    {
        base.OnLoaded(api);
        PlacedPriorityInteract=true;
    }
    internal static PipePlacement Plan(IWorldAccessor world,IPlayer player,BlockSelection hit)
    {
        var blocks=world.BlockAccessor;
        bool single=player.Entity.Controls.ShiftKey;
        var first=hit.Face.IsVertical ? null : single ? hit.Face : hit.Face.Opposite;
        int ports=0,mates=0;
        foreach (var face in BlockFacing.HORIZONTALS)
        {
            if (single && face!=first) continue;
            var pos=hit.Position.AddCopy(face);
            if (blocks.GetChunkAtBlockPos(pos)==null || !SteamWorkshopSystem.SameClaim(world,hit.Position,pos)) continue;
            var node=blocks.GetBlockEntity(pos);
            if (node is CastingChannel { Writable:true } adjacent)
            {
                if (!adjacent.Has(face.Opposite))
                {
                    if (face!=first || single) continue;
                    mates|=1<<face.Index;
                }
                ports|=1<<face.Index;
            }
            else if (node is CrucibleFurnace furnace ? furnace.Spout==face.Opposite : face==first)
                ports|=1<<face.Index;
        }
        return new PipePlacement(ports,mates,ports);
    }

    internal static bool MayJoin(IWorldAccessor world,IPlayer player,BlockPos pos,int mates)
    {
        foreach (var face in BlockFacing.HORIZONTALS)
            if ((mates & 1<<face.Index)!=0 && !PipePlacement.MayBuild(world,player,pos.AddCopy(face))) return false;
        return true;
    }

    public override bool TryPlaceBlock(IWorldAccessor world,IPlayer player,ItemStack stack,BlockSelection selection,ref string failureCode)
    {
        var pos=selection.Position;
        var plan=Plan(world,player,selection);
        if (!MayJoin(world,player,pos,plan.Mates)) { failureCode="claimed"; return false; }
        if (!base.TryPlaceBlock(world,player,stack,selection,ref failureCode)) return false;
        if (world.Side==EnumAppSide.Server && world.BlockAccessor.GetBlockEntity(pos) is CastingChannel tile)
        {
            tile.Configure(plan.Ports);
            foreach (var face in BlockFacing.HORIZONTALS)
                if ((plan.Mates & 1<<face.Index)!=0 &&
                    world.BlockAccessor.GetBlockEntity(pos.AddCopy(face)) is CastingChannel mate)
                    mate.SetPort(face.Opposite,true);
        }
        return true;
    }

    public override Cuboidf[] GetSelectionBoxes(IBlockAccessor accessor,BlockPos pos)
    {
        var boxes=new List<Cuboidf> { new(.18f,0,.18f,.82f,.46f,.82f) };
        if (accessor.GetBlockEntity(pos) is CastingChannel tile)
            foreach (var face in BlockFacing.HORIZONTALS)
                if (tile.Has(face)) boxes.Add(new Cuboidf(.30f,.29f,0,.70f,.68f,.31f)
                    .RotatedCopy(0,-face.Index*90,0,new Vec3d(.5,.5,.5)));
        return boxes.ToArray();
    }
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
