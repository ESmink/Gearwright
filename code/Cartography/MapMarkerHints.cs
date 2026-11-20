using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;

namespace Gearwright.Cartography;

/// <summary>One cached marker-name tooltip, with no dialog or input capture.</summary>
internal sealed class MapMarkerHints : IRenderer
{
    private readonly ICoreClientAPI api;
    private readonly Func<string> read;
    private LoadedTexture? hover;
    private string hoverText = "";
    private double scale;
    private int width;
    private bool disposed;
    private static readonly Vec4f White = new(1, 1, 1, 1);

    internal MapMarkerHints(ICoreClientAPI api, Func<string> read)
    {
        this.api = api; this.read = read;
        api.Event.RegisterRenderer(this, EnumRenderStage.Ortho, "gearwright-map-marker-hints");
    }
    public double RenderOrder => 1.1;
    public int RenderRange => MapPrototypeActivity.RenderRange;

    public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
    {
        if (disposed) return;
        double currentScale = GuiElement.scaled(1);
        int currentWidth = Math.Max(1, Math.Min(GuiElement.scaledi(360), api.Render.FrameWidth - GuiElement.scaledi(24)));
        if (scale != currentScale || width != currentWidth) { Clear(); scale = currentScale; width = currentWidth; }
        Update(Plain(read()));
        double y = api.Render.FrameHeight / 2.0 + GuiElement.scaled(22);
        if (hover?.TextureId > 0) Draw(hover, y);
    }
    private static string Plain(string text) => string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    private void Update(string text)
    {
        if (text == hoverText) return;
        hover?.Dispose(); hover = null; hoverText = text;
        if (text == "") return;
        int padding = GuiElement.scaledi(6);
        var font = CairoFont.WhiteSmallText();
        using var measure = new ImageSurface(Format.Argb32, 1, 1);
        using var measuring = new Context(measure); font.SetupContext(measuring);
        var lines = Wrap(measuring, text, width);
        var metrics = measuring.FontExtents;
        int lineHeight = Math.Max(1, (int)Math.Ceiling(metrics.Height));
        int contentWidth = Math.Max(1, (int)Math.Ceiling(lines.Max(line => Measure(measuring, line))));
        int contentHeight = lineHeight * lines.Count;
        using var surface = new ImageSurface(Format.Argb32, contentWidth + 2 * padding, contentHeight + 2 * padding);
        using var context = new Context(surface);
        context.SetSourceRGBA(GuiStyle.DialogStrongBgColor);
        GuiElement.RoundRectangle(context, 0, 0, surface.Width, surface.Height, GuiElement.scaled(4)); context.Fill();
        font.SetupContext(context);
        for (int row = 0; row < lines.Count; row++)
        {
            double lineWidth = Measure(context, lines[row]);
            context.MoveTo(padding + (contentWidth - lineWidth) / 2, padding + metrics.Ascent + row * lineHeight);
            context.ShowText(lines[row]);
        }
        hover = new LoadedTexture(api);
        api.Gui.LoadOrUpdateCairoTexture(surface, false, ref hover);
    }
    private static double Measure(Context context, string text)
    {
        var extent = context.TextExtents(text);
        return Math.Max(extent.XAdvance, extent.XBearing + extent.Width) + 1;
    }
    private static List<string> Wrap(Context context, string text, int maximum)
    {
        var result = new List<string>(); string line = "";
        foreach (string word in text.Split(' '))
        {
            string next = line == "" ? word : line + " " + word;
            if (Measure(context, next) <= maximum) { line = next; continue; }
            if (line != "") { result.Add(line); line = ""; }
            var letters = StringInfo.GetTextElementEnumerator(word);
            while (letters.MoveNext())
            {
                string letter = letters.GetTextElement();
                if (line != "" && Measure(context, line + letter) > maximum) { result.Add(line); line = ""; }
                line += letter;
            }
        }
        if (line != "") result.Add(line);
        return result;
    }
    private void Draw(LoadedTexture texture, double y) => api.Render.Render2DTexturePremultipliedAlpha(texture.TextureId,
        (api.Render.FrameWidth - texture.Width) / 2.0, y, texture.Width, texture.Height, 50, White);
    private void Clear()
    {
        hover?.Dispose(); hover = null; hoverText = "";
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true; api.Event.UnregisterRenderer(this, EnumRenderStage.Ortho); Clear();
    }
}
