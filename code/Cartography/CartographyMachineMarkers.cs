using System;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Gearwright.Cartography;

public sealed partial class CartographyTableSystem
{
    internal const int SurveyorRange = 16;

    internal MapPrototypeSystem? SurveyorTable(BlockPos source, IServerPlayer player, BlockPos? destination = null)
    {
        if (server == null) return null;
        double Distance(BlockPos position) => position.ToVec3d().SquareDistanceTo(source.ToVec3d());
        var table = servers.Values.Where(entry => {
            var pos = entry.Owner.Pos;
            return (destination == null || destination.Equals(pos)) && Distance(pos) <= SurveyorRange * SurveyorRange &&
                server.World.BlockAccessor.GetChunkAtBlockPos(pos) != null &&
                ReferenceEquals(server.World.BlockAccessor.GetBlockEntity(pos), entry.Owner) &&
                CartographyTableGeometry.Cells(entry.Owner.Facing).All(cell =>
                    server.World.Claims.TryAccess(player, pos.AddCopy(cell), EnumBlockAccessFlags.Use));
        }).OrderBy(entry => Distance(entry.Owner.Pos))
            .ThenBy(entry => entry.Owner.Pos.X).ThenBy(entry => entry.Owner.Pos.Y).ThenBy(entry => entry.Owner.Pos.Z).FirstOrDefault();
        return table?.Surface;
    }

}

public sealed partial class MapPrototypeSystem
{
    internal BlockPos SurveyorDestination => tableOwner!.Pos.Copy();
    internal MapMarkerInfo[] SurveyorMarkersFor(IServerPlayer actor)
    {
        var shared = markerStore?.All ?? Array.Empty<MapMarkerInfo>();
        if (NativeMarkers?.Waypoints is not { } waypoints) return shared;
        var groups = actor.ServerData?.PlayerGroupMemberships;
        return shared.Concat(waypoints.Where(w => w?.Position != null && !w.Temporary &&
            (w.OwningPlayerUid == actor.PlayerUID || groups?.ContainsKey(w.OwningPlayerGroupId) == true))
            .Select(MapMarkerInfo.From)).ToArray();
    }

    internal string SurveyorCanDeliver(IServerPlayer actor)
    {
        if (server == null || tableOwner == null || !TableCurrent || !MapAllowed(actor) || !TableUseAllowed(actor)) return "unavailable";
        if (markerStore?.CanWrite != true || !tableOwner.Document.CanWrite) return "read-only";
        if (!ArmPowered) return "no-rift";
        return markerStore.All.Length >= MapMarkerStore.Capacity ? "marker-limit" : "applied";
    }

    internal string TableMachineMarker(IServerPlayer actor, string producer, MapMarkerInfo marker)
    {
        if (server == null || tableOwner == null || !TableCurrent || !MapAllowed(actor) || !TableUseAllowed(actor)) return "unavailable";
        if (markerStore?.CanWrite != true || !tableOwner.Document.CanWrite) return "read-only";
        if (!marker.Valid || marker.X >= server.WorldManager.MapSizeX || marker.Z >= server.WorldManager.MapSizeZ ||
            marker.Y >= server.World.BlockAccessor.MapSizeY) return "invalid-marker";
        if (markerStore.Link(producer, marker.Id) != "") return "unchanged";
        if (!ArmPowered) return "no-rift";
        var spacing = new WorldspikeMarkerSpacing(SurveyorMarkersFor(actor));
        if (spacing.Excludes(marker.X,marker.Z,WorldspikePins.SpacingGroup(marker))) return "already-marked";
        var next = markerStore.Clone();
        string result = next.Add(producer, marker.PersonalCopy(producer, marker.Id));
        if (result != "applied") return result;
        var view = state.Copy();
        var target = MapMarkerOverlay.Position(view, marker);
        // Machine delivery alone may recenter; manual marker actions retain their view.
        bool recenter = target.U < 0 || target.U > 1 || target.V < 0 || target.V > 1;
        bool changed = recenter || !view.Awake;
        if (changed && view.Revision == long.MaxValue) return "revision-limit";
        if (recenter) { view.CenterX = marker.X; view.CenterZ = marker.Z; }
        if (changed) { view.Awake = true; view.Revision++; }
        try
        {
            // Commit the pin and any recentering as one schema-preserving document update.
            if (!tableOwner.CommitMachineMarker(next.Serialize(), view)) return "read-only";
        }
        catch (Exception exception)
        {
            server.Logger.Error("[Gearwright] Machine marker commit failed: {0}", exception.Message);
            return "write-failed";
        }
        markerStore = next; state = view;
        activity.Touch(server.World.ElapsedMilliseconds);
        if (changed) { images.Remember(state); network!.BroadcastPacket(state); }
        foreach (var viewer in server.World.AllOnlinePlayers.OfType<IServerPlayer>())
            if (CanSeeImage(viewer)) SendMarkers(viewer, false, 0, "snapshot");
        NotifyWaypoint(1, next.All.First(value => value.Id == next.Link(producer, marker.Id)));
        return "applied";
    }
}
