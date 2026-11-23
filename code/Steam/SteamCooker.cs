using System;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Gearwright.Steam;

public sealed class SteamCooker : SteamMachine
{
    internal const float PlateHeight = .7f;
    internal Block? PotBlock => (Inventory[2].Itemstack ?? Inventory[1].Itemstack)?.Block;
    internal static readonly BlockFacing[] Inlets = [BlockFacing.EAST, BlockFacing.NORTH, BlockFacing.SOUTH,
        BlockFacing.WEST, BlockFacing.DOWN];
    private volatile int connectedFaces;
    private GuiDialogBlockEntityFirepit? dialog;

    internal void RefreshSocketMesh()
    {
        int mask = 0;
        foreach (var face in Inlets)
            if (Pipe(face) != null) mask |= 1 << face.Index;
        if (mask == connectedFaces) return;
        connectedFaces = mask;
        Api.World.BlockAccessor.MarkBlockDirty(Pos);
    }
    private sealed class PotInventory : InventorySmelting
    {
        public PotInventory() : base(null!,null!) { }
        public override bool CanContain(ItemSlot sink, ItemSlot source)
        {
            return (sink == this[1] || CookingSlots.Contains(sink)) && base.CanContain(sink,source);
        }
        public override ItemSlot GetAutoPushIntoSlot(Vintagestory.API.MathTools.BlockFacing face, ItemSlot source) => null!;
        public override ItemSlot GetAutoPullFromSlot(Vintagestory.API.MathTools.BlockFacing face) => null!;
    }
    public SteamCooker() : base(new PotInventory()) { }
    private InventorySmelting Pots => (InventorySmelting)Inventory;
    internal void SetDialogValues(ITreeAttribute values)
    {
        ItemSlot input = Pots[1];
        values.SetInt("maxTemperature",100);
        values.SetFloat("furnaceTemperature",(float)State.Temperature);
        values.SetFloat("maxFuelBurnTime",1);
        values.SetFloat("fuelBurnTime",State.Temperature > 20 ? 1 : 0);
        values.SetFloat("oreCookingTime",(float)State.Progress);
        if (input.Itemstack is { } stack)
        {
            values.SetFloat("oreTemperature",stack.Collectible.GetTemperature(Api.World,stack));
            values.SetFloat("maxOreCookingTime",Math.Max(1,stack.Collectible.GetMeltingDuration(Api.World,Pots,input)));
        }
        else values.RemoveAttribute("oreTemperature");
        values.SetString("outputText",Pots.GetOutputText());
        values.SetInt("haveCookingContainer",Pots.HaveCookingContainer ? 1 : 0);
        values.SetInt("quantityCookingSlots",Pots.CookingSlots.Length);
    }
    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world)
    {
        base.FromTreeAttributes(tree,world);
        if (dialog?.IsOpened() == true) SetDialogValues(dialog.Attributes);
    }
    public override void Initialize(ICoreAPI api)
    {
        Pots.pos = Pos;
        base.Initialize(api);
    }
    protected override void Changed(int slot)
    {
        if (Api.Side == EnumAppSide.Server && slot != 2) State.Progress = 0;
        if (dialog?.IsOpened() == true) SetDialogValues(dialog.Attributes);
        MarkDirty(true);
    }
    internal override bool Interact(IPlayer player, BlockSelection selection)
    {
        if (!State.Writable || !Gearwright.Pneumatics.PneumaticPlacement.InReach(player,Pos)) return false;
        ItemSlot hand = player.InventoryManager.ActiveHotbarSlot;
        if (hand.Itemstack is { } held && UseHeldItem(player,hand,held))
        {
            PlacementFeedback(held,player);
            return true;
        }
        if (Api is ICoreClientAPI client)
        {
            if (dialog?.IsOpened() == true) { CloseDialog(); return true; }
            dialog?.Dispose();
            var values = new SyncedTreeAttribute();
            SetDialogValues(values);
            dialog = new GuiDialogBlockEntityFirepit(Block.GetPlacedBlockName(Api.World,Pos),Pots,Pos,values,client);
            dialog.TryOpen();
        }
        else player.InventoryManager.OpenInventory(Pots);
        return true;
    }
    private bool UseHeldItem(IPlayer player, ItemSlot hand, ItemStack held)
    {
        ItemSlot input = Pots[1], output = Pots[2];
        bool InsertOne(EnumMergePriority priority)
        {
            if (Api.Side == EnumAppSide.Client) return input.CanTakeFrom(hand,priority) && input.GetRemainingSlotSpace(held) > 0;
            var move = new ItemStackMoveOperation(Api.World,EnumMouseButton.Left,default,priority,1);
            return hand.TryPutInto(input,ref move) > 0;
        }
        if (player.Entity.Controls.ShiftKey && held.Collectible.GetCombustibleProperties(Api.World,held,Pos)?.MeltingPoint > 0 &&
            InsertOne(EnumMergePriority.DirectMerge)) return true;

        bool bowl = held.ItemAttributes?.IsTrue("mealContainer") == true;
        ItemSlot meal = output.Itemstack?.Collectible is BlockCookedContainer ? output : input;
        if (bowl && meal.Itemstack?.Collectible is BlockCookedContainer pot)
        {
            if (Api.Side == EnumAppSide.Server)
            {
                ItemSlot serving = hand.StackSize == 1 ? hand : new DummySlot(hand.TakeOut(1));
                pot.ServeIntoStack(serving,meal,Api.World);
                if (serving != hand && serving.Itemstack is { } dish && !player.InventoryManager.TryGiveItemstack(dish,true))
                    Api.World.SpawnItemEntity(dish,player.Entity.Pos.XYZ);
                hand.MarkDirty();
            }
            return true;
        }
        bool container = held.Collectible is BlockCookingContainer or BlockCookedContainer or BlockSmeltingContainer or BlockSmeltedContainer;
        return (container || (bowl && input.Empty)) && InsertOne(EnumMergePriority.AutoMerge);
    }
    private void PlacementFeedback(ItemStack held,IPlayer player)
    {
        (player as IClientPlayer)?.TriggerFpAnimation(EnumHandInteract.HeldItemInteract);
        if (held.ItemAttributes?["placeSound"].AsString() is { } sound)
            Api.World.PlaySoundAt(AssetLocation.Create(sound,held.Collectible.Code.Domain).WithPathPrefixOnce("sounds/"),
                Pos.X,Pos.InternalY,Pos.Z,player,(float)(.88+.24*Api.World.Rand.NextDouble()));
    }
    public override void OnReceivedClientPacket(IPlayer player, int packetid, byte[] data)
    {
        if (packetid == 1001) { player.InventoryManager.CloseInventory(Pots); return; }
        if (packetid < 0 || packetid >= 1000 || !State.Writable || !Pots.HasOpened(player) ||
            !Gearwright.Pneumatics.PneumaticPlacement.InReach(player,Pos) ||
            !Api.World.Claims.TryAccess(player,Pos,EnumBlockAccessFlags.Use)) return;
        Pots.InvNetworkUtil.HandleClientPacket(player,packetid,data);
        Api.World.BlockAccessor.GetChunkAtBlockPos(Pos)?.MarkModified();
    }
    private void CloseDialog()
    {
        dialog?.TryClose();
        dialog?.Dispose();
        dialog = null;
    }
    public override void OnBlockRemoved() { CloseDialog(); base.OnBlockRemoved(); }
    public override void OnBlockUnloaded() { CloseDialog(); base.OnBlockUnloaded(); }
    private void StopHeating()
    {
        if (State.Temperature == 20) return;
        State.Temperature = 20;
        MarkDirty();
    }
    internal void Cook(double hours, double seconds)
    {
        ItemSlot input = Inventory[1], output = Inventory[2];
        if (!State.Writable || hours <= 0 || seconds <= 0) return;
        var stack = input.Itemstack;
        if (stack == null || (stack.Collectible is BlockCookingContainer ? !output.Empty :
            stack.Collectible.GetCombustibleProperties(Api.World,stack,Pos)?.SmeltingType is not (EnumSmeltType.Cook or EnumSmeltType.Bake)) ||
            !stack.Collectible.CanSmelt(Api.World,Pots,stack,output.Itemstack!))
        {
            StopHeating();
            return;
        }
        double demand = 60 * hours;
        double paid = DrawSteam(demand);
        if (paid <= 0) { StopHeating(); return; }
        State.Temperature = 100;
        Vec3d vent = new(13.1/16,13.5/16,15.0/16);
        VentSteam(vent,vent,BlockFacing.UP,paid/demand);
        State.Progress += seconds * paid/demand;
        double duration = Math.Max(1,stack.Collectible.GetMeltingDuration(Api.World,Pots,input));
        float target = (float)(20 + 80 * Math.Min(1,State.Progress/duration));
        foreach (var slot in Pots.CookingSlots.Append(input))
        {
            var ingredient = slot.Itemstack;
            if (ingredient != null && ingredient.Collectible.GetTemperature(Api.World,ingredient) < target)
                ingredient.Collectible.SetTemperature(Api.World,ingredient,target);
        }
        if (State.Progress >= duration)
        {
            stack.Collectible.DoSmelt(Api.World,Pots,input,output);
            State.Progress = 0;
            output.MarkDirty();
            MarkDirty(true);
            return;
        }
        MarkDirty();
    }
    public override bool OnTesselation(ITerrainMeshPool pool, ITesselatorAPI tess)
    {
        if (PotBlock is { } potBlock && Api is ICoreClientAPI client)
        {
            var pot = client.TesselatorManager.GetDefaultBlockMesh(potBlock)?.Clone();
            if (pot != null) { pot.Translate(0, PlateHeight, 0); pool.AddMeshData(pot); }
        }
        if (Api is not ICoreClientAPI capi) return base.OnTesselation(pool,tess);
        void Draw(string piece, BlockFacing? face = null)
        {
            var shape = Shape.TryGet(capi,"gearwright:shapes/block/steam/" + piece + ".json");
            if (shape == null) return;
            tess.TesselateShape(Block,shape,out var mesh,new Vec3f());
            if (face != null)
            {
                Vec3f center = new(.5f,.5f,.5f);
                if (face == BlockFacing.DOWN) mesh.Rotate(center,-GameMath.PIHALF,0,0);
                else mesh.Rotate(center,0,-face.Index*GameMath.PIHALF,0);
            }
            pool.AddMeshData(mesh);
        }
        Draw("hotplate-body");
        var mask = connectedFaces;
        foreach (var face in Inlets)
            Draw((mask & (1 << face.Index)) == 0 ? "hotplate-plug" : "hotplate-socket",face);
        return true;
    }
    public override void GetBlockInfo(IPlayer player, StringBuilder text)
    {
        base.GetBlockInfo(player,text);
        if (!Inventory[2].Empty) text.AppendLine(Inventory[2].Itemstack!.GetName());
        else if (!Inventory[1].Empty)
        {
            text.AppendLine(Pots.GetOutputText());
            foreach (var slot in Pots.CookingSlots.Where(s => !s.Empty))
                text.AppendLine($"{slot.StackSize} × {slot.Itemstack!.GetName()}");
            text.AppendLine(Lang.Get("gearwright:steam-cook-progress",State.Progress));
        }
    }
}
