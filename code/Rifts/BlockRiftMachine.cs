using System;
using Gearwright.Cartography;
using Gearwright.Steam;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Gearwright.Rifts;

public sealed class BlockRiftMachine : Block, IMultiBlockColSelBoxes
{
    internal bool Creative => Code.Path.StartsWith("creative-rift-", StringComparison.Ordinal);
    internal bool Generator => Creative || Code.Path.StartsWith("rift-generator-", StringComparison.Ordinal);
    internal BlockFacing Front => BlockFacing.FromCode(Variant["facing"]);
    internal Vec3i[] Cells => Generator ? CartographyTableGeometry.Cells(Front.Index) : [new(), new(0,1,0)];
    private Cuboidf[] Boxes(bool upper)
    {
        if (!Generator) return upper ? [new(.14f,0,.14f,.86f,.43f,.86f)] : [new(.08f,0,.08f,.92f,1,.92f)];
        if (!upper) return [new(0,0,0,1,1,1)];
        return Front.Axis == EnumAxis.Z ? [new(0,0,.22f,1,.90f,.66f)] : [new(.22f,0,0,.66f,.90f,1)];
    }
    public override Cuboidf[] GetSelectionBoxes(IBlockAccessor accessor, BlockPos pos) => Boxes(false);
    public override Cuboidf[] GetCollisionBoxes(IBlockAccessor accessor, BlockPos pos) => Boxes(false);
    public Cuboidf[] MBGetSelectionBoxes(IBlockAccessor accessor, BlockPos pos, Vec3i offset) => Boxes(offset.Y != 0);
    public Cuboidf[] MBGetCollisionBoxes(IBlockAccessor accessor, BlockPos pos, Vec3i offset) => Boxes(offset.Y != 0);

    public override bool TryPlaceBlock(IWorldAccessor world, IPlayer player, ItemStack stack, BlockSelection selection, ref string failure)
    {
        double x = player.Entity.Pos.X - selection.Position.X - .5, z = player.Entity.Pos.Z - selection.Position.Z - .5;
        string front = Math.Abs(x) > Math.Abs(z) ? (x > 0 ? "east" : "west") : (z > 0 ? "south" : "north");
        var code = new AssetLocation(Code.Domain, (Creative ? "creative-rift-" : Generator ? "rift-generator-" : "rift-stabilizer-") + front);
        return world.GetBlock(code) is BlockRiftMachine block && block.CanPlaceBlock(world, player, selection, ref failure) &&
            block.DoPlaceBlock(world, player, selection, stack);
    }

    public override bool CanPlaceBlock(IWorldAccessor world, IPlayer player, BlockSelection selection, ref string failure)
    {
        if (Creative && player?.WorldData?.CurrentGameMode != EnumGameMode.Creative)
        { failure = "gearwright-creative-only"; return false; }
        if (selection.Position.dimension != 0) { failure = "gearwright-rift-dimension"; return false; }
        foreach (var cell in Cells)
        {
            var p = selection.Position.AddCopy(cell);
            if (!world.BlockAccessor.IsValidPos(p) || world.BlockAccessor.GetChunkAtBlockPos(p) == null ||
                !world.BlockAccessor.GetBlock(p).IsReplacableBy(this)) { failure = "notenoughspace"; return false; }
            if (!SteamWorkshopSystem.SameClaim(world, selection.Position, p) ||
                player != null && !world.Claims.TryAccess(player, p, EnumBlockAccessFlags.BuildOrBreak))
            { failure = "claimed"; return false; }
            if (world.GetIntersectingEntities(p, Boxes(cell.Y != 0), e => e.IsInteractable).Length > 0)
            { failure = "entityintersecting"; return false; }
        }
        return base.CanPlaceBlock(world, player, selection, ref failure);
    }

    public override void OnBlockBroken(IWorldAccessor world, BlockPos pos, IPlayer player, float multiplier = 1)
    {
        foreach (var cell in Cells)
        {
            var p = pos.AddCopy(cell);
            if (world.BlockAccessor.GetChunkAtBlockPos(p) == null ||
                player != null && !world.Claims.TryAccess(player, p, EnumBlockAccessFlags.BuildOrBreak)) return;
        }
        if (world.BlockAccessor.GetBlockEntity(pos) is RiftMachine m && m.InterceptBreak()) return;
        base.OnBlockBroken(world, pos, player, multiplier);
    }

    public override void OnBlockExploded(IWorldAccessor world, BlockPos pos, BlockPos center, EnumBlastType type, string uid)
    {
        if (world.BlockAccessor.GetBlockEntity(pos) is RiftMachine m && (m.State.Broken || m.InterceptBreak())) return;
        base.OnBlockExploded(world, pos, center, type, uid);
    }
}
