using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.CompilerServices;
using Gearwright.Cartography;
using HarmonyLib;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Gearwright.Contracts;

internal static class CartographySharingFixture
{
    internal static void Run(Action<bool, string> check)
    {
        Operators(check);
        Images(check);
        Capture(check);
    }

    private static MapPrototypeSnapshot View() => new() {
        Session = Guid.NewGuid().ToString("N"), Active = true, Awake = true, Revision = 4, CenterX = 1000, CenterZ = 1000,
        SourceUid = "first", SourceName = "First", SourceGeneration = 1,
    };

    private static void Operators(Action<bool, string> check)
    {
        var view = View();
        var touch = new MapPrototypeRequest { Session = view.Session, Revision = view.Revision, Serial = 1, Operation = 3 };
        string status = MapPrototypeView.ApplyFromOperator(view, touch, "second", "Second", 10000, 10000, out var next);
        check(status == "applied" && next.SourceUid == "second" && next.SourceName == "Second" &&
            next.SourceGeneration == 2 && next.Revision == 5 && next.CenterX == view.CenterX,
            "A valid touch selects its operator's terrain with one source generation and revision increment");
        check(MapPrototypeView.ApplyFromOperator(next, touch, "third", "Third", 10000, 10000, out var stale) == "stale" &&
            stale.SourceUid == "second" && stale.SourceGeneration == 2, "A stale touch cannot steal terrain ownership");
        touch.Revision = next.Revision;
        check(MapPrototypeView.ApplyFromOperator(next, touch, "second", "Second", 10000, 10000, out var same) == "unchanged" &&
            same.Revision == next.Revision && same.SourceGeneration == next.SourceGeneration,
            "Repeated touches by the current source do not advance the revision");
        var asleep = next.Copy(); asleep.Awake = false;
        check(MapPrototypeView.ApplyFromOperator(asleep, touch, "second", "Second", 10000, 10000, out var woken) == "applied" &&
            woken.Awake && woken.SourceGeneration == asleep.SourceGeneration && woken.Revision == asleep.Revision + 1 &&
            woken.CenterX == asleep.CenterX && woken.Scale == asleep.Scale,
            "A valid touch wakes the same owner's sleeping map without changing terrain ownership or viewport");
        touch.Operation = 1; touch.DeltaX = .2;
        check(MapPrototypeView.ApplyFromOperator(next, touch, "third", "Third", 10000, 10000, out var pan) == "applied" &&
            pan.SourceUid == "third" && pan.Revision == next.Revision + 1 && pan.SourceGeneration == next.SourceGeneration + 1 &&
            pan.CenterX > next.CenterX, "A pan and source transfer commit together at one revision");
    }

