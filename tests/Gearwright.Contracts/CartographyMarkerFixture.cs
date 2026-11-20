using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Gearwright.Cartography;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;
using static Gearwright.Contracts.PumpRuntimeFixture;

namespace Gearwright.Contracts;

internal static class CartographyMarkerFixture
{
    internal static void Run(Action<bool, string> check)
    { Buffer(check); Persistence(check); Lifecycle(check); Overlay(check); Server(check); }
    private static Waypoint Original(string owner = "alice") => new() {
        Guid = Guid.NewGuid().ToString(), OwningPlayerUid = owner, Position = new Vec3d(512.5, 120, 768.5),
        Title = "Copper", Text = "Surface samples", Color = unchecked((int)0xffcc5533), Icon = "pickaxe", Pinned = true,
    };
    private static MapPrototypeSnapshot View() => new() { Active = true, Awake = true,
        Session = Guid.NewGuid().ToString("N"), SourceUid = "alice", SourceGeneration = 1, Revision = 4,
        CenterX = 1000, CenterZ = 1000, Scale = 64 };

    private static void Buffer(Action<bool, string> check)
    {
        var view = View();
        int width = 320, height = 160;
        int[] terrain = Enumerable.Range(0, width * height).Select(i => unchecked((int)0xff000000) | i).ToArray();
        var frame = MapPrototypePixels.Encode(view, 1, terrain, MapPrototypePixels.Border);
        var wire = SerializerUtil.Deserialize<MapPrototypePixels>(SerializerUtil.Serialize(frame));
        check(wire.Valid && wire.ImageWidth == width && wire.ImageHeight == height && wire.Decode(out var decoded) && decoded.SequenceEqual(terrain),
            "Buffered terrain retains 12.5 percent beyond every screen edge with exact native-pixel network round trips");
        var output = new int[MapPrototypePixels.PixelCount]; frame.Reproject(view, terrain, output);
        check(output.Select((color, index) => color == terrain[(index / 256 + 16) * width + index % 256 + 32]).All(v => v),
            "The visible center crops the overscan buffer without reducing the existing map pixel density");
        foreach (var delta in new[] { (.1, 0.0), (-.1, 0.0), (0.0, .1), (0.0, -.1) })
        {
            var pan = view.Copy(); pan.CenterX += delta.Item1 * 2 * view.Scale; pan.CenterZ += delta.Item2 * view.Scale;
            frame.Reproject(pan, terrain, output);
            check(output.All(pixel => pixel != ExploredMapCache.Blank), "A ten-percent pan keeps terrain on all screen edges while the replacement image is pending");
        }
        var unsupported = frame.Copy(); unsupported.Padding++;
        check(!unsupported.Valid && !unsupported.Decode(out _), "Unrecognized overscan dimensions fail before decompression");
        var shortBuffer = frame.Copy(); shortBuffer.Data = MapPrototypePixels.Encode(view, 1, new int[MapPrototypePixels.PixelCount]).Data;
        check(!shortBuffer.Decode(out _), "Buffered packets cannot claim more pixels than their bounded compressed data contains");
    }

