using System;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Gearwright.Cartography;

/// <summary>The independent, versioned document carried by a table and its dropped item.</summary>
internal sealed class CartographyTableDocument
{
    internal const string StorageKey = "cartographyTableState";
    internal const int SchemaVersion = 1;
    private const string Format = "gearwright-cartography-table";
    private const int DocumentLimit = 4194304;
    private readonly JObject document;
    private readonly byte[]? original;
    private readonly MapMarkerStore markers;
    internal bool CanWrite { get; }
    internal string Notice { get; }
    internal double CenterX { get; }
    internal double CenterZ { get; }
    internal double Scale { get; } = 64;
    // Return an independent library so a caller cannot mutate this committed document.
    internal MapMarkerStore Markers => markers.Clone();

    private CartographyTableDocument(JObject document, MapMarkerStore markers, bool writable,
        double centerX = 0, double centerZ = 0, double scale = 64, byte[]? original = null, string notice = "")
    {
        this.document = document; this.markers = markers; CanWrite = writable;
        CenterX = centerX; CenterZ = centerZ; Scale = scale;
        this.original = original == null ? null : (byte[])original.Clone(); Notice = notice;
    }

    internal static CartographyTableDocument Create() => new(new JObject {
        ["format"] = Format, ["schemaVersion"] = SchemaVersion,
        ["view"] = new JObject { ["centerX"] = 0d, ["centerZ"] = 0d, ["scale"] = 64d },
        ["markers"] = JObject.Parse(Encoding.UTF8.GetString(MapMarkerStore.Create().Serialize())),
    }, MapMarkerStore.Create(), true);

    internal static CartographyTableDocument Load(byte[]? bytes)
    {
        if (bytes == null) return Create();
        try
        {
            if (bytes.Length == 0 || bytes.Length > DocumentLimit) throw new JsonSerializationException();
            var root = JObject.Parse(new UTF8Encoding(false, true).GetString(bytes),
                new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            if (root["format"]?.Type != JTokenType.String || root.Value<string>("format") != Format ||
                root["schemaVersion"]?.Type != JTokenType.Integer || root.Value<long>("schemaVersion") != SchemaVersion ||
                root["view"] != null && root["view"] is not JObject ||
                root["markers"] != null && root["markers"] is not JObject) throw new JsonSerializationException();
            var view = root["view"] as JObject ?? new JObject();
            double x = Number(view, "centerX", 0), z = Number(view, "centerZ", 0), scale = Number(view, "scale", 64);
            if (!ValidView(x, z, scale)) throw new JsonSerializationException();
            MapMarkerStore library = root["markers"] is JObject stored
                ? MapMarkerStore.Load(Encoding.UTF8.GetBytes(stored.ToString(Formatting.None))) : MapMarkerStore.Create();
            if (!library.CanWrite) throw new JsonSerializationException();
            root["view"] = view;
            root["markers"] ??= JObject.Parse(Encoding.UTF8.GetString(library.Serialize()));
            return new CartographyTableDocument(root, library, true, x, z, scale);
        }
        catch (Exception exception) when (exception is JsonException || exception is DecoderFallbackException ||
            exception is OverflowException || exception is FormatException || exception is InvalidCastException || exception is ArgumentException)
        {
            return new CartographyTableDocument(new JObject(), MapMarkerStore.Load(Array.Empty<byte>()), false,
                original: bytes, notice: "Cartography table data is malformed, newer or unsupported. Original bytes remain untouched; table writes are disabled.");
        }
    }

    internal CartographyTableDocument WithView(MapPrototypeSnapshot view)
    {
        if (!CanWrite) return this;
        if (!ValidView(view.CenterX, view.CenterZ, view.Scale)) throw new ArgumentException("Invalid cartography viewport.", nameof(view));
        var next = (JObject)document.DeepClone();
        var viewport = (JObject)next["view"]!;
        viewport["centerX"] = view.CenterX; viewport["centerZ"] = view.CenterZ; viewport["scale"] = view.Scale;
        return new CartographyTableDocument(next, markers.Clone(), true, view.CenterX, view.CenterZ, view.Scale);
    }

    internal CartographyTableDocument WithMarkers(byte[] bytes)
    {
        if (!CanWrite) return this;
        var library = MapMarkerStore.Load(bytes);
        if (!library.CanWrite) throw new ArgumentException("Invalid cartography marker document.", nameof(bytes));
        var next = (JObject)document.DeepClone();
        next["markers"] = JObject.Parse(Encoding.UTF8.GetString(library.Serialize()));
        return new CartographyTableDocument(next, library, true, CenterX, CenterZ, Scale);
    }

    internal byte[] Serialize()
    {
        if (!CanWrite) return (byte[])original!.Clone();
        byte[] bytes = Encoding.UTF8.GetBytes(document.ToString(Formatting.None));
        if (bytes.Length > DocumentLimit) throw new InvalidOperationException("The cartography table document exceeds its size limit.");
        return bytes;
    }

    private static bool ValidView(double x, double z, double scale) => double.IsFinite(x) && double.IsFinite(z) &&
        x >= 0 && x <= 64000000 && z >= 0 && z <= 64000000 && double.IsFinite(scale) &&
        scale >= MapPrototypeView.MinScale && scale <= MapPrototypeView.MaxScale;

    private static double Number(JObject root, string name, double fallback)
    {
        if (root[name] == null) return fallback;
        if (root[name]!.Type is not (JTokenType.Integer or JTokenType.Float)) throw new JsonSerializationException();
        return root[name]!.Value<double>();
    }
}
