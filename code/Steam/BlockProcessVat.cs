using System;
using Gearwright.Pneumatics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Gearwright.Steam;

public sealed class ProcessVatSystem : ModSystem
{
    public override void Start(ICoreAPI api)
    {
        api.RegisterBlockClass("GearwrightProcessVat", typeof(BlockProcessVat));
        api.RegisterBlockEntityClass("GearwrightProcessVat", typeof(ProcessVat));
        api.RegisterBlockBehaviorClass("GearwrightVatFootprint", typeof(ProcessVatFootprint));
    }
}

public sealed class BlockProcessVat : Block, IMultiBlockColSelBoxes
{
    internal BlockFacing Front => BlockFacing.FromCode(Variant["facing"]);
    private static Cuboidf[] UpperBox() => [new(.08f, 0, .08f, .92f, .66f, .92f)];
    public Cuboidf[] MBGetSelectionBoxes(IBlockAccessor accessor, BlockPos pos, Vec3i offset) => UpperBox();
    public Cuboidf[] MBGetCollisionBoxes(IBlockAccessor accessor, BlockPos pos, Vec3i offset) => UpperBox();

    public override bool TryPlaceBlock(IWorldAccessor world, IPlayer player, ItemStack stack, BlockSelection selection, ref string failureCode)
    {
        if (VatBatch.Read(stack.Attributes[VatBatch.Key], world) == null) { failureCode = "gearwright-vat-readonly"; return false; }
        double x = player.Entity.Pos.X - selection.Position.X - .5, z = player.Entity.Pos.Z - selection.Position.Z - .5;
        string front = Math.Abs(x) > Math.Abs(z) ? (x > 0 ? "east" : "west") : (z > 0 ? "south" : "north");
        return world.GetBlock(new AssetLocation("gearwright", "process-vat-" + front)) is BlockProcessVat block &&
            block.CanPlaceBlock(world, player, selection, ref failureCode) && block.DoPlaceBlock(world, player, selection, stack);
    }
    public override bool CanPlaceBlock(IWorldAccessor world, IPlayer player, BlockSelection selection, ref string failureCode)
    {
        var top = selection.Position.UpCopy();
        if (!world.BlockAccessor.IsValidPos(top) || world.BlockAccessor.GetChunkAtBlockPos(top) == null ||
            !world.BlockAccessor.GetBlock(top).IsReplacableBy(this)) { failureCode = "notenoughspace"; return false; }
        if (!SteamWorkshopSystem.SameClaim(world, selection.Position, top) ||
            player != null && !world.Claims.TryAccess(player, top, EnumBlockAccessFlags.BuildOrBreak)) { failureCode = "claimed"; return false; }
        if (world.GetIntersectingEntities(top, UpperBox(), entity => entity.IsInteractable).Length > 0) { failureCode = "entityintersecting"; return false; }
        return base.CanPlaceBlock(world, player, selection, ref failureCode);
    }
    public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer player, BlockSelection selection)
    {
        var pos = selection.Position;
        return world.BlockAccessor.GetBlockEntity(pos) is ProcessVat vat && PneumaticPlacement.InReach(player, pos) &&
            world.Claims.TryAccess(player, pos, EnumBlockAccessFlags.Use) && world.Claims.TryAccess(player, pos.UpCopy(), EnumBlockAccessFlags.Use) &&
            vat.Interact(player);
    }
    public override ItemStack[] GetDrops(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float multiplier = 1)
    {
        var drops = base.GetDrops(world, pos, byPlayer, multiplier) ?? [];
        if (world.BlockAccessor.GetBlockEntity(pos) is not ProcessVat { Batch: { Empty: false } batch }) return drops;
        var vat = Array.Find(drops, stack => stack.Collectible is BlockProcessVat);
        if (vat == null) return drops;
        if (vat.StackSize > 1)
        {
            var packed = vat.Clone();
            packed.StackSize = 1;
            vat.StackSize--;
            packed.Attributes[VatBatch.Key] = batch.Write();
            return [.. drops, packed];
        }
        vat.Attributes[VatBatch.Key] = batch.Write();
        return drops;
    }
    public override void OnBlockBroken(IWorldAccessor world, BlockPos pos, IPlayer player, float multiplier = 1)
    {
        if (world.BlockAccessor.GetChunkAtBlockPos(pos.UpCopy()) == null ||
            world.BlockAccessor.GetBlockEntity(pos) is ProcessVat { Writable: false } ||
            player != null && (!world.Claims.TryAccess(player, pos, EnumBlockAccessFlags.BuildOrBreak) ||
                               !world.Claims.TryAccess(player, pos.UpCopy(), EnumBlockAccessFlags.BuildOrBreak))) return;
        base.OnBlockBroken(world, pos, player, multiplier);
    }
}

public sealed class ProcessVatFootprint(Block block) : BlockBehaviorMultiblock(block)
{
    public override void OnBlockRemoved(IWorldAccessor world, BlockPos pos, ref EnumHandling handling)
    {
        var top = pos.UpCopy();
        if (world.BlockAccessor.GetChunkAtBlockPos(top) != null &&
            world.BlockAccessor.GetBlock(top) is BlockMultiblock part && part.GetControlBlockPos(top).Equals(pos))
            world.BlockAccessor.SetBlock(0, top);
        world.BlockAccessor.MarkBlockModified(pos);
        handling = EnumHandling.PassThrough;
    }
}
