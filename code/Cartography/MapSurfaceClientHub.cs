using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Vintagestory.API.Client;
using Vintagestory.GameContent;

namespace Gearwright.Cartography;

/// <summary>One native tile observer per world, and one nearest/captured surface for mouse input.</summary>
internal sealed class MapSurfaceClientHub : IDisposable
{
    private static readonly ConditionalWeakTable<ICoreClientAPI, MapSurfaceClientHub> Hubs = new();
    private readonly ICoreClientAPI api;
    private readonly HashSet<MapPrototypeClient> clients = new();
    private readonly long tick;
    private bool disposed;
    internal readonly MapTerrainCapture Capture = new();
    private long pickedAt = long.MinValue;
    private MapPrototypeClient? picked;
    private MapSurfaceClientHub(ICoreClientAPI api)
    {
        this.api = api; api.Event.LeaveWorld += Dispose;
        tick = api.Event.RegisterGameTickListener(Bind, 50);
    }
    internal static MapSurfaceClientHub Get(ICoreClientAPI api) => Hubs.GetValue(api, key => new MapSurfaceClientHub(key));
    internal void Add(MapPrototypeClient client) { clients.Add(client); pickedAt = long.MinValue; }
    internal void Remove(MapPrototypeClient client)
    {
        clients.Remove(client); pickedAt = long.MinValue;
        if (clients.Count == 0) Dispose();
    }
    private void Bind(float dt)
    {
        if (disposed) return;
        var manager = api.ModLoader.GetModSystem<WorldMapManager>();
        Capture.Bind(api.World.Player?.Entity != null && manager?.mapAllowedClient() == true
            ? manager.MapLayers.OfType<ChunkMapLayer>().FirstOrDefault() : null);
    }
    internal bool Selected(MapPrototypeClient client)
    {
        long now = api.World.ElapsedMilliseconds;
        if (now != pickedAt)
        {
            pickedAt = now; picked = null; double nearest = double.MaxValue;
            foreach (var candidate in clients)
            {
                if (!candidate.RawAim(out _, out _, out double distance)) continue;
                if (candidate.IsDragging) { picked = candidate; break; }
                if (distance < nearest) { picked = candidate; nearest = distance; }
            }
        }
        return ReferenceEquals(picked, client);
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true; Hubs.Remove(api); api.Event.LeaveWorld -= Dispose; api.Event.UnregisterGameTickListener(tick);
        foreach (var client in clients.ToArray()) client.Dispose();
        clients.Clear(); Capture.Dispose();
    }
}
