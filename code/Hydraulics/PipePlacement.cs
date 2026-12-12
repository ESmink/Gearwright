using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Gearwright.Hydraulics;

/// <summary>Six-bit masks, indexed by BlockFacing. Only the deliberately targeted
/// copper socket (or the two ends of an irrigator) may open a closed neighbour.</summary>
internal readonly record struct PipePlacement(int Ports, int Mates, int Connected)
{
    internal static int Bit(BlockFacing face) => 1 << face.Index;

    internal static PipePlacement Plan(IBlockAccessor blocks, BlockPos pos, BlockFacing first,
        bool single, bool irrigator = false)
    {
        int requested = Bit(first) | (irrigator ? Bit(first.Opposite) : 0);
        int ports = 0, mates = 0, connected = 0;
        foreach (var face in BlockFacing.ALLFACES)
        {
            int bit = Bit(face);
            bool targeted = (requested & bit) != 0;
            if (!targeted && (single || irrigator)) continue;
            var adjacent = pos.AddCopy(face);
            var node = blocks.GetBlockEntity(adjacent);
            if (node is IHydraulicNetworkNode socket && socket.CanConnect(face.Opposite))
                connected |= bit;
            else if (targeted && node is BlockEntityFluidPipe { CanWriteState: true } pipe &&
                     pipe is not BlockEntityIrrigatorPipe && pipe.GetAddon(face.Opposite) == HydraulicFaceAddon.None)
            {
                mates |= bit;
                connected |= bit;
            }
            // A plain wall or floor is a fallback, not an extra branch. Keep
            // deliberately targeted machine ports, including multiblock inlets.
            if ((connected & bit) != 0 || targeted && (node is IHydraulicNetworkNode ||
                blocks.GetBlock(adjacent) is BlockMultiblock)) ports |= bit;
        }
        return new(irrigator || ports == 0 ? requested : ports, mates, connected);
    }

    internal static bool MayBuild(IWorldAccessor world, IPlayer player, BlockPos pos) =>
        world.Claims.TestAccess(player, pos, EnumBlockAccessFlags.BuildOrBreak) == EnumWorldAccessResponse.Granted;

    internal bool Validate(IWorldAccessor world, IPlayer player, BlockPos pos, ref string failure)
    {
        foreach (var face in BlockFacing.ALLFACES)
        {
            if ((Mates & Bit(face)) == 0) continue;
            var neighbor = pos.AddCopy(face);
            if (world.BlockAccessor.GetChunkAtBlockPos(neighbor) == null || !MayBuild(world, player, neighbor))
            { failure = "claimed"; return false; }
        }
        if (HydraulicNetworkSystem.ConflictingContents(world, pos, Connected))
        { failure = "gearwright-pipe-content-conflict"; return false; }
        return true;
    }
}
