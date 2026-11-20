using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Gearwright.Cartography;
using Microsoft.Data.Sqlite;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Gearwright.Contracts;

internal static class CartographyMapFixture
{
    internal static void Run(Action<bool, string> check)
    {
        Viewport(check);
        Picking(check);
        Cache(check);
        Activity(check);
    }

    private static MapPrototypeSnapshot View() => new() {
        Session = Guid.NewGuid().ToString("N"), Active = true, Awake = true, Revision = 7,
        X = 100, Y = 50, Z = 200, CenterX = 1000, CenterZ = 2000, Scale = 64,
    };

    private static MapPrototypeRequest Request(MapPrototypeSnapshot view, int operation) => new() {
        Session = view.Session, Revision = view.Revision, Serial = 1, Operation = operation,
    };

    private static bool Near(double a, double b) => Math.Abs(a - b) < 1e-8;

    private static void Viewport(Action<bool, string> check)
    {
        var view = View();
        var pan = Request(view, 1); pan.DeltaX = .25; pan.DeltaY = -.5;
        string result = MapPrototypeView.Apply(view, pan, 10000, 10000, out var moved);
        check(result == "applied" && moved.CenterX == 1032 && moved.CenterZ == 1968 && moved.Revision == 8,
            "Relative pan applies the surface aspect ratio and advances the authoritative revision once");
        check(view.CenterX == 1000 && view.CenterZ == 2000 && view.Revision == 7,
            "Applying a viewport request leaves the previous snapshot unchanged");
        check(MapPrototypeView.Apply(moved, pan, 10000, 10000, out var duplicate) == "stale" &&
            duplicate.CenterX == moved.CenterX && duplicate.Revision == moved.Revision,
            "Replaying the same request cannot pan twice");
        var oldSession = Request(view, 1); oldSession.Session = Guid.NewGuid().ToString("N");
        check(MapPrototypeView.Apply(view, oldSession, 10000, 10000, out _) == "stale",
            "A request from a previous prototype session is rejected");

        foreach (double u in new[] { 0.0, .3, 1.0 })
        foreach (double v in new[] { 0.0, .7, 1.0 })
        {
            var zoom = Request(view, 2); zoom.DeltaX = 2; zoom.U = u; zoom.V = v;
            MapPrototypeView.Apply(view, zoom, 10000, 10000, out var scaled);
            check(Near(view.CenterX + (u - .5) * 2 * view.Scale, scaled.CenterX + (u - .5) * 2 * scaled.Scale) &&
                Near(view.CenterZ + (.5 - v) * view.Scale, scaled.CenterZ + (.5 - v) * scaled.Scale),
                "Zoom preserves the world coordinate under the selected surface point");
        }
        var edge = View(); edge.CenterX = 0; edge.CenterZ = 9999;
        var outward = Request(edge, 1); outward.DeltaX = -.5; outward.DeltaY = .5;
        check(MapPrototypeView.Apply(edge, outward, 10000, 10000, out var clamped) == "unchanged" &&
            clamped.CenterX == 0 && clamped.CenterZ == 9999 && clamped.Revision == edge.Revision,
            "World edge clamping does not manufacture a revision when nothing moves");
        foreach (double limit in new[] { MapPrototypeView.MinScale, MapPrototypeView.MaxScale })
        {
            var limited = View(); limited.Scale = limit;
            var zoom = Request(limited, 2); zoom.DeltaX = limit == 8 ? 2 : -2;
            check(MapPrototypeView.Apply(limited, zoom, 10000, 10000, out var next) == "unchanged" && next.Scale == limit,
                "Zoom remains at its configured minimum or maximum");
        }
        var wide = View();
        for (int i = 0; i < 7; i++)
        {
            var zoomOut = Request(wide, 2); zoomOut.DeltaX = -2;
            MapPrototypeView.Apply(wide, zoomOut, 100000, 100000, out wide);
        }
        check(wide.Valid && wide.Scale == 8192 && wide.Scale * 2 == 16384,
            "Seven two-notch zoom steps reach the 16,384-block-wide regional view");
        var preview = MapPrototypeView.Preview(view, pan, .1, -.1, 0, .5, .5);
        check(Near(preview.CenterX, moved.CenterX + 12.8) && Near(preview.CenterZ, moved.CenterZ - 6.4) && view.Revision == 7,
            "Visual prediction includes the in-flight and newly queued gestures without changing authoritative state");
        var settled = MapPrototypeView.Preview(moved, pan, 0, 0, 0, .5, .5);
        check(settled.CenterX == moved.CenterX && settled.CenterZ == moved.CenterZ,
            "A broadcast committed revision prevents prediction from applying the in-flight pan twice");
        foreach (double bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            var invalid = Request(view, 1); invalid.DeltaX = bad;
            check(MapPrototypeView.Apply(view, invalid, 10000, 10000, out var next) == "invalid" && next.Revision == view.Revision,
                "Nonfinite pan input cannot change shared state");
            invalid = Request(view, 2); invalid.U = bad;
            check(!invalid.Valid, "Nonfinite cursor coordinates are rejected");
            var invalidSnapshot = view.Copy(); invalidSnapshot.Scale = bad;
            check(!invalidSnapshot.Valid, "Nonfinite snapshots cannot enter client state");
        }
        var excessive = Request(view, 1); excessive.DeltaY = .5001;
        check(MapPrototypeView.Apply(view, excessive, 10000, 10000, out _) == "invalid",
            "A pan exceeding the bounded per-request movement is rejected");
        var full = View(); full.Revision = long.MaxValue;
        check(MapPrototypeView.Apply(full, Request(full, 1), 10000, 10000, out _) == "revision-limit",
            "Revision exhaustion cannot wrap into a stale revision");
        view.Facing = 3; view.Ack = 42; view.Status = "applied";
        var restored = SerializerUtil.Deserialize<MapPrototypeSnapshot>(SerializerUtil.Serialize(view));
        check(restored.Valid && restored.Session == view.Session && restored.Active && restored.Revision == view.Revision &&
            restored.X == view.X && restored.Y == view.Y && restored.Z == view.Z && restored.Facing == view.Facing &&
            restored.CenterX == view.CenterX && restored.CenterZ == view.CenterZ && restored.Scale == view.Scale &&
            restored.Ack == 42 && restored.Status == "applied", "Protobuf preserves the complete authoritative viewport snapshot");
        check(restored.Awake, "An awake map survives native snapshot serialization");
        view.Awake = false;
        check(!SerializerUtil.Deserialize<MapPrototypeSnapshot>(SerializerUtil.Serialize(view)).Awake,
            "A sleeping map survives native snapshot serialization without defaulting to awake");
    }

