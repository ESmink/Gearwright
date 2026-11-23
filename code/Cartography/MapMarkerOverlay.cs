using System;
using System.Collections.Generic;
using Path = System.IO.Path;
using System.Linq;
using System.Text.RegularExpressions;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using IAsset = Vintagestory.API.Common.IAsset;

namespace Gearwright.Cartography;

/// <summary>Small owned CPU glyphs from the game's SVG icons, composited only when the displayed map changes.</summary>
internal sealed class MapMarkerOverlay
{
    internal const int Size = 11;
    private readonly Func<string, int, byte[]> draw;
    private readonly Dictionary<(string Icon, int Color, bool Registered), byte[]> glyphs = new();
    internal MapMarkerOverlay(Func<string, int, byte[]> draw) { this.draw = draw; }
    internal MapMarkerOverlay(ICoreClientAPI api)
    {
        Dictionary<string, IAsset>? assets = null;
        draw = (icon, color) => {
            assets ??= api.Assets.GetMany("textures/icons/worldmap/", null, false).GroupBy(
                asset => Regex.Replace(Path.GetFileNameWithoutExtension(asset.Name), @"\d+\-", ""), StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Last(), StringComparer.Ordinal);
            using var surface = new ImageSurface(Format.Argb32, Size, Size);
            if (!assets.TryGetValue(icon, out var asset)) assets.TryGetValue("circle", out asset);
            // The native SVG tint writes RGBA bytes directly into Cairo's BGRA surface.
            if (asset != null) api.Gui.DrawSvg(asset, surface, 0, 0, Size, Size, ColorUtil.ReverseColorBytes(color));
            else
            {
                using var context = new Context(surface);
                api.Gui.Icons.DrawIcon(context, "wpCircle", 1, 1, Size - 2, Size - 2,
                    new[] { ((color >> 16) & 255) / 255.0, ((color >> 8) & 255) / 255.0, (color & 255) / 255.0, 1.0 });
            }
            surface.Flush();
            var pixels = new byte[Size * Size * 4];
            for (int row = 0; row < Size; row++) Buffer.BlockCopy(surface.Data, row * surface.Stride, pixels, row * Size * 4, Size * 4);
            return pixels;
        };
    }
    internal void Clear() => glyphs.Clear();
    internal void Draw(MapPrototypeSnapshot view, int[] output, IEnumerable<MapMarkerInfo> markers) =>
        Draw(view, output, markers.Select(m => new MapSurfaceMarker(m, true)));
    internal void Draw(MapPrototypeSnapshot view, int[] output, IEnumerable<MapSurfaceMarker> markers)
    {
        foreach (var surface in markers)
        {
            var marker = surface.Info;
            var (u, v) = Position(view, marker);
            if (u < 0 || u > 1 || v < 0 || v > 1) continue;
            var key = (marker.Icon, marker.Color, surface.Registered);
            if (!glyphs.TryGetValue(key, out var pixels))
            {
                if (glyphs.Count >= MapMarkerStore.Capacity * 2) glyphs.Clear();
                glyphs[key] = pixels = draw(marker.Icon, marker.Color);
                if (!surface.Registered) glyphs[key] = pixels = Outline(pixels);
            }
            if (pixels.Length != Size * Size * 4) continue;
            int left = (int)Math.Round(u * ExploredMapCache.Width - .5) - Size / 2;
            int top = (int)Math.Round((1 - v) * ExploredMapCache.Height - .5) - Size / 2;
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                int px = left + x, py = top + y;
                if (px < 0 || px >= ExploredMapCache.Width || py < 0 || py >= ExploredMapCache.Height) continue;
                int offset = (y * Size + x) * 4, alpha = pixels[offset + 3];
                if (alpha == 0) continue;
                int dest = py * ExploredMapCache.Width + px, prior = output[dest], inverse = 255 - alpha;
                // Cairo supplies premultiplied BGRA; the game texture expects packed RGBA.
                int r = Math.Min(255, pixels[offset + 2] + (prior & 255) * inverse / 255);
                int g = Math.Min(255, pixels[offset + 1] + ((prior >> 8) & 255) * inverse / 255);
                int b = Math.Min(255, pixels[offset] + ((prior >> 16) & 255) * inverse / 255);
                output[dest] = unchecked((int)0xff000000) | r | g << 8 | b << 16;
            }
        }
    }
    private static byte[] Outline(byte[] pixels)
    {
        if (pixels.Length != Size * Size * 4) return pixels;
        var outline = (byte[])pixels.Clone();
        for (int y = 1; y < Size - 1; y++)
        for (int x = 1; x < Size - 1; x++)
        {
            int offset = (y * Size + x) * 4;
            if (pixels[offset + 3] == 0) continue;
            bool interior = true;
            for (int dy = -1; dy <= 1 && interior; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (pixels[((y + dy) * Size + x + dx) * 4 + 3] < 32) { interior = false; break; }
            if (interior) Array.Clear(outline, offset, 4);
        }
        return outline;
    }
    internal static (double U, double V) Position(MapPrototypeSnapshot view, MapMarkerInfo marker) =>
        (.5 + (marker.X - view.CenterX) / (2 * view.Scale), .5 - (marker.Z - view.CenterZ) / view.Scale);
    internal static string Nearest(MapPrototypeSnapshot view, double u, double v, IEnumerable<MapMarkerInfo> markers)
        => Pick(view, u, v, markers.Select(m => new MapSurfaceMarker(m, true)))?.Info.Id ?? "";
    internal static MapSurfaceMarker? Pick(MapPrototypeSnapshot view, double u, double v, IEnumerable<MapSurfaceMarker> markers)
    {
        MapSurfaceMarker? nearest = null; double best = 8 * 8;
        foreach (var marker in markers)
        {
            var p = Position(view, marker.Info);
            if (p.U < 0 || p.U > 1 || p.V < 0 || p.V > 1) continue;
            double dx = (u - p.U) * ExploredMapCache.Width, dy = (v - p.V) * ExploredMapCache.Height;
            if (dx * dx + dy * dy <= best) { best = dx * dx + dy * dy; nearest = marker; }
        }
        return nearest;
    }
}
