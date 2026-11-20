using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Gearwright.Cartography;

internal sealed class WorldspikeClay(ICoreServerAPI api)
{
    private const int Size=GlobalConstants.ChunkSize;
    private Dictionary<int,string>? materials;
    private static readonly (int X,int Z)[] Neighbors = { (-1,0),(1,0),(0,-1),(0,1) };

    internal void Find(BlockPos source, WorldspikeMarkerSpacing markers, List<WorldspikeTarget> targets)
    {
        materials ??= (api.World.SearchBlocks(new AssetLocation("game:rawclay-*-*")) ?? Array.Empty<Block>())
            .Where(b => b.Code.Path.Split('-') is [_, "red" or "blue" or "fire", _])
            .ToDictionary(b=>b.BlockId,b=>b.Code.Path.Split('-')[1]);
        if (materials.Count==0) return;
        const int radius=WorldspikeSurvey.Radius;
        var samples=new Dictionary<(int X,int Z),(string Clay,int Y)>();
        var palette=new List<int>();
        var world=api.WorldManager;
        for (int cz=Math.Max(0,source.Z-radius)/Size; cz<=Math.Min(world.MapSizeZ-1,source.Z+radius)/Size; cz++)
        for (int cx=Math.Max(0,source.X-radius)/Size; cx<=Math.Min(world.MapSizeX-1,source.X+radius)/Size; cx++)
        {
            if (world.GetMapChunk(cx,cz)?.WorldGenTerrainHeightMap is not { Length: Size*Size } heights) continue;
            int min=heights.Min(),max=heights.Max();
            for (int cy=Math.Max(0,min-2)/Size; cy<=max/Size; cy++)
            {
                if (world.GetChunk(cx,cy,cz) is not { Disposed:false } chunk) continue;
                chunk.Unpack_ReadOnly();
                var data=chunk.Data;
                palette.Clear();
                data.FuzzyListBlockIds(palette);
                if (!palette.Any(materials.ContainsKey)) continue;
                data.TakeBulkReadLock();
                try
                {
                    for (int i=0;i<heights.Length;i++)
                    {
                        int surface=heights[i]-cy*Size;
                        for (int y=Math.Min(Size-1,surface); y>=Math.Max(0,surface-2); y--)
                        {
                            if (!materials.TryGetValue(data.GetBlockIdUnsafe(y*Size*Size+i),out var type)) continue;
                            samples[(cx*Size+i%Size,cz*Size+i/Size)]=(type,cy*Size+y);
                            break;
                        }
                    }
                }
                finally { data.ReleaseBulkReadLock(); }
            }
        }
        foreach (var target in Patches(samples))
            if (WorldspikeSurvey.Distance(source,target.X,target.Z)<=radius*radius &&
                !markers.Excludes(target.X,target.Z,"clay")) targets.Add(target);
    }

    internal static IEnumerable<WorldspikeTarget> Patches(Dictionary<(int X,int Z),(string Clay,int Y)> samples)
    {
        var seen=new HashSet<(int,int)>();
        var patch=new List<(int X,int Z)>();
        foreach (var (start,material) in samples)
        {
            if (!seen.Add(start)) continue;
            patch.Clear();
            patch.Add(start);
            for (int i=0;i<patch.Count;i++)
            foreach (var delta in Neighbors)
            {
                var p=(patch[i].X+delta.X,patch[i].Z+delta.Z);
                if (samples.TryGetValue(p,out var neighbor) && neighbor.Clay==material.Clay && seen.Add(p)) patch.Add(p);
            }
            double cx=patch.Average(p=>p.X),cz=patch.Average(p=>p.Z);
            var pin=patch.MinBy(p=>((p.X-cx)*(p.X-cx)+(p.Z-cz)*(p.Z-cz),p.Z,p.X));
            yield return new("clay/"+material.Clay,"clay","game:item-clay-"+material.Clay,pin.X,samples[pin].Y,pin.Z);
        }
    }
}
