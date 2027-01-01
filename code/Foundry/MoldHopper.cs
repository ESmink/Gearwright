using System;
using System.Linq;
using Gearwright.Audio;
using Gearwright.Steam;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Gearwright.Foundry;

public sealed class MoldSeat(Block block) : BlockBehavior(block)
{
    internal static bool Supports(Block mold) => mold.Code?.Domain == "game" && mold is BlockToolMold or BlockIngotMold;
    public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer player, BlockSelection selection, ref EnumHandling handling)
    {
        // Let the held mold's own placement method handle this click before the hopper opens its inventory.
        if (selection.Face == BlockFacing.UP && player.Entity.Controls.ShiftKey &&
            player.InventoryManager.ActiveHotbarSlot.Itemstack?.Block is { } held && Supports(held))
            handling = EnumHandling.PreventSubsequent;
        return false;
    }

    public override bool CanAttachBlockAt(IBlockAccessor accessor, Block attachingBlock, BlockPos pos,
        BlockFacing face, ref EnumHandling handling, Cuboidi? area = null)
    {
        if (face != BlockFacing.UP || !Supports(attachingBlock)) return false;
        handling = EnumHandling.PreventDefault;
        return true;
    }

    public override void OnNeighbourBlockChange(IWorldAccessor world, BlockPos pos, BlockPos neighbor, ref EnumHandling handling)
    {
        if (neighbor.Equals(pos.UpCopy())) world.BlockAccessor.MarkBlockDirty(pos);
    }
}

public sealed class MoldHopper(BlockEntity owner) : BlockEntityBehavior(owner)
{
    private WorkshopCue drop;
    public override void Initialize(ICoreAPI api, JsonObject properties)
    {
        base.Initialize(api, properties);
        if (api.Side == EnumAppSide.Server) Blockentity.RegisterGameTickListener(Collect, 2400);
    }

    internal void Collect(float dt)
    {
        var world = Api.World;
        var above = Pos.UpCopy();
        if (Blockentity is not BlockEntityItemFlow hopper || hopper.Inventory.PutLocked ||
            hopper.AcceptFromFaces?.Contains(BlockFacing.UP) != true ||
            world.BlockAccessor.GetChunkAtBlockPos(above) == null || !SteamWorkshopSystem.SameClaim(world, Pos, above) ||
            !MoldSeat.Supports(world.BlockAccessor.GetBlock(above))) return;
        var mold = world.BlockAccessor.GetBlockEntity(above);
        switch (mold)
        {
            case BlockEntityIngotMold ingots when !ingots.BeingChiseled:
                for (int side = 0; side < Math.Min(2, ingots.QuantityMolds); side++)
                {
                    bool right = side == 1;
                    if (right ? ingots.ShatteredRight || !ingots.IsFullRight || !ingots.IsHardenedRight :
                                ingots.ShatteredLeft || !ingots.IsFullLeft || !ingots.IsHardenedLeft) continue;
                    var casting = right ? ingots.GetStateAwareContentsRight() : ingots.GetStateAwareContentsLeft();
                    if (casting == null || !Store(Api, hopper.Inventory, [casting], () =>
                    {
                        if (right) { ingots.ContentsRight = null; ingots.FillLevelRight = 0; }
                        else { ingots.ContentsLeft = null; ingots.FillLevelLeft = 0; }
                    })) continue;
                    ingots.MarkDirty(true);
                    hopper.MarkDirty();
                    drop.Play(world, Pos, "cast-drop");
                    return;
                }
                break;
            case BlockEntityToolMold tool when !tool.BeingChiseled && !tool.Shattered && tool.IsFull && tool.IsHardened:
                if (!Store(Api, hopper.Inventory, tool.GetStateAwareMoldedStacks(), () =>
                {
                    tool.MetalContent = null;
                    tool.FillLevel = 0;
                })) return;
                if (tool.BreaksWhenFilled) world.BlockAccessor.SetBlock(0, above);
                else tool.MarkDirty(true);
                hopper.MarkDirty();
                drop.Play(world, Pos, "cast-drop");
                break;
        }
    }

    // A native hopper uses general-purpose slots. Run the game's actual merge
    // operations on copies, including temperature blending, before releasing the mold.
    internal static bool Store(ICoreAPI api, InventoryBase hopper, ItemStack[]? castings, Action release)
    {
        if (hopper.PutLocked || castings == null || castings.Length == 0) return false;
        var preview = new InventoryGeneric(hopper.Count, null, null) { Api = api };
        var changed = new bool[hopper.Count];
        for (int i = 0; i < hopper.Count; i++)
        {
            preview[i].MaxSlotStackSize = hopper[i].MaxSlotStackSize;
            preview[i].Itemstack = hopper[i].Itemstack?.Clone();
        }
        foreach (var casting in castings)
        {
            if (casting == null || casting.StackSize < 1) return false;
            var source = new DummySlot(casting.Clone());
            for (int i = 0; i < hopper.Count && !source.Empty; i++)
                if (hopper[i].CanHold(source) && source.TryPutInto(api.World, preview[i], source.StackSize) > 0) changed[i] = true;
            if (!source.Empty) return false;
        }
        for (int i = 0; i < hopper.Count; i++)
            if (changed[i]) hopper[i].Itemstack = preview[i].Itemstack;
        release();
        for (int i = 0; i < hopper.Count; i++)
            if (changed[i]) hopper[i].MarkDirty();
        return true;
    }

    public override bool OnTesselation(ITerrainMeshPool pool, ITesselatorAPI tess)
    {
        if (Api is ICoreClientAPI client && MoldSeat.Supports(client.World.BlockAccessor.GetBlock(Pos.UpCopy())))
            FoundryEntity.Mesh(client, Blockentity.Block, pool, tess, "mold-seat", BlockFacing.NORTH);
        return false;
    }
}
