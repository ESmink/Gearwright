using System;
using Gearwright.Hydraulics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace Gearwright.Mechanics;

public sealed class BlockLargeFlywheel : BlockAxle, IMultiBlockColSelBoxes
{
    internal bool AlongX => Variant["rotation"] == "we";
    internal bool Hanging => Variant["mount"] == "hanging";
    internal string Model => "block/large-flywheel-" + Variant["mount"];

    // The full rotor sweeps this space. Clip the corners of the silhouette
    // except along the beam, where the feet or ceiling straps reach the edges.
    internal static Cuboidf[] Bounds(bool alongX, bool hanging, Vec3i offset)
    {
        int row = (hanging ? -1 : 1) * offset.Y;
        int column = alongX ? offset.Z : offset.X;
        if (Math.Abs(row)>2 || Math.Abs(column)>2 || (alongX ? offset.X : offset.Z)!=0) return [];
        float inset = Math.Abs(column)==2 && Math.Abs(row)==2 ? .68f : 0;
        float a = column>0 ? inset : 0, b = column<0 ? 1-inset : 1;
        Cuboidf Box(float left,float lower,float right,float upper) => alongX
            ? new(.025f,lower,left,.975f,upper,right) : new(left,lower,.025f,right,upper,.975f);
        if (row==2 && inset>0)
            return [Box(a,0,b,1), Box(0,hanging ? .64f : 0,1,hanging ? 1 : .36f)];
        return [Box(a,0,b,1)];
    }

    public override Cuboidf[] GetSelectionBoxes(IBlockAccessor accessor, BlockPos pos) => Bounds(AlongX,Hanging,new());
    public override Cuboidf[] GetCollisionBoxes(IBlockAccessor accessor, BlockPos pos) => GetSelectionBoxes(accessor,pos);
    public Cuboidf[] MBGetSelectionBoxes(IBlockAccessor accessor, BlockPos pos, Vec3i offset) => Bounds(AlongX,Hanging,offset);
    public Cuboidf[] MBGetCollisionBoxes(IBlockAccessor accessor, BlockPos pos, Vec3i offset) => MBGetSelectionBoxes(accessor,pos,offset);

    internal BlockLargeFlywheel? Resolve(IWorldAccessor world, IPlayer player, BlockSelection placement)
    {
        var face = placement.Face;
        bool ceiling = face==BlockFacing.DOWN || face.IsHorizontal && player.Entity.Controls.ShiftKey;
        if (!face.IsHorizontal)
            placement.Position = ceiling ? placement.Position.DownCopy(2) : placement.Position.UpCopy(2);
        foreach (var side in BlockFacing.HORIZONTALS)
        {
            var next = placement.Position.AddCopy(side);
            if (world.BlockAccessor.GetChunkAtBlockPos(next)!=null &&
                world.BlockAccessor.GetBlock(next) is IMechanicalPowerBlock neighbour &&
                neighbour.HasMechPowerConnectorAt(world,next,side.Opposite,this))
            {
                face = side;
                break;
            }
        }
        var axis = face.IsHorizontal ? face.Axis : BlockFacing.HorizontalFromYaw(player.Entity.Pos.Yaw).Axis;
        string rotation = axis==EnumAxis.X ? "we" : "ns";
        string mount = ceiling ? "hanging" : "floor";
        return world.GetBlock(new AssetLocation(Code.Domain,$"largeflywheel-{mount}-{rotation}")) as BlockLargeFlywheel;
    }

    internal bool Accessible(IWorldAccessor world, IPlayer player, BlockPos center)
    {
        for (int y=-2; y<=2; y++)
        for (int i=-2; i<=2; i++)
        {
            var cell = center.AddCopy(AlongX ? 0 : i, y, AlongX ? i : 0);
            if (!world.BlockAccessor.IsValidPos(cell) || world.BlockAccessor.GetChunkAtBlockPos(cell)==null ||
                !PipePlacement.MayBuild(world,player,cell)) return false;
        }
        return true;
    }

    public override bool TryPlaceBlock(IWorldAccessor world, IPlayer player, ItemStack stack, BlockSelection selection, ref string failure)
    {
        var placement = selection.Clone();
        var wheel = Resolve(world,player,placement);
        if (wheel==null || !wheel.Accessible(world,player,placement.Position)) { failure="claimed"; return false; }
        if (!wheel.CanPlaceBlock(world,player,placement,ref failure) || !wheel.DoPlaceBlock(world,player,placement,stack)) return false;
        bool joined = false;
        foreach (var side in BlockLateralCrank.FacesFor(wheel.Variant["rotation"]))
        {
            var adjacent = placement.Position.AddCopy(side);
            if (world.BlockAccessor.GetBlock(adjacent) is not IMechanicalPowerBlock neighbour ||
                !neighbour.HasMechPowerConnectorAt(world,adjacent,side.Opposite,wheel)) continue;
            neighbour.DidConnectAt(world,adjacent,side.Opposite);
            wheel.WasPlaced(world,placement.Position,side);
            joined = true;
        }
        if (!joined) wheel.WasPlaced(world,placement.Position,null);
        return true;
    }

    public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer player, BlockSelection hit)
    {
        if (!BlockFluidPipe.IsWrench(player.InventoryManager.ActiveHotbarSlot.Itemstack)) return false;
        if (world.Side==EnumAppSide.Server && world.Claims.TryAccess(player,hit.Position,EnumBlockAccessFlags.BuildOrBreak))
            world.BlockAccessor.GetBlockEntity(hit.Position)?.GetBehavior<BEBehaviorMPLargeFlywheel>()?.Adjust(player);
        return true;
    }
}
