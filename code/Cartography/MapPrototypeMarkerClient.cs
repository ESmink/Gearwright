using System;
using System.Linq;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace Gearwright.Cartography;

internal sealed partial class MapPrototypeClient
{
    private MapMarkerSnapshot? markerData;
    private MapMarkerOverlay? markerOverlay;
    private MapSurfaceMarker[] surfaceMarkers = Array.Empty<MapSurfaceMarker>();
    private bool markerDirty = true, markerPending;
    private long markerSerial, markerSentAt = -1000, nextMarkerRefresh, nextMarkerScan;
    private int markerOperation;
    private string markerRequestedId = "", markerRequestedTitle = "";
    private int queuedMarkerOperation;
    private string queuedMarkerId = "";
    private string pressedMarker = "";
    private double dragDistance;

    internal void ReceiveMarkers(MapMarkerSnapshot packet)
    {
        if (IsDisposed || !packet.Valid) return;
        api.Event.EnqueueMainThreadTask(() => {
            if (IsDisposed || view == null || packet.Session != view.Session || !Allowed() ||
                !MapPrototypeActivity.Near(view, api.World.Player.Entity.Pos, RenderRange) ||
                markerData != null && packet.Revision < markerData.Revision) return;
            bool response = markerPending && packet.Ack == markerSerial;
            if (response) markerPending = false;
            if (!packet.Personal && markerData?.Personal == true)
            {
                var previous = markerData.Table.ToDictionary(m => m.Id);
                foreach (var marker in packet.Table)
                    marker.OnPersonalMap = previous.TryGetValue(marker.Id, out var before) && before.OnPersonalMap;
                packet.Personal = true; packet.Own = markerData.Own;
                var ids = packet.Table.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
                foreach (var marker in packet.Own) if (!ids.Contains(marker.TableId)) marker.TableId = "";
            }
            markerData = packet;
            RefreshSurfaceMarkers();
            if (response && markerOperation == 3 && packet.Status == "applied")
            {
                string title = packet.Table.FirstOrDefault(m => m.Id == markerRequestedId)?.Title ?? markerRequestedTitle;
                string message = Lang.Get("gearwright:cartography-copied", title).Replace("<", "&lt;").Replace(">", "&gt;");
                api.TriggerIngameError(this, "cartography-copied", "<font color=\"#ffffff\">" + message + "</font>");
            }
            if (response && markerOperation != 0 && packet.Status != "applied" && packet.Status != "unchanged")
                api.TriggerIngameError(this, "cartography-" + packet.Status, Lang.Get("gearwright:cartography-status-" + packet.Status));
        }, "gearwright-cartography-markers");
    }
    private void RefreshSurfaceMarkers()
    {
        var own = api.ModLoader.GetModSystem<WorldMapManager>()?.MapLayers?.OfType<WaypointMapLayer>().FirstOrDefault()?.ownWaypoints;
        var next = MapSurfaceMarker.Compose(api.World.Player.PlayerUID, own, markerData);
        if (surfaceMarkers == null || !MapSurfaceMarker.Same(surfaceMarkers, next)) { surfaceMarkers = next; markerDirty = true; }
    }
    private void RequestMarkers(int operation, string id)
    {
        if (IsDisposed || view?.Active != true || !channel.Connected || markerSerial == long.MaxValue) return;
        long now = api.World.ElapsedMilliseconds;
        if (markerPending || now - markerSentAt < 220)
        {
            if (operation != 0) { queuedMarkerOperation = operation; queuedMarkerId = id; }
            return;
        }
        var request = new MapMarkerRequest { Session = view.Session, Revision = markerData?.Revision ?? 0,
            Serial = ++markerSerial, Operation = operation, Id = id, Personal = true };
        markerRequestedId = id; markerRequestedTitle = markerData?.Table.FirstOrDefault(m => m.Id == id)?.Title ?? "";
        markerPending = true; markerOperation = operation; markerSentAt = now; nextMarkerRefresh = now + 2000;
        channel.SendPacket(request);
    }
    internal string MarkerHints()
    {
        if (IsDisposed) return "";
        return CanDisplay() && Aim(out double u, out double v) ?
            MapMarkerOverlay.Pick(displayed ?? view!, u, v, surfaceMarkers)?.Info.Title ?? "" : "";
    }
    private void TickMarkers(long now)
    {
        if (!CanDisplay())
        { ClearMarkers(); return; }
        if (markerPending && now - markerSentAt >= 2000) markerPending = false;
        if (now >= nextMarkerScan)
        {
            nextMarkerScan = now + 250; RefreshSurfaceMarkers();
        }
        // Native personal markers are already on this client. Ask only for authoritative associations while aimed.
        if (!Aim(out _, out _)) { queuedMarkerOperation = 0; queuedMarkerId = ""; return; }
        if (queuedMarkerOperation != 0 && !markerPending && now - markerSentAt >= 220)
        {
            int operation = queuedMarkerOperation; string id = queuedMarkerId;
            queuedMarkerOperation = 0; queuedMarkerId = ""; RequestMarkers(operation, id);
        }
        else if (now >= nextMarkerRefresh) RequestMarkers(0, "");
    }
    private void ClearMarkers()
    {
        markerData = null; surfaceMarkers = Array.Empty<MapSurfaceMarker>(); markerDirty = true; markerPending = false;
        pressedMarker = ""; nextMarkerRefresh = nextMarkerScan = 0;
        queuedMarkerOperation = 0; queuedMarkerId = "";
    }
}