    private static void Persistence(Action<bool, string> check)
    {
        byte[] fixture = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", "cartography-markers-schema1.json"));
        var store = MapMarkerStore.Load(fixture);
        check(store.CanWrite && store.Revision == 3 && store.All.Single().Title == "Fixture copper", "The oldest shared-marker schema fixture loads without changing native waypoint storage");
        check(MapMarkerStore.CopyGuid("fixture-owner", store.All.Single().Id) == "445ed5bf-af03-a0d6-56cc-5a68f9f77374",
            "Schema-one personal-copy identifiers retain their exact persisted identity across future builds");
        var next = store.Clone(); next.Add("alice", Original());
        var document = JObject.Parse(Encoding.UTF8.GetString(next.Serialize()));
        check(document["futureLibraryField"]?["keep"]?.Value<bool>() == true &&
            document["markers"]?[0]?["futureMarkerField"]?["keep"]?.Value<int>() == 17,
            "Adding a marker preserves unrecognized fields in both the library and existing marker records");
        var reload = MapMarkerStore.Load(next.Serialize());
        check(reload.CanWrite && reload.All.Length == 2 && MapMarkerStore.Load(reload.Serialize()).Revision == 4,
            "Schema one loads, changes, saves and loads again with a stable revision and both marker copies");
        foreach (byte[] bad in new[] { Array.Empty<byte>(), new byte[] { 0xff, 0xfe }, Encoding.UTF8.GetBytes("{"),
            Encoding.UTF8.GetBytes("{\"format\":\"gearwright-cartography-markers\",\"schemaVersion\":2,\"revision\":0,\"markers\":[]}"),
            Encoding.UTF8.GetBytes("{\"format\":\"other\",\"schemaVersion\":1,\"revision\":0,\"markers\":[]}") })
        {
            byte[] original = (byte[])bad.Clone(); var locked = MapMarkerStore.Load(bad);
            bool refused = false; try { locked.Serialize(); } catch (InvalidOperationException) { refused = true; }
            check(!locked.CanWrite && refused && bad.SequenceEqual(original) && locked.Add("alice", Original()) == "read-only",
                "Malformed, empty, newer and unknown-format marker documents remain byte-for-byte untouched and reject writes");
        }
        var duplicate = JObject.Parse(Encoding.UTF8.GetString(fixture));
        ((JArray)duplicate["markers"]!).Add(duplicate["markers"]![0]!.DeepClone());
        check(!MapMarkerStore.Load(Encoding.UTF8.GetBytes(duplicate.ToString())).CanWrite, "Duplicate persisted marker identifiers lock the library rather than resetting it");
    }

    private static void Lifecycle(Action<bool, string> check)
    {
        var store = MapMarkerStore.Create(); var original = Original(); var native = new List<Waypoint> { original };
        check(store.Add("mallory", original) == "invalid-marker" && store.All.Length == 0, "A player cannot share another player's private native waypoint");
        check(store.Add("alice", original) == "applied" && store.Add("alice", original) == "unchanged", "Sharing stores one independent marker and repeated sharing cannot duplicate it");
        string id = store.All.Single().Id;
        original.Position.X += 50; original.Title = "Edited privately"; original.Text = "Private note";
        check(store.All.Single().X == 512.5 && store.All.Single().Title == "Copper" && store.All.Single().Text == "Surface samples",
            "Editing a native original cannot mutate its independently stored table position, name or notes");
        check(store.PrepareCopy(id, "alice", native, out _) == "already-local", "The original owner's surviving native marker counts as already on their map");
        native.Remove(original);
        check(store.PrepareCopy(id, "alice", native, out var replacement) == "applied" && replacement != null && replacement.Guid != original.Guid,
            "Deleting a local original leaves a new independent copy available from the table");
        native.Add(replacement!);
        check(store.PrepareCopy(id, "alice", native, out _) == "already-local" && store.Link("alice", replacement!.Guid) == id,
            "Copies are recognized by the share toggle and duplicate copy requests leave native markers alone");
        native.Remove(replacement!);
        check(store.PrepareCopy(id, "alice", native, out var again) == "applied" && again!.Guid == replacement!.Guid,
            "Deleting a personal copy permits copying again without a permanent copied flag");
        native.Add(again!);
        store.PrepareCopy(id, "bob", native, out var other); native.Add(other!);
        check(other!.Guid != again!.Guid && other.OwningPlayerUid == "bob" && other.OwningPlayerGroupId == -1 &&
            other.Title == "Copper" && other.Text == "Surface samples" && other.Icon == "pickaxe" && other.Pinned &&
            !ReferenceEquals(other.Position, again.Position), "Each player's native copy owns its metadata and vector and has a distinct stable private identifier");
        check(store.Remove(id) == "applied" && store.All.Length == 0 && native.Count == 2,
            "Deleting from the table removes only the shared copy and keeps all personal copies intact");
    }

