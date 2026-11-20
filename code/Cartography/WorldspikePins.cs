using System.Collections.Generic;
using System;
using System.Linq;
using Vintagestory.API.Config;

namespace Gearwright.Cartography;

internal static class WorldspikePins
{
    internal const string Producer="gearwright:machine:worldspike";
    // Opaque waypoint ARGB. Keep dark rocks legible against the terrain map.
    private static readonly Dictionary<string,int> RockColors = new() {
        ["andesite"]=0x80827e, ["basalt"]=0x55545c, ["bauxite"]=0xc57549, ["chalk"]=0xe8e2ca,
        ["chert"]=0xaf9b87, ["claystone"]=0xb68972, ["conglomerate"]=0xa48f77, ["granite"]=0xb59791,
        ["greenmarble"]=0x779d82, ["halite"]=0xd7b0a0, ["kimberlite"]=0x79908c, ["limestone"]=0xd0bea0,
        ["obsidian"]=0x655770, ["peridotite"]=0x899568, ["phyllite"]=0x898683, ["redmarble"]=0xbc7c79,
        ["sandstone"]=0xcaa271, ["scoria"]=0x955f53, ["shale"]=0x777980, ["slate"]=0x697c8e,
        ["suevite"]=0xa17b75, ["travertine"]=0xd2b78d, ["tuff"]=0x929584, ["whitemarble"]=0xe7e2d7,
    };

    private static readonly Dictionary<int,string> SpecialColors = RockColors
        .Where(pair => WorldspikeDial.StopFor("stone/rock-"+pair.Key) == "special")
        .ToDictionary(pair => pair.Value, pair => "stone/rock-"+pair.Key);

    // Waypoints retain their title, description, icon and color through table and personal copies.
    // Old uniform circle pins predate the material palette and must be identified by their report and name.
    internal static string? SpacingGroup(MapMarkerInfo pin)
    {
        int rgb = pin.Color & 0xffffff;
        bool Matches(string report,string titleKey) => pin.FromWorldspike ||
            pin.Text==Lang.Get("gearwright:worldspike-"+report+"-report") || pin.Title==Lang.GetMatching(titleKey);
        if (pin.Icon == "vessel")
        {
            string? clay=rgb switch { 0xc77550=>"red", 0x8299af=>"blue", 0xd0b395=>"fire", _=>null };
            if (clay!=null && Matches("clay","game:item-clay-"+clay)) return "clay";
        }
        if (pin.Icon == "rocks" && SpecialColors.TryGetValue(rgb,out var code) && Matches("rock","game:block-"+code["stone/".Length..]))
            return code;
        if (pin.Icon == "circle" && rgb == 0x54c9bd &&
            (pin.FromWorldspike || pin.Text == Lang.Get("gearwright:worldspike-rock-report") ||
             pin.Text == "Worldspike survey of a geological peak. Local depth and thickness vary."))
            return SpecialColors.Values.FirstOrDefault(rock => pin.Title == Lang.GetMatching("game:block-"+rock["stone/".Length..]));
        return null;
    }

    internal static string? SpacingGroup(WorldspikeTarget target) => target.Stop switch {
        "special" => target.Code, "clay" => "clay", _ => null,
    };

    internal static MapMarkerInfo Create(WorldspikeTarget t, string id)
    {
        var (icon, rgb, report) = t.Group switch {
            "merchants" => ("trader", 0xe6b24f, "structure"),
            "ruins" => ("ruins", 0xab947b, "structure"),
            "clay" => ("vessel", t.Code switch { "clay/red" => 0xc77550, "clay/blue" => 0x8299af, _ => 0xd0b395 }, "clay"),
            _ => ("rocks", RockColors.GetValueOrDefault(t.Code.Split('-')[^1], 0xa29a91), "rock"),
        };
        string title=t.Group=="ruins" && t.NameKey.StartsWith(WorldspikeStructures.RuinPrefix,StringComparison.Ordinal)
            ? Lang.Get("gearwright:worldspike-ruin-name",WorldspikeStructures.RuinTitle(t.NameKey)) : Lang.GetMatching(t.NameKey);
        return new() { Id=id, X=t.X, Y=t.Y, Z=t.Z, Title=title, FromWorldspike=true,
            Text=Lang.Get("gearwright:worldspike-"+report+"-report"), Icon=icon, Color=unchecked((int)0xff000000)|rgb };
    }
}