    private static byte[] Compress(byte[] source)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Fastest, true)) deflate.Write(source);
        return output.ToArray();
    }

    private static void Images(Action<bool, string> check)
    {
        var view = View();
        int[] pixels = Enumerable.Range(0, MapPrototypePixels.PixelCount).Select(i => unchecked(i * 7919 | (int)0xff000000)).ToArray();
        pixels[0] = int.MinValue; pixels[1] = int.MaxValue; pixels[2] = 0; pixels[3] = -1;
        var frame = MapPrototypePixels.Encode(view, 1, pixels);
        check(frame.Valid, $"Encoded raster has a valid bounded envelope ({frame.Data.Length} compressed bytes)");
        bool decodedOk = frame.Decode(out var decoded);
        using (var input = new MemoryStream(frame.Data))
        using (var deflate = new DeflateStream(input, CompressionMode.Decompress))
        using (var raw = new MemoryStream())
        {
            deflate.CopyTo(raw);
            check(raw.Length == MapPrototypePixels.ByteCount, $"Encoded raster expands to the exact expected length ({raw.Length} bytes)");
        }
        check(decodedOk && decoded.SequenceEqual(pixels),
            "Compressed terrain round-trips every packed pixel bit, including transparent and signed values");
        if (!frame.Valid || !decodedOk) return;
        var wire = SerializerUtil.Deserialize<MapPrototypePixels>(SerializerUtil.Serialize(frame));
        check(wire.ForSource(view) && wire.Sequence == frame.Sequence && wire.Revision == frame.Revision &&
            wire.Decode(out var wirePixels) && wirePixels.SequenceEqual(pixels),
            "The native network serializer preserves image ownership, viewport key and exact terrain pixels");
        pixels[0] = 123;
        check(frame.Decode(out decoded) && decoded[0] == int.MinValue, "Encoding owns its pixels independently of the source array");
        bool rejectedSize = false;
        try { MapPrototypePixels.Encode(view, 1, new int[3]); } catch (ArgumentException) { rejectedSize = true; }
        check(rejectedSize, "Encoding rejects a raster with the wrong dimensions");
        var truncated = frame.Copy(); truncated.Data = frame.Data.Take(frame.Data.Length / 2).ToArray();
        check(!truncated.Decode(out _), "A truncated compressed raster is rejected");
        var tooLong = frame.Copy(); tooLong.Data = new byte[MapPrototypePixels.ByteCount + 1025];
        check(!tooLong.Valid && !tooLong.Decode(out _), "Oversized compressed packets fail before decompression");
        var bomb = frame.Copy(); bomb.Data = Compress(new byte[MapPrototypePixels.ByteCount + 1]);
        check(bomb.Valid && !bomb.Decode(out _), "A small packet expanding beyond the fixed raster is rejected");
        var shortImage = frame.Copy(); shortImage.Data = Compress(new byte[MapPrototypePixels.ByteCount - 1]);
        check(!shortImage.Decode(out _), "A decoded raster shorter than its declared dimensions is rejected");

        var relay = new MapPrototypeImageRelay();
        check(!relay.Accept(view, "intruder", frame, 1000), "A viewer cannot upload terrain for another source owner");
        var wrongSession = frame.Copy(); wrongSession.Session = Guid.NewGuid().ToString("N");
        check(!relay.Accept(view, "first", wrongSession, 1000), "Images from a retired plane session are rejected");
        var wrongView = frame.Copy(); wrongView.Revision--;
        check(!relay.Accept(view, "first", wrongView, 1000), "An upload for a stale viewport is rejected");
        var wrongGeneration = frame.Copy(); wrongGeneration.SourceGeneration++;
        check(!relay.Accept(view, "first", wrongGeneration, 1000), "An upload from a different source generation is rejected");
        check(relay.Accept(view, "first", frame, 1000), "The current operator can upload its matching terrain image");
        var asleepView = view.Copy(); asleepView.Awake = false;
        check(!relay.Accept(asleepView, "first", MapPrototypePixels.Encode(asleepView, 2, pixels), 1200) &&
            relay.ForView(asleepView)?.Data.SequenceEqual(frame.Data) == true,
            "Sleeping refuses new uploads while preserving the exact last complete image for later viewers");
        var second = MapPrototypePixels.Encode(view, 2, pixels);
        check(!relay.Accept(view, "first", second, 1199) && relay.Accept(view, "first", second, 1200),
            "The relay enforces its 200 millisecond upload interval including the exact boundary");
        check(!relay.Accept(view, "first", frame, 2000) && !relay.Accept(view, "first", second, 2000),
            "Duplicate and decreasing image sequences cannot replace the accepted raster");
        byte[] accepted = (byte[])second.Data.Clone(); second.Data[0] ^= 0x7f;
        var firstViewer = relay.ForView(view)!; var lateViewer = relay.ForView(view)!;
        check(firstViewer.Data.SequenceEqual(accepted) && lateViewer.Data.SequenceEqual(accepted) &&
            !ReferenceEquals(firstViewer.Data, lateViewer.Data), "Existing and late-joining viewers receive identical independently owned image bytes");
        firstViewer.Data[0] ^= 1;
        check(relay.ForView(view)!.Data.SequenceEqual(accepted), "A returned image array cannot mutate server-retained terrain");
        var panned = view.Copy(); panned.Revision++;
        check(relay.ForView(panned)?.Data.SequenceEqual(accepted) == true,
            "A same-owner pan retains the last complete image while its replacement is pending");
        var swapped = panned.Copy(); swapped.SourceUid = "second"; swapped.SourceGeneration++;
        check(relay.ForView(swapped) == null && !relay.Accept(swapped, "first", frame, 2000),
            "Source changes hide the previous operator's raster and reject its delayed upload");
        relay.Clear();
        check(relay.ForView(view) == null, "Clearing the plane retires its retained terrain image");
        var malformed = frame.Copy(); malformed.Data = Compress(new byte[1]);
        check(!relay.Accept(view, "first", malformed, 3000) && !relay.Accept(view, "first", frame, 3199) &&
            relay.Accept(view, "first", frame, 3200), "Failed decompression still consumes the full rate limit window");

        relay.Clear(); relay.Remember(view);
        panned.CenterX += 16; relay.Remember(panned);
        check(relay.Accept(panned, "first", frame, 4000),
            "A completed image for a recent approved view still relays while the source is continuously panning");
        var forged = frame.Copy(); forged.Sequence++; forged.CenterX++;
        check(!relay.Accept(panned, "first", forged, 4200),
            "Image viewport metadata must match the server's approved history");
        var future = frame.Copy(); future.Sequence++; future.Revision = panned.Revision + 1;
        check(!relay.Accept(panned, "first", future, 4200), "A client cannot submit images for an uncommitted future view");
        var rendered = new int[MapPrototypePixels.PixelCount];
        frame.Decode(out var original);
        frame.Reproject(panned, original, rendered);
        check(rendered[0] == original[32] && rendered[223] == original[255] &&
            rendered[224] == ExploredMapCache.Blank && rendered[256] == original[288],
            "Immediate reprojection moves the same terrain image with the shared center and blanks uncovered edges without wrapping");
        var zoomed = view.Copy(); zoomed.Scale /= 2;
        frame.Reproject(zoomed, original, rendered);
        check(rendered[0] == original[32 * 256 + 64], "Reprojection zooms about the center using the image's own viewport metadata");
        for (int i = 1; i <= 64; i++) { var recent = view.Copy(); recent.Revision += i; relay.Remember(recent); }
        frame.Sequence += 5;
        check(!relay.Accept(panned, "first", frame, 4500), "The relay retires old viewport history after 64 approved revisions");
    }

    private static void Capture(Action<bool, string> check)
    {
        var target = AccessTools.Method(typeof(ChunkMapLayer), nameof(ChunkMapLayer.GenerateChunkImage));
        string[] before = Harmony.GetPatchInfo(target)?.Postfixes.Select(p => p.owner).ToArray() ?? Array.Empty<string>();
        var capture = new MapTerrainCapture();
        string[] during = Harmony.GetPatchInfo(target)?.Postfixes.Select(p => p.owner).ToArray() ?? Array.Empty<string>();
        try
        {
            check(during.Length == before.Length + 1 && before.All(during.Contains),
                "Terrain capture patches the installed native generator without replacing another owner's patch");
            var layer = (ChunkMapLayer)RuntimeHelpers.GetUninitializedObject(typeof(ChunkMapLayer));
            capture.Bind(layer);
            var pixels = Enumerable.Repeat(1234, 1024).ToArray(); capture.Observe(1, 2, pixels);
            long version = capture.Version;
            pixels[0] = 99;
            check(capture.TryGet(1, 2, out var original) && original[0] == 1234,
                "Captured tiles clone native worker arrays before later source changes");
            capture.Observe(1, 2, Enumerable.Repeat(1234, 1024).ToArray());
            check(capture.Version == version, "Identical terrain does not manufacture a new capture version");
            capture.Observe(1, 2, pixels);
            check(capture.TryGet(1, 2, out var replacement) && replacement[0] == 99 && original[0] == 1234 &&
                !ReferenceEquals(original, replacement), "Updating a tile replaces its array while previously returned snapshots stay immutable");
            capture.Bind(layer);
            check(capture.TryGet(1, 2, out _), "Rebinding the same native layer preserves terrain");
            capture.Observe(5, 6, new int[2]);
            check(!capture.TryGet(5, 6, out _), "Incomplete native results are not captured");
            for (int i = 0; i < 129; i++) capture.Observe(100 + i, 10, pixels);
            check(!capture.TryGet(100, 10, out _) && Enumerable.Range(101, 128).All(x => capture.TryGet(x, 10, out _)),
                "Capture retains at most 128 owned tiles and evicts the oldest entry");
            capture.Bind((ChunkMapLayer)RuntimeHelpers.GetUninitializedObject(typeof(ChunkMapLayer)));
            check(!capture.TryGet(228, 10, out _), "Changing the native layer retires pixels from the previous world");
            capture.Observe(1, 2, pixels); capture.Bind(null);
            check(!capture.TryGet(1, 2, out _), "Unbinding the world clears captured terrain");
            capture.Observe(1, 2, pixels);
        }
        finally { capture.Dispose(); }
        capture.Observe(1, 2, new int[1024]);
        check(!capture.TryGet(1, 2, out _), "Disposed capture rejects new callbacks and exposes no retained terrain");
        string[] after = Harmony.GetPatchInfo(target)?.Postfixes.Select(p => p.owner).ToArray() ?? Array.Empty<string>();
        check(after.OrderBy(x => x).SequenceEqual(before.OrderBy(x => x)), "Disposal removes only the capture's own Harmony patch");
        capture.Dispose();
    }
}
