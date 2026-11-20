using System;
using System.Linq;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace Gearwright.Cartography;

internal sealed class WorldspikeSelectorDialog : GuiDialog
{
    private WorldspikeSelectorState state;
    private readonly Action<string> select;
    private readonly Action fire;
    private readonly Dial dial;
    private int stop, soundVariant;
    private bool dragging, awaitingSelection, requestedFire;
    public override string ToggleKeyCombinationCode => null!;

    internal WorldspikeSelectorDialog(ICoreClientAPI capi, WorldspikeSelectorState state,
        Action<string> select, Action fire) : base(capi)
    {
        this.state = state;
        this.select = select;
        this.fire = fire;
        stop = WorldspikeDial.Index(state.Selected);
        double scale = Math.Min(.84, Math.Min(capi.Render.FrameWidth / (1032d * RuntimeEnv.GUIScale),
            capi.Render.FrameHeight / (632d * RuntimeEnv.GUIScale)));
        dial = new Dial(capi, this, ElementBounds.Fixed(0, 0, 1016 * scale, 616 * scale));
        SingleComposer = capi.Gui.CreateCompo("gearwright-worldspike-selector",
            ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle))
            .AddInteractiveElement(dial, "dial").Compose();
    }

    internal void Update(WorldspikeSelectorState next, bool acknowledged = true)
    {
        state = next;
        if (acknowledged)
        {
            awaitingSelection = requestedFire = false;
            if (!dragging) stop = WorldspikeDial.Index(next.Selected);
        }
    }

    private bool CanSelect => state.Phase is "ready" or "winding";
    private bool CanFire => state.Phase == "ready" && !requestedFire && !awaitingSelection &&
        !dragging && WorldspikeDial.Stops[stop] == state.Selected && state.Options.Contains(state.Selected);
    private static string T(string key, params object[] args) => Lang.Get("gearwright:worldspike-selector-" + key, args);

    private void Move(int value)
    {
        if (value < 0 || value == stop) return;
        stop = value;
        int variant = soundVariant++ & 3;
        capi.Gui.PlaySound(new AssetLocation("gearwright:sounds/machines/worldspike-selector" +
            (variant == 0 ? "" : "-" + (variant + 1)) + ".ogg"), false, .25f);
    }

    private void Commit()
    {
        string code = WorldspikeDial.Stops[stop];
        if (!CanSelect || code == state.Selected) return;
        awaitingSelection = true;
        select(code);
    }

    public override void OnKeyDown(KeyEvent args)
    {
        if (CanSelect && args.KeyCode is (int)GlKeys.Left or (int)GlKeys.Right)
        {
            Move(Math.Clamp(stop + (args.KeyCode == (int)GlKeys.Left ? -1 : 1), 0, WorldspikeDial.Stops.Length - 1));
            Commit();
            args.Handled = true;
        }
        else base.OnKeyDown(args);
    }

    private sealed class Dial(ICoreClientAPI api, WorldspikeSelectorDialog dialog, ElementBounds bounds)
        : GuiElement(api, bounds)
    {
        private LoadedTexture overlay = new(api);
        private readonly int[] plates = new int[WorldspikeDial.Stops.Length];
        private (int Stop, int Charge, string Phase, string Status, bool Ready)? drawn;
        private (double X, double Y) Point(MouseEvent e) =>
            ((e.X - Bounds.renderX) * 1016 / Bounds.OuterWidth, (e.Y - Bounds.renderY) * 616 / Bounds.OuterHeight);

        public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent e)
        {
            if (e.Button != EnumMouseButton.Left) return;
            var (x,y) = Point(e);
            if (x is >= 852 and <= 881 && y is >= 455 and <= 489) dialog.TryClose();
            else if (x is >= 720 and <= 845 && y is >= 508 and <= 545 && dialog.CanFire)
            {
                dialog.requestedFire = true;
                dialog.fire();
            }
            else if (dialog.CanSelect && WorldspikeDial.Hit(x,y) is var hit && hit >= 0)
            {
                dialog.dragging = true;
                dialog.Move(hit);
            }
            e.Handled = true;
        }

        public override void OnMouseMove(ICoreClientAPI api, MouseEvent e)
        {
            if (!dialog.dragging) return;
            var (x,y) = Point(e);
            dialog.Move(WorldspikeDial.Hit(x,y));
            e.Handled = true;
        }

        public override void OnMouseUp(ICoreClientAPI api, MouseEvent e)
        {
            if (!dialog.dragging) return;
            dialog.dragging = false;
            dialog.Commit();
            e.Handled = true;
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            int selected = dialog.stop;
            if (plates[selected] == 0)
                plates[selected] = api.Render.GetOrLoadTexture(new AssetLocation("gearwright",
                    "textures/gui/worldspike/" + WorldspikeDial.Stops[selected] + ".png"));
            // The painted plate occupies the upper 586 units. The remaining space holds transient status.
            api.Render.Render2DTexture(plates[selected], (float)Bounds.renderX, (float)Bounds.renderY,
                (float)Bounds.OuterWidth, (float)(Bounds.OuterHeight * 586 / 616), 50);
            var state = dialog.state;
            int charge = (int)Math.Round(Math.Clamp(state.Charge, 0, 1) * 1000);
            var current = (selected, charge, state.Phase, state.Status, dialog.CanFire);
            if (current != drawn)
            {
                Redraw(selected, charge);
                drawn = current;
            }
            api.Render.Render2DTexturePremultipliedAlpha(overlay.TextureId, Bounds, 51);
        }

        private void Redraw(int selected, int charge)
        {
            using var surface = new ImageSurface(Format.Argb32, Math.Max(1, Bounds.OuterWidthInt), Math.Max(1, Bounds.OuterHeightInt));
            using var ctx = new Context(surface);
            ctx.Scale(surface.Width / 1016d, surface.Height / 616d);
            void Label(string value, double x, double baseline, double size, double maxWidth)
            {
                ctx.SetFontSize(size);
                double width = ctx.TextExtents(value).Width;
                if (width > maxWidth) ctx.SetFontSize(size * maxWidth / width);
                ctx.MoveTo(x, baseline);
                ctx.ShowText(value);
            }
            ctx.SetSourceRGB(.94,.89,.77);
            Label(T(WorldspikeDial.Stops[selected]), 173, 523, 22, 247);
            Label(T("phase-" + dialog.state.Phase), 173, 547, 17, 245);
            for (int i=0; i<17; i++)
            {
                if (i*1000 < charge*17) ctx.SetSourceRGB(.75,.63,.39); else ctx.SetSourceRGB(.31,.30,.26);
                ctx.Rectangle(432+i*10, 523, 6, 11); ctx.Fill();
            }
            ctx.SetSourceRGB(.88,.81,.64);
            Label((charge / 10d).ToString("0.0") + "%", 618, 537, 18, 90);
            if (dialog.CanFire) ctx.SetSourceRGB(1,.87,.57); else ctx.SetSourceRGB(.64,.61,.54);
            Label(T("fire"), 728, 533, 17, 109);
            ctx.SetSourceRGB(.94,.89,.77);
            Label("×", 859, 479, 23, 21);
            if (dialog.state.Status.Length > 0)
            {
                ctx.SetSourceRGBA(.11,.12,.11,.91); ctx.Rectangle(150, 563, 716, 37); ctx.Fill();
                ctx.SetSourceRGB(.94,.90,.81); Label(dialog.state.Status, 164, 587, 18, 690);
            }
            generateTexture(surface, ref overlay);
        }

        public override void Dispose() { overlay.Dispose(); base.Dispose(); }
    }
}
