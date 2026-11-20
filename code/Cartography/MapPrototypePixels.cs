using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using ProtoBuf;

namespace Gearwright.Cartography;

/// <summary>Only the displayed terrain raster crosses the network, never a player's map database.</summary>
[ProtoContract]
public sealed class MapPrototypePixels
{
    internal const int PixelCount = ExploredMapCache.Width * ExploredMapCache.Height;
    internal const int ByteCount = PixelCount * 4;
    internal const int Border = 16;
    [ProtoMember(1)] public int Protocol = 1;
    [ProtoMember(2)] public string Session = "";
    [ProtoMember(3)] public long Revision;
    [ProtoMember(4)] public string SourceUid = "";
    [ProtoMember(5)] public long SourceGeneration;
    [ProtoMember(6)] public long Sequence;
    [ProtoMember(7)] public byte[] Data = Array.Empty<byte>();
    // Additive viewport metadata lets a received image move immediately with newer shared views.
    [ProtoMember(8)] public double CenterX;
    [ProtoMember(9)] public double CenterZ;
    [ProtoMember(10)] public double Scale;
    [ProtoMember(11)] public int Padding;
    internal int ImageWidth => ExploredMapCache.Width + 4 * Padding;
    internal int ImageHeight => ExploredMapCache.Height + 2 * Padding;
    internal int ImageByteCount => ImageWidth * ImageHeight * 4;

    internal bool HasViewport => double.IsFinite(CenterX) && double.IsFinite(CenterZ) &&
        CenterX >= 0 && CenterZ >= 0 && CenterX <= 64000000 && CenterZ <= 64000000 &&
        double.IsFinite(Scale) && Scale >= MapPrototypeView.MinScale && Scale <= MapPrototypeView.MaxScale;

    internal bool Valid => Protocol == 1 && Guid.TryParseExact(Session, "N", out _) && Revision >= 0 &&
        SourceUid != null && SourceUid.Length > 0 && SourceUid.Length <= 256 && SourceGeneration > 0 &&
        Sequence > 0 && (Padding == 0 || Padding == Border) && (Padding == 0 || HasViewport) &&
        Data != null && Data.Length > 0 && Data.Length <= ImageByteCount + 1024 && (Scale == 0 || HasViewport);

    internal bool ForSource(MapPrototypeSnapshot view) => Valid && view.Active && Session == view.Session &&
        SourceUid == view.SourceUid && SourceGeneration == view.SourceGeneration;

    internal bool MatchesViewport(MapPrototypeSnapshot view) => !HasViewport ||
        CenterX == view.CenterX && CenterZ == view.CenterZ && Scale == view.Scale;

    internal void Reproject(MapPrototypeSnapshot target, int[] pixels, int[] output)
    {
        if (Padding == 0 && (!HasViewport || CenterX == target.CenterX && CenterZ == target.CenterZ && Scale == target.Scale))
        { Array.Copy(pixels, output, PixelCount); return; }
        int width = ExploredMapCache.Width, height = ExploredMapCache.Height;
        int sourceWidth = ImageWidth, sourceHeight = ImageHeight;
        double span = Scale * sourceHeight / height;
        Span<int> columns = stackalloc int[ExploredMapCache.Width];
        for (int col = 0; col < width; col++) columns[col] = (int)Math.Floor(
            (.5 + (target.CenterX + ((col + .5) / width - .5) * 2 * target.Scale - CenterX) / (2 * span)) * sourceWidth);
        for (int row = 0; row < height; row++)
        {
            int sourceRow = (int)Math.Floor((.5 + (target.CenterZ + ((row + .5) / height - .5) * target.Scale - CenterZ) / span) * sourceHeight);
            for (int col = 0; col < width; col++) output[row * width + col] =
                sourceRow >= 0 && sourceRow < sourceHeight && columns[col] >= 0 && columns[col] < sourceWidth ?
                pixels[sourceRow * sourceWidth + columns[col]] : ExploredMapCache.Blank;
        }
    }

