using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Gearwright.Cartography;

/// <summary>Owns one independent live map context per loaded cartography controller.</summary>
public sealed partial class CartographyTableSystem : ModSystem
{
    internal const string Channel = "gearwright-cartography-table-v1";
    internal const int RetainedPublisherLimit = 64;
    private ICoreServerAPI? server;
    private ICoreClientAPI? client;
    private IServerNetworkChannel? serverChannel;
    private IClientNetworkChannel? clientChannel;
    private readonly Dictionary<(int X, int Y, int Z), ServerTable> servers = new();
    private readonly Dictionary<(int X, int Y, int Z), ClientTable> clients = new();
    private long serverTick, clientTick;
    private Rifts.RiftWorkshopSystem? rifts;
    private long workTick;

    private sealed class ServerTable
    {
        internal readonly BlockEntityCartographyTable Owner;
        internal readonly MapPrototypeSystem Surface;
        internal readonly CartographyTableServerTransport Transport;
        internal long WorkSequence, WorkStarted;
        internal CartographyTableWork? Work;
        internal ServerTable(BlockEntityCartographyTable owner, MapPrototypeSystem surface, CartographyTableServerTransport transport)
        { Owner = owner; Surface = surface; Transport = transport; }
    }

    private sealed class ClientTable
    {
        internal BlockEntityCartographyTable? Owner;
        internal readonly MapPrototypeClient Surface;
        internal CartographyTableRenderer? Renderer;
        internal long RenderGeneration;
        // Track delivery immediately; MapPrototypeClient accepts its packet on the next main-thread task.
        internal MapPrototypeSnapshot? Latest;
        internal ClientTable(MapPrototypeClient surface) { Surface = surface; }
        internal void Dispose() { Renderer?.Dispose(); Renderer = null; Surface.Dispose(); }
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        server = api;
        rifts = api.ModLoader.GetModSystem<Rifts.RiftWorkshopSystem>();
        workTick = api.Event.RegisterGameTickListener(DrawPower, 200);
        serverChannel = api.Network.RegisterChannel(Channel).RegisterMessageType<CartographyTablePacket>()
            .SetMessageHandler<CartographyTablePacket>(ReceiveServer);
        api.Event.PlayerNowPlaying += Join;
        serverTick = api.Event.RegisterGameTickListener(TickServer, 1000);
    }

    public override void StartClientSide(ICoreClientAPI api)
    {
        client = api;
        clientChannel = api.Network.RegisterChannel(Channel).RegisterMessageType<CartographyTablePacket>()
            .SetMessageHandler<CartographyTablePacket>(ReceiveClient);
        clientTick = api.Event.RegisterGameTickListener(TickClient, 1000);
        api.Event.LeaveWorld += ClearClients;
    }

    internal void Attach(BlockEntityCartographyTable owner)
    {
        if (owner.Pos.dimension != 0) return;
        var key = Key(owner.Pos);
        if (server != null && serverChannel != null && owner.Api.Side == EnumAppSide.Server)
        {
            if (servers.Remove(key, out var old)) old.Surface.TableClose();
            var transport = new CartographyTableServerTransport(serverChannel, key.X, key.Y, key.Z);
            var surface = MapPrototypeSystem.CreateTable(server, transport, owner);
            surface.Rifts = rifts;
            var table = new ServerTable(owner, surface, transport);
            servers[key] = table;
            surface.WaypointHandled = (operation, marker) => WorkCommitted(table, operation, marker);
            return;
        }
        if (client == null || clientChannel == null || owner.Api.Side != EnumAppSide.Client) return;
        if (!clients.TryGetValue(key, out var local))
        {
            local = CreateClient(key); clients[key] = local;
        }
        local.Renderer?.Dispose();
        local.Renderer = null;
        local.Owner = owner;
        long generation = ++local.RenderGeneration;
        CartographyTableRenderer.CreateOnMainThread(owner, client,
            () => clients.TryGetValue(key, out var current) && ReferenceEquals(current, local) &&
                ReferenceEquals(local.Owner, owner) && local.RenderGeneration == generation,
            renderer => {
                local.Renderer = renderer;
                // Subscribe after renderer creation so live work cannot arrive
                // between initialization and the deferred native mesh upload.
                clientChannel?.SendPacket(CartographyTablePacket.Wrap(key.X, key.Y, key.Z, new MapPrototypeRequest()));
            });
    }

    internal void Detach(BlockEntityCartographyTable owner)
    {
        var key = Key(owner.Pos);
        if (server != null && servers.TryGetValue(key, out var remote) && ReferenceEquals(remote.Owner, owner))
        { servers.Remove(key); remote.Surface.TableClose(); }
        if (client == null || !clients.TryGetValue(key, out var local) || !ReferenceEquals(local.Owner, owner)) return;
        local.RenderGeneration++; local.Owner = null; local.Renderer?.Dispose(); local.Renderer = null;
        if (!Publishing(local) || clients.Count(entry => entry.Value.Owner == null) > RetainedPublisherLimit)
        { clients.Remove(key); local.Dispose(); }
    }

