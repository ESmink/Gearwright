using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

namespace Gearwright.Cartography;

/// <summary>Identify the warped generator cells underneath the native province-type map.
/// Adjacent cells may both be shields. The complete cell determines its center, independently of the strike.</summary>
internal sealed class WorldspikeProvinces
{
    private readonly ICoreServerAPI api;
    private readonly int scale = TerraGenConfig.geoProvMapScale;
    private readonly int strataScale = TerraGenConfig.rockStrataScale;
    private readonly int worldWidth, worldDepth, seaLevel;
    private readonly NormalizedSimplexNoise warpX, warpZ;
    private readonly SimplexNoise strataX, strataZ;
    private readonly ProvinceRandom random;
    private readonly GeologicProvinceVariant[] types;
    private readonly Layer[] layers;
    private readonly string? baseStone;
    private readonly Dictionary<(int X,int Z), WorldspikeTarget[]> cache = new();
    private sealed class ProvinceRandom(long seed) : NoiseBase(seed);
    private sealed record Layer(string Code, string NameKey, int Group, EnumStratumGenDir Direction,
        SimplexNoise Noise, double[] Thresholds)
    {
        internal float Thickness(int x, int z, float fx, float fz)
        {
            // Native map values are truncated to bytes before sampling between pixel centers.
            int Sample(int sx, int sz) => (int)Math.Clamp(Noise.Noise(sx,sz,Thresholds),0,255);
            return GameMath.BiLerp(Sample(x,z),Sample(x+1,z),Sample(x,z+1),Sample(x+1,z+1),fx,fz);
        }
    }

    internal WorldspikeProvinces(ICoreServerAPI api)
    {
        this.api = api;
        worldWidth = api.WorldManager.MapSizeX;
        worldDepth = api.WorldManager.MapSizeZ;
        seaLevel = api.World.SeaLevel;
        long seed = api.World.Seed + 8;
        warpX = NormalizedSimplexNoise.FromDefaultOctaves(4,.4f/(1.5f*scale),.9f,seed+2);
        warpZ = NormalizedSimplexNoise.FromDefaultOctaves(4,.4f/(1.5f*scale),.9f,seed+1231296);
        random = new(seed);
        double[] amplitudes={14,9,6,3}, frequencies={1/100d,1/50d,1/25d,1/12.5};
        strataX=new SimplexNoise(amplitudes,frequencies,api.World.SeaLevel+9876);
        strataZ=new SimplexNoise(amplitudes,frequencies,api.World.SeaLevel+9877);
        var assets = api.Assets;
        baseStone=assets.TryGet(new AssetLocation("game:worldgen/global.json"))?.ToObject<GlobalConfig>()?.defaultRockCode?.ToShortString();
        types = assets.TryGet(new AssetLocation("game:worldgen/geologicprovinces.json"))?
            .ToObject<GeologicProvinces>()?.Variants ?? Array.Empty<GeologicProvinceVariant>();
        int height = api.WorldManager.MapSizeY;
        foreach (var type in types) type.init(height);
        var config = assets.TryGet(new AssetLocation("game:worldgen/rockstrata.json"))?.ToObject<RockStrataConfig>();
        var result = new List<Layer>();
        if (config?.Variants != null)
        for (int i=0; i<config.Variants.Length; i++)
        {
            var v = config.Variants[i];
            v.Init(api.World);
            var block = api.World.GetBlock(v.BlockId);
            if (block?.Code == null || v.Amplitudes.Length == 0 ||
                v.Amplitudes.Length != v.Thresholds.Length || v.Amplitudes.Length != v.Frequencies.Length) continue;
            // MapLayerCustomPerlin constructs its SimplexNoise with this seed offset.
            var noise = new SimplexNoise(v.Amplitudes.Select(a => a*height).ToArray(),
                v.Frequencies.Select(f => f/TerraGenConfig.rockStrataOctaveScale).ToArray(), api.World.Seed+23423+i+12321);
            result.Add(new("stone/"+block.Code.ToShortString(), block.Code.Domain+":block-"+block.Code.Path,
                (int)v.RockGroup, v.GenDir, noise, v.Thresholds.Select(t => t*height).ToArray()));
        }
        layers = result.ToArray();
    }

