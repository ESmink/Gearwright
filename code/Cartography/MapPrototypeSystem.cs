using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Gearwright.Cartography;

/// <summary>One session-only map; the server owns its view and relays the last operator's terrain image.</summary>
public sealed partial class MapPrototypeSystem : ModSystem
{
    private const string Channel = "gearwright-map-prototype-v1";
    private ICoreServerAPI? server;
    private IServerNetworkChannel? network;
    private MapPrototypeClient? client;
    private MapPrototypeSnapshot state = new() { Session = Guid.NewGuid().ToString("N") };
    private readonly Dictionary<string, long> requests = new();
    private readonly MapPrototypeImageRelay images = new();
    private readonly MapPrototypeActivity activity = new();
    private long activityTick;

    public override void StartServerSide(ICoreServerAPI api)
    {
        server = api;
        network = api.Network.RegisterChannel(Channel).RegisterMessageType<MapPrototypeRequest>()
            .RegisterMessageType<MapPrototypeSnapshot>().RegisterMessageType<MapPrototypePixels>()
            .RegisterMessageType<MapMarkerRequest>().RegisterMessageType<MapMarkerSnapshot>()
            .SetMessageHandler<MapPrototypeRequest>(Receive).SetMessageHandler<MapPrototypePixels>(ReceivePixels)
            .SetMessageHandler<MapMarkerRequest>(ReceiveMarkers);
        api.Event.PlayerNowPlaying += Join;
        api.Event.SaveGameLoaded += LoadMarkers;
        api.Event.GameWorldSave += SaveMarkers;
        activityTick = api.Event.RegisterGameTickListener(UpdateActivity, 1000);
        api.ChatCommands.Create("gearwrightmap").WithDescription(Lang.Get("gearwright:map-prototype-command"))
            .RequiresPrivilege(Privilege.chat).RequiresPlayer()
            .BeginSubCommand("place").WithDescription(Lang.Get("gearwright:map-prototype-place-command"))
                .RequiresPrivilege(Privilege.controlserver).HandleWith(Place).EndSubCommand()
            .BeginSubCommand("remove").WithDescription(Lang.Get("gearwright:map-prototype-remove-command"))
                .RequiresPrivilege(Privilege.controlserver).HandleWith(Remove).EndSubCommand()
            .BeginSubCommand("status").WithDescription(Lang.Get("gearwright:map-prototype-status-command"))
                .HandleWith(Status).EndSubCommand();
    }

    public override void StartClientSide(ICoreClientAPI api)
    {
        var channel = api.Network.RegisterChannel(Channel).RegisterMessageType<MapPrototypeRequest>()
            .RegisterMessageType<MapPrototypeSnapshot>().RegisterMessageType<MapPrototypePixels>()
            .RegisterMessageType<MapMarkerRequest>().RegisterMessageType<MapMarkerSnapshot>();
        client = new MapPrototypeClient(api, channel);
        channel.SetMessageHandler<MapPrototypeSnapshot>(client.Receive);
        channel.SetMessageHandler<MapPrototypePixels>(client.ReceivePixels);
        channel.SetMessageHandler<MapMarkerSnapshot>(client.ReceiveMarkers);
    }

    private void Join(IServerPlayer player) => Reply(player, 0, "snapshot", true);

    private void Reply(IServerPlayer player, long serial, string status, bool includeImage = false)
    {
        var snapshot = state.Copy(); snapshot.Ack = serial; snapshot.Status = status;
        network!.SendPacket(snapshot, player);
        if (includeImage && CanSeeImage(player))
        {
            if (images.ForView(state) is { } image) network.SendPacket(image, player);
            SendMarkers(player, false, 0, "snapshot");
        }
    }

    private bool CanSeeImage(IServerPlayer player) => state.Awake && MapAllowed(player) &&
        MapPrototypeActivity.Near(state, player.Entity.Pos, MapPrototypeActivity.RenderRange);

    private void UpdateActivity(float deltaTime)
    {
        if (server == null || !state.Active || state.Revision == long.MaxValue) return;
        int range = state.Awake ? MapPrototypeActivity.KeepRange : MapPrototypeActivity.WakeRange;
        bool nearby = server.World.AllOnlinePlayers.OfType<IServerPlayer>().Any(player =>
            MapAllowed(player) && MapPrototypeActivity.Near(state, player.Entity.Pos, range));
        bool awake = activity.Update(state.Awake, nearby, server.World.ElapsedMilliseconds);
        if (awake == state.Awake) return;
        state = state.Copy(); state.Awake = awake; state.Revision++;
        images.Remember(state); network!.BroadcastPacket(state);
        if (awake) SendRetainedImage();
    }

