using System;
using Gearwright.Pneumatics;
using Gearwright.Steam;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace Gearwright.OreWashing;

public sealed class BlockShakingTable : Block, IMultiBlockColSelBoxes
{
    internal BlockFacing Aisle => BlockFacing.FromCode(Variant["facing"]) ?? BlockFacing.NORTH;
    internal BlockFacing Tail => Aisle.GetCW();

    public override bool TryPlaceBlock(IWorldAccessor world, IPlayer player, ItemStack stack, BlockSelection selection, ref string failureCode)
    {
        return Rendering.TablePlacementPreview.Place(world, player, this, stack, selection, ref failureCode);
    }

    internal bool InitialMirror(IWorldAccessor world, BlockPos pos) =>
        !HasAxle(world,pos,Aisle.Opposite) && HasAxle(world,pos,Aisle);

    internal static bool HasAxle(IWorldAccessor world, BlockPos pos, BlockFacing side)
    {
        var drive = pos.AddCopy(side);
        return world.BlockAccessor.GetChunkAtBlockPos(drive)!=null && SteamWorkshopSystem.SameClaim(world,pos,drive) &&
            world.BlockAccessor.GetBlock(drive) is BlockAxle axle && axle.IsOrientedTo(side);
    }

    public override bool CanPlaceBlock(IWorldAccessor world, IPlayer player, BlockSelection selection, ref string failureCode)
    {
        var tail = selection.Position.AddCopy(Tail);
        if (!world.BlockAccessor.IsValidPos(tail) || world.BlockAccessor.GetChunkAtBlockPos(tail) == null ||
            !world.BlockAccessor.GetBlock(tail).IsReplacableBy(this))
        { failureCode = "notenoughspace"; return false; }
        if (!SteamWorkshopSystem.SameClaim(world, selection.Position, tail) ||
            player != null && !world.Claims.TryAccess(player, tail, EnumBlockAccessFlags.BuildOrBreak))
        { failureCode = "claimed"; return false; }
        if (world.GetIntersectingEntities(tail, TailBox(), entity => entity.IsInteractable).Length != 0)
        { failureCode = "entityintersecting"; return false; }
        return base.CanPlaceBlock(world, player, selection, ref failureCode);
    }

    private static Cuboidf[] TailBox() => [new(.02f, 0, .02f, .98f, .68f, .98f)];
    public Cuboidf[] MBGetSelectionBoxes(IBlockAccessor accessor, BlockPos pos, Vec3i offset) => TailBox();
    public Cuboidf[] MBGetCollisionBoxes(IBlockAccessor accessor, BlockPos pos, Vec3i offset) => TailBox();

    public override void OnBlockBroken(IWorldAccessor world, BlockPos pos, IPlayer player, float multiplier = 1)
    {
        var tail = pos.AddCopy(Tail);
        if (world.BlockAccessor.GetChunkAtBlockPos(tail) == null ||
            world.BlockAccessor.GetBlockEntity(pos) is ShakingTable { Writable: false } ||
            player != null && (!world.Claims.TryAccess(player, tail, EnumBlockAccessFlags.BuildOrBreak) ||
                               !world.Claims.TryAccess(player, pos, EnumBlockAccessFlags.BuildOrBreak))) return;
        base.OnBlockBroken(world, pos, player, multiplier);
    }

    public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer player, BlockSelection selection)
    {
        if (world.BlockAccessor.GetBlockEntity(selection.Position) is not ShakingTable table ||
            !PneumaticPlacement.InReach(player, selection.Position) ||
            !world.Claims.TryAccess(player, selection.Position, EnumBlockAccessFlags.Use) ||
            !world.Claims.TryAccess(player, selection.Position.AddCopy(Tail), EnumBlockAccessFlags.Use)) return false;
        return table.Interact(player);
    }
}

public sealed class ShakingTableFootprint : BlockBehaviorMultiblock
{
    public ShakingTableFootprint(Block block) : base(block) { }

    public override void OnBlockRemoved(IWorldAccessor world, BlockPos pos, ref EnumHandling handling)
    {
        var tail = pos.AddCopy(((BlockShakingTable)block).Tail);
        if (world.BlockAccessor.GetChunkAtBlockPos(tail) != null &&
            world.BlockAccessor.GetBlock(tail) is BlockMultiblock part && part.GetControlBlockPos(tail).Equals(pos))
            world.BlockAccessor.SetBlock(0, tail);
        world.BlockAccessor.MarkBlockModified(pos);
        handling = EnumHandling.PassThrough;
    }
}
