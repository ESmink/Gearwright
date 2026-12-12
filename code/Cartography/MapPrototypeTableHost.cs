using System;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Gearwright.Cartography;

public sealed partial class MapPrototypeSystem
{
    private BlockEntityCartographyTable? tableOwner;
    internal Action<int, MapMarkerInfo>? WaypointHandled;
    internal Rifts.RiftWorkshopSystem? Rifts;
    private bool ArmPowered => tableOwner == null || Rifts == null || Rifts.Source(tableOwner.Pos) != null;
    internal MapPrototypeSnapshot TableState => state.Copy();

    internal static MapPrototypeSystem CreateTable(ICoreServerAPI api, IServerNetworkChannel transport, BlockEntityCartographyTable owner)
    {
        var doc = owner.Document;
        return new MapPrototypeSystem { server = api, network = transport, tableOwner = owner, markerStore = doc.Markers,
            state = new MapPrototypeSnapshot { Session = Guid.NewGuid().ToString("N"), Active = true, Geometry = 1,
                X = owner.Pos.X, Y = owner.Pos.Y, Z = owner.Pos.Z, Facing = owner.Facing,
                CenterX = Math.Clamp(doc.CenterX, 0, api.WorldManager.MapSizeX - 1),
                CenterZ = Math.Clamp(doc.CenterZ, 0, api.WorldManager.MapSizeZ - 1), Scale = doc.Scale } };
    }
    internal void TableTick(float dt) => UpdateActivity(dt);
    internal void TableSync(IServerPlayer player) => Reply(player, 0, "snapshot");
    internal void TableRequest(IServerPlayer player, MapPrototypeRequest request) => Receive(player, request);
    internal void TablePixels(IServerPlayer player, MapPrototypePixels pixels) => ReceivePixels(player, pixels);
    internal void TableMarkers(IServerPlayer player, MapMarkerRequest request) => ReceiveMarkers(player, request);
    internal void TablePlacedSource(IServerPlayer player)
    {
        if (server == null || !MapAllowed(player) || !TableCurrent || tableOwner?.Document.CanWrite != true) return;
        state = state.Copy(); state.SourceUid = player.PlayerUID; state.SourceName = player.PlayerName;
        state.SourceGeneration = 1; state.Awake = true; state.Revision++;
        activity.Touch(server.World.ElapsedMilliseconds); images.Remember(state); network!.BroadcastPacket(state);
    }
    internal void TableClose()
    {
        state = state.Copy(); state.Active = state.Awake = false;
        if (state.Revision < long.MaxValue) state.Revision++;
        network?.BroadcastPacket(state);
        images.Clear(); requests.Clear(); markerRequests.Clear(); WaypointHandled = null;
        server = null; network = null; tableOwner = null;
    }
    private bool TableCurrent => tableOwner == null || server != null &&
        server.World.BlockAccessor.GetChunkAtBlockPos(tableOwner.Pos) != null &&
        ReferenceEquals(server.World.BlockAccessor.GetBlockEntity(tableOwner.Pos), tableOwner);
    private bool IgnoreTablePart(BlockPos position, Block block) => tableOwner != null && server != null &&
        BlockCartographyTable.IsOwnedPart(server.World.BlockAccessor, position, tableOwner.Pos);
    private bool TableUseAllowed(IServerPlayer player) => tableOwner == null || server != null &&
        CartographyTableGeometry.Cells(tableOwner.Facing).All(cell => server.World.Claims.TryAccess(player,
            tableOwner.Pos.AddCopy(cell), EnumBlockAccessFlags.Use));
    private bool CommitTableView(MapPrototypeSnapshot next)
    {
        if (tableOwner == null) return true;
        if (!tableOwner.Document.CanWrite || !TableCurrent) return false;
        if (next.CenterX == tableOwner.Document.CenterX && next.CenterZ == tableOwner.Document.CenterZ && next.Scale == tableOwner.Document.Scale) return true;
        return tableOwner.CommitView(next);
    }
    private void CommitMarkerBytes(byte[] bytes)
    {
        if (tableOwner == null) server!.WorldManager.SaveGame.StoreData(MapMarkerStore.StorageKey, bytes);
        else if (!tableOwner.CommitMarkers(bytes)) throw new InvalidOperationException("The table marker document is read-only or unloaded.");
    }
    private void NotifyWaypoint(int operation, MapMarkerInfo? marker)
    {
        if (marker == null || WaypointHandled == null) return;
        if (tableOwner != null) Rifts?.Source(tableOwner.Pos)?.Draw(tableOwner.Pos);
        try { WaypointHandled(operation, marker); }
        catch (Exception exception) { server?.Logger.Warning("[Gearwright] Cartography work notification failed: {0}", exception.Message); }
    }
}

public sealed partial class CartographyTableSystem
{
    internal void SelectPlacedSource(BlockEntityCartographyTable owner, IPlayer player)
    {
        if (player is IServerPlayer actor && servers.TryGetValue((owner.Pos.X, owner.Pos.Y, owner.Pos.Z), out var table) &&
            ReferenceEquals(table.Owner, owner)) table.Surface.TablePlacedSource(actor);
    }
    internal bool IsAimingSurface(IWorldAccessor world, IPlayer player, BlockEntityCartographyTable owner)
    {
        if (player.Entity?.Pos.Dimension != 0 || !ReferenceEquals(world.BlockAccessor.GetBlockEntity(owner.Pos), owner)) return false;
        var surface = new MapPrototypeSnapshot { Geometry = 1, X = owner.Pos.X, Y = owner.Pos.Y, Z = owner.Pos.Z, Facing = owner.Facing };
        return MapPrototypeSystem.VisibleHit(world, surface, player.Entity.Pos.XYZ.AddCopy(player.Entity.LocalEyePos),
            player.Entity.Pos.GetViewVector(), out _, out _, (pos, _) => BlockCartographyTable.IsOwnedPart(world.BlockAccessor, pos, owner.Pos));
    }
}