    internal (int X,int Z) Cell(int mx, int mz) =>
        ((mx+(int)(1.5f*scale*warpX.Noise(mx,mz)))/scale, (mz+(int)(1.5f*scale*warpZ.Noise(mx,mz)))/scale);

    internal GeologicProvinceVariant Province((int X,int Z) cell)
    {
        random.InitPositionSeed(cell.X,cell.Z);
        int draw=random.NextInt(types.Sum(t=>t.Weight));
        return types.First(t=>(draw-=t.Weight)<=0);
    }

    internal readonly record struct Area(int MinX,int MinZ,int MaxX,int MaxZ);

    internal Area SearchArea(BlockPos source)
    {
        const int radius = WorldspikeSurvey.PredictionRadius;
        // The native displacement is nonnegative and strictly less than 1.5 cells.
        int offset = (int)Math.Ceiling(1.5*scale)-1;
        int Min(int position) => Math.Max(0,position-radius)/scale/scale;
        int Max(int position,int size) => (Math.Min(size-1,position+radius)/scale+offset)/scale;
        return new(Min(source.X),Min(source.Z),Max(source.X,worldWidth),Max(source.Z,worldDepth));
    }

    // Single worker only. This method uses captured dimensions and private seeded noise.
    // Neighboring provinces share footprint samples, so calculate the warp once per map pixel.
    internal WorldspikeTarget[] Predict(Area area,CancellationToken cancellation)
    {
        if (layers.Length==0 || types.Length==0) return Array.Empty<WorldspikeTarget>();
        var result = new List<WorldspikeTarget>();
        var missing = new Dictionary<(int X,int Z), List<(int X,int Z)>>();
        for (int z=area.MinZ; z<=area.MaxZ; z++)
        for (int x=area.MinX; x<=area.MaxX; x++)
        {
            if (cache.TryGetValue((x,z),out var sites)) result.AddRange(sites);
            else missing.Add((x,z),new());
        }
        if (missing.Count==0) return result.ToArray();
        int offset = (int)Math.Ceiling(1.5*scale);
        int minX = Math.Max(0,missing.Keys.Min(c=>c.X)*scale-offset);
        int minZ = Math.Max(0,missing.Keys.Min(c=>c.Z)*scale-offset);
        int endX = Math.Min((missing.Keys.Max(c=>c.X)+1)*scale,(worldWidth+scale-1)/scale);
        int endZ = Math.Min((missing.Keys.Max(c=>c.Z)+1)*scale,(worldDepth+scale-1)/scale);
        for (int z=minZ; z<endZ; z++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (int x=minX; x<endX; x++)
                if (missing.TryGetValue(Cell(x,z),out var points)) points.Add((x,z));
        }
        foreach (var (cell,points) in missing)
        {
            cancellation.ThrowIfCancellationRequested();
            var sites=Sites(cell,points,cancellation);
            if (cache.Count>=128) cache.Remove(cache.Keys.First());
            cache[cell]=sites;
            result.AddRange(sites);
        }
        return result.ToArray();
    }

    // Live terrain access stays on the server thread. Check only nearest eligible columns,
    // stopping as soon as each family has a verified or ungenerated site.
    internal void Find(BlockPos source, WorldspikeMarkerSpacing markers, WorldspikeTarget[] predictions,
        List<WorldspikeTarget> targets)
    {
        var foundStops=new HashSet<string>();
        foreach (var site in predictions.OrderBy(t=>WorldspikeSurvey.Distance(source,t.X,t.Z))
            .ThenBy(t=>t.Code,StringComparer.Ordinal).ThenBy(t=>t.Z).ThenBy(t=>t.X))
        {
            if (foundStops.Contains(site.Stop) || !WorldspikeSurvey.InRange(source,site) ||
                markers.Excludes(site.X,site.Z,WorldspikePins.SpacingGroup(site))) continue;
            var verified=ColumnHeight(site);
            if (verified == -1) continue;
            targets.Add(site with { Y=verified ?? site.Y });
            foundStops.Add(site.Stop);
        }
    }