    private void SendRetainedImage()
    {
        var viewers = server!.World.AllOnlinePlayers.OfType<IServerPlayer>().Where(CanSeeImage).ToArray();
        if (images.ForView(state) is { } image)
        {
            if (viewers.Length > 0) network!.SendPacket(image, viewers);
        }
        foreach (var viewer in viewers) SendMarkers(viewer, false, 0, "snapshot");
    }

    private void Receive(IServerPlayer player, MapPrototypeRequest input)
    {
        if (server == null || !input.Valid) return;
        long now = server.World.ElapsedMilliseconds;
        if (requests.TryGetValue(player.PlayerUID, out long previous) && now - previous < 100) return;
        if (requests.Count >= 256 && !requests.ContainsKey(player.PlayerUID)) requests.Remove(requests.MinBy(p => p.Value).Key);
        requests[player.PlayerUID] = now;
        if (input.Operation == 0) { Reply(player, input.Serial, "snapshot", true); return; }
        if (input.Serial <= 0) return;
        if (!state.Active) { Reply(player, input.Serial, "inactive"); return; }
        if (tableOwner?.Document.CanWrite == false) { Reply(player, input.Serial, "read-only"); return; }
        if (!CanUse(player)) { Reply(player, input.Serial, "unavailable"); return; }
        string result = MapPrototypeView.ApplyFromOperator(state, input, player.PlayerUID, player.PlayerName,
            server.WorldManager.MapSizeX, server.WorldManager.MapSizeZ, out var next);
        if (result == "applied" || result == "unchanged") activity.Touch(now);
        if (result == "applied")
        {
            try { if (!CommitTableView(next)) { Reply(player, input.Serial, "read-only"); return; } }
            catch (Exception exception)
            {
                server.Logger.Error("[Gearwright] Cartography viewport commit failed: {0}", exception.Message);
                Reply(player, input.Serial, "write-failed"); return;
            }
            bool waking = !state.Awake && next.Awake;
            if (next.SourceGeneration != state.SourceGeneration) images.Clear();
            state = next; images.Remember(state); network!.BroadcastPacket(state);
            if (waking) SendRetainedImage();
        }
        Reply(player, input.Serial, result);
    }

    private void ReceivePixels(IServerPlayer player, MapPrototypePixels frame)
    {
        if (server == null || player.PlayerUID != state.SourceUid || !CanPublish(player)) return;
        if (images.Accept(state, player.PlayerUID, frame, server.World.ElapsedMilliseconds))
        {
            // A distant source receives its echo as acknowledgement, but other distant players receive no image.
            var viewers = server.World.AllOnlinePlayers.OfType<IServerPlayer>()
                .Where(viewer => CanSeeImage(viewer) || viewer.PlayerUID == state.SourceUid && MapAllowed(viewer)).ToArray();
            if (viewers.Length > 0) network!.SendPacket(images.ForView(state)!, viewers);
        }
    }

    private bool MapAllowed(IServerPlayer player) => server != null &&
        (server.World.Config.GetBool("allowMap", true) || player.Privileges.Contains("allowMap"));

    private bool CanPublish(IServerPlayer player)
    {
        if (server == null || !TableCurrent || !TableUseAllowed(player) || !state.Active || !state.Awake || player.Entity.Pos.Dimension != 0 || !MapAllowed(player)) return false;
        var anchor = new BlockPos(state.X, state.Y, state.Z);
        return server.World.BlockAccessor.GetChunkAtBlockPos(anchor) != null &&
            server.World.BlockAccessor.GetBlock(anchor).Id != 0 && server.World.Claims.TryAccess(player, anchor, EnumBlockAccessFlags.Use);
    }

    private bool CanUse(IServerPlayer player)
    {
        if (server == null || !TableCurrent || !TableUseAllowed(player) || player.Entity.Pos.Dimension != 0) return false;
        if (!MapAllowed(player)) return false;
        var anchor = new BlockPos(state.X, state.Y, state.Z);
        if (server.World.BlockAccessor.GetChunkAtBlockPos(anchor) == null || server.World.BlockAccessor.GetBlock(anchor).Id == 0 ||
            !server.World.Claims.TryAccess(player, anchor, EnumBlockAccessFlags.Use)) return false;
        return VisibleHit(server.World, state, player.Entity.Pos.XYZ.AddCopy(player.Entity.LocalEyePos),
            player.Entity.Pos.GetViewVector(), out _, out _, tableOwner == null ? null : IgnoreTablePart);
    }

