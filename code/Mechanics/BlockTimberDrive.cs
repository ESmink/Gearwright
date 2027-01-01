using Gearwright.Hydraulics;
using Gearwright.Steam;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace Gearwright.Mechanics;

public sealed class BlockTimberDrive : BlockMPBase, IMultiBlockColSelBoxes
{
    internal bool Belt => Variant["device"] == "belt";
    internal BlockFacing Front => BlockFacing.FromCode(Variant["facing"]);
    internal BlockFacing Second => Belt ? BlockFacing.HORIZONTALS[(Front.Index+1)%4] : Front.Opposite;
    internal string Model => Belt ? "block/leather-belts" : "block/guided-roller";

    private Cuboidf[] Bounds() => [new(0,0,0,1,Belt ? .86f : .96f,1)];
    public override Cuboidf[] GetSelectionBoxes(IBlockAccessor accessor, BlockPos pos) => Bounds();
    public override Cuboidf[] GetCollisionBoxes(IBlockAccessor accessor, BlockPos pos) => Bounds();
    public Cuboidf[] MBGetSelectionBoxes(IBlockAccessor accessor, BlockPos pos, Vec3i offset) => Bounds();
    public Cuboidf[] MBGetCollisionBoxes(IBlockAccessor accessor, BlockPos pos, Vec3i offset) => Bounds();

    internal BlockTimberDrive? Resolve(IWorldAccessor world, IPlayer player, BlockSelection placement)
    {
        BlockFacing front = placement.Face.IsHorizontal ? placement.Face.Opposite :
            BlockFacing.HorizontalFromYaw(player.Entity.Pos.Yaw).Opposite;
        if (player.Entity.Controls.ShiftKey) front = front.Opposite;
        return world.GetBlock(CodeWithVariant("facing",front.Code)) as BlockTimberDrive;
    }

    internal bool Accessible(IWorldAccessor world, IPlayer player, BlockPos pos)
    {
        BlockPos second = pos.AddCopy(Second);
        var blocks = world.BlockAccessor;
        return blocks.IsValidPos(second) && blocks.GetChunkAtBlockPos(pos)!=null &&
            blocks.GetChunkAtBlockPos(second)!=null && PipePlacement.MayBuild(world,player,pos) &&
            PipePlacement.MayBuild(world,player,second) && SteamWorkshopSystem.SameClaim(world,pos,second);
    }

    public override bool TryPlaceBlock(IWorldAccessor world, IPlayer player, ItemStack stack, BlockSelection hit, ref string failure)
    {
        var block = Resolve(world,player,hit);
        if (block==null || !block.Accessible(world,player,hit.Position)) { failure="claimed"; return false; }
        return block.CanPlaceBlock(world,player,hit,ref failure) && block.DoPlaceBlock(world,player,hit,stack);
    }

    public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer player, BlockSelection hit)
    {
        if (!BlockFluidPipe.IsWrench(player.InventoryManager.ActiveHotbarSlot.Itemstack)) return false;
        if (world.Side==EnumAppSide.Server && Accessible(world,player,hit.Position))
            world.BlockAccessor.GetBlockEntity(hit.Position)?.GetBehavior<TimberDrive>()?.Adjust(player);
        return true;
    }

    // Only the two external neighbours join vanilla networks. Letting discovery
    // pass through the drive would short the two independently turning shafts.
    public override bool HasMechPowerConnectorAt(IWorldAccessor world, BlockPos pos, BlockFacing face, BlockMPBase fromBlock) => false;
    public override MechanicalNetwork GetNetwork(IWorldAccessor world, BlockPos pos) => null!;
    public override void DidConnectAt(IWorldAccessor world, BlockPos pos, BlockFacing face) { }
    public override void OnNeighbourBlockChange(IWorldAccessor world, BlockPos pos, BlockPos neighbour) =>
        world.BlockAccessor.GetBlockEntity(pos)?.GetBehavior<TimberDrive>()?.Refresh();
}
