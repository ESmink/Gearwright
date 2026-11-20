using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.GameContent;

namespace Gearwright.Cartography;

/// <summary>Private native previews and independent registered records share one display and picking list.</summary>
internal sealed record MapSurfaceMarker(MapMarkerInfo Info, bool Registered)
{
    internal static bool Same(MapSurfaceMarker[] first, MapSurfaceMarker[] second) => first.Length == second.Length && first.Zip(second).All(pair =>
        pair.First.Registered == pair.Second.Registered && pair.First.Info.Id == pair.Second.Info.Id &&
        pair.First.Info.Title == pair.Second.Info.Title && pair.First.Info.TableId == pair.Second.Info.TableId &&
        pair.First.Info.X == pair.Second.Info.X && pair.First.Info.Z == pair.Second.Info.Z &&
        pair.First.Info.Color == pair.Second.Info.Color && pair.First.Info.Icon == pair.Second.Info.Icon);

    internal static MapSurfaceMarker[] Compose(string owner, IEnumerable<Waypoint>? native, MapMarkerSnapshot? snapshot)
    {
        var table = snapshot?.Table ?? Array.Empty<MapMarkerInfo>();
        var links = (snapshot?.Own ?? Array.Empty<MapMarkerInfo>()).Where(m => m.TableId != "")
            .ToDictionary(m => m.Id, m => m.TableId, StringComparer.Ordinal);
        foreach (var marker in table) links[MapMarkerStore.CopyGuid(owner, marker.Id)] = marker.Id;
        var shared = table.ToDictionary(m => m.Id, StringComparer.Ordinal);
        var result = new List<MapSurfaceMarker>();
        foreach (var waypoint in (native ?? Enumerable.Empty<Waypoint>()).Where(w => w != null && !w.Temporary && w.OwningPlayerUid == owner).Take(2048))
        {
            var info = MapMarkerInfo.From(waypoint);
            if (!info.Valid) continue;
            info.Text = "";
            if (links.TryGetValue(info.Id, out string? id) && shared.TryGetValue(id, out var registered))
            {
                info.TableId = id;
                if (info.X == registered.X && info.Z == registered.Z) continue;
            }
            result.Add(new MapSurfaceMarker(info, false));
        }
        // Registered markers draw on top and win picking ties when personal markers overlap them.
        result.AddRange(table.Select(marker => new MapSurfaceMarker(marker, true)));
        return result.ToArray();
    }
}
