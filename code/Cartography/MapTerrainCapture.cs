using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Gearwright.Cartography;

/// <summary>Observes native terrain generation without driving discovery or changing native cache state.</summary>
internal sealed class MapTerrainCapture : IDisposable
{
    private static readonly object Gate = new();
    private static MapTerrainCapture? owner;
    private readonly Harmony harmony;
    private readonly string patchId = "gearwright.map-terrain-capture." + Guid.NewGuid().ToString("N");
    private readonly Dictionary<(int X, int Z), int[]> tiles = new();
    private readonly Queue<(int X, int Z)> order = new();
    private ChunkMapLayer? layer;
    private bool disposed;
    private long version;

    internal MapTerrainCapture()
    {
        harmony = new Harmony(patchId);
        lock (Gate)
        {
            if (owner != null) throw new InvalidOperationException("A native map terrain capture is already active.");
            try
            {
                MethodInfo target = typeof(ChunkMapLayer).GetMethod(nameof(ChunkMapLayer.GenerateChunkImage),
                    new[] { typeof(FastVec2i), typeof(Vintagestory.API.Common.IMapChunk), typeof(bool) })
                    ?? throw new MissingMethodException(typeof(ChunkMapLayer).FullName, nameof(ChunkMapLayer.GenerateChunkImage));
                harmony.Patch(target, postfix: new HarmonyMethod(typeof(MapTerrainCapture), nameof(AfterGenerate)));
                owner = this;
            }
            catch { harmony.UnpatchAll(patchId); throw; }
        }
    }

    internal long Version { get { lock (Gate) return version; } }

    /// <summary>Bind on the client tick; a different layer or null marks a world boundary and retires all old pixels.</summary>
    internal void Bind(ChunkMapLayer? nativeLayer)
    {
        lock (Gate)
        {
            if (disposed || ReferenceEquals(layer, nativeLayer)) return;
            layer = nativeLayer;
            tiles.Clear(); order.Clear(); Advance();
        }
    }

    /// <summary>Returns an owned immutable tile snapshot. Consumers must never modify the returned array.</summary>
    internal bool TryGet(int x, int z, out int[] pixels)
    {
        lock (Gate)
        {
            if (!disposed && tiles.TryGetValue((x, z), out var found)) { pixels = found; return true; }
            pixels = Array.Empty<int>(); return false;
        }
    }

    /// <summary>Copies successful native pixels; later mutation of the source cannot affect captured terrain.</summary>
    internal void Observe(int x, int z, int[] pixels)
    {
        lock (Gate) Store(x, z, pixels);
    }

    private void Store(int x, int z, int[]? pixels)
    {
        if (disposed || x < 0 || z < 0 || pixels?.Length != 1024) return;
        var key = (x, z);
        if (tiles.TryGetValue(key, out var previous))
        {
            if (previous.AsSpan().SequenceEqual(pixels)) return;
        }
        else
        {
            if (tiles.Count >= 128) tiles.Remove(order.Dequeue());
            order.Enqueue(key);
        }
        tiles[key] = (int[])pixels.Clone();
        Advance();
    }

    private void Advance() { if (version < long.MaxValue) version++; }

    private static void AfterGenerate(ChunkMapLayer __instance, FastVec2i chunkPos, int[]? __result)
    {
        lock (Gate)
        {
            var capture = owner;
            if (capture == null || capture.disposed || !ReferenceEquals(capture.layer, __instance)) return;
            capture.Store(chunkPos.X, chunkPos.Y, __result);
        }
    }

    public void Dispose()
    {
        lock (Gate)
        {
            if (disposed) return;
            disposed = true;
            if (ReferenceEquals(owner, this)) owner = null;
            layer = null; tiles.Clear(); order.Clear(); Advance();
        }
        // Deactivate first: an already-running postfix can only observe the retired owner or no owner.
        harmony.UnpatchAll(patchId);
    }
}
