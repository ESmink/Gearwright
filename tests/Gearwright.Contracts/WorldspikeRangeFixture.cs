using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Gearwright.Cartography;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using static Gearwright.Contracts.PumpRuntimeFixture;

namespace Gearwright.Contracts;

internal static class WorldspikeRangeFixture
{
    internal static void Run(Action<bool,string> check)
    {
        Spacing(check);
        Colors(check);
        Traders(check);
    }

    private static void Spacing(Action<bool,string> check)
    {
        var rock = new WorldspikeTarget("stone/rock-greenmarble","stone","game:block-rock-greenmarble",100,80,100);
        var marker = WorldspikePins.Create(rock,Guid.NewGuid().ToString("N"));
        var personal = MapMarkerInfo.From(marker.PersonalCopy("alice",marker.Id));
        var marks=new WorldspikeMarkerSpacing(new[]{personal});
        check(marks.Excludes(700,900,rock.Code) && !marks.Excludes(700.01,900,rock.Code) &&
            !marks.Excludes(700,900,"stone/rock-redmarble") && marks.Excludes(106,108,"stone/rock-redmarble"),
            "A copied special pin spaces only its own stone to exactly 1,000 horizontal blocks");
        var legacy=personal.Copy();
        legacy.Icon="circle"; legacy.Color=unchecked((int)0xff54c9bd);
        legacy.Text="Worldspike survey of a geological peak. Local depth and thickness vary.";
        check(new WorldspikeMarkerSpacing(new[]{legacy}).Excludes(1100,100,rock.Code),"Original circular Worldspike pins count for special spacing");
        var clay=WorldspikePins.Create(new("clay/red","clay","game:item-clay-red",100,25,100),marker.Id);
        marks=new(new[]{MapMarkerInfo.From(clay.PersonalCopy("alice",clay.Id))});
        check(marks.Excludes(130,140,"clay") && !marks.Excludes(130,140.01,"clay") &&
            !marks.Excludes(130,140,"stone/rock-halite"),"All clay colors share the 50-block clearance; other finds still use ten");
        var origin=new BlockPos(1000,90,1000,0);
        var edges=new[]{("stone/rock-shale",10000),("stone/rock-slate",10000),("stone/rock-scoria",10000),
            ("stone/rock-halite",1536),("merchants",10000),("ruins",1536),("clay/fire",1536)};
        check(edges.All(pair=>{
            var hit=rock with { Code=pair.Item1,X=origin.X+pair.Item2,Z=origin.Z };
            return WorldspikeSurvey.InRange(origin,hit) && !WorldspikeSurvey.InRange(origin,hit with { Z=hit.Z+1 });
        }),"Each of the seven dial stops has its documented circular search radius");
        string Named(string file)=>WorldspikeStructures.RuinTitle(WorldspikeStructures.RuinKey(new AssetLocation(file)));
        check(Named("worldgen/schematics/surface/housetiny/tiny1.json")=="Tiny House 1" &&
            Named("worldgen/schematics/surface/ancient/eight-gods.json")=="Eight Gods",
            "Ruin titles preserve the verified schematic's name and variant number");
    }