    private ClientTable CreateClient((int X, int Y, int Z) key) => new(new MapPrototypeClient(client!,
        new CartographyTableClientTransport(clientChannel!, key.X, key.Y, key.Z)));

    private static (int X, int Y, int Z) Key(BlockPos pos) => (pos.X, pos.Y, pos.Z);

    private void ReceiveServer(IServerPlayer player, CartographyTablePacket packet)
    {
        if (server == null || !packet.Valid || player.Entity?.Pos.Dimension != 0) return;
        var key = (packet.X, packet.Y, packet.Z);
        if (!servers.TryGetValue(key, out var table)) return;
        var accessor = server.World.BlockAccessor;
        if (accessor.GetChunkAtBlockPos(table.Owner.Pos) == null ||
            !ReferenceEquals(accessor.GetBlockEntity(table.Owner.Pos), table.Owner)) return;
        string session = table.Surface.TableState.Session;
        if (packet.Request is { } request && (request.Operation == 0 && request.Session == "" || request.Session == session))
        {
            table.Surface.TableRequest(player, request);
            CancelMovedWork(table);
            if (request.Operation == 0) SendWork(table, player);
        }
        else if (packet.Pixels is { } pixels && pixels.Session == session) table.Surface.TablePixels(player, pixels);
        else if (packet.MarkerRequest is { } markers && markers.Session == session) table.Surface.TableMarkers(player, markers);
    }

    private void ReceiveClient(CartographyTablePacket packet)
    {
        if (client == null || !packet.Valid) return;
        client.Event.EnqueueMainThreadTask(() => DispatchClient(packet), "gearwright-cartography-table-packet");
    }

    private void DispatchClient(CartographyTablePacket packet)
    {
        if (client == null) return;
        var key = (packet.X, packet.Y, packet.Z);
        clients.TryGetValue(key, out var table);
        if (packet.Snapshot is { } snapshot)
        {
            if (!snapshot.Valid || snapshot.X != packet.X || snapshot.Y != packet.Y || snapshot.Z != packet.Z || snapshot.Geometry != 1) return;
            bool ownSource = snapshot.Active && snapshot.Awake && snapshot.SourceUid == client.World.Player?.PlayerUID;
            if (table == null)
            {
                // Distant broadcasts must not allocate renderers, captures, or map workers for every table.
                if (!ownSource || clients.Count(entry => entry.Value.Owner == null) >= RetainedPublisherLimit) return;
                table = CreateClient(key); clients[key] = table;
            }
            if (table.Latest != null && snapshot.Session == table.Latest.Session && snapshot.Revision < table.Latest.Revision) return;
            if (table.Latest?.Session != snapshot.Session) table.Renderer?.ResetSession(snapshot.Session);
            table.Latest = snapshot.Copy();
            table.Surface.Receive(snapshot);
            if (table.Owner == null && !ownSource) { clients.Remove(key); table.Dispose(); }
            return;
        }
        if (table?.Latest is not { } view) return;
        if (packet.Pixels is { } pixels && pixels.Session == view.Session) table.Surface.ReceivePixels(pixels);
        else if (packet.Markers is { } markers && markers.Session == view.Session) table.Surface.ReceiveMarkers(markers);
        else if (packet.Work is { } work && work.Session == view.Session && work.Valid) table.Renderer?.Receive(work);
    }

    private bool Publishing(ClientTable table)
    {
        var view = table.Latest ?? table.Surface.CurrentView;
        return client != null && view is { Active: true, Awake: true } && view.SourceUid == client.World.Player?.PlayerUID;
    }

    private void TickClient(float dt)
    {
        foreach (var entry in clients.ToArray())
        {
            if (entry.Value.Owner is { } owner && client != null &&
                (client.World.BlockAccessor.GetChunkAtBlockPos(owner.Pos) == null ||
                !ReferenceEquals(client.World.BlockAccessor.GetBlockEntity(owner.Pos), owner))) Detach(owner);
            if (entry.Value.Owner == null && !Publishing(entry.Value))
            { clients.Remove(entry.Key); entry.Value.Dispose(); }
        }
    }

    private void TickServer(float dt)
    {
        foreach (var table in servers.Values.ToArray())
        {
            if (server == null) return;
            var accessor = server.World.BlockAccessor;
            if (accessor.GetChunkAtBlockPos(table.Owner.Pos) == null ||
                !ReferenceEquals(accessor.GetBlockEntity(table.Owner.Pos), table.Owner)) Detach(table.Owner);
            else { table.Surface.TableTick(dt); CancelMovedWork(table); AdvanceWork(table); }
        }
    }

    private void Join(IServerPlayer player)
    {
        foreach (var table in servers.Values)
        { table.Surface.TableSync(player); SendWork(table, player); }
    }

