using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Data.Sqlite;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Gearwright.Cartography;

/// <summary>Used by one worker at a time; owns only a read-only native cache connection.</summary>
internal sealed class ExploredMapCache : IDisposable
{
    internal const int Width = 256, Height = 128, Capacity = 8192, BatchSize = 256;
    // Plain paper RGB(198,188,145), in the upload's packed RGBA byte order.
    internal const int Blank = unchecked((int)0xff91bcc6);
    private readonly SqliteConnection connection;
    private readonly Func<int, int, int[]?>? live;
    private readonly Dictionary<(int X, int Z), (int[]? Pixels, long Time)> tiles = new();
    private readonly Queue<(int X, int Z)> order = new();
    internal string Status { get; private set; } = "ready";
    internal int LastTileLookups { get; private set; }
    internal int LastQueries { get; private set; }

    internal ExploredMapCache(string filename, Func<int, int, int[]?>? live = null)
    {
        this.live = live;
        connection = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = Path.GetFullPath(filename), Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private, Pooling = false, DefaultTimeout = 0,
        }.ToString());
        try
        {
            connection.Open();
            using var guard = connection.CreateCommand();
            guard.CommandText = "PRAGMA query_only=ON"; guard.ExecuteNonQuery();
        }
        catch { connection.Dispose(); throw; }
    }

    internal int[] Raster(MapPrototypeSnapshot view, long now, CancellationToken cancellation = default, int padding = 0)
    {
        if (padding != 0 && padding != MapPrototypePixels.Border) throw new ArgumentOutOfRangeException(nameof(padding));
        int width = Width + 4 * padding, height = Height + 2 * padding;
        double span = view.Scale * height / Height;
        Status = "ready"; LastTileLookups = LastQueries = 0;
        var result = new int[width * height]; Array.Fill(result, Blank);
        var samples = new Dictionary<(int X, int Z), List<(int Output, int Pixel)>>();
        for (int row = 0; row < height; row++)
        {
            int z = (int)Math.Floor(view.CenterZ + ((row + .5) / height - .5) * span);
            for (int col = 0; col < width; col++)
            {
                int x = (int)Math.Floor(view.CenterX + ((col + .5) / width - .5) * 2 * span);
                if (x < 0 || z < 0) continue;
                var key = (x / 32, z / 32);
                if (!samples.TryGetValue(key, out var points)) samples[key] = points = new();
                points.Add((row * width + col, (z % 32) * 32 + x % 32));
            }
        }
        // Resolve each tile once, rather than taking the capture lock for every output pixel.
        var missing = new List<(int X, int Z)>();
        foreach (var entry in samples)
        {
            cancellation.ThrowIfCancellationRequested(); LastTileLookups++;
            int[]? pixels = live?.Invoke(entry.Key.X, entry.Key.Z);
            if (pixels?.Length == 1024) Paint(result, entry.Value, pixels);
            else if (tiles.TryGetValue(entry.Key, out var tile) && now - tile.Time < 5000) Paint(result, entry.Value, tile.Pixels);
            else missing.Add(entry.Key);
        }
        // Batched key queries finish a viewport in one pass, even when zoomed far out.
        // Only a single batch of decoded arrays is retained beyond the bounded cache.
        for (int start = 0; start < missing.Count; start += BatchSize)
        {
            cancellation.ThrowIfCancellationRequested();
            var batch = missing.Skip(start).Take(BatchSize).ToArray();
            var found = new Dictionary<long, int[]>();
            try
            {
                using var read = connection.CreateCommand();
                read.CommandText = "SELECT position,data FROM mappiece WHERE position IN (" +
                    string.Join(",", Enumerable.Range(0, batch.Length).Select(i => "@p" + i)) + ")";
                for (int i = 0; i < batch.Length; i++)
                    read.Parameters.AddWithValue("@p" + i, unchecked((long)new FastVec2i(batch[i].X, batch[i].Z).ToChunkIndex()));
                LastQueries++;
                using var reader = read.ExecuteReader();
                while (reader.Read())
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (reader.GetValue(1) is not byte[] bytes || bytes.Length > 65536)
                    { Status = "invalid-tile"; continue; }
                    try
                    {
                        var piece = SerializerUtil.Deserialize<MapPieceDB>(bytes);
                        if (piece?.Pixels?.Length == 1024) found[reader.GetInt64(0)] = piece.Pixels;
                        else Status = "invalid-tile";
                    }
                    catch (Exception e) when (e is ProtoBuf.ProtoException || e is IOException || e is OverflowException)
                    { Status = "unreadable-tile"; }
                }
            }
            catch (SqliteException e) { Status = e.SqliteErrorCode == 5 || e.SqliteErrorCode == 6 ? "busy" : "unreadable-tile"; }
            foreach (var key in batch)
            {
                found.TryGetValue(unchecked((long)new FastVec2i(key.X, key.Z).ToChunkIndex()), out var pixels);
                if (!tiles.ContainsKey(key))
                {
                    if (tiles.Count >= Capacity) tiles.Remove(order.Dequeue());
                    order.Enqueue(key);
                }
                tiles[key] = (pixels, now); Paint(result, samples[key], pixels);
            }
        }
        return result;
    }

    private static void Paint(int[] output, List<(int Output, int Pixel)> points, int[]? pixels)
    {
        if (pixels == null) return;
        foreach (var point in points) if (pixels[point.Pixel] != 0) output[point.Output] = pixels[point.Pixel];
    }

    public void Dispose() { connection.Dispose(); tiles.Clear(); order.Clear(); }
}