    internal static bool VisibleHit(IWorldAccessor world, MapPrototypeSnapshot view, Vec3d eye, Vec3f direction,
        out double u, out double v, System.Func<BlockPos, Block, bool>? ignore = null)
    {
        if (!MapPrototypeView.Hit(view, eye, new Vec3d(direction.X, direction.Y, direction.Z), out u, out v, out var hit)) return false;
        BlockSelection? block = null; EntitySelection? entity = null;
        world.RayTraceForSelection(eye, hit, ref block, ref entity, ignore == null ? null! : (position, candidate) => !ignore(position, candidate), _ => false);
        if (block != null)
        {
            Vec3d obstruction = block.Position.ToVec3d().Add(block.HitPosition);
            if (obstruction.SquareDistanceTo(eye) + .002 < hit.SquareDistanceTo(eye)) return false;
        }
        return true;
    }

    private TextCommandResult Place(TextCommandCallingArgs args)
    {
        var player = (IServerPlayer)args.Caller.Player;
        var anchor = player.CurrentBlockSelection?.Position;
        if (anchor == null || player.Entity.Pos.Dimension != 0 || server!.World.BlockAccessor.GetChunkAtBlockPos(anchor) == null)
            return TextCommandResult.Error(Lang.Get("gearwright:map-prototype-select-block"));
        if (!server.World.Claims.TryAccess(player, anchor, EnumBlockAccessFlags.Use))
            return TextCommandResult.Error(Lang.Get("gearwright:map-prototype-protected"));
        if (state.Revision == long.MaxValue) return TextCommandResult.Error("revision-limit");
        double dx = player.Entity.Pos.X - anchor.X - .5, dz = player.Entity.Pos.Z - anchor.Z - .5;
        int facing = Math.Abs(dx) > Math.Abs(dz) ? dx > 0 ? 1 : 3 : dz > 0 ? 2 : 0;
        state = new MapPrototypeSnapshot { Active = true, Awake = true, Session = Guid.NewGuid().ToString("N"), Revision = state.Revision + 1,
            X = anchor.X, Y = anchor.Y, Z = anchor.Z, Facing = facing,
            SourceUid = player.PlayerUID, SourceName = player.PlayerName, SourceGeneration = 1,
            CenterX = Math.Clamp(player.Entity.Pos.X, 0, server.WorldManager.MapSizeX - 1),
            CenterZ = Math.Clamp(player.Entity.Pos.Z, 0, server.WorldManager.MapSizeZ - 1) };
        activity.Touch(server.World.ElapsedMilliseconds);
        images.Clear(); images.Remember(state); network!.BroadcastPacket(state);
        return TextCommandResult.Success(Lang.Get("gearwright:map-prototype-placed"));
    }

    private TextCommandResult Remove(TextCommandCallingArgs _)
    {
        if (state.Revision == long.MaxValue) return TextCommandResult.Error("revision-limit");
        state = new MapPrototypeSnapshot { Session = Guid.NewGuid().ToString("N"), Revision = state.Revision + 1 };
        images.Clear(); network!.BroadcastPacket(state);
        return TextCommandResult.Success(Lang.Get("gearwright:map-prototype-removed"));
    }

    private TextCommandResult Status(TextCommandCallingArgs _) => TextCommandResult.Success(state.Active ?
        Lang.Get("gearwright:map-prototype-status", state.CenterX, state.CenterZ, state.Scale * 2, state.Revision, state.SourceName,
            Lang.Get(state.Awake ? "gearwright:map-prototype-awake" : "gearwright:map-prototype-asleep")) :
        Lang.Get("gearwright:map-prototype-inactive"));

    public override void Dispose()
    {
        client?.Dispose(); client = null;
        if (server != null)
        {
            server.Event.PlayerNowPlaying -= Join;
            server.Event.UnregisterGameTickListener(activityTick);
            server.Event.SaveGameLoaded -= LoadMarkers;
            server.Event.GameWorldSave -= SaveMarkers;
        }
        server = null; network = null; requests.Clear(); images.Clear();
    }
}