    internal MapPrototypePixels Copy()
    {
        var copy = (MapPrototypePixels)MemberwiseClone(); copy.Data = (byte[])Data.Clone(); return copy;
    }

    internal static MapPrototypePixels Encode(MapPrototypeSnapshot view, long sequence, int[] pixels, int padding = 0)
    {
        if (padding != 0 && padding != Border) throw new ArgumentOutOfRangeException(nameof(padding));
        int count = (ExploredMapCache.Width + 4 * padding) * (ExploredMapCache.Height + 2 * padding);
        if (pixels.Length != count) throw new ArgumentException("Map pixels must match the declared viewport buffer.");
        byte[] bytes = new byte[count * 4];
        for (int i = 0; i < pixels.Length; i++) BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i * 4, 4), pixels[i]);
        using var output = new MemoryStream();
        using (var compressed = new DeflateStream(output, CompressionLevel.Fastest, true)) compressed.Write(bytes);
        // Some noisy images expand under the fast encoder. Stored DEFLATE blocks keep the wire bound exact.
        if (output.Length > bytes.Length)
        {
            output.SetLength(0); output.Position = 0;
            using var stored = new DeflateStream(output, CompressionLevel.NoCompression, true);
            stored.Write(bytes);
        }
        return new MapPrototypePixels { Session = view.Session, Revision = view.Revision, SourceUid = view.SourceUid,
            SourceGeneration = view.SourceGeneration, Sequence = sequence, Data = output.ToArray(),
            CenterX = view.CenterX, CenterZ = view.CenterZ, Scale = view.Scale, Padding = padding };
    }

    internal bool Decode(out int[] pixels)
    {
        pixels = Array.Empty<int>();
        if (!Valid) return false;
        try
        {
            using var input = new MemoryStream(Data, false);
            using var compressed = new DeflateStream(input, CompressionMode.Decompress);
            byte[] bytes = new byte[ImageByteCount];
            compressed.ReadExactly(bytes);
            if (compressed.ReadByte() != -1) return false;
            pixels = new int[ImageWidth * ImageHeight];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(i * 4, 4));
            return true;
        }
        catch (Exception e) when (e is IOException || e is InvalidDataException) { return false; }
    }
}

internal sealed class MapPrototypeImageRelay
{
    internal const int Interval = 200;
    private MapPrototypePixels? latest;
    private long nextAttempt;
    private readonly Dictionary<long, MapPrototypeSnapshot> history = new();
    private readonly Queue<long> revisions = new();

    internal void Clear() { latest = null; nextAttempt = 0; history.Clear(); revisions.Clear(); }

    internal void Remember(MapPrototypeSnapshot view)
    {
        if (history.ContainsKey(view.Revision)) return;
        if (history.Count >= 64) history.Remove(revisions.Dequeue());
        revisions.Enqueue(view.Revision); history[view.Revision] = view.Copy();
    }

    internal MapPrototypePixels? ForView(MapPrototypeSnapshot view) =>
        latest?.ForSource(view) == true && latest.Revision <= view.Revision ? latest.Copy() : null;

    internal bool Accept(MapPrototypeSnapshot view, string sender, MapPrototypePixels frame, long now)
    {
        MapPrototypeSnapshot? approved = frame.Revision == view.Revision ? view : history.GetValueOrDefault(frame.Revision);
        if (!view.Awake || sender != view.SourceUid || !frame.ForSource(view) || frame.Revision > view.Revision || approved == null ||
            !frame.MatchesViewport(approved) || frame.Revision != view.Revision && !frame.HasViewport ||
            now < nextAttempt || latest != null && frame.Sequence <= latest.Sequence) return false;
        // Failed decoding is charged too, so malformed images cannot bypass the read budget.
        nextAttempt = now + Interval;
        if (!frame.Decode(out _)) return false;
        latest = frame.Copy(); return true;
    }
}
