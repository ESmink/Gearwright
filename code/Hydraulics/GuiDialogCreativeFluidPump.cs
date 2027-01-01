using System;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace Gearwright.Hydraulics;

public sealed class GuiDialogCreativeFluidPump : GuiDialogBlockEntity
{
    private const string ContentKey = "content";
    private const string PressureKey = "pressure";
    private readonly BlockEntityCreativeFluidPump pump;
    private AssetLocation selectedContent;
    private int selectedPressure;

    public GuiDialogCreativeFluidPump(BlockEntityCreativeFluidPump pump, ICoreClientAPI capi)
        : base(Lang.Get("gearwright:creative-pump-title"), pump.Pos, capi)
    {
        this.pump = pump;
        selectedContent = pump.ConfiguredContentCode;
        selectedPressure = (int)Math.Round(pump.ConfiguredPressure);
        ComposeDialog(capi);
    }

    private void ComposeDialog(ICoreClientAPI capi)
    {
        Item[] liquids = capi.World.Items
            .Where(item => item?.Attributes?["waterTightContainerProps"].Exists == true)
            .OrderBy(item => item.Code.ToString(), StringComparer.Ordinal)
            .ToArray();
        string[] values = new[] { HydraulicCodes.Steam }
            .Concat(liquids.Select(item => item.Code.ToString())).ToArray();
        string[] names = new[] { Lang.Get("gearwright:pipe-content-steam") }
            .Concat(liquids.Select(item => new ItemStack(item).GetName())).ToArray();
        int selectedIndex = Math.Max(0, Array.FindIndex(values, value => value == selectedContent.ToString()));

        ElementBounds dialogBounds = ElementStdBounds.AutosizedMainDialog
            .WithAlignment(EnumDialogArea.CenterMiddle)
            .WithFixedAlignmentOffset(0, -40);
        ElementBounds background = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
        ElementBounds liquidLabel = ElementBounds.Fixed(0, 35, 300, 25);
        ElementBounds liquidBounds = ElementBounds.Fixed(0, 62, 222, 35);
        ElementBounds steamBounds = ElementBounds.Fixed(232, 62, 138, 35);
        ElementBounds pressureLabel = ElementBounds.Fixed(0, 108, 300, 25);
        ElementBounds pressureBounds = ElementBounds.Fixed(0, 137, 370, 30);
        ElementBounds applyBounds = ElementBounds.Fixed(270, 182, 100, 32);

        // Autosized dialogs need fixed-size descendants before their background is composed.
        // Without this relationship, the background resolves to 0x0 and Cairo rejects it.
        background.BothSizing = ElementSizing.FitToChildren;
        background.WithChildren(liquidLabel, liquidBounds, steamBounds, pressureLabel, pressureBounds, applyBounds);

        SingleComposer = capi.Gui.CreateCompo("gearwright-creative-fluid-pump" + BlockEntityPosition, dialogBounds)
            .AddShadedDialogBG(background, true)
            .AddDialogTitleBar(Lang.Get("gearwright:creative-pump-title"), () => TryClose())
            .BeginChildElements(background)
            .AddStaticText(Lang.Get("gearwright:creative-pump-content"), CairoFont.WhiteSmallText(), liquidLabel)
            .AddDropDown(values, names, selectedIndex, OnContentSelected, liquidBounds, ContentKey)
            .AddButton(Lang.Get("gearwright:creative-pump-steam"), SelectSteam, steamBounds)
            .AddStaticText(Lang.Get("gearwright:creative-pump-pressure"), CairoFont.WhiteSmallText(), pressureLabel)
            .AddSlider(OnPressureChanged, pressureBounds, PressureKey)
            .AddButton(Lang.Get("gearwright:apply"), Apply, applyBounds)
            .EndChildElements()
            .Compose();

        SingleComposer.GetSlider(PressureKey).SetValues(
            selectedPressure, 0, (int)HydraulicMath.MaximumCreativePressure, 10, " kPa");
    }

    private bool SelectSteam()
    {
        selectedContent = new AssetLocation(HydraulicCodes.Steam);
        SingleComposer.GetDropDown(ContentKey).SetSelectedIndex(0);
        return true;
    }

    private void OnContentSelected(string code, bool selected)
    {
        if (!selected) return;
        try { selectedContent = new AssetLocation(code); }
        catch { }
    }

    private bool OnPressureChanged(int value)
    {
        selectedPressure = value;
        return true;
    }

    private bool Apply()
    {
        pump.SendConfiguration(selectedContent, selectedPressure);
        TryClose();
        return true;
    }
}
