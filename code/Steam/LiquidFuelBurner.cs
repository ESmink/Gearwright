using System;
using System.Text;
using Gearwright.Pneumatics;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Gearwright.Steam;

public sealed class LiquidFuelBurner : SteamMachine
{
    internal const string Biofuel = "gearwright:biofuelportion";
    internal const string Key = "gearwrightLiquidBurner";
    internal const int Capacity = 800;
    internal const double LitresPerCharge = 2;
    internal int Portions { get; private set; }
    internal override bool Operational => base.Operational && frozen == null;
    private ITreeAttribute template = new TreeAttribute();
    private ITreeAttribute? frozen;
    private int bankReserve;

    internal static bool Valid(IAttribute? document) => document == null ||
        document is ITreeAttribute tree && tree["schemaVersion"] is IntAttribute { value: 1 } &&
        tree["portions"] is IntAttribute { value: >= 0 and <= Capacity } &&
        (!tree.HasAttribute("bankPortions") || tree["bankPortions"] is IntAttribute { value: >= 0 and <= Capacity * 64 });

    internal ITreeAttribute ReserveDocument()
    {
        var doc = template.Clone();
        doc.SetInt("schemaVersion", 1);
        doc.SetInt("portions", Portions);
        doc.SetInt("bankPortions", bankReserve);
        return doc;
    }

    internal void ChangeReserve(int change)
    {
        Portions += change;
        MarkDirty();
    }
    internal void ShowReserve(int total)
    {
        if (bankReserve == total) return;
        bankReserve = total;
        MarkDirty();
    }
    private void ReadReserve(ITreeAttribute? doc)
    {
        template = doc?.Clone() ?? new TreeAttribute();
        Portions = template.GetInt("portions");
        bankReserve = template.GetInt("bankPortions", Portions);
    }
    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world)
    {
        if (!Valid(tree[Key]) || !SteamState.Read(tree[SteamState.Key]).Writable)
        {
            frozen = tree.Clone();
            world.Logger.Error("[Gearwright] Unrecognized or damaged liquid-fuel burner at {0}. Original data is read-only.", Pos);
            return;
        }
        frozen = null;
        base.FromTreeAttributes(tree, world);
        ReadReserve(tree.GetTreeAttribute(Key));
    }
    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        if (frozen != null) { foreach (var field in frozen) tree[field.Key] = field.Value.Clone(); return; }
        base.ToTreeAttributes(tree);
        tree[Key] = ReserveDocument();
    }
    public override void OnBlockPlaced(ItemStack? stack = null)
    {
        base.OnBlockPlaced(stack);
        if (stack?.Attributes[Key] is not ITreeAttribute doc || !Valid(doc)) return;
        ReadReserve(doc);
        State = SteamState.Read(stack.Attributes[SteamState.Key]);
        State.Lit = State.HatchOpen = false;
        MarkDirty(true);
    }
    internal override bool Interact(IPlayer player, BlockSelection selection)
    {
        if (!Operational || !AtHatch(selection.Face) || !PneumaticPlacement.InReach(player, Pos)) return false;
        var hand = player.InventoryManager.ActiveHotbarSlot;
        if (hand.Itemstack?.Collectible is not BlockLiquidContainerBase { AllowHeldLiquidTransfer: true } vessel) return false;
        if (Api.Side == EnumAppSide.Server && Bank is { } bank)
            vessel.SplitStackAndPerformAction(player.Entity, hand, stack => bank.TransferFuel(this, vessel, stack, player.Entity.Controls.ShiftKey));
        return true;
    }
    public override void GetBlockInfo(IPlayer player, StringBuilder text)
    {
        if (!Operational) { text.AppendLine(Lang.Get("gearwright:steam-protected")); return; }
        base.GetBlockInfo(player, text);
        if (AtHatch(ServiceFace))
            text.AppendLine(Lang.Get("gearwright:burner-inlet-info", bankReserve / 100d, Lang.Get("game:" + ServiceFace.Code)));
        else text.AppendLine(Lang.Get("gearwright:burner-storage-info", Portions / 100d));
    }
}

public sealed class BlockLiquidFuelBurner : BlockBoilerFirebox
{
    public override bool TryPlaceBlock(IWorldAccessor world, IPlayer player, ItemStack stack, BlockSelection selection, ref string failureCode)
    {
        if (!LiquidFuelBurner.Valid(stack.Attributes[LiquidFuelBurner.Key]) || !SteamState.Read(stack.Attributes[SteamState.Key]).Writable)
        { failureCode = "gearwright-burner-readonly"; return false; }
        return base.TryPlaceBlock(world, player, stack, selection, ref failureCode);
    }
    public override ItemStack[] GetDrops(IWorldAccessor world, BlockPos pos, IPlayer player, float multiplier = 1)
    {
        var drops = base.GetDrops(world, pos, player, multiplier) ?? [];
        if (world.BlockAccessor.GetBlockEntity(pos) is not LiquidFuelBurner { Operational: true } burner) return drops;
        var drop = Array.Find(drops, stack => stack.Collectible is BlockLiquidFuelBurner);
        if (drop == null) return drops;
        if (drop.StackSize > 1)
        {
            var packed = drop.Clone();
            packed.StackSize = 1;
            drop.StackSize--;
            drops = [.. drops, packed];
            drop = packed;
        }
        drop.Attributes[LiquidFuelBurner.Key] = burner.ReserveDocument();
        drop.Attributes[SteamState.Key] = burner.State.Write();
        return drops;
    }
    public override void OnBlockBroken(IWorldAccessor world, BlockPos pos, IPlayer player, float multiplier = 1)
    {
        if (world.BlockAccessor.GetBlockEntity(pos) is LiquidFuelBurner { Operational: false }) return;
        base.OnBlockBroken(world, pos, player, multiplier);
    }
}
