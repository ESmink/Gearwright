using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Gearwright.Cartography;

/// <summary>Uses the engine's part placement and forwarding, with ownership-checked removal.</summary>
public sealed class BlockBehaviorCartographyMultiblock : BlockBehaviorMultiblock
{
    public BlockBehaviorCartographyMultiblock(Block block) : base(block) { }

    public override void OnBlockRemoved(IWorldAccessor world, BlockPos pos, ref EnumHandling handling)
    {
        // Never force-load a neighbour or remove a replacement belonging to another controller.
        foreach (Vec3i cell in CartographyTableGeometry.Cells(CartographyTableGeometry.Facing(block)))
        {
            if (cell.X == 0 && cell.Y == 0 && cell.Z == 0) continue;
            BlockPos partPos = pos.AddCopy(cell);
            if (world.BlockAccessor.GetChunkAtBlockPos(partPos) == null) continue;
            if (world.BlockAccessor.GetBlock(partPos) is BlockMultiblock part && part.GetControlBlockPos(partPos).Equals(pos))
                world.BlockAccessor.SetBlock(0, partPos);
        }
        world.BlockAccessor.MarkBlockModified(pos);
        handling = EnumHandling.PassThrough;
    }
}