    private static void Activity(Action<bool, string> check)
    {
        var view = View();
        var viewer = new Vintagestory.API.Common.Entities.EntityPos()
            .SetPos(view.X + .5 + MapPrototypeActivity.WakeRange, view.Y + 1, view.Z + .5);
        check(MapPrototypeActivity.Near(view, viewer, MapPrototypeActivity.WakeRange),
            "A viewer at exactly 32 blocks can wake the live map");
        viewer.X += .001;
        check(!MapPrototypeActivity.Near(view, viewer, MapPrototypeActivity.WakeRange) &&
            MapPrototypeActivity.Near(view, viewer, MapPrototypeActivity.KeepRange),
            "The 32-to-40-block margin keeps an awake map stable without waking a sleeping one");
        viewer.Dimension = 1;
        check(!MapPrototypeActivity.Near(view, viewer, MapPrototypeActivity.RenderRange),
            "Players in another dimension do not keep map resources alive");
        var activity = new MapPrototypeActivity();
        check(!activity.Update(false, false, 0), "An unattended sleeping map stays asleep");
        check(activity.Update(false, true, 1000) && activity.Update(true, false, 10999) &&
            !activity.Update(true, false, 11000), "Viewer departure keeps a ten-second grace period, then suspends work at the exact boundary");
        check(activity.Update(false, true, 12000), "Any approaching viewer wakes the map again without touching it");
        activity.Touch(13000);
        check(activity.Update(true, false, 22999) && !activity.Update(true, false, 23000),
            "A valid interaction renews the full idle grace period");
    }

    private static Vec3d Add(Vec3d a, Vec3d b, double factor) => new(a.X + b.X * factor, a.Y + b.Y * factor, a.Z + b.Z * factor);

    private static void Picking(Action<bool, string> check)
    {
        for (int facing = 0; facing < 4; facing++)
        {
            var view = View(); view.Facing = facing;
            var p = MapPrototypeView.Plane(view);
            var target = Add(Add(p.Origin, p.U, .6), p.V, .7);
            var direction = new Vec3d(-p.Normal.X * 9, -p.Normal.Y * 9, -p.Normal.Z * 9);
            check(MapPrototypeView.Hit(view, Add(target, p.Normal, 2), direction, out double u, out double v, out var hit) &&
                Near(u, .3) && Near(v, .7) && Near(hit.X, target.X) && Near(hit.Y, target.Y) && Near(hit.Z, target.Z),
                $"Facing {facing} picks the same surface coordinates with a non-unit ray");
            check(!MapPrototypeView.Hit(view, Add(target, p.Normal, 6.01), direction, out _, out _, out _),
                $"Facing {facing} rejects interaction beyond six blocks");
            check(!MapPrototypeView.Hit(view, Add(target, p.Normal, -2), p.Normal, out _, out _, out _),
                $"Facing {facing} rejects the back of the map");
            var outside = Add(Add(p.Origin, p.U, 2.1), p.V, .5);
            check(!MapPrototypeView.Hit(view, Add(outside, p.Normal, 2), direction, out _, out _, out _),
                $"Facing {facing} rejects a ray outside the map bounds");
            check(!MapPrototypeView.Hit(view, Add(target, p.Normal, 2), p.U, out _, out _, out _) &&
                !MapPrototypeView.Hit(view, target, new Vec3d(), out _, out _, out _),
                $"Facing {facing} rejects parallel and zero-length rays");
        }
    }