    private static void Colors(Action<bool,string> check)
    {
        string iconPath=Path.Combine(AppContext.BaseDirectory,"runtime-worldgen","vessel.svg");
        var icons=new List<IAsset>();
        object? loader=null;
        MethodInfo? nativeDraw=null;
        IconUtil? fallbackIcons=null;
        var assets=Stub.Create<IAssetManager>((m,_)=>m.Name=="GetMany"?icons:null);
        var gui=Stub.Create<IGuiAPI>((m,args)=>m.Name switch {
            "DrawSvg"=>nativeDraw!.Invoke(loader,args),"get_Icons"=>fallbackIcons,_=>null });
        var client=Stub.Create<ICoreClientAPI>((m,_)=>m.Name switch { "get_Assets"=>assets,"get_Gui"=>gui,_=>null });
        // The dedicated server SDK has Cairo, but omits the client's map icons and native SVG loader.
        if (File.Exists(iconPath))
        {
            byte[] svg=File.ReadAllBytes(iconPath);
            icons.Add(Stub.Create<IAsset>((m,_)=>m.Name switch {
                "get_Name"=>"vessel.svg","get_Data"=>svg,"ToText"=>Encoding.UTF8.GetString(svg),_=>null }));
            var loaderType=Assembly.Load("VintagestoryLib").GetType("Vintagestory.Client.NoObf.SvgLoader",true)!;
            nativeDraw=loaderType.GetMethods().Single(m=>m.Name=="DrawSvg" && m.GetParameters().Length==7);
            loader=Activator.CreateInstance(loaderType,client);
        }
        else fallbackIcons=new IconUtil(client);
        var overlay=new MapMarkerOverlay(client);
        var view=new MapPrototypeSnapshot{CenterX=100,CenterZ=100,Scale=64};
        foreach (string material in new[]{"red","blue"})
        {
            var pin=WorldspikePins.Create(new("clay/"+material,"clay","game:item-clay-"+material,100,80,100),Guid.NewGuid().ToString("N"));
            var pixels=new int[MapPrototypePixels.PixelCount];
            overlay.Draw(view,pixels,new[]{pin});
            int expected=ColorUtil.ReverseColorBytes(pin.Color);
            var native=new WaypointMapComponent(0,pin.PersonalCopy("alice",pin.Id),null!,client);
            var tint=(Vec4f)typeof(WaypointMapComponent).GetField("color",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(native)!;
            check(pixels.Contains(expected) && (tint.R>tint.B)==(material=="red") &&
                ((expected&255)>((expected>>16)&255))==(material=="red"),
                $"The {(icons.Count>0 ? "installed SVG" : "fallback Cairo")} marker and the personal waypoint both show {material} clay in its material color");
        }
        GC.KeepAlive(loader);
    }

    private static void Traders(Action<bool,string> check)
    {
        var box=new Cuboidi(10098,70,98,10102,74,102);
        var site=new GeneratedStructure { Code="camp.json/trader-forest",Group="trader",Location=box };
        var structures=new List<GeneratedStructure>{site};
        var region=Stub.Create<IMapRegion>((m,_)=>m.Name=="get_GeneratedStructures"?structures:null);
        byte[]? saved=null; int writes=0;
        var save=Stub.Create<ISaveGame>((m,a)=>{
            if (m.Name=="StoreData") { saved=(byte[])a![1]!; writes++; }
            return m.Name switch { "GetData"=>saved,"get_WorldType"=>"flat",_=>null };
        });
        var manager=Stub.Create<IWorldManagerAPI>((m,a)=>m.Name switch {
            "get_SaveGame"=>save,"get_RegionSize"=>512,"get_MapSizeX" or "get_MapSizeZ"=>32768,
            "GetMapRegion" when (int)a![0]! == box.Center.X/512 && (int)a[1]! == 0 =>region,_=>null });
        var trader=new EntityTrader { EntityId=41,Code=new AssetLocation("trader-male-furniture-temperate"),Alive=true };
        trader.Pos.SetPos(10100,71,100);
        Entity[] live={trader};
        var world=Stub.Create<IServerWorldAccessor>((m,_)=>m.Name switch {
            "GetEntityById"=>live.FirstOrDefault(),"GetEntitiesInsideCuboid"=>live,_=>null });
        var events=Stub.Create<IServerEventAPI>((_,_)=>null);
        var logger=Stub.Create<ILogger>((_,_)=>null);
        var api=Stub.Create<ICoreServerAPI>((m,_)=>m.Name switch {
            "get_WorldManager"=>manager,"get_World"=>world,"get_Event"=>events,"get_Logger"=>logger,_=>null });
        var source=new BlockPos(100,80,100,0);
        var markers=new WorldspikeMarkerSpacing(Array.Empty<MapMarkerInfo>());
        using var remote=new WorldspikeSurvey(api);
        check(remote.FindKnownSites(source,markers).Single().X==10100 &&
            remote.FindKnownSites(source.AddCopy(-1,0,0),markers).Length==0,
            "A live trader 10,000 blocks away is found; a trader one block farther is outside the search");
        using var tracker=new WorldspikeTraderIndex(api);
        tracker.Load(); tracker.Observe(trader);
        tracker.Despawned(trader,new EntityDespawnData{Reason=EnumDespawnReason.Unload}); tracker.Save();
        live=Array.Empty<Entity>(); structures.Clear();
        var doc=JObject.Parse(Encoding.UTF8.GetString(saved!)); doc["futureField"]=27;
        saved=Encoding.UTF8.GetBytes(doc.ToString());
        using var restored=new WorldspikeTraderIndex(api);
        restored.Load();
        var hits=new List<WorldspikeTarget>();
        restored.Find(source,markers,hits);
        check(hits.Single().NameKey.EndsWith("furniture-temperate") && hits[0].X==10100,
            "A confirmed distant camp keeps the merchant's profession across unload and restart");
        restored.Despawned(trader,new EntityDespawnData{Reason=EnumDespawnReason.Death});
        restored.Save(); hits.Clear(); restored.Find(source,markers,hits);
        check(hits.Count==0 && JObject.Parse(Encoding.UTF8.GetString(saved!))["futureField"]!.Value<int>()==27,
            "Death removes the dormant camp, retaining unrecognized saved fields");
        foreach (var bytes in new[]{Encoding.UTF8.GetBytes("{\"schemaVersion\":2,\"camps\":{}}"),new byte[]{0xff}})
        {
            saved=bytes; int before=writes;
            using var invalid=new WorldspikeTraderIndex(api);
            invalid.Load(); invalid.Observe(trader); invalid.Save();
            check(writes==before && ReferenceEquals(saved,bytes),"Unsupported or malformed trader records keep their original bytes");
        }
    }
}
