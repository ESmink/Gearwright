using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Gearwright.Cartography;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using static Gearwright.Contracts.PumpRuntimeFixture;

namespace Gearwright.Contracts;

internal static class CartographyTableTransportFixture
{
    internal static void Run(Action<bool, string> check)
    { Envelopes(check); Adapters(check); ServerRouting(check); FiniteMotion(check); ServerBusyWork(check); }

    private static void ServerBusyWork(Action<bool, string> check)
    {
        long now = 1000;
        var world = Stub.Create<IServerWorldAccessor>((method, _) => method.Name switch {
            "get_ElapsedMilliseconds" => now, "get_AllOnlinePlayers" => Array.Empty<IPlayer>(), _ => null,
        });
        var manager = Stub.Create<IWorldManagerAPI>((method, _) => method.Name is "get_MapSizeX" or "get_MapSizeZ" ? 8192 : null);
        var api = Stub.Create<ICoreServerAPI>((method, _) => method.Name switch {
            "get_World" => world, "get_WorldManager" => manager, "get_Side" => EnumAppSide.Server, _ => null,
        });
        var service = new CartographyTableSystem(); Set(service, "server", api);
        Set(service, "serverChannel", Stub.Create<IServerNetworkChannel>((_, _) => null));
        var owner = new BlockEntityCartographyTable { Pos = new BlockPos(10, 80, 10), Api = api };
        Set(owner, "Block", new BlockCartographyTable { Code = new AssetLocation("gearwright:cartography-table-north") });
        service.Attach(owner);
        var tables = (System.Collections.IDictionary)typeof(CartographyTableSystem).GetField("servers", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(service)!;
        var table = tables.Values.Cast<object>().Single();
        object? Field(string name) => table.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(table);
        void Call(string name) => typeof(CartographyTableSystem).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(service, new[] { table });
        var surface = (MapPrototypeSystem)Field("Surface")!;
        var view = surface.TableState; view.CenterX = view.CenterZ = 512; view.Scale = 64; view.Revision = 3;
        Set(surface, "state", view);
        byte[] saved = owner.Document.Serialize();
        MapMarkerInfo Marker(int index) => new() { Id = Guid.NewGuid().ToString("N"), Title = "Marker " + index,
            X = 520 + index * .01, Z = 508, Y = 80 };
        var first = Marker(0); surface.WaypointHandled!(1, first);
        var work = (CartographyTableWork)Field("Work")!;
        check(work.Valid && work.RigVersion == 1 && work.U == .5625 && work.V == .5625 && work.MarkerId == first.Id,
            "The server projects committed waypoint coordinates onto the actual current view");
        MapMarkerInfo last = first;
        for (int index = 1; index <= 40; index++) { last = Marker(index); surface.WaypointHandled(3, last); }
        check(ReferenceEquals(work, Field("Work")) && (long)Field("WorkSequence")! == work.Sequence,
            "A burst leaves the running animation intact and does not create new work sequences");
        now += work.DurationMs + 1; Call("AdvanceWork");
        check(Field("Work") == null && (long)Field("WorkSequence")! == work.Sequence,
            "Finishing a cycle parks without replaying any ignored marker animation");
        surface.WaypointHandled!(3, last);
        var next = (CartographyTableWork)Field("Work")!;
        check(next.MarkerId == last.Id && next.Operation == 2 && next.Sequence > work.Sequence,
            "A new marker action starts normally after the table has returned to rest");
        now += 300; view = surface.TableState; view.CenterX++; view.Revision++; Set(surface, "state", view);
        surface.WaypointHandled!(3, last);
        var cancel = (CartographyTableWork)Field("Work")!;
        check(cancel.Retracting && cancel.ReverseFromFrame == 9 && cancel.Sequence > next.Sequence,
            "A machine view change cancels the old approach immediately on marker delivery, before the next server tick");
        surface.WaypointHandled!(1, first);
        check(ReferenceEquals(cancel, Field("Work")), "Further marker actions cannot restart or queue behind a withdrawal");
        now += cancel.DurationMs + 1; Call("AdvanceWork");
        check(Field("Work") == null, "An interrupted approach returns to rest without starting an ignored animation");
        surface.WaypointHandled!(3, last);
        next = (CartographyTableWork)Field("Work")!;
        check(!next.Retracting && next.MarkerId == last.Id && next.Operation == 2 &&
            Math.Abs(next.U - (.5 + (last.X - view.CenterX) / (2 * view.Scale))) < 1e-10,
            "A fresh action after withdrawal uses the current map view");
        var plan = new CartographyTablePlan(next.U, next.V);
        now += (long)Math.Ceiling(plan.Segments.Take(8).Sum(value => value.Frames) * 1000d / 30) + 1;
        view = surface.TableState; view.Scale *= 2; view.Revision++; Set(surface, "state", view); Call("CancelMovedWork");
        check(ReferenceEquals(next, Field("Work")), "Navigation during lift or return cannot rewind the arm into another contact");
        now += next.DurationMs; Call("AdvanceWork");
        var offscreen = Marker(0); offscreen.X = 2000; surface.WaypointHandled(2, offscreen);
        check(Field("Work") == null && surface.TableState.Scale == view.Scale,
            "An off-screen waypoint never triggers automatic navigation or a clamped stamp");
        check(saved.SequenceEqual(owner.Document.Serialize()), "Transient rig jobs never alter the schema-one saved table document");
        service.Detach(owner);
    }

    private static void ServerRouting(Action<bool, string> check)
    {
        var owners = new Dictionary<BlockPos, BlockEntityCartographyTable>();
        var delivered = new List<CartographyTablePacket>();
        long now = 1000;
        var chunk = Stub.Create<IWorldChunk>((_, _) => null);
        var blocks = Stub.Create<IBlockAccessor>((method, args) => method.Name switch {
            "GetChunkAtBlockPos" => owners.ContainsKey((BlockPos)args![0]!) ? chunk : null,
            "GetBlockEntity" => owners.GetValueOrDefault((BlockPos)args![0]!), _ => null,
        });
        var world = Stub.Create<IServerWorldAccessor>((method, _) => method.Name switch {
            "get_BlockAccessor" => blocks, "get_ElapsedMilliseconds" => now, "get_Config" => new TreeAttribute(), _ => null,
        });
        var manager = Stub.Create<IWorldManagerAPI>((method, _) => method.Name is "get_MapSizeX" or "get_MapSizeZ" ? 8192 : null);
        var api = Stub.Create<ICoreServerAPI>((method, _) => method.Name switch {
            "get_World" => world, "get_WorldManager" => manager, "get_Side" => EnumAppSide.Server, _ => null,
        });
        var channel = Stub.Create<IServerNetworkChannel>((method, args) => {
            if (method.Name is "SendPacket" or "BroadcastPacket") delivered.Add((CartographyTablePacket)args![0]!);
            return null;
        });
        var service = new CartographyTableSystem(); Set(service, "server", api); Set(service, "serverChannel", channel);
        BlockEntityCartographyTable Owner(int x)
        {
            var owner = new BlockEntityCartographyTable { Pos = new BlockPos(x, 80, 10), Api = api };
            Set(owner, "Block", new BlockCartographyTable { Code = new AssetLocation("gearwright:cartography-table-north") });
            owners[owner.Pos] = owner; service.Attach(owner); return owner;
        }
        var first = Owner(10); var second = Owner(20);
        var entity = new EntityPlayer();
        var player = Stub.Create<IServerPlayer>((method, _) => method.Name switch {
            "get_Entity" => entity, "get_PlayerUID" => "operator", _ => null,
        });
        void Request(BlockEntityCartographyTable owner, string session = "")
        {
            now += 200; delivered.Clear();
            typeof(CartographyTableSystem).GetMethod("ReceiveServer", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(service, new object[] { player, CartographyTablePacket.Wrap(owner.Pos.X, owner.Pos.Y, owner.Pos.Z,
                    new MapPrototypeRequest { Session = session }) });
        }
        Request(first); var a = delivered.Single().Snapshot!;
        Request(second); var b = delivered.Single().Snapshot!;
        check(a.Session != b.Session && a.X == first.Pos.X && b.X == second.Pos.X && a.Geometry == 1 && b.Geometry == 1,
            "Two attached tables receive independent sessions and physical geometry through the real service dispatch path");
        Request(second, a.Session);
        check(delivered.Count == 0, "A request with another table's session cannot operate the addressed controller");
        entity.Pos.Dimension = 1; Request(first);
        check(delivered.Count == 0, "A table packet from another dimension is rejected before reaching its context");
        entity.Pos.Dimension = 0; owners.Remove(first.Pos); Request(first);
        check(delivered.Count == 0, "An unloaded controller rejects table requests even if its old context is retained");
        var replacement = new BlockEntityCartographyTable { Pos = first.Pos.Copy(), Api = api };
        owners[first.Pos] = replacement; Request(first);
        check(delivered.Count == 0, "A replacement at the same coordinates cannot be operated through the previous owner's context");
        service.Detach(first); service.Detach(second);
    }

    private static void Envelopes(Action<bool, string> check)
    {
        string session = Guid.NewGuid().ToString("N");
        var packet = CartographyTablePacket.Wrap(17, 80, 29,
            new CartographyTableWork { Session = session, Sequence = 2, Operation = 1, AgeMs = 700 });
        var wire = SerializerUtil.Deserialize<CartographyTablePacket>(SerializerUtil.Serialize(packet));
        check(wire.Valid && wire.X == 17 && wire.Y == 80 && wire.Z == 29 && wire.Work?.Valid == true &&
            wire.Work.Session == session && wire.Work.AgeMs == 700,
            "Table transport preserves controller address and authoritative finite-work timing across protobuf serialization");
        wire.Request = new MapPrototypeRequest();
        check(!wire.Valid, "Table transport rejects ambiguous envelopes with multiple payloads");
        wire.Work = null; wire.Y = -1;
        check(!wire.Valid, "Table transport rejects invalid controller heights before resolving block entities");
        wire.Y = 80; wire.X = int.MinValue;
        check(!wire.Valid, "Extreme controller coordinates fail without integer overflow");
        check(!new CartographyTablePacket().Valid, "Empty table envelopes cannot cause a table lookup or allocation");
        foreach (var work in new[] {
            new CartographyTableWork { Session = session, Sequence = 0, Operation = 1 },
            new CartographyTableWork { Session = session, Sequence = 1, Operation = 4 },
            new CartographyTableWork { Session = session, Sequence = 1, Operation = 1, AgeMs = -1 },
            new CartographyTableWork { Session = session, Sequence = 1, Operation = 1, AgeMs = 4001 },
            new CartographyTableWork { Session = "unknown", Sequence = 1, Operation = 1 },
        }) check(!work.Valid, "Invalid work sessions, sequences, operations and ages are rejected before animation playback");
    }

    private static void Adapters(Action<bool, string> check)
    {
        var delivered = new List<CartographyTablePacket>();
        var server = Stub.Create<IServerNetworkChannel>((method, args) => {
            if (method.Name == "SendPacket" || method.Name == "BroadcastPacket") delivered.Add((CartographyTablePacket)args![0]!);
            return null;
        });
        var a = new CartographyTableServerTransport(server, 1, 80, 2);
        var b = new CartographyTableServerTransport(server, 30, 80, 40);
        a.SendPacket(new MapPrototypeSnapshot()); b.SendPacket(new MapPrototypeSnapshot());
        a.SendPacket(new MapPrototypePixels()); a.SendPacket(new MapMarkerSnapshot());
        a.BroadcastPacket(new MapPrototypeSnapshot());
        check(delivered.Count == 5 && delivered[0].X == 1 && delivered[1].X == 30 &&
            delivered[1].Z == 40 && delivered.All(value => value.Valid),
            "Independent table server adapters address snapshots, pixels, markers and broadcasts to their own controller");
        delivered.Clear();
        var client = Stub.Create<IClientNetworkChannel>((method, args) => {
            if (method.Name == "SendPacket") delivered.Add((CartographyTablePacket)args![0]!);
            return method.Name == "get_Connected" ? true : null;
        });
        var sender = new CartographyTableClientTransport(client, 50, 90, 70);
        sender.SendPacket(new MapPrototypeRequest()); sender.SendPacket(new MapPrototypePixels()); sender.SendPacket(new MapMarkerRequest());
        check(sender.Connected && delivered.Count == 3 && delivered.All(value => value.Valid && value.X == 50 && value.Y == 90 && value.Z == 70) &&
            delivered[0].Request != null && delivered[1].Pixels != null && delivered[2].MarkerRequest != null,
            "The existing map client routes view, terrain and marker operations through the explicit table address adapter");
        bool rejected = false;
        try { a.SendPacket("unsupported"); } catch (NotSupportedException) { rejected = true; }
        check(rejected, "Unexpected packet types cannot escape the table envelope");
    }

    private static void FiniteMotion(Action<bool, string> check)
    {
        string session = Guid.NewGuid().ToString("N");
        CartographyTableWork Work(long sequence, int operation = 1, int age = 0) => new() {
            Session = session, Sequence = sequence, Operation = operation, AgeMs = age,
            RigVersion = 1, U = .5, V = .5, Scale = 64,
        };
        var motion = new CartographyTableMotion();
        motion.Advance(100000);
        check(motion.Operation == 0 && motion.Frame == 0, "An idle table stays parked indefinitely");
        motion.Receive(Work(1), 100); motion.Advance(400);
        check(motion.Operation == 1 && motion.Sequence == 1 && motion.Frame == 9,
            "Waypoint motion advances at the approved thirty authored frames per second");
        var cancel = Work(2); cancel.Retracting = true; cancel.ReverseFromFrame = 9;
        motion.Receive(cancel, 400);
        check(motion.Frame == 9, "A server cancellation starts at the exact current pose");
        motion.Advance(500);
        check(motion.Frame == 6, "Cancelled approach retraces the supported mechanism path");
        motion.Advance(4100); motion.Receive(Work(1), 4200);
        check(motion.Operation == 0 && motion.Frame == 0, "Retraction parks and reordered events cannot restart it");
        var late = Work(3, 2, 1500);
        motion.Receive(late, 9000);
        check(motion.Operation == 2 && motion.Frame == 45,
            "Late observers reconstruct the original cycle age rather than starting a new cycle");
        motion.Advance(9000 + late.DurationMs - 1500);
        check(motion.Operation == 0 && motion.Frame == 0, "Late playback stops at its original deadline");
        var expired = Work(4); expired.AgeMs = expired.DurationMs; motion.Receive(expired, 50000);
        check(motion.Operation == 0, "Expired work is acknowledged without replay");
        session = Guid.NewGuid().ToString("N"); motion.Receive(Work(1, 3), 51000);
        check(motion.Operation == 3 && motion.Sequence == 1, "Replacement sessions have independent work sequences");
        motion.ResetSession(Guid.NewGuid().ToString("N")); motion.Advance(52000);
        check(motion.Operation == 0 && motion.Frame == 0, "Session reset discards all transient motion");
        var invalid = Work(2); invalid.U = double.NaN; motion.Receive(invalid, 53000);
        check(motion.Operation == 0, "Nonfinite targets cannot enter the runtime mechanism");
        invalid = Work(2); invalid.V = 1.001;
        check(!invalid.Valid, "Off-screen targets fail validation instead of clamping to another position");
        invalid = Work(2); invalid.ReverseFromFrame = double.PositiveInfinity;
        check(!invalid.Valid, "Nonfinite reverse timelines are rejected");
        invalid = Work(2); invalid.AgeMs = invalid.DurationMs + 1;
        check(!invalid.Valid, "Work ages are bounded by the selected target's actual duration");
        var payload = Work(7, 2, 1200); payload.U = .13; payload.V = .87; payload.MarkerId = "target-marker";
        var wire = SerializerUtil.Deserialize<CartographyTableWork>(SerializerUtil.Serialize(payload));
        check(wire.Valid && wire.RigVersion == 1 && wire.U == .13 && wire.V == .87 && wire.MarkerId == payload.MarkerId,
            "Additive work fields preserve variable waypoint coordinates across protobuf");
        motion.Receive(Work(8), 54000); motion.Advance(1000000);
        check(motion.Operation == 0, "A long culling gap cannot prolong a completed job");
    }
}
