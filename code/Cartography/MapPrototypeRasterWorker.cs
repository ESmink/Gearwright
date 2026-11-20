using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace Gearwright.Cartography;

internal sealed record MapRasterResult(MapPrototypePixels? Frame, int[]? Pixels, string Status);

/// <summary>One owned, cancellable job at a time. SQLite, sampling and compression never run on the game thread.</summary>
internal sealed class MapPrototypeRasterWorker : IDisposable
{
    private readonly string path;
    private readonly Func<int, int, int[]?> live;
    private readonly CancellationTokenSource cancellation = new();
    private ExploredMapCache? cache;
    private Task<MapRasterResult>? running;
    private bool disposed;

    internal MapPrototypeRasterWorker(string path, Func<int, int, int[]?> live)
    { this.path = path; this.live = live; }

    internal bool TryStart(MapPrototypeSnapshot view, long sequence, long now)
    {
        if (disposed || running != null) return false;
        var snapshot = view.Copy();
        running = Task.Run(() => {
            try
            {
                cancellation.Token.ThrowIfCancellationRequested();
                cache ??= new ExploredMapCache(path, live);
                int[] pixels = cache.Raster(snapshot, now, cancellation.Token, MapPrototypePixels.Border);
                cancellation.Token.ThrowIfCancellationRequested();
                return new MapRasterResult(MapPrototypePixels.Encode(snapshot, sequence, pixels, MapPrototypePixels.Border), pixels, cache.Status);
            }
            catch (OperationCanceledException) { return new MapRasterResult(null, null, "canceled"); }
            catch (Exception e) when (e is SqliteException || e is IOException || e is UnauthorizedAccessException)
            { return new MapRasterResult(null, null, "map-cache-unavailable"); }
        });
        return true;
    }

    internal bool TryTake(out MapRasterResult? result)
    {
        result = null;
        if (disposed || running?.IsCompleted != true) return false;
        result = running.GetAwaiter().GetResult(); running = null; return true;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true; cancellation.Cancel();
        if (running?.IsCompleted == false)
            _ = running.ContinueWith(_ => Release(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        else Release();
    }

    private void Release() { cache?.Dispose(); cache = null; cancellation.Dispose(); }
}
