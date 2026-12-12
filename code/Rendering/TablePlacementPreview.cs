using System;
using Gearwright.Cartography;
using Gearwright.Hydraulics;
using Gearwright.Jonas;
using Gearwright.OreWashing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Gearwright.Rendering;

/// <summary>Table placement and the hologram resolve the oriented variant from the same anchor.</summary>
internal static class TablePlacementPreview
{
    internal static string Facing(double dx, double dz) =>
        Math.Abs(dx)>Math.Abs(dz) ? (dx>0 ? "east" : "west") : (dz>0 ? "south" : "north");

    internal static Block? Oriented(IWorldAccessor world, IPlayer player, Block held, BlockPos anchor)
    {
        var front = Facing(player.Entity.Pos.X-anchor.X-.5, player.Entity.Pos.Z-anchor.Z-.5);
        // All table codes have a dashed base followed by the facing suffix.
        string prefix = held.Code.Path[..(held.Code.Path.LastIndexOf('-')+1)];
        return world.GetBlock(new AssetLocation(held.Code.Domain, prefix+front));
    }

    internal static bool Place(IWorldAccessor world, IPlayer player, Block held, ItemStack stack,
        BlockSelection target, ref string failure)
    {
        var block = Oriented(world, player, held, target.Position);
        return block != null && block.GetType()==held.GetType() &&
            block.CanPlaceBlock(world, player, target, ref failure) && block.DoPlaceBlock(world, player, target, stack);
    }

    // Test claims silently before entering ordinary placement checks, which
    // may notify the player on denied access.
    internal static bool Accessible(IWorldAccessor world, IPlayer player, Block variant, BlockPos pos)
    {
        if (variant is BlockShakingTable table)
            return PipePlacement.MayBuild(world, player, pos) && PipePlacement.MayBuild(world, player, pos.AddCopy(table.Tail));
        if (variant is not (BlockCartographyTable or BlockJonasComparator)) return false;
        foreach (var cell in CartographyTableGeometry.Cells(CartographyTableGeometry.Facing(variant)))
            if (!PipePlacement.MayBuild(world, player, pos.AddCopy(cell))) return false;
        return true;
    }
}
