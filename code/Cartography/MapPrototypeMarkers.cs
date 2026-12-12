using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Gearwright.Cartography;

public sealed partial class MapPrototypeSystem
{
    private MapMarkerStore? markerStore;
    private readonly Dictionary<string, long> markerRequests = new();
    private WaypointMapLayer? NativeMarkers => server?.ModLoader?.GetModSystem<WorldMapManager>()?
        .MapLayers.OfType<WaypointMapLayer>().FirstOrDefault();

    private void LoadMarkers()
    {
        markerStore = MapMarkerStore.Load(server!.WorldManager.SaveGame.GetData(MapMarkerStore.StorageKey));
        if (!markerStore.CanWrite) server.Logger.Error("[Gearwright] {0}", markerStore.Notice);
    }
    private void SaveMarkers()
    {
        if (markerStore?.CanWrite == true)
            server!.WorldManager.SaveGame.StoreData(MapMarkerStore.StorageKey, markerStore.Serialize());
    }
    private void SendMarkers(IServerPlayer player, bool personal, long ack, string status)
    {
        if (server == null || network == null || markerStore == null) return;
        bool readable = CanSeeImage(player) || personal && CanUse(player);
        var table = readable ? markerStore.All : Array.Empty<MapMarkerInfo>();
        var own = Array.Empty<MapMarkerInfo>();
        if (personal && readable)
        {
            var links = markerStore.Links(player.PlayerUID);
            own = (NativeMarkers?.Waypoints ?? new List<Waypoint>()).Where(w => w != null && !w.Temporary &&
                w.OwningPlayerUid == player.PlayerUID).Select(MapMarkerInfo.From).Where(m => m.Valid)
                .Take(2048).Select(m => { m.TableId = links.GetValueOrDefault(m.Id, ""); m.Text = ""; return m; }).ToArray();
            var held = own.Where(m => m.TableId != "").Select(m => m.TableId).ToHashSet(StringComparer.Ordinal);
            foreach (var info in table) info.OnPersonalMap = held.Contains(info.Id);
        }
        network.SendPacket(new MapMarkerSnapshot { Session = state.Session, Revision = markerStore.Revision,
            Ack = ack, Status = markerStore.CanWrite ? status : "read-only", CanWrite = readable && markerStore.CanWrite,
            Personal = personal, Table = table, Own = own }, player);
    }
    private void ReceiveMarkers(IServerPlayer player, MapMarkerRequest input)
    {
        if (server == null || !input.Valid || markerStore == null) return;
        long now = server.World.ElapsedMilliseconds;
        if (markerRequests.TryGetValue(player.PlayerUID, out long previous) && now - previous < 200) return;
        if (markerRequests.Count >= 256 && !markerRequests.ContainsKey(player.PlayerUID))
            markerRequests.Remove(markerRequests.MinBy(entry => entry.Value).Key);
        markerRequests[player.PlayerUID] = now;
        bool interacting = input.Personal || input.Operation != 0;
        if (input.Session != state.Session || !state.Active || (interacting ? !CanUse(player) : !CanSeeImage(player)))
        { SendMarkers(player, false, input.Serial, "unavailable"); return; }
        if (input.Operation == 0) { SendMarkers(player, input.Personal, input.Serial, "snapshot"); return; }
        if (!markerStore.CanWrite) { SendMarkers(player, true, input.Serial, "read-only"); return; }
        if (!ArmPowered) { SendMarkers(player, true, input.Serial, "no-rift"); return; }
        if (input.Revision != markerStore.Revision) { SendMarkers(player, true, input.Serial, "stale"); return; }
        var layer = NativeMarkers;
        if (layer == null) { SendMarkers(player, true, input.Serial, "native-unavailable"); return; }
        string result;
        bool changed = false;
        MapMarkerInfo? handled = input.Operation == 1 ? null : markerStore.All.FirstOrDefault(m => m.Id == input.Id);
        if (input.Operation == 3)
        {
            result = markerStore.PrepareCopy(input.Id, player.PlayerUID, layer.Waypoints, out var copy);
            if (copy?.Position is { } pos && (pos.X >= server.WorldManager.MapSizeX || pos.Z >= server.WorldManager.MapSizeZ ||
                pos.Y >= server.World.BlockAccessor.MapSizeY)) result = "invalid-marker";
            if (result == "applied" && copy != null)
            {
                try { layer.AddWaypoint(copy, player); }
                catch (Exception exception)
                {
                    // AddWaypoint adds before sending. Roll back only this new object if its notification failed.
                    layer.Waypoints.Remove(copy); result = "write-failed";
                    server.Logger.Error("[Gearwright] Native cartography copy failed: {0}", exception.Message);
                }
            }
        }
        else
        {
            var next = markerStore.Clone();
            if (input.Operation == 1)
            {
                var original = layer.Waypoints.FirstOrDefault(w => w != null && w.OwningPlayerUid == player.PlayerUID &&
                    !w.Temporary && w.Guid == input.Id);
                result = original == null ? "missing" : next.Add(player.PlayerUID, original);
                if (original != null) handled = MapMarkerInfo.From(original);
                if (original?.Position is { } position && (position.X >= server.WorldManager.MapSizeX ||
                    position.Z >= server.WorldManager.MapSizeZ || position.Y >= server.World.BlockAccessor.MapSizeY)) result = "invalid-marker";
            }
            else result = next.Remove(input.Id);
            if (result == "applied")
            {
                try
                {
                    // Commit the independent shared copy before acknowledging or broadcasting it.
                    CommitMarkerBytes(next.Serialize());
                    markerStore = next; changed = true;
                }
                catch (Exception exception)
                {
                    result = "write-failed";
                    server.Logger.Error("[Gearwright] Cartography marker commit failed: {0}", exception.Message);
                }
            }
        }
        if (result == "applied") NotifyWaypoint(input.Operation, handled);
        SendMarkers(player, true, input.Serial, result);
        if (changed)
            foreach (var viewer in server.World.AllOnlinePlayers.OfType<IServerPlayer>())
                if (viewer.PlayerUID != player.PlayerUID && CanSeeImage(viewer)) SendMarkers(viewer, false, 0, "snapshot");
    }
}
