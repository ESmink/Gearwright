using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Gearwright.Cartography;

/// <summary>Records thickness peaks of natural deposits while their generated terrain is still pristine.</summary>
internal sealed class WorldspikeFormations(ICoreServerAPI api) : IDisposable
{
    internal const string Key = "gearwright:worldspike-formations";
    internal sealed record Peak(string Rock, int X, int Y, int Z, int Thickness);
    private sealed record Column(int SchemaVersion, Peak[] Peaks);
    private readonly ConditionalWeakTable<IMapChunk, Column> readCache = new();
    private const int Step = 4, Size = GlobalConstants.ChunkSize, Grid = Size / Step;
    private Dictionary<int,string> rocks = new();
    private readonly Dictionary<(int X,int Z),IMapChunk> loadedDeposits = new();

    internal void Start()
    {
        api.Event.ChunkColumnLoaded += ColumnLoaded;
        api.Event.ChunkColumnUnloaded += ColumnUnloaded;
        api.Event.InitWorldGenerator(() =>
        {
            var materials = new Dictionary<int,string>();
            foreach (var pair in WorldspikeDial.StoneGroups)
            {
                string blockCode = pair.Key["stone/".Length..];
                if (pair.Value != "special" && blockCode is not ("rock-scoria" or "rock-tuff")) continue;
                if (api.World.GetBlock(new AssetLocation(blockCode)) is { BlockId: > 0 } block)
                    materials[block.BlockId] = blockCode;
            }
            rocks = materials;
        }, "standard");
        api.Event.ChunkColumnGeneration(request => Record(request.Chunks), EnumWorldGenPass.PreDone, "standard");
    }

