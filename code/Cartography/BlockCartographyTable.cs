using System;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Gearwright.Cartography;

/// <summary>A two-block-wide and two-block-high drafting table with one owning block entity.</summary>
public sealed class BlockCartographyTable : Block, IMultiBlockColSelBoxes, IMultiBlockInteract
{
    public override void OnLoaded(ICoreAPI api)
    {
        base.OnLoaded(api); PlacedPriorityInteract = true;
    }

    public override Cuboidf[] GetSelectionBoxes(IBlockAccessor accessor, BlockPos pos) =>
        CartographyTableGeometry.ForPart(CartographyTableGeometry.Facing(this), new Vec3i());
    public override Cuboidf[] GetCollisionBoxes(IBlockAccessor accessor, BlockPos pos) => GetSelectionBoxes(accessor, pos);
    public Cuboidf[] MBGetSelectionBoxes(IBlockAccessor accessor, BlockPos pos, Vec3i offset) =>
        CartographyTableGeometry.ForPart(CartographyTableGeometry.Facing(this), offset);
    public Cuboidf[] MBGetCollisionBoxes(IBlockAccessor accessor, BlockPos pos, Vec3i offset) => MBGetSelectionBoxes(accessor, pos, offset);

    public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack,
        BlockSelection blockSel, ref string failureCode)
    {
        double dx = byPlayer.Entity.Pos.X - blockSel.Position.X - .5;
        double dz = byPlayer.Entity.Pos.Z - blockSel.Position.Z - .5;
        string facing = Math.Abs(dx) > Math.Abs(dz) ? dx > 0 ? "east" : "west" : dz > 0 ? "south" : "north";
        if (world.GetBlock(FacingCode(facing)) is not BlockCartographyTable selected)
        { failureCode = "notenoughspace"; return false; }
        return selected.CanPlaceBlock(world, byPlayer, blockSel, ref failureCode) &&
            selected.DoPlaceBlock(world, byPlayer, blockSel, itemstack);
    }

    public override bool CanPlaceBlock(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref string failureCode)
    {
        if (blockSel.Position.dimension != 0)
        { failureCode = "gearwright-cartography-normal-world"; return false; }
        int facing = CartographyTableGeometry.Facing(this);
        foreach (var cell in CartographyTableGeometry.Cells(facing))
        {
            BlockPos pos = blockSel.Position.AddCopy(cell);
            if (!world.BlockAccessor.IsValidPos(pos) || world.BlockAccessor.GetChunkAtBlockPos(pos) == null)
            { failureCode = "notenoughspace"; return false; }
            if (byPlayer != null && !world.Claims.TryAccess(byPlayer, pos, EnumBlockAccessFlags.BuildOrBreak))
            { failureCode = "claimed"; return false; }
            if (!world.BlockAccessor.GetBlock(pos).IsReplacableBy(this))
            { failureCode = "notenoughspace"; return false; }
            var boxes = CartographyTableGeometry.ForPart(facing, new Vec3i(-cell.X, -cell.Y, -cell.Z));
            if (boxes.Length > 0 && world.GetIntersectingEntities(pos, boxes, entity => entity.IsInteractable).Length > 0)
            { failureCode = "entityintersecting"; return false; }
        }
        return base.CanPlaceBlock(world, byPlayer, blockSel, ref failureCode);
    }

    public override bool DoPlaceBlock(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ItemStack itemstack)
    {
        // Direct callers receive the same all-or-nothing validation as ordinary placement.
        string failure = "";
        if (!CanPlaceBlock(world, byPlayer, blockSel, ref failure) || !base.DoPlaceBlock(world, byPlayer, blockSel, itemstack)) return false;
        if (byPlayer != null && world.BlockAccessor.GetBlockEntity(blockSel.Position) is BlockEntityCartographyTable table)
            table.InitializePlacement(byPlayer, itemstack);
        return true;
    }

    public override void OnBlockBroken(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1)
    {
        foreach (var cell in CartographyTableGeometry.Cells(CartographyTableGeometry.Facing(this)))
        {
            BlockPos partPos = pos.AddCopy(cell);
            if (world.BlockAccessor.GetChunkAtBlockPos(partPos) == null ||
                byPlayer != null && !world.Claims.TryAccess(byPlayer, partPos, EnumBlockAccessFlags.BuildOrBreak)) return;
        }
        base.OnBlockBroken(world, pos, byPlayer, dropQuantityMultiplier);
    }

    public override ItemStack[] GetDrops(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1)
    {
        Block canonical = world.GetBlock(FacingCode("north")) is BlockCartographyTable north ? north : this;
        var stack = new ItemStack(canonical);
        if (world.BlockAccessor.GetBlockEntity(pos) is BlockEntityCartographyTable table) table.WriteItemState(stack);
        return new[] { stack };
    }

    public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos) => GetDrops(world, pos, null!)[0];

    // The SDK's CodeWithVariant keeps only the first dash-separated base part.
    // Retain the complete public cartography-table code for placement and items.
    private AssetLocation FacingCode(string facing) => new(Code.Domain, "cartography-table-" + facing);

    public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection selection) =>
        Resolve(world.BlockAccessor, selection.Position) is { } owner &&
        world.Api.ModLoader.GetModSystem<CartographyTableSystem>().IsAimingSurface(world, byPlayer, owner);

    public bool MBDoPartialSelection(IWorldAccessor world, BlockPos pos, Vec3i offset) => true;
    public bool MBOnBlockInteractStart(IWorldAccessor world, IPlayer player, BlockSelection selection, Vec3i offset) =>
        OnBlockInteractStart(world, player, ControllerSelection(selection, offset));
    public bool MBOnBlockInteractStep(float secondsUsed, IWorldAccessor world, IPlayer player, BlockSelection selection, Vec3i offset) =>
        OnBlockInteractStep(secondsUsed, world, player, ControllerSelection(selection, offset));
    public void MBOnBlockInteractStop(float secondsUsed, IWorldAccessor world, IPlayer player, BlockSelection selection, Vec3i offset) =>
        OnBlockInteractStop(secondsUsed, world, player, ControllerSelection(selection, offset));
    public bool MBOnBlockInteractCancel(float secondsUsed, IWorldAccessor world, IPlayer player, BlockSelection selection,
        EnumItemUseCancelReason reason, Vec3i offset) =>
        OnBlockInteractCancel(secondsUsed, world, player, ControllerSelection(selection, offset), reason);
    public ItemStack MBOnPickBlock(IWorldAccessor world, BlockPos pos, Vec3i offset) => OnPickBlock(world, pos.AddCopy(offset));
    public WorldInteraction[] MBGetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer player, Vec3i offset) =>
        GetPlacedBlockInteractionHelp(world, ControllerSelection(selection, offset), player);
    public BlockSounds MBGetSounds(IBlockAccessor accessor, BlockSelection selection, ItemStack stack, Vec3i offset) =>
        GetSounds(accessor, ControllerSelection(selection, offset), stack);

    private static BlockSelection ControllerSelection(BlockSelection selection, Vec3i offset)
    {
        var controller = selection.Clone();
        controller.Position = selection.Position.AddCopy(offset);
        // Footstep/inside-block sound probes have a position but no hit point.
        controller.HitPosition = selection.HitPosition?.AddCopy(-offset.X, -offset.Y, -offset.Z);
        return controller;
    }

    internal static BlockEntityCartographyTable? Resolve(IBlockAccessor accessor, BlockPos position)
    {
        if (accessor.GetChunkAtBlockPos(position) == null) return null;
        var block = accessor.GetBlock(position);
        BlockPos controller = block is BlockMultiblock part ? part.GetControlBlockPos(position) : position;
        if (accessor.GetChunkAtBlockPos(controller) == null || accessor.GetBlock(controller) is not BlockCartographyTable table) return null;
        if (!CartographyTableGeometry.Cells(CartographyTableGeometry.Facing(table))
            .Any(offset => controller.AddCopy(offset).Equals(position))) return null;
        return accessor.GetBlockEntity(controller) as BlockEntityCartographyTable;
    }

    internal static bool IsOwnedPart(IBlockAccessor accessor, BlockPos position, BlockPos controller)
    {
        if (accessor.GetChunkAtBlockPos(position) == null || accessor.GetChunkAtBlockPos(controller) == null ||
            accessor.GetBlock(controller) is not BlockCartographyTable table) return false;
        if (!CartographyTableGeometry.Cells(CartographyTableGeometry.Facing(table))
            .Any(offset => controller.AddCopy(offset).Equals(position))) return false;
        if (position.Equals(controller)) return true;
        return accessor.GetBlock(position) is BlockMultiblock part && part.GetControlBlockPos(position).Equals(controller);
    }
}