    private bool CanSeeWork(ServerTable table, IServerPlayer player) => server != null &&
        (server.World.Config.GetBool("allowMap", true) || player.Privileges.Contains("allowMap")) &&
        MapPrototypeActivity.Near(table.Surface.TableState, player.Entity.Pos, MapPrototypeActivity.RenderRange) &&
        server.World.Claims.TryAccess(player, table.Owner.Pos, EnumBlockAccessFlags.Use);

    private void WorkCommitted(ServerTable table, int operation, MapMarkerInfo marker)
    {
        if (server == null || table.WorkSequence == long.MaxValue || operation < 1 || operation > 3 || !marker.Valid) return;
        CancelMovedWork(table);
        AdvanceWork(table);
        if (table.Work != null) return;
        StartWork(table, operation, marker);
    }

    private void StartWork(ServerTable table, int operation, MapMarkerInfo marker)
    {
        if (server == null || table.WorkSequence == long.MaxValue) return;
        var view = table.Surface.TableState;
        var target = MapMarkerOverlay.Position(view, marker);
        // Navigation remains manual. Off-screen committed operations do not move the view or arm.
        if (!double.IsFinite(target.U) || !double.IsFinite(target.V) || target.U < 0 || target.U > 1 || target.V < 0 || target.V > 1) return;
        table.WorkStarted = server.World.ElapsedMilliseconds;
        table.Work = new CartographyTableWork { Session = view.Session, RigVersion = 1, U = target.U, V = target.V,
            CenterX = view.CenterX, CenterZ = view.CenterZ, Scale = view.Scale, ViewRevision = view.Revision, MarkerId = marker.Id,
            Sequence = ++table.WorkSequence, Operation = operation switch { 3 => 2, 2 => 3, _ => 1 } };
        BroadcastWork(table);
    }

    private void DrawPower(float dt)
    {
        foreach (var table in servers.Values)
        {
            if (table.Work == null) continue;
            AdvanceWork(table);
            if (table.Work != null) rifts?.Source(table.Owner.Pos)?.Draw(table.Owner.Pos);
        }
    }

    private void AdvanceWork(ServerTable table)
    {
        if (server == null || table.Work == null || server.World.ElapsedMilliseconds - table.WorkStarted < table.Work.DurationMs) return;
        table.Work = null;
    }

    private void CancelMovedWork(ServerTable table)
    {
        if (server == null || table.Work is not { Retracting: false } work || table.WorkSequence == long.MaxValue) return;
        var view = table.Surface.TableState;
        if (work.CenterX == view.CenterX && work.CenterZ == view.CenterZ && work.Scale == view.Scale) return;
        var plan = new CartographyTablePlan(work.U, work.V);
        double frame = Math.Clamp((server.World.ElapsedMilliseconds - table.WorkStarted) * CartographyTablePlan.Fps / 1000d, 0, plan.Frames);
        // Once lift has begun, the forward path already returns safely. Reversing
        // that half would revisit contact, so let it finish in its current direction.
        if (frame >= plan.Segments.Take(8).Sum(segment => segment.Frames)) return;
        var cancel = work.Copy(); cancel.Sequence = ++table.WorkSequence; cancel.Retracting = true;
        cancel.ReverseFromFrame = frame; cancel.AgeMs = 0;
        table.Work = cancel; table.WorkStarted = server.World.ElapsedMilliseconds;
        // Reverse the exact supported path: lift before folding, with no jump to home.
        BroadcastWork(table);
    }

    private void BroadcastWork(ServerTable table)
    {
        if (server == null || table.Work == null) return;
        var viewers = server.World.AllOnlinePlayers.OfType<IServerPlayer>().Where(player => CanSeeWork(table, player)).ToArray();
        if (viewers.Length > 0) table.Transport.SendPacket(table.Work, viewers);
    }

    private void SendWork(ServerTable table, IServerPlayer player)
    {
        if (server == null || table.Work == null || !CanSeeWork(table, player)) return;
        long age = server.World.ElapsedMilliseconds - table.WorkStarted;
        if (age < 0 || age >= table.Work.DurationMs) return;
        var work = table.Work.Copy(); work.AgeMs = (int)age;
        table.Transport.SendPacket(work, player);
    }

    private void ClearClients()
    { foreach (var table in clients.Values) table.Dispose(); clients.Clear(); }

    public override void Dispose()
    {
        ClearClients();
        if (client != null)
        { client.Event.UnregisterGameTickListener(clientTick); client.Event.LeaveWorld -= ClearClients; }
        if (server != null)
        {
            server.Event.PlayerNowPlaying -= Join;
            server.Event.UnregisterGameTickListener(serverTick);
            server.Event.UnregisterGameTickListener(workTick);
            foreach (var table in servers.Values) table.Surface.TableClose();
        }
        servers.Clear(); server = null; client = null; serverChannel = null; clientChannel = null;
    }
}