    private static void Cache(Action<bool, string> check)
    {
        SQLitePCL.Batteries_V2.Init();
        string directory = Path.Combine(Path.GetTempPath(), "gearwright-map-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string filename = Path.Combine(directory, "map.db");
        try
        {
            int[] pixels = Enumerable.Range(0, 1024).Select(i => unchecked((int)0xff000000) | (i * 7919 & 0x00ffffff)).ToArray();
            using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = filename, Pooling = false }.ToString()))
            {
                db.Open();
                using var command = db.CreateCommand();
                command.CommandText = "CREATE TABLE mappiece (position INTEGER PRIMARY KEY, data BLOB)"; command.ExecuteNonQuery();
                command.CommandText = "INSERT INTO mappiece VALUES (@pos,@data)";
                command.Parameters.Add("@pos", SqliteType.Integer); command.Parameters.Add("@data", SqliteType.Blob);
                foreach (var entry in new[] { (X: 10, Data: SerializerUtil.Serialize(new MapPieceDB { Pixels = pixels })),
                    (X: 11, Data: new byte[] { 0x0a, 0xff }),
                    (X: 12, Data: SerializerUtil.Serialize(new MapPieceDB { Pixels = new int[3] })) })
                {
                    command.Parameters[0].Value = unchecked((long)new FastVec2i(entry.X, 20).ToChunkIndex());
                    command.Parameters[1].Value = entry.Data; command.ExecuteNonQuery();
                }
                using var transaction = db.BeginTransaction(); command.Transaction = transaction;
                byte[] nativeTile = SerializerUtil.Serialize(new MapPieceDB { Pixels = pixels });
                for (int z = 108; z < 124; z++)
                for (int x = 100; x < 132; x++)
                {
                    command.Parameters[0].Value = unchecked((long)new FastVec2i(x, z).ToChunkIndex());
                    command.Parameters[1].Value = nativeTile; command.ExecuteNonQuery();
                }
                transaction.Commit();
            }
            byte[] before = File.ReadAllBytes(filename);
            using (var cache = new ExploredMapCache(filename))
            {
                var view = View(); view.CenterX = 336; view.CenterZ = 656; view.Scale = 8;
                int[] raster = cache.Raster(view, 1000);
                check(raster.Select((color, index) => {
                    int x = (int)Math.Floor(336 + ((index % 256 + .5) / 256 - .5) * 16);
                    int z = (int)Math.Floor(656 + ((index / 256 + .5) / 128 - .5) * 8);
                    return color == pixels[(z % 32) * 32 + x % 32];
                }).All(value => value), "Native protobuf terrain pixels preserve north/south orientation and every packed style bit");
                foreach (int chunkX in new[] { 11, 12, 13 })
                {
                    view.CenterX = chunkX * 32 + 16;
                    check(cache.Raster(view, 7000 + chunkX).All(color => color == ExploredMapCache.Blank),
                        "Corrupt, wrong-sized and unexplored map tiles remain blank");
                }
                view.CenterX = 336; view.CenterZ = 656; view.Scale = 128;
                cache.Raster(view, 15000);
                check(cache.LastTileLookups == 45 && cache.LastQueries == 1,
                    "A 45-tile viewport finishes in one batched read instead of four tiles every half-second");
                cache.Raster(view, 15001);
                check(cache.LastQueries == 0, "An unchanged viewport reuses its bounded tile cache without new disk queries");
                view.Scale = 512; view.CenterX = view.CenterZ = 3712;
                var timer = Stopwatch.StartNew();
                var populated = cache.Raster(view, 16000); timer.Stop();
                check(populated.All(pixel => pixel != ExploredMapCache.Blank) && cache.LastTileLookups == 512 && cache.LastQueries == 2,
                    $"A populated 1,024-block-wide native viewport completes all 512 tiles in two queries ({timer.Elapsed.TotalMilliseconds:0.0} ms)");
                view.Scale = MapPrototypeView.MaxScale; view.CenterX = view.CenterZ = 20000;
                timer.Restart();
                cache.Raster(view, 20000);
                timer.Stop();
                check(cache.LastTileLookups == MapPrototypePixels.PixelCount && cache.LastQueries == 128,
                    $"The widest sparse view finishes all sampled tiles in 128 bounded batches ({timer.Elapsed.TotalMilliseconds:0.0} ms), without a progressive-read backlog");
                using var canceled = new CancellationTokenSource(); canceled.Cancel();
                bool stopped = false;
                try { cache.Raster(view, 21000, canceled.Token); } catch (OperationCanceledException) { stopped = true; }
                check(stopped, "A retired raster can be canceled before database work");
                var connection = (SqliteConnection)typeof(ExploredMapCache).GetField("connection", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cache)!;
                check(new SqliteConnectionStringBuilder(connection.ConnectionString).Mode == SqliteOpenMode.ReadOnly,
                    "The terrain cache explicitly opens the source database read-only");
                bool denied = false;
                try { using var write = connection.CreateCommand(); write.CommandText = "DELETE FROM mappiece"; write.ExecuteNonQuery(); }
                catch (SqliteException e) when (e.SqliteErrorCode == 8) { denied = true; }
                check(denied, "SQLite denies writes through the cache's actual connection");
            }
            int mainThread = Environment.CurrentManagedThreadId, workerThread = mainThread;
            using (var worker = new MapPrototypeRasterWorker(filename, (_, _) => {
                workerThread = Environment.CurrentManagedThreadId; return pixels;
            }))
            {
                var workerView = View(); workerView.SourceUid = "source"; workerView.SourceGeneration = 1;
                check(worker.TryStart(workerView, 1, 1000) && !worker.TryStart(workerView, 2, 1000),
                    "The map worker admits one job and coalesces further work instead of creating a task backlog");
                MapRasterResult? result = null;
                bool done = SpinWait.SpinUntil(() => worker.TryTake(out result), 10000);
                check(done && workerThread != mainThread && result?.Frame?.Decode(out _) == true,
                    "Terrain lookup, raster generation and compression finish off the calling game thread");
                worker.Dispose();
                check(!worker.TryStart(workerView, 3, 1100), "A disposed map worker cannot restart");
            }
            using (var entered = new ManualResetEventSlim())
            using (var release = new ManualResetEventSlim())
            using (var worker = new MapPrototypeRasterWorker(filename, (_, _) => {
                entered.Set(); release.Wait(10000); return pixels;
            }))
            {
                var workerView = View(); workerView.SourceUid = "source"; workerView.SourceGeneration = 1;
                worker.TryStart(workerView, 1, 1000);
                try
                {
                    bool started = entered.Wait(10000);
                    check(started, "Idle-cancellation regression reaches an active native cache read");
                    if (started)
                    {
                        var owned = (ExploredMapCache)typeof(MapPrototypeRasterWorker)
                            .GetField("cache", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(worker)!;
                        var connection = (SqliteConnection)typeof(ExploredMapCache)
                            .GetField("connection", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owned)!;
                        worker.Dispose();
                        check(!release.IsSet && !worker.TryStart(workerView, 2, 1100),
                            "Sleeping cancels an active raster without waiting for its current read or permitting another job");
                        release.Set();
                        check(SpinWait.SpinUntil(() => connection.State == System.Data.ConnectionState.Closed, 10000),
                            "The canceled map worker closes its actual SQLite connection after leaving its current read");
                    }
                }
                finally { release.Set(); }
            }
            int[] live = Enumerable.Repeat(unchecked((int)0xff123456), 1024).ToArray();
            using (var liveCache = new ExploredMapCache(filename, (x, z) => z == 20 && (x == 10 || x == 14) ? live : null))
            {
                var liveView = View(); liveView.CenterZ = 656; liveView.Scale = 8;
                foreach (int x in new[] { 10, 14 })
                {
                    liveView.CenterX = x * 32 + 16;
                    check(liveCache.Raster(liveView, 9000).All(pixel => pixel == live[0]),
                        "Current native pixels override stale disk tiles and display before the native database flushes");
                }
            }
            check(before.SequenceEqual(File.ReadAllBytes(filename)), "Terrain reads and corrupt tiles leave source database bytes untouched");
        }
        finally
        {
            string target = Path.GetFullPath(directory);
            string parent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
            if (!string.Equals(Path.GetDirectoryName(target), parent, StringComparison.OrdinalIgnoreCase) ||
                !Path.GetFileName(target).StartsWith("gearwright-map-", StringComparison.Ordinal) ||
                (new DirectoryInfo(target).Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Refusing cleanup outside the owned map-test temporary directory.");
            Directory.Delete(target, true);
        }
    }
}
