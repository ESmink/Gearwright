using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

namespace Gearwright.Cartography;

internal sealed record WorldspikeTarget(string Code, string Group, string NameKey, int X, int Y, int Z)
{
    internal string Stop => WorldspikeDial.StopFor(Code);
}

/// <summary>Reads the same seed-driven rock thickness layer used by standard terrain generation.</summary>
internal sealed class WorldspikeSurvey(ICoreServerAPI api, WorldspikeFormations? formations = null,
    WorldspikeTraderIndex? traders = null) : IDisposable
{
    internal const int Radius = 1536;
    internal const int PredictionRadius = 10_000;
    internal const int MerchantRadius = 10_000;
    internal const int MarkerClearance = 10;
    private WorldspikeProvinces? provinces;
    private readonly WorldspikeClay clay = new(api);
    private readonly WorldspikeStructures sites = new(api);
    private readonly CancellationTokenSource shutdown = new();
    private readonly Dictionary<WorldspikeProvinces.Area,WorldspikeTarget[]> forecasts = new();
    private WorldspikeProvinces.Area runningArea;
    private Task<WorldspikeTarget[]>? running;
    private long retryAfter;

    internal static bool IsOrdinary(string stop) => stop is "sedimentary" or "metamorphic" or "igneous";
    internal static int RangeFor(string stop) => stop=="merchants" ? MerchantRadius :
        IsOrdinary(stop) ? PredictionRadius : Radius;
    internal static bool InRange(BlockPos source,WorldspikeTarget target)
    {
        int radius=RangeFor(target.Stop);
        return Distance(source,target.X,target.Z) <= (long)radius*radius;
    }

    // Called only by the server thread. Share a single worker and retain overlapping forecasts.
    internal bool TryPredictions(BlockPos source,out WorldspikeTarget[] predictions)
    {
        predictions=Array.Empty<WorldspikeTarget>();
        if (api.WorldManager.SaveGame.WorldType != "standard") return true;
        var geometry=provinces ??= new WorldspikeProvinces(api);
        var area=geometry.SearchArea(source);
        if (running?.IsCompleted == true)
        {
            if (running.IsCompletedSuccessfully)
            {
                if (forecasts.Count>=16) forecasts.Remove(forecasts.Keys.First());
                forecasts[runningArea]=running.Result;
            }
            else if (running.Exception is { } failure)
            {
                api.Logger.Error("[Gearwright] Worldspike province prediction failed: {0}",failure.GetBaseException());
                retryAfter=api.World.ElapsedMilliseconds+30_000;
            }
            running=null;
        }
        if (forecasts.TryGetValue(area,out var cached)) { predictions=cached; return true; }
        if (running==null && api.World.ElapsedMilliseconds>=retryAfter)
        {
            runningArea=area;
            var token=shutdown.Token;
            running=Task.Run(()=>geometry.Predict(area,token),token);
        }
        return false;
    }

    internal WorldspikeTarget[] FindKnownSites(BlockPos source, WorldspikeMarkerSpacing markers)
    {
        var targets = new List<WorldspikeTarget>();
        if (api.WorldManager.SaveGame.WorldType == "standard")
        {
            clay.Find(source, markers, targets);
            formations?.Find(source, markers, targets);
            FindHalite(source, markers, targets);
        }
        FindStructures(source, markers, targets);
        traders?.Find(source,markers,targets);
        return NearestPerStop(source, targets);
    }

    internal WorldspikeTarget[] WithPredictions(BlockPos source, WorldspikeMarkerSpacing markers,
        WorldspikeTarget[] knownSites, WorldspikeTarget[] predictions)
    {
        if (predictions.Length == 0) return knownSites;
        var candidates = new List<WorldspikeTarget>(knownSites);
        provinces?.Find(source, markers, predictions, candidates);
        return NearestPerStop(source, candidates);
    }

    public void Dispose()
    {
        shutdown.Cancel();
        shutdown.Dispose();
        formations?.Dispose();
        traders?.Dispose();
    }

    internal static WorldspikeTarget[] NearestPerStop(BlockPos source, IEnumerable<WorldspikeTarget> targets) =>
        targets.Where(target => WorldspikeDial.HasStop(target.Stop)).GroupBy(target => target.Stop)
            .Select(group => group.OrderBy(t => Distance(source, t.X, t.Z)).ThenBy(t => t.Code, StringComparer.Ordinal)
                .ThenBy(t => t.Z).ThenBy(t => t.X).First())
            .OrderBy(t => WorldspikeDial.Index(t.Stop)).ToArray();


    internal static bool IsPeak(int[] field, int width, int x, int z, int minimum = 4)
    {
        int index = z * width + x;
        int thickness = field[index];
        if (thickness < minimum) return false;
        bool descending = false;
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            int neighbor = index + dz * width + dx;
            if (neighbor == index) continue;
            if (field[neighbor] > thickness || field[neighbor] == thickness && neighbor < index) return false;
            descending |= field[neighbor] < thickness;
        }
        return descending;
    }

    private void FindStructures(BlockPos source, WorldspikeMarkerSpacing markers, List<WorldspikeTarget> targets)
    {
        int regionSize = api.WorldManager.RegionSize;
        if (regionSize <= 0) return;
        var candidates = new List<(long Distance,string Group,GeneratedStructure Site)>();
        int maxX = Math.Min(api.WorldManager.MapSizeX - 1, source.X + MerchantRadius) / regionSize;
        int maxZ = Math.Min(api.WorldManager.MapSizeZ - 1, source.Z + MerchantRadius) / regionSize;
        for (int rz = Math.Max(0, source.Z - MerchantRadius) / regionSize; rz <= maxZ; rz++)
        for (int rx = Math.Max(0, source.X - MerchantRadius) / regionSize; rx <= maxX; rx++)
        {
            var structures = api.WorldManager.GetMapRegion(rx, rz)?.GeneratedStructures;
            if (structures == null) continue;
            GeneratedStructure[] entries;
            lock (structures) entries = structures.ToArray();
            foreach (var structure in entries)
            {
                string? group = StructureGroup(structure.Group, structure.Code);
                if (group == null || structure.Location == null) continue;
                var center = structure.Location.Center;
                long distance = Distance(source, center.X, center.Z);
                int radius=RangeFor(group);
                if (distance <= (long)radius*radius && !markers.Excludes(center.X,center.Z,null))
                    candidates.Add((distance,group,structure));
            }
        }
        foreach (var group in candidates.GroupBy(c=>c.Group))
        foreach (var candidate in group.OrderBy(c=>c.Distance)
            .ThenBy(c=>c.Site.Location.Center.Z).ThenBy(c=>c.Site.Location.Center.X))
        {
            if (sites.Verify(candidate.Site,candidate.Group) is not { } target) continue;
            targets.Add(target);
            break;
        }
    }

    private void FindHalite(BlockPos source, WorldspikeMarkerSpacing markers, List<WorldspikeTarget> targets)
    {
        // Salt domes have their own vanilla ore-density map, including in pre-existing worlds.
        int size = api.WorldManager.RegionSize;
        if (size <= 0) return;
        for (int rz = Math.Max(0, (source.Z-Radius)/size); rz <= Math.Min(api.WorldManager.MapSizeZ-1,source.Z+Radius)/size; rz++)
        for (int rx = Math.Max(0, (source.X-Radius)/size); rx <= Math.Min(api.WorldManager.MapSizeX-1,source.X+Radius)/size; rx++)
        {
            var maps = api.WorldManager.GetMapRegion(rx,rz)?.OreMaps;
            if (maps == null || !maps.TryGetValue("halite", out var map) || map.InnerSize is < 3 or > 256 ||
                map.Data == null || map.Size is < 3 or > 260 || map.Data.Length != map.Size*map.Size) continue;
            var values = Array.ConvertAll(map.Data, value => value & 255);
            for (int z=0; z<map.InnerSize; z++)
            for (int x=0; x<map.InnerSize; x++)
            {
                int i=x+map.TopLeftPadding,j=z+map.TopLeftPadding;
                if (i < 1 || j < 1 || i+1 >= map.Size || j+1 >= map.Size || !IsPeak(values,map.Size,i,j)) continue;
                int wx=rx*size+x*size/map.InnerSize,wz=rz*size+z*size/map.InnerSize;
                if (Distance(source,wx,wz) > Radius*Radius || markers.Excludes(wx,wz,"stone/rock-halite")) continue;
                targets.Add(new("stone/rock-halite","stone","game:block-rock-halite",wx,SurfaceY(wx,wz),wz));
            }
        }
    }

    internal static string? StructureGroup(string? group, string? code)
    {
        static bool Contains(string? value, string token) => value?.Contains(token, StringComparison.OrdinalIgnoreCase) == true;
        if (Contains(group, "trader") || Contains(group, "merchant") || Contains(code, "/trader")) return "merchants";
        if (Contains(group, "ruin") || Contains(code, "ruin")) return "ruins";
        return null;
    }

    internal static long Distance(BlockPos source, int x, int z)
    {
        long dx = x - (long)source.X, dz = z - (long)source.Z;
        return dx * dx + dz * dz;
    }

    private int SurfaceY(int x, int z)
    {
        int size = GlobalConstants.ChunkSize;
        var heights = api.WorldManager.GetMapChunk(x / size, z / size)?.WorldGenTerrainHeightMap;
        int index = (z % size) * size + x % size;
        int y = heights != null && heights.Length > index ? heights[index] : api.World.SeaLevel;
        return Math.Clamp(y, 1, api.WorldManager.MapSizeY - 1);
    }
}