    private static void Overlay(Action<bool, string> check)
    {
        int draws = 0;
        var overlay = new MapMarkerOverlay((_, _) => {
            draws++; var glyph = new byte[MapMarkerOverlay.Size * MapMarkerOverlay.Size * 4];
            for (int i = 0; i < glyph.Length; i += 4) { glyph[i + 2] = 255; glyph[i + 3] = 255; }
            return glyph;
        });
        var view = View(); var marker = MapMarkerInfo.From(Original()); marker.X = view.CenterX; marker.Z = view.CenterZ;
        var pixels = Enumerable.Repeat(ExploredMapCache.Blank, MapPrototypePixels.PixelCount).ToArray();
        overlay.Draw(view, pixels, new[] { marker });
        check(pixels.Count(p => p == unchecked((int)0xff0000ff)) == 121 && draws == 1,
            "Marker overlays convert Cairo BGRA to the map's RGBA pixels without changing the surrounding terrain");
        overlay.Draw(view, pixels, new[] { marker });
        check(draws == 1 && MapMarkerOverlay.Nearest(view, .5, .5, new[] { marker }) == marker.Id,
            "Native glyphs are cached and right-click selection uses the same marker position as rendering");
        Array.Fill(pixels, ExploredMapCache.Blank);
        overlay.Draw(view, pixels, new[] { new MapSurfaceMarker(marker, false) });
        check(pixels.Count(p => p == unchecked((int)0xff0000ff)) == 40 &&
            pixels[64 * 256 + 128] == ExploredMapCache.Blank,
            "Private marker previews keep a hollow native-icon outline and preserve the map underneath its center");
        overlay.Draw(view, pixels, new[] { new MapSurfaceMarker(marker, true) });
        check(pixels[64 * 256 + 128] == unchecked((int)0xff0000ff) && draws == 2,
            "Registered markers fill the same glyph while hollow and filled variants remain independently cached");
        marker.X = view.CenterX + view.Scale; marker.Z = view.CenterZ - view.Scale / 2;
        Array.Fill(pixels, ExploredMapCache.Blank); overlay.Draw(view, pixels, new[] { marker });
        check(pixels.TakeLast(256).All(p => p == ExploredMapCache.Blank) && pixels.Count(p => p != ExploredMapCache.Blank) is > 0 and < 121,
            "Markers at map corners clip to the actual surface without wrapping pixels to the opposite edge");
        marker.X += 1; Array.Fill(pixels, ExploredMapCache.Blank); overlay.Draw(view, pixels, new[] { marker });
        check(pixels.All(p => p == ExploredMapCache.Blank), "Markers beyond the visible map stay out of the image even when terrain is buffered there");
    }

