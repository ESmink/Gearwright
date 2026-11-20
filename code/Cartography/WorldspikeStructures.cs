using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Gearwright.Cartography;

internal sealed class WorldspikeStructures(ICoreServerAPI api)
{
    private ILookup<string,AssetLocation>? schematics;
    private readonly Dictionary<AssetLocation,Pattern> patterns=new();
    internal sealed record Probe(int X,int Y,int Z,string Material);
    internal sealed record Pattern(int X,int Y,int Z,Probe[] Probes);
    internal const string RuinPrefix = "gearwright:worldspike-ruin-site-";

    internal static string RuinKey(AssetLocation schematic)
    {
        string name=Path.GetFileNameWithoutExtension(schematic.Path);
        var house=Regex.Match(name,@"^(tiny|small|medium)([0-9]+)$");
        if (house.Success && schematic.Path.Contains("/house"+house.Groups[1].Value+"/",StringComparison.Ordinal))
            name=house.Groups[1].Value+"-house-"+house.Groups[2].Value;
        name=Regex.Replace(name,@"[^a-zA-Z0-9]+","-").Trim('-');
        if (name.Length==0) return "gearwright:worldspike-target-ruins";
        return RuinPrefix+name[..Math.Min(name.Length,120-RuinPrefix.Length)];
    }

    internal static string RuinTitle(string key)
    {
        string words=Regex.Replace(key[RuinPrefix.Length..].Replace('-',' '),@"(?<=[a-z])(?=\d)"," ");
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(words);
    }

    internal WorldspikeTarget? Verify(GeneratedStructure entry,string group)
    {
        var box=entry.Location;
        var center=box.Center;
        if (group=="merchants")
        {
            // The native entry describes the camp. A failed or abandoned camp can still have that entry.
            var traders=api.World.GetEntitiesInsideCuboid(new BlockPos(box.MinX,box.MinY,box.MinZ,0),
                new BlockPos(box.MaxX,box.MaxY,box.MaxZ,0),e=>e is EntityTrader && e.Alive);
            var trader=traders?.OfType<EntityTrader>().Where(t=>t.Alive && t.Pos.Dimension==0 && box.Contains(t.Pos.XYZ))
                .OrderBy(t=>t.Pos.SquareDistanceTo(center.X,center.Y,center.Z)).ThenBy(t=>t.EntityId).FirstOrDefault();
            if (trader?.Code?.Path.Split('-') is not ["trader", _, _, _]) return null;
            return new(group,group,trader.Code.Domain+":item-creature-"+trader.Code.Path,center.X,(int)trader.Pos.Y,center.Z);
        }

        if (string.IsNullOrEmpty(entry.Code)) return null;
        schematics ??= api.Assets.GetLocations("worldgen/schematics/").ToLookup(a=>a.GetNameWithDomain(),StringComparer.Ordinal);
        var name=entry.Code.Split('/')[0];
        foreach (var file in schematics[name])
        {
            if (!patterns.TryGetValue(file,out var pattern))
            {
                var schematic=api.Assets.TryGet(file)?.ToObject<BlockSchematic>();
                if (schematic==null) continue;
                pattern=ReadPattern(schematic);
                if (patterns.Count>=256) patterns.Remove(patterns.Keys.First());
                patterns[file]=pattern;
            }
            var accessor=api.World.BlockAccessor;
            string? At(int x,int y,int z)
            {
                var pos=new BlockPos(x,y,z,0);
                return accessor.GetChunkAtBlockPos(pos) == null ? null : accessor.GetBlock(pos).Code?.FirstCodePart();
            }
            if (Match(pattern,box,At))
                return new(group,group,RuinKey(file),center.X,center.Y,center.Z);
        }
        return null;
    }

    internal static Pattern ReadPattern(BlockSchematic schematic)
    {
        var probes=new List<Probe>();
        for (int i=0;i<Math.Min(schematic.Indices.Count,schematic.BlockIds.Count);i++)
        {
            if (!schematic.BlockCodes.TryGetValue(schematic.BlockIds[i],out var block)) continue;
            string material=block.FirstCodePart();
            if (material is not ("cobblestone" or "cobblestoneslab" or "cobblestonestairs" or "stonebricks" or
                "stonebrick" or "drystone" or "claybricks" or "agedstone" or "microblock" or "chiseledblock" or
                "clutter" or "lootvessel" or "planks" or "plank" or "bonysoil" or "ashlar" or "polishedrock")) continue;
            uint index=schematic.Indices[i];
            probes.Add(new((int)(index&1023),(int)((index>>20)&1023),(int)((index>>10)&1023),material));
        }
        int count=Math.Min(64,probes.Count);
        return new(schematic.SizeX,schematic.SizeY,schematic.SizeZ,
            Enumerable.Range(0,count).Select(i=>probes[(int)((long)i*probes.Count/count)]).ToArray());
    }

    // The record keeps bounds but omits rotation. Test each fitting orientation, allowing local rock variants.
    internal static bool Match(Pattern pattern,Cuboidi box,System.Func<int,int,int,string?> read)
    {
        if (pattern.Y!=box.SizeY || pattern.Probes.Length<2) return false;
        for (int turn=0;turn<4;turn++)
        {
            if ((turn%2==0 ? (pattern.X,pattern.Z) : (pattern.Z,pattern.X))!=(box.SizeX,box.SizeZ)) continue;
            int matches=0;
            foreach (var p in pattern.Probes)
            {
                var (x,z)=turn switch {
                    1=>(pattern.Z-1-p.Z,p.X), 2=>(pattern.X-1-p.X,pattern.Z-1-p.Z),
                    3=>(p.Z,pattern.X-1-p.X), _=>(p.X,p.Z),
                };
                if (read(box.MinX+x,box.MinY+p.Y,box.MinZ+z)==p.Material &&
                    ++matches>=Math.Min(4,pattern.Probes.Length)) return true;
            }
        }
        return false;
    }
}
