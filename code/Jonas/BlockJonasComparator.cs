using Gearwright.Cartography;
using Gearwright.Foundry;
using Gearwright.Rendering;
using Gearwright.Steam;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using static Gearwright.Cartography.BlockCartographyTable;

namespace Gearwright.Jonas;

public sealed class JonasSystem : ModSystem
{
    public override void Start(ICoreAPI api)
    {
        api.RegisterBlockClass("GearwrightJonasComparator",typeof(BlockJonasComparator));
        api.RegisterBlockEntityClass("GearwrightJonasComparator",typeof(JonasComparator));
        api.RegisterBlockBehaviorClass("GearwrightComparatorFootprint",typeof(BlockBehaviorCartographyMultiblock));
    }
}

public sealed class BlockJonasComparator : FoundryBlock, IMultiBlockColSelBoxes, IMultiBlockInteract
{
    protected override FoundryEntity NewState() => new JonasComparator();
    internal Vec3i[] Cells => CartographyTableGeometry.Cells(CartographyTableGeometry.Facing(this));
    private static Cuboidf Box(float x,float y,float z,float x2,float y2,float z2) =>
        new(x/16,y/16,z/16,x2/16,y2/16,z2/16);
    // The upper blocks contain separate dial, gear and vise silhouettes.
    // Leave the space over the front edge clear for tools and the player's view.
    private static readonly Cuboidf[] Bounds = [
        Box(1.2f,0,1,4.6f,9,15), Box(27,0,1,30.4f,9,15),
        Box(3,2.3f,11,30,3.5f,12.1f), Box(8,4.4f,1.6f,19.1f,9,12.1f),
        Box(.4f,8.5f,.75f,31.6f,11.6f,15.2f),
        Box(0,4,3.5f,8.5f,19.5f,12.6f), Box(8.5f,11.6f,4,27.5f,17.1f,11),
        Box(17.8f,11.6f,1,24.2f,14,4.6f), Box(24.6f,1.3f,3,30.2f,17.5f,10.5f),
        Box(9.7f,11.6f,11.8f,27.5f,20.6f,14.7f), Box(11.2f,20.6f,11.8f,25.2f,26,14.7f)
    ];
    private Cuboidf[] Boxes(Vec3i offset) =>
        CartographyTableGeometry.ForPart(CartographyTableGeometry.Facing(this),offset,Bounds);
    public override Cuboidf[] GetSelectionBoxes(IBlockAccessor accessor, BlockPos pos) => Boxes(new());
    public override Cuboidf[] GetCollisionBoxes(IBlockAccessor accessor, BlockPos pos) => Boxes(new());
    public Cuboidf[] MBGetSelectionBoxes(IBlockAccessor accessor,BlockPos pos,Vec3i offset) => Boxes(offset);
    public Cuboidf[] MBGetCollisionBoxes(IBlockAccessor accessor,BlockPos pos,Vec3i offset) => Boxes(offset);
    public bool MBDoPartialSelection(IWorldAccessor world, BlockPos pos, Vec3i offset) => true;
    public bool MBOnBlockInteractStart(IWorldAccessor world, IPlayer player, BlockSelection selection, Vec3i offset) =>
        OnBlockInteractStart(world, player, ControllerSelection(selection, offset));
    public bool MBOnBlockInteractStep(float dt, IWorldAccessor world, IPlayer player, BlockSelection selection, Vec3i offset) =>
        OnBlockInteractStep(dt, world, player, ControllerSelection(selection, offset));
    public void MBOnBlockInteractStop(float dt, IWorldAccessor world, IPlayer player, BlockSelection selection, Vec3i offset) =>
        OnBlockInteractStop(dt, world, player, ControllerSelection(selection, offset));
    public bool MBOnBlockInteractCancel(float dt, IWorldAccessor world, IPlayer player, BlockSelection selection,
        EnumItemUseCancelReason reason, Vec3i offset) =>
        OnBlockInteractCancel(dt, world, player, ControllerSelection(selection, offset), reason);
    public ItemStack MBOnPickBlock(IWorldAccessor world, BlockPos pos, Vec3i offset) => OnPickBlock(world, pos.AddCopy(offset));
    public WorldInteraction[] MBGetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer player, Vec3i offset) =>
        GetPlacedBlockInteractionHelp(world, ControllerSelection(selection, offset), player);
    public BlockSounds MBGetSounds(IBlockAccessor accessor, BlockSelection selection, ItemStack stack, Vec3i offset) =>
        GetSounds(accessor, ControllerSelection(selection, offset), stack);
    public override bool TryPlaceBlock(IWorldAccessor world,IPlayer player,ItemStack stack,BlockSelection sel,ref string failure)
    {
        var state = NewState();
        if (!state.Load(stack.Attributes[state.Key],world)) { failure="gearwright-jonas-readonly"; return false; }
        return TablePlacementPreview.Place(world,player,this,stack,sel,ref failure);
    }
    protected override bool Permitted(IWorldAccessor world,IPlayer player,BlockPos pos,EnumBlockAccessFlags access)
    {
        foreach (var cell in Cells)
        {
            var p=pos.AddCopy(cell);
            if (world.BlockAccessor.GetChunkAtBlockPos(p)==null || !SteamWorkshopSystem.SameClaim(world,pos,p) ||
                !base.Permitted(world,player,p,access)) return false;
        }
        return true;
    }
    public override bool CanPlaceBlock(IWorldAccessor world,IPlayer player,BlockSelection sel,ref string failure)
    {
        foreach (var cell in Cells)
        {
            var p=sel.Position.AddCopy(cell);
            if (!world.BlockAccessor.IsValidPos(p) || world.BlockAccessor.GetChunkAtBlockPos(p)==null ||
                !world.BlockAccessor.GetBlock(p).IsReplacableBy(this))
            { failure="notenoughspace"; return false; }
            if (world.GetIntersectingEntities(p,Boxes(new(-cell.X,-cell.Y,-cell.Z)),e=>e.IsInteractable).Length>0)
            { failure="entityintersecting"; return false; }
        }
        if (!Permitted(world,player,sel.Position,EnumBlockAccessFlags.BuildOrBreak))
        { failure="claimed"; return false; }
        return base.CanPlaceBlock(world,player,sel,ref failure);
    }
}
