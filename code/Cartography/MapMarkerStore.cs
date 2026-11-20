using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.GameContent;

namespace Gearwright.Cartography;

/// <summary>An independent, versioned world library. Native waypoints and unrecognized JSON fields stay intact.</summary>
internal sealed class MapMarkerStore
{
    internal const int Capacity = 256;
    internal const string StorageKey = "gearwright:cartography-markers";
    private const string Format = "gearwright-cartography-markers";
    private const int DocumentLimit = 2097152;
    private readonly JObject document;
    internal bool CanWrite { get; }
    internal string Notice { get; }
    internal long Revision => CanWrite ? document.Value<long>("revision") : 0;
    private MapMarkerStore(JObject document, bool writable, string notice = "")
    { this.document = document; CanWrite = writable; Notice = notice; }
    internal static MapMarkerStore Create() => new(new JObject {
        ["format"] = Format, ["schemaVersion"] = 1, ["revision"] = 0L, ["markers"] = new JArray(),
    }, true);
    internal static MapMarkerStore Load(byte[]? bytes)
    {
        if (bytes == null) return Create();
        try
        {
            if (bytes.Length == 0 || bytes.Length > DocumentLimit) throw new JsonSerializationException();
            var root = JObject.Parse(new UTF8Encoding(false, true).GetString(bytes),
                new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            if (root["format"]?.Type != JTokenType.String || root.Value<string>("format") != Format ||
                root["schemaVersion"]?.Type != JTokenType.Integer || root.Value<long>("schemaVersion") != 1 ||
                root["revision"]?.Type != JTokenType.Integer || root.Value<long>("revision") < 0 ||
                root["markers"] is not JArray entries || entries.Count > Capacity) throw new JsonSerializationException();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (JObject entry in entries.Cast<JObject>())
            {
                var info = Read(entry);
                if (!info.Valid || !ids.Add(info.Id) || String(entry, "originOwner").Length is < 1 or > 256 ||
                    !Guid.TryParse(String(entry, "originGuid"), out _)) throw new JsonSerializationException();
            }
            return new MapMarkerStore(root, true);
        }
        catch (Exception e) when (e is JsonException || e is DecoderFallbackException || e is OverflowException ||
            e is FormatException || e is InvalidCastException || e is ArgumentException)
        { return new MapMarkerStore(new JObject(), false, "Cartography marker data is malformed, newer or unsupported. Original bytes were left untouched; marker writes are disabled."); }
    }
    internal byte[] Serialize()
    {
        if (!CanWrite) throw new InvalidOperationException("Read-only marker data cannot be overwritten.");
        byte[] bytes = new UTF8Encoding(false).GetBytes(document.ToString(Formatting.None));
        if (bytes.Length > DocumentLimit) throw new InvalidOperationException("The marker library exceeds its bounded document size.");
        return bytes;
    }
    internal MapMarkerInfo[] All => !CanWrite ? Array.Empty<MapMarkerInfo>() :
        ((JArray)document["markers"]!).Cast<JObject>().Select(Read).ToArray();
    internal MapMarkerStore Clone() => new((JObject)document.DeepClone(), CanWrite, Notice);
    internal string Link(string owner, string waypointGuid)
    {
        return Links(owner).GetValueOrDefault(waypointGuid, "");
    }
    internal Dictionary<string, string> Links(string owner)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!CanWrite) return result;
        foreach (var entry in ((JArray)document["markers"]!).Cast<JObject>())
        {
            string id = String(entry, "id");
            if (String(entry, "originOwner") == owner) result[String(entry, "originGuid")] = id;
            result[CopyGuid(owner, id)] = id;
        }
        return result;
    }
    internal string Add(string owner, Waypoint waypoint)
    {
        if (!CanWrite) return "read-only";
        var info = MapMarkerInfo.From(waypoint);
        if (!info.Valid || waypoint.Temporary || owner.Length is < 1 or > 256 || waypoint.OwningPlayerUid != owner) return "invalid-marker";
        if (Link(owner, info.Id) != "") return "unchanged";
        var entries = (JArray)document["markers"]!;
        if (entries.Count >= Capacity) return "marker-limit";
        if (Revision == long.MaxValue) return "revision-limit";
        entries.Add(new JObject {
            ["id"] = Guid.NewGuid().ToString("N"), ["originOwner"] = owner, ["originGuid"] = info.Id,
            ["x"] = info.X, ["y"] = info.Y, ["z"] = info.Z, ["title"] = info.Title, ["text"] = info.Text,
            ["color"] = info.Color, ["icon"] = info.Icon, ["pinned"] = info.Pinned, ["showInWorld"] = info.ShowInWorld,
        });
        document["revision"] = Revision + 1; return "applied";
    }
    internal string Remove(string id)
    {
        if (!CanWrite) return "read-only";
        var entry = ((JArray)document["markers"]!).Cast<JObject>().FirstOrDefault(e => String(e, "id") == id);
        if (entry == null) return "missing";
        if (Revision == long.MaxValue) return "revision-limit";
        entry.Remove(); document["revision"] = Revision + 1; return "applied";
    }
    internal string PrepareCopy(string id, string owner, IEnumerable<Waypoint> native, out Waypoint? copy)
    {
        copy = null;
        if (!CanWrite) return "read-only";
        var info = All.FirstOrDefault(m => m.Id == id);
        if (info == null) return "missing";
        var links = Links(owner);
        if (native.Any(w => w != null && w.OwningPlayerUid == owner && !w.Temporary && links.GetValueOrDefault(w.Guid ?? "") == id)) return "already-local";
        copy = info.PersonalCopy(owner, CopyGuid(owner, id)); return "applied";
    }
    internal static string CopyGuid(string owner, string id) => new Guid(
        SHA256.HashData(Encoding.UTF8.GetBytes("gearwright-cartography-copy-v1\n" + owner + "\n" + id)).AsSpan(0, 16)).ToString();

    private static MapMarkerInfo Read(JObject entry) => new() {
        FromWorldspike=String(entry,"originOwner")==WorldspikePins.Producer,
        Id = String(entry, "id"), Title = String(entry, "title"), Text = String(entry, "text", ""),
        X = Number(entry, "x"), Y = Number(entry, "y"), Z = Number(entry, "z"), Color = Integer(entry, "color"),
        Icon = String(entry, "icon", "circle"), Pinned = Boolean(entry, "pinned"), ShowInWorld = Boolean(entry, "showInWorld"),
    };
    private static string String(JObject entry, string field, string? missing = null) =>
        entry[field] == null && missing != null ? missing : entry[field]?.Type == JTokenType.String ? entry.Value<string>(field)! : throw new JsonSerializationException();
    private static double Number(JObject entry, string field) => entry[field]?.Type is JTokenType.Integer or JTokenType.Float ?
        double.Parse(entry[field]!.ToString(Formatting.None), CultureInfo.InvariantCulture) : throw new JsonSerializationException();
    private static int Integer(JObject entry, string field) => entry[field]?.Type == JTokenType.Integer ?
        int.Parse(entry[field]!.ToString(Formatting.None), CultureInfo.InvariantCulture) : throw new JsonSerializationException();
    private static bool Boolean(JObject entry, string field) => entry[field] == null ? false :
        entry[field]?.Type == JTokenType.Boolean ? entry.Value<bool>(field) : throw new JsonSerializationException();
}