    internal void Record(IServerChunk[] chunks)
    {
        if (chunks.Length == 0 || chunks[0]?.MapChunk is not { } map || rocks.Count == 0) return;
        // The survey never replaces an existing document, including unknown future versions.
        if (map.GetModdata(Key) != null) return;
        var peaks = Measure(chunks, rocks);
        if (peaks.Length == 0) return;
        map.SetModdata(Key, System.Text.Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new Column(1, peaks))));
        map.MarkDirty();
    }

    internal static Peak[] Measure(IServerChunk[] chunks, Dictionary<int,string> rocks)
    {
        var layers = new Dictionary<int,(int[] Height, int[] Y)>();
        var palette = new List<int>();
        // Count vertical runs at each survey point. Adjacent vertical chunks share the running length.
        var previous = new int[Grid*Grid];
        var lengths = new int[Grid*Grid];
        for (int cy=0; cy<chunks.Length; cy++)
        {
            var chunk = chunks[cy];
            if (chunk == null || chunk.Disposed)
            {
                Array.Clear(previous);
                continue;
            }
            // False also means it was already unpacked, as is usual during world generation.
            chunk.Unpack_ReadOnly();
            var data = chunk.Data;
            palette.Clear();
            data?.FuzzyListBlockIds(palette);
            if (data == null || !palette.Any(rocks.ContainsKey))
            {
                Array.Clear(previous);
                continue;
            }
            data.TakeBulkReadLock();
            try
            {
                for (int z = 0; z < Grid; z++)
                for (int x = 0; x < Grid; x++)
                {
                    int cell = z*Grid+x;
                    int local = (z*Step+Step/2)*Size+x*Step+Step/2;
                    for (int y = 0; y < Size; y++, local += Size*Size)
                    {
                        int id = data.GetBlockIdUnsafe(local);
                        int length = previous[cell] == id ? lengths[cell]+1 : 1;
                        lengths[cell] = length;
                        previous[cell] = id;
                        if (!rocks.ContainsKey(id)) continue;
                        if (!layers.TryGetValue(id, out var layer))
                            layers[id] = layer = (new int[Grid*Grid], new int[Grid*Grid]);
                        if (length <= layer.Height[cell]) continue;
                        layer.Height[cell] = length;
                        layer.Y[cell] = cy*Size+y-length/2;
                    }
                }
            }
            finally { data.ReleaseBulkReadLock(); }
        }
        var peaks=new List<Peak>();
        foreach (var (id, layer) in layers)
        for (int z=1; z<Grid-1; z++)
        for (int x=1; x<Grid-1; x++)
        {
            int cell=z*Grid+x;
            if (WorldspikeSurvey.IsPeak(layer.Height,Grid,x,z,minimum:1))
                peaks.Add(new(rocks[id], x*Step+Step/2, layer.Y[cell],z*Step+Step/2,layer.Height[cell]));
        }
        return peaks.ToArray();
    }

    private Column Read(byte[] bytes, int cx, int cz)
    {
        try
        {
            if (bytes.Length > 128*1024) throw new JsonException("Size exceeds the column limit");
            var column = JsonConvert.DeserializeObject<Column>(System.Text.Encoding.UTF8.GetString(bytes));
            if (column is not { SchemaVersion: 1, Peaks: not null } || column.Peaks.Length > 9*Grid*Grid ||
                column.Peaks.Any(p => p == null || string.IsNullOrEmpty(p.Rock) || p.Rock.Length > 96 ||
                    p.X is < 0 or >= Size || p.Z is < 0 or >= Size || p.Y < 0 || p.Y >= api.WorldManager.MapSizeY ||
                    p.Thickness <= 0 || p.Thickness > api.WorldManager.MapSizeY))
                throw new JsonException("Unsupported schema or invalid formation");
            return column;
        }
        catch (JsonException error)
        {
            api.Logger.Error("[Gearwright] Worldspike formation data for column {0},{1} is read-only: {2}",cx,cz,error.Message);
            return new(0,Array.Empty<Peak>());
        }
    }

    internal void ColumnLoaded(Vec2i pos,IWorldChunk[] chunks)
    {
        if (chunks.FirstOrDefault()?.MapChunk is { } map && map.GetModdata(Key) != null)
            loadedDeposits[(pos.X,pos.Y)]=map;
    }

    internal void ColumnUnloaded(Vec3i pos) => loadedDeposits.Remove((pos.X,pos.Z));

    public void Dispose()
    {
        api.Event.ChunkColumnLoaded -= ColumnLoaded;
        api.Event.ChunkColumnUnloaded -= ColumnUnloaded;
        loadedDeposits.Clear();
    }

    internal void Find(BlockPos source, WorldspikeMarkerSpacing markers, List<WorldspikeTarget> targets)
    {
        // Existing saves can have local formation records in map chunks whose block columns are unloaded.
        const int local = WorldspikeSurvey.Radius;
        var world = api.WorldManager;
        int minX = Math.Max(0, source.X-local)/Size, maxX = Math.Min(world.MapSizeX-1, source.X+local)/Size;
        int minZ = Math.Max(0, source.Z-local)/Size, maxZ = Math.Min(world.MapSizeZ-1, source.Z+local)/Size;
        for (int cz=minZ; cz<=maxZ; cz++)
        for (int cx=minX; cx<=maxX; cx++)
            if (world.GetMapChunk(cx,cz) is { } map) AddSites(cx,cz,map);

        foreach (var ((cx,cz),map) in loadedDeposits)
        {
            if (cx>=minX && cx<=maxX && cz>=minZ && cz<=maxZ) continue;
            if (Math.Abs(cx*Size-source.X)>WorldspikeSurvey.PredictionRadius+Size ||
                Math.Abs(cz*Size-source.Z)>WorldspikeSurvey.PredictionRadius+Size) continue;
            AddSites(cx,cz,map);
        }

        void AddSites(int cx,int cz,IMapChunk map)
        {
            if (!readCache.TryGetValue(map,out var column))
            {
                if (map.GetModdata(Key) is not { } bytes) return;
                column=readCache.GetValue(map,_=>Read(bytes,cx,cz));
            }
            foreach (var peak in column.Peaks)
            {
                int x=cx*Size+peak.X,z=cz*Size+peak.Z;
                var target=new WorldspikeTarget("stone/"+peak.Rock,"stone","game:block-"+peak.Rock,x,peak.Y,z);
                if (WorldspikeSurvey.InRange(source,target) && !markers.Excludes(x,z,WorldspikePins.SpacingGroup(target)))
                    targets.Add(target);
            }
        }
    }
}
