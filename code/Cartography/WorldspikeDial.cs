using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace Gearwright.Cartography;

internal static class WorldspikeDial
{
    internal static readonly string[] Stops = { "sedimentary", "metamorphic", "igneous", "special", "merchants", "ruins", "clay" };
    internal static readonly Dictionary<string, string> StoneGroups = LoadGroups();

    private static Dictionary<string, string> LoadGroups()
    {
        using var stream = typeof(WorldspikeDial).Assembly.GetManifestResourceStream("Gearwright.WorldspikeStones")!;
        using var reader = new StreamReader(stream);
        var groups = JsonConvert.DeserializeObject<Dictionary<string, string[]>>(reader.ReadToEnd())!;
        return groups.SelectMany(group => group.Value.Select(stone => (stone, group.Key)))
            .ToDictionary(pair => "stone/rock-" + pair.stone, pair => pair.Key, StringComparer.Ordinal);
    }

    // Accept old exact-stone settings on read. New requests always carry the group code.
    internal static string StopFor(string code) => code.StartsWith("clay/", StringComparison.Ordinal)
        ? "clay" : StoneGroups.GetValueOrDefault(code) ?? code;
    internal static int Index(string code) => Math.Max(0, Array.IndexOf(Stops, StopFor(code)));
    internal static bool HasStop(string code) => Array.IndexOf(Stops, code) >= 0;

    internal static int Hit(double x, double y)
    {
        double dx = x - 508, dy = 452 - y;
        double r2 = dx*dx + dy*dy;
        return dy < 0 || r2 < 128*128 || r2 > 454*454 ? -1 :
            Math.Clamp((int)((Math.PI - Math.Atan2(dy, dx)) * Stops.Length / Math.PI), 0, Stops.Length - 1);
    }
}