    private sealed class ServerRig
    {
        internal readonly MapPrototypeSystem System = new();
        internal readonly WaypointMapLayer Layer = (WaypointMapLayer)RuntimeHelpers.GetUninitializedObject(typeof(WaypointMapLayer));
        internal readonly Dictionary<string, byte[]> Documents = new();
        internal readonly List<MapMarkerSnapshot> Responses = new();
        internal readonly List<(IServerPlayer Player, byte[] Data)> NativeUpdates = new();
        internal readonly EntityPlayer AliceEntity = new(), BobEntity = new();
        internal readonly IServerPlayer Alice, Bob;
        internal bool Denied, FailWrites, FailNativeSend, Occluded;
        internal long Now = 1000, Serial;
        internal ServerRig()
        {
            foreach (var entity in new[] { AliceEntity, BobEntity })
            { entity.LocalEyePos = new Vec3d(); entity.Pos.SetPos(10.5, 11.33, 13); entity.Pos.Yaw = 0; entity.Pos.Pitch = 0; }
            var groups = Stub.Create<IServerPlayerData>((m, _) => m.Name == "get_PlayerGroupMemberships" ? new Dictionary<int, PlayerGroupMembership>() : null);
            Alice = Player("alice", AliceEntity, groups); Bob = Player("bob", BobEntity, groups);
            Layer.Waypoints = new List<Waypoint>();
            var sink = Stub.Create<IWorldMapManager>((m, a) => {
                if (m.Name == "SendMapDataToClient")
                {
                    if (FailNativeSend) throw new IOException("fixture-notification-failure");
                    NativeUpdates.Add(((IServerPlayer)a![1]!, (byte[])a[2]!));
                }
                return null;
            }); Set(Layer, "mapSink", sink);
            var manager = (WorldMapManager)RuntimeHelpers.GetUninitializedObject(typeof(WorldMapManager));
            Set(manager, "MapLayers", new List<MapLayer> { Layer });
            var mods = Stub.Create<IModLoader>((m, _) => m.Name == "GetModSystem" ? manager : null);
            var save = Stub.Create<ISaveGame>((m, a) => {
                if (m.Name == "GetData") return Documents.GetValueOrDefault((string)a![0]!);
                if (m.Name == "StoreData")
                {
                    if (FailWrites) throw new IOException("fixture-write-failure");
                    Documents[(string)a![0]!] = (byte[])a[1]!;
                }
                return null;
            });
            var worldManager = Stub.Create<IWorldManagerAPI>((m, _) => m.Name switch {
                "get_SaveGame" => save, "get_MapSizeX" or "get_MapSizeZ" => 8192, _ => null });
            var chunk = Stub.Create<IWorldChunk>((_, _) => null);
            var blocks = Stub.Create<IBlockAccessor>((m, _) => m.Name switch {
                "GetChunkAtBlockPos" => chunk, "GetBlock" => new Block { BlockId = 1 }, "get_MapSizeY" => 512, _ => null });
            var claims = Stub.Create<ILandClaimAPI>((m, _) => m.Name == "TryAccess" ? !Denied : null);
            var world = Stub.Create<IServerWorldAccessor>((m, a) => {
                if (m.Name == "RayTraceForSelection" && Occluded)
                    a![2] = new BlockSelection { Position = new BlockPos(10, 11, 12), HitPosition = new Vec3d(.5, .33, 0) };
                return m.Name switch {
                "get_ElapsedMilliseconds" => Now, "get_BlockAccessor" => blocks, "get_Claims" => claims,
                "get_Config" => new TreeAttribute(), "get_AllOnlinePlayers" => new IPlayer[] { Alice, Bob }, _ => null };
            });
            var logger = Stub.Create<ILogger>((_, _) => null);
            var api = Stub.Create<ICoreServerAPI>((m, _) => m.Name switch {
                "get_World" => world, "get_WorldManager" => worldManager, "get_ModLoader" => mods, "get_Logger" => logger, _ => null });
            var channel = Stub.Create<IServerNetworkChannel>((m, a) => {
                if (m.Name == "SendPacket" && a![0] is MapMarkerSnapshot packet) Responses.Add(packet);
                return null;
            });
            Set(System, "server", api); Set(System, "network", channel); Set(System, "markerStore", MapMarkerStore.Create());
            var view = View(); view.X = view.Y = view.Z = 10; view.Facing = 2; Set(System, "state", view);
        }
        private static IServerPlayer Player(string uid, EntityPlayer entity, IServerPlayerData data) =>
            Stub.Create<IServerPlayer>((m, _) => m.Name switch { "get_PlayerUID" => uid, "get_PlayerName" => uid,
                "get_Entity" => entity, "get_ServerData" => data, "get_Privileges" => Array.Empty<string>(), _ => null });
        internal MapMarkerStore Store => (MapMarkerStore)typeof(MapPrototypeSystem).GetField("markerStore", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(System)!;
        internal MapMarkerSnapshot Request(IServerPlayer player, int operation, string id = "", long? revision = null)
        {
            Now += 250; Responses.Clear();
            var view = (MapPrototypeSnapshot)typeof(MapPrototypeSystem).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(System)!;
            var request = new MapMarkerRequest { Session = view.Session, Revision = revision ?? Store.Revision,
                Serial = ++Serial, Operation = operation, Id = id, Personal = true };
            typeof(MapPrototypeSystem).GetMethod("ReceiveMarkers", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(System, new object[] { player, request });
            return Responses.First(packet => packet.Ack == Serial);
        }
    }
    private static void Server(Action<bool, string> check)
    {
        var rig = new ServerRig(); var original = Original(); rig.Layer.Waypoints.Add(original);
        var hidden = Original(); hidden.Title = "Private unshared marker"; rig.Layer.Waypoints.Add(hidden);
        var published = rig.Request(rig.Alice, 1, original.Guid); string id = rig.Store.All.Single().Id;
        check(published.Status == "applied" && rig.Documents.ContainsKey(MapMarkerStore.StorageKey) && rig.Layer.Waypoints.Count == 2,
            "The real marker handler commits an independent library document before replying and leaves native originals intact");
        var theft = rig.Request(rig.Bob, 1, hidden.Guid);
        check(theft.Status == "missing" && theft.Own.Length == 0 && theft.Table.Length == 1 && theft.Table.All(m => m.Title != hidden.Title),
            "A forged share request cannot read or publish another player's private waypoint");
        var copied = rig.Request(rig.Bob, 3, id);
        var bob = rig.Layer.Waypoints.Single(w => w.OwningPlayerUid == "bob");
        var delivered = SerializerUtil.Deserialize<List<Waypoint>>(rig.NativeUpdates.Last().Data);
        check(copied.Status == "applied" && bob.Icon == original.Icon && bob.Text == original.Text && delivered.Single().Guid == bob.Guid &&
            rig.NativeUpdates.Last().Player == rig.Bob, "Copy uses the installed native AddWaypoint API and sends the normal personal-map update only to its owner");
        rig.Layer.Waypoints.Remove(bob); rig.Request(rig.Bob, 3, id);
        check(rig.Layer.Waypoints.Count(w => w.OwningPlayerUid == "bob") == 1 && rig.Layer.Waypoints.Any(w => w.Guid == bob.Guid),
            "Deleting a local copy and copying again works through the real server handler without duplicate native markers");
        rig.Layer.Waypoints.Remove(original); rig.Request(rig.Alice, 3, id);
        check(rig.Layer.Waypoints.Any(w => w.OwningPlayerUid == "alice" && w.Title == "Copper") && rig.Store.All.Length == 1,
            "Deleting the native original still permits recovery from the table through the server handler");
        int count = rig.Layer.Waypoints.Count;
        var stale = rig.Request(rig.Bob, 2, id, rig.Store.Revision - 1);
        check(stale.Status == "stale" && rig.Store.All.Length == 1, "A stale marker delete cannot remove a newer shared entry");
        rig.Denied = true;
        check(rig.Request(rig.Bob, 2, id).Status == "unavailable" && rig.Store.All.Length == 1,
            "Direct shared marker actions obey server claim access");
        rig.Denied = false; rig.BobEntity.Pos.SetPos(2000, 11, 2000);
        var far = rig.Request(rig.Bob, 0);
        check(far.Status == "unavailable" && far.Table.Length == 0 && far.Own.Length == 0, "Distant marker requests return no shared or personal marker contents");
        rig.BobEntity.Pos.SetPos(10.5, 11.33, 13);
        check(rig.Request(rig.Bob, 2, id).Status == "applied" && rig.Store.All.Length == 0 && rig.Layer.Waypoints.Count == count,
            "Deleting a shared marker through the server never deletes any native player's original or copy");
        var failed = new ServerRig(); var seed = Original(); failed.Layer.Waypoints.Add(seed); failed.FailWrites = true;
        check(failed.Request(failed.Alice, 1, seed.Guid).Status == "write-failed" && failed.Store.All.Length == 0 &&
            failed.Documents.Count == 0 && failed.Layer.Waypoints.Single() == seed,
            "A failed shared-marker commit rolls back its candidate and preserves the native original");
        failed.FailWrites = false; failed.Request(failed.Alice, 1, seed.Guid); id = failed.Store.All.Single().Id;
        failed.FailNativeSend = true;
        check(failed.Request(failed.Bob, 3, id).Status == "write-failed" && failed.Layer.Waypoints.Single() == seed && failed.Store.All.Length == 1,
            "A native copy notification failure rolls back only the new copy and retains the recoverable table marker");
        failed.FailNativeSend = false; failed.Occluded = true;
        check(failed.Request(failed.Alice, 2, id).Status == "unavailable" && failed.Store.All.Length == 1,
            "An intervening block prevents marker operations through the actual server ray check");
        failed.Occluded = false; failed.BobEntity.Pos.Dimension = 1;
        check(failed.Request(failed.Bob, 2, id).Status == "unavailable" && failed.Store.All.Length == 1,
            "Another dimension cannot operate shared markers at matching apparent coordinates");
        failed.BobEntity.Pos.Dimension = 0;
        byte[] future = Encoding.UTF8.GetBytes("{\"format\":\"gearwright-cartography-markers\",\"schemaVersion\":2,\"revision\":0,\"markers\":[]}");
        failed.Documents[MapMarkerStore.StorageKey] = future;
        Set(failed.System, "markerStore", MapMarkerStore.Load(future));
        check(failed.Request(failed.Alice, 1, seed.Guid).Status == "read-only" &&
            failed.Documents[MapMarkerStore.StorageKey].SequenceEqual(future),
            "The server refuses marker writes after a downgrade and leaves the future document bytes untouched");
        typeof(MapPrototypeSystem).GetMethod("SaveMarkers", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(failed.System, null);
        check(failed.Documents[MapMarkerStore.StorageKey].SequenceEqual(future),
            "Normal world saving also leaves a newer unsupported marker document untouched");
    }
}