    private WorldspikeTarget[] Sites((int X,int Z) cell,List<(int X,int Z)> points,CancellationToken cancellation)
    {
        if (points.Count == 0) return Array.Empty<WorldspikeTarget>();
        double cx=points.Average(p=>p.X), cz=points.Average(p=>p.Z);
        var province=Province(cell);
        var caps=province.RockStrataIndexed.Select(group=>group.ScaledMaxThickness).ToArray();
        var used = new int[caps.Length];
        var sites = new Dictionary<string,WorldspikeTarget>();
        var active=layers.Where(l=>caps[l.Group]>0).ToArray();
        var basement=layers.FirstOrDefault(l=>l.Code=="stone/"+baseStone);
        int possible=active.Select(l=>l.Code).Append(basement?.Code).Where(code=>code!=null).Distinct().Count();
        foreach (var p in points.OrderBy(p=>(p.X-cx)*(p.X-cx)+(p.Z-cz)*(p.Z-cz)))
        {
            cancellation.ThrowIfCancellationRequested();
            int x=Math.Min(p.X*scale+scale/2,worldWidth-1);
            int z=Math.Min(p.Z*scale+scale/2,worldDepth-1);
            float dx=(float)strataX.Noise(x,z), dz=(float)strataZ.Noise(x,z);
            float nx=(x%strataScale+dx)/strataScale-.5f, nz=(z%strataScale+dz)/strataScale-.5f;
            int mx=(int)Math.Floor(nx), mz=(int)Math.Floor(nz);
            float thicknessFactor=Math.Clamp((dx+dz)/30f,.9f,1.1f);
            int bottom=1,top=seaLevel;
            Array.Clear(used);
            foreach (var layer in active)
            {
                if (bottom>top) break;
                float budget=caps[layer.Group]*thicknessFactor-used[layer.Group];
                if (budget<2) continue;
                var thickness=Math.Min(budget,layer.Thickness(x/strataScale+mx,z/strataScale+mz,nx-mx,nz-mz));
                if (thickness<2) continue;
                int placed=Math.Min((int)Math.Ceiling(thickness),top-bottom+1);
                bool rises=layer.Direction==EnumStratumGenDir.BottomUp;
                int y=rises ? bottom+placed/2 : top-placed/2;
                if (placed>=4 && !sites.ContainsKey(layer.Code)) sites.Add(layer.Code,new(layer.Code,"stone",layer.NameKey,x,y,z));
                if (rises) bottom+=placed; else top-=placed;
                used[layer.Group]+=placed;
            }
            if (basement!=null && top-bottom>=3 && !sites.ContainsKey(basement.Code))
                sites.Add(basement.Code,new(basement.Code,"stone",basement.NameKey,x,(top+bottom)/2,z));
            if (sites.Count==possible) break;
        }
        return sites.Values.ToArray();
    }

    // Null denotes unobserved terrain. It retains the seeded prediction without loading a chunk.
    private int? ColumnHeight(WorldspikeTarget site)
    {
        const int size=GlobalConstants.ChunkSize;
        var world=api.WorldManager;
        int cx=site.X/size,cz=site.Z/size, index=site.Z%size*size+site.X%size;
        if (world.GetMapChunk(cx,cz)?.WorldGenTerrainHeightMap is not { } heights || index>=heights.Length) return null;
        if (api.World.GetBlock(new AssetLocation(site.Code["stone/".Length..])) is not { BlockId: > 0 } rock) return -1;
        int block=rock.BlockId;
        int top=heights[index];
        bool missing=false;
        for (int cy=top/size; cy>=0; cy--)
        {
            if (world.GetChunk(cx,cy,cz) is not { Disposed:false } chunk) { missing=true; continue; }
            chunk.Unpack_ReadOnly();
            var data=chunk.Data;
            data.TakeBulkReadLock();
            try
            {
                for (int y=Math.Min(top-cy*size,size-1); y>=0; y--)
                    if (data.GetBlockIdUnsafe(y*size*size+index)==block) return cy*size+y;
            }
            finally { data.ReleaseBulkReadLock(); }
        }
        return missing ? null : -1;
    }
}
