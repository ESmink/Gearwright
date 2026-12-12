using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Gearwright.Cartography;
using Gearwright.Mechanics;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;
using static Gearwright.Contracts.PumpRuntimeFixture;

namespace Gearwright.Contracts;

internal static class GroundSurveyorFixture
{
    internal static void Run(Action<bool, string> check)
    {
        const string locale = "gearwright-surveyor-fixture";
        string previous = Lang.CurrentLocale, fallback = Lang.DefaultLocale;
        Lang.AvailableLanguages[locale] = Stub.Create<ITranslationService>((method, args) => method.Name switch {
            "Get" or "GetMatching" => args![0]!.ToString(), "HasTranslation" => true, _ => null,
        });
        var property = typeof(Lang).GetProperty(nameof(Lang.CurrentLocale))!;
        try
        {
            property.SetValue(null, locale); Lang.DefaultLocale = locale;
            Placement(check); Delivery(check); Worldspike(check); Survey(check); FindEvidence(check); Formations(check); Selector(check); Renderer(check);
            WorldspikeRangeFixture.Run(check);
        }
        finally { property.SetValue(null, previous); Lang.DefaultLocale = fallback; Lang.AvailableLanguages.Remove(locale); }
    }

    private static void Survey(Action<bool, string> check)
    {
        int seed = 91543, chunkReads = 0, mapSize = 8192;
        var config = JsonConvert.DeserializeObject<RockStrataConfig>("""
            {"variants":[
              {"blockcode":"rock-slate","rockGroup":"Metamorphic","amplitudes":[2,1],"thresholds":[0,0],"frequencies":[1,2]},
              {"blockcode":"rock-basalt","rockGroup":"Volcanic","amplitudes":[2,1],"thresholds":[0,0],"frequencies":[1,2]}
            ]}
            """)!;
        var asset = Stub.Create<IAsset>((method, _) => method.Name == "ToObject" ? config : null);
        var province = JsonConvert.DeserializeObject<GeologicProvinces>("""
            {"variants":[{"code":"test","weight":100,"rockstrata":{"Metamorphic":{"maxThickness":60},
              "Volcanic":{"maxThickness":60},"Igneous":{"maxThickness":100},"Sedimentary":{"maxThickness":60}}}]}
            """)!;
        var provinceAsset = Stub.Create<IAsset>((m,_) => m.Name == "ToObject" ? province : null);
        var assets = Stub.Create<IAssetManager>((method, args) => method.Name is "Get" or "TryGet"
            ? ((AssetLocation)args![0]!).Path switch {
                "worldgen/geologicprovinces.json"=>provinceAsset,"worldgen/rockstrata.json"=>asset,_=>null } : null);
        var blocks = new Dictionary<string, Block>(StringComparer.Ordinal);
        Block Resolve(AssetLocation location)
        {
            if (blocks.TryGetValue(location.Path, out var existing)) return existing;
            var block = new Block { Code = location, BlockId = blocks.Count + 1 };
            blocks[location.Path] = block;
            return block;
        }
        var world = Stub.Create<IServerWorldAccessor>((method, args) => method.Name switch {
            "get_Seed" => seed,
            "get_SeaLevel" => 110,
            "GetBlock" when args![0] is AssetLocation location => Resolve(location),
            "GetBlock" when args![0] is int id => blocks.Values.FirstOrDefault(block => block.BlockId == id),
            _ => null,
        });
        var save = Stub.Create<ISaveGame>((method, _) => method.Name == "get_WorldType" ? "standard" : null);
        var manager = Stub.Create<IWorldManagerAPI>((method, _) => method.Name switch {
            "get_MapSizeX" or "get_MapSizeZ" => mapSize,
            "get_MapSizeY" => 256,
            "get_RegionSize" => 512,
            "get_SaveGame" => save,
            "LoadChunkColumn" or "LoadChunkColumnPriority" => ++chunkReads,
            _ => null,
        });
        var api = Stub.Create<ICoreServerAPI>((method, _) => method.Name switch {
            "get_World" => world, "get_WorldManager" => manager, "get_Assets" => assets, _ => null,
        });
        var origin = new BlockPos(4096, 110, 4096, 0);
        using var survey = new WorldspikeSurvey(api);
        WorldspikeTarget[] Completed(WorldspikeSurvey search,BlockPos pos,params MapMarkerInfo[] pins)
        {
            WorldspikeTarget[] sites=Array.Empty<WorldspikeTarget>();
            if (!System.Threading.SpinWait.SpinUntil(()=>search.TryPredictions(pos,out sites),TimeSpan.FromSeconds(60)))
                throw new TimeoutException("Worldspike forecast did not complete");
            var markers = new WorldspikeMarkerSpacing(pins);
            return search.WithPredictions(pos,markers,search.FindKnownSites(pos,markers),sites);
        }
        var first = Completed(survey,origin);
        check(first.Length == 2 && first.Select(target => target.Code).ToHashSet().SetEquals(new[] { "stone/rock-slate", "stone/rock-basalt" }) &&
            first.SequenceEqual(Completed(survey,origin)),
            $"Worldspike discovers rock options from loaded strata assets and finds repeatable seed centers " +
            $"(strata scale {TerraGenConfig.rockStrataScale}, found {string.Join(", ", first.Select(target => target.Code))})");
        if (first.Length == 0) return;
        var hit = first[0];
        var excluded = new[] { new MapMarkerInfo { X = hit.X, Z = hit.Z } };
        var geometry=new WorldspikeProvinces(api);
        var plate=geometry.Cell(hit.X/TerraGenConfig.geoProvMapScale,hit.Z/TerraGenConfig.geoProvMapScale);
        var again=Completed(survey,origin.AddCopy(64,0,0),excluded);
        var spacing=new WorldspikeMarkerSpacing(excluded);
        check(again.All(t=>!spacing.Excludes(t.X,t.Z,null) && (t.Code!=hit.Code ||
            geometry.Cell(t.X/TerraGenConfig.geoProvMapScale,t.Z/TerraGenConfig.geoProvMapScale)!=plate)),
            "A second strike and an offset machine cannot pick another bump of the same stone in a marked province");
        seed++;
        using var reseeded=new WorldspikeSurvey(api);
        var other = Completed(reseeded,origin);
        check(!first.SequenceEqual(other) && chunkReads == 0,
            "Changing the seed moves the predicted results without generating chunks");
        string vanilla = Path.Combine(AppContext.BaseDirectory, "runtime-worldgen", "rockstrata.json");
        if (!File.Exists(vanilla)) return;
        config = JsonConvert.DeserializeObject<RockStrataConfig>(File.ReadAllText(vanilla))!;
        using var vanillaSurvey=new WorldspikeSurvey(api);
        var baseGame = Completed(vanillaSurvey,origin);
        check(baseGame.Length > 0 && baseGame.Select(target => target.Stop).Distinct().Count() == baseGame.Length,
            "The installed standard rock strata supply one nearest result per available family");
        province=JsonConvert.DeserializeObject<GeologicProvinces>(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory,"runtime-worldgen","geologicprovinces.json")))!;
        mapSize=131072;
        var realGeometry=new WorldspikeProvinces(api);
        using var background=new WorldspikeSurvey(api);
        var benchmarkOrigin=new BlockPos(65536,110,65536,0);
        var clock=System.Diagnostics.Stopwatch.StartNew();
        bool ready=background.TryPredictions(benchmarkOrigin,out var forecast);
        double cold=clock.Elapsed.TotalMilliseconds;
        check(!ready && System.Threading.SpinWait.SpinUntil(()=>background.TryPredictions(benchmarkOrigin,out forecast),TimeSpan.FromSeconds(60)),
            "A cold 10,000-block forecast returns pending and completes on the shared worker");
        double elapsed=clock.Elapsed.TotalMilliseconds;
        var valid=forecast.Where(t=>WorldspikeSurvey.InRange(benchmarkOrigin,t)).ToArray();
        var local=valid.Where(t=>WorldspikeSurvey.Distance(benchmarkOrigin,t.X,t.Z)<=1536L*1536)
            .Select(t=>new MapMarkerInfo { X=t.X,Z=t.Z }).ToArray();
        var distant=new List<WorldspikeTarget>();
        realGeometry.Find(benchmarkOrigin,new(local),forecast,distant);
        check(distant.Any() && distant.All(t=>WorldspikeSurvey.Distance(benchmarkOrigin,t.X,t.Z)>1536L*1536 &&
            WorldspikeSurvey.Distance(benchmarkOrigin,t.X,t.Z)<=10000L*10000) && chunkReads==0,
            "Marked local plate centers lead to a distant seeded prediction without chunk loads");
        var empty=new WorldspikeMarkerSpacing(Array.Empty<MapMarkerInfo>());
        clock.Restart();
        for (int sample=0;sample<10;sample++)
        {
            background.TryPredictions(benchmarkOrigin,out var reused);
            realGeometry.Find(benchmarkOrigin,empty,reused,new());
        }
        Console.WriteLine($"Worldspike plate query: dispatch {cold:F2} ms; background ready {elapsed:F2} ms; warm {clock.Elapsed.TotalMilliseconds/10:F2} ms");
        var previous=NoiseGeoProvince.provinces;
        try
        {
            var native=GenMaps.GetGeologicProvinceMapGen(seed+3,api).GenLayer(0,0,128,128);
            check(native.Distinct().Count()>1 && native.Select((value,i)=>province.Variants[value].Code==
                realGeometry.Province(realGeometry.Cell(i%128,i/128)).Code).All(equal=>equal),
                "Province cell boundaries reproduce all 16,384 pixels from the installed Vintage Story generator");
        }
        finally { NoiseGeoProvince.provinces=previous; }
    }

    private static void FindEvidence(Action<bool,string> check)
    {
        var footprint=new Cuboidi(100,70,200,104,73,206);
        var site=new GeneratedStructure { Code="wagon.json/trader-forest", Group="trader", Location=footprint };
        var traders=Array.Empty<Entity>();
        var world=Stub.Create<IServerWorldAccessor>((m,_)=>m.Name=="GetEntitiesInsideCuboid"?traders:null);
        var api=Stub.Create<ICoreServerAPI>((m,_)=>m.Name=="get_World"?world:null);
        var structures=new WorldspikeStructures(api);
        check(structures.Verify(site,"merchants")==null,"An empty generated camp yields no merchant pin");
        var trader=new EntityTrader { Code=new AssetLocation("game:trader-male-furniture-temperate"), Alive=true };
        trader.Pos.SetPos(101,71,202);
        traders=new Entity[]{trader};
        var merchant=structures.Verify(site,"merchants");
        check(merchant?.NameKey=="game:item-creature-trader-male-furniture-temperate",
            "A living merchant in the recorded camp supplies the profession on the pin");
        trader.Alive=false;
        check(structures.Verify(site,"merchants")==null,"A dead merchant cannot verify a camp");
        trader.Alive=true;
        trader.Pos.X=150;
        check(structures.Verify(site,"merchants")==null,"A trader outside the recorded footprint cannot verify a camp");
        var pattern=new WorldspikeStructures.Pattern(6,3,4,new[] {
            new WorldspikeStructures.Probe(0,1,0,"cobblestone"),new WorldspikeStructures.Probe(4,1,2,"microblock") });
        var surviving=new Dictionary<(int,int,int),string> { [(103,71,200)]="cobblestone",[(101,71,204)]="microblock" };
        string? Read(int x,int y,int z)=>surviving.GetValueOrDefault((x,y,z));
        check(WorldspikeStructures.Match(pattern,footprint,Read),"A rotated ruin matches distinct built blocks at their schematic offsets");
        surviving.Clear();
        check(!WorldspikeStructures.Match(pattern,footprint,Read),"An empty ruin record yields no evidence");
        var tiny=JsonConvert.DeserializeObject<BlockSchematic>(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory,"runtime-worldgen","tiny1.json")))!;
        var nativePattern=WorldspikeStructures.ReadPattern(tiny);
        check(nativePattern.Probes.Length>=4 && nativePattern.Probes.All(p=>p.Material is "cobblestone" or "microblock"),
            "The installed tiny ruin yields structural evidence while ignoring soil and schematic placeholders");

        var samples=new Dictionary<(int,int),(string,int)> {
            [(31,4)]=("blue",80),[(32,4)]=("blue",81),[(33,4)]=("blue",80),
            [(34,4)]=("red",78),[(10,2)]=("fire",74) };
        var patches=WorldspikeClay.Patches(samples).ToArray();
        check(patches.Length==3 && patches.All(t=>t.Stop=="clay") &&
            patches.Single(t=>t.Code=="clay/blue") is { X:32,Y:81,Z:4 },
            "Red, blue and fire clay produce distinct deposits, with one on-clay pin across a chunk boundary");
        string id=Guid.NewGuid().ToString("N");
        var clayPins=patches.Select(t=>WorldspikePins.Create(t,id)).ToArray();
        var shale=WorldspikePins.Create(new("stone/rock-shale","stone","game:block-rock-shale",0,80,0),id);
        var chalk=WorldspikePins.Create(new("stone/rock-chalk","stone","game:block-rock-chalk",0,80,0),id);
        var ruin=WorldspikePins.Create(new("ruins","ruins","gearwright:worldspike-target-ruins",0,80,0),id);
        check(clayPins.All(p=>p.Icon=="vessel") && clayPins.Select(p=>p.Color).Distinct().Count()==3 &&
            shale.Icon=="rocks" && shale.Color!=chalk.Color && ruin.Icon=="ruins" &&
            WorldspikePins.Create(merchant!,id).Icon=="trader","Native survey icons and material colors identify all four kinds of find");
        var report=new WorldspikeReport(new BlockPos(5,70,5,0),patches[0],id);
        check(WorldspikeReport.Load(report.Write())?.Target==report.Target,"A pending surface clay report survives a save and reload");
        var clayBlocks=new[]{"blue","red","fire"}.Select((type,i)=>new Block {
            Code=new AssetLocation("game:rawclay-"+type+"-verysparse"),BlockId=i+1 }).ToArray();
        var height=Enumerable.Repeat((ushort)75,1024).ToArray();
        var map=Stub.Create<IServerMapChunk>((m,_)=>m.Name=="get_WorldGenTerrainHeightMap"?height:null);
        var data=Stub.Create<IChunkBlocks>((m,a)=>{
            if (m.Name=="FuzzyListBlockIds") ((List<int>)a![0]!).AddRange(new[]{1,2,3});
            if (m.Name!="GetBlockIdUnsafe") return null;
            int address=(int)a![0]!, y=64+address/1024,x=address%32,z=address/32%32;
            return (x,y,z) switch { (1,75,4)=>1,(7,74,8)=>2,(12,73,14)=>3,(24,65,24)=>3,_=>0 };
        });
        var chunk=Stub.Create<IServerChunk>((m,_)=>m.Name=="get_Data"?data:null);
        var manager=Stub.Create<IWorldManagerAPI>((m,a)=>m.Name switch {
            "GetMapChunk"=>map,"GetChunk" when (int)a![1]! == 2=>chunk,"get_MapSizeX" or "get_MapSizeZ"=>32,_=>null });
        var clayWorld=Stub.Create<IServerWorldAccessor>((m,_)=>m.Name=="SearchBlocks"?clayBlocks:null);
        var clayApi=Stub.Create<ICoreServerAPI>((m,_)=>m.Name switch { "get_World"=>clayWorld,"get_WorldManager"=>manager,_=>null });
        var hits=new List<WorldspikeTarget>();
        new WorldspikeClay(clayApi).Find(new BlockPos(16,75,16,0),new(Array.Empty<MapMarkerInfo>()),hits);
        check(hits.Count==3 && hits.All(t=>t.Y>=73) && hits.Select(t=>t.Code).Distinct().Count()==3,
            "Surface clay scanning reads real blocks of each type and skips the deep fire clay seam");
    }

    private static void Formations(Action<bool, string> check)
    {
        var source = new BlockPos(256, 100, 256, 0);
        var a = new WorldspikeTarget("stone/rock-chalk","stone","game:block-rock-chalk",268,80,256);
        var b = new WorldspikeTarget("stone/rock-shale","stone","game:block-rock-shale",304,85,256);
        var choices = new[] { b, a, a with { Code="stone/rock-basalt" } };
        var first = WorldspikeSurvey.NearestPerStop(source, choices);
        var marked = new[] { new MapMarkerInfo { X=a.X, Z=a.Z } };
        var spacing = new WorldspikeMarkerSpacing(marked);
        var next = WorldspikeSurvey.NearestPerStop(source, choices.Where(t=>!spacing.Excludes(t.X,t.Z,null)));
        check(first.Length == 2 && first[0] == a && next.Single() == b && b.Stop == a.Stop,
            "Two sedimentary strikes select the next closest unmarked peak and report the actual stone");
        check(WorldspikeDial.StoneGroups.Count == 24 && !WorldspikeDial.HasStop(a.Code) &&
            WorldspikeDial.StopFor("stone/rock-whitemarble") == "special" && WorldspikeDial.StopFor(a.Code) == "sedimentary",
            "Legacy choices resolve to a family and exact-stone requests cannot select a detent");
        for (int i=0;i<WorldspikeDial.Stops.Length;i++)
        {
            double theta=Math.PI-(i+.5)*Math.PI/WorldspikeDial.Stops.Length;
            check(WorldspikeDial.Hit(508+272*Math.Cos(theta),452-272*Math.Sin(theta))==i,
                "Painted selector sector matches hit position " + i);
        }
        check(WorldspikeDial.Hit(508,452)==-1 && WorldspikeDial.Hit(508,500)==-1,
            "The pivot and status panel cannot change a survey target");

        int blockId=103, writes=0;
        byte[]? stored=null;
        var map = Stub.Create<IServerMapChunk>((m,args) => {
            if (m.Name=="SetModdata") { stored=(byte[])args![1]!; writes++; }
            return m.Name=="GetModdata" ? stored : null;
        });
        var data=Stub.Create<IChunkBlocks>((m,args) => {
            if (m.Name=="FuzzyListBlockIds") ((List<int>)args![0]!).Add(blockId);
            if (m.Name!="GetBlockIdUnsafe") return null;
            int address=(int)args![0]!, x=address%32,z=address/32%32,y=address/1024;
            return y>=9 && y<15 && x==14 && z==18 ? blockId : 0;
        });
        var chunk=Stub.Create<IServerChunk>((m,_) => m.Name switch {
            "get_Data"=>data,"get_MapChunk"=>map,"Unpack_ReadOnly"=>false,_=>null
        });
        var manager=Stub.Create<IWorldManagerAPI>((m,args) => m.Name switch {
            "get_MapSizeX" or "get_MapSizeZ"=>512,"get_MapSizeY"=>256,
            "GetMapChunk" when (int)args![0]! == 8 && (int)args[1]! == 8 => map,_=>null
        });
        var api=Stub.Create<ICoreServerAPI>((m,_)=>m.Name=="get_WorldManager"?manager:null);
        var formations=new WorldspikeFormations(api);
        Set(formations,"rocks",new Dictionary<int,string> { [blockId]="rock-greenmarble" });
        formations.Record(new[] {chunk});
        formations.Record(new[] {chunk});
        check(writes==1 && stored!=null,"Natural deposit measurements are stored once in the generated column");
        var targets=new List<WorldspikeTarget>();
        var reloaded=new WorldspikeFormations(api);
        reloaded.Find(source,new(Array.Empty<MapMarkerInfo>()),targets);
        check(targets.Count==1 && targets[0].X==270 && targets[0].Z==274 && targets[0].Stop=="special" &&
            targets[0].Code=="stone/rock-greenmarble","Reloaded natural marble peaks retain their location and exact report");
        var unknown=System.Text.Encoding.UTF8.GetBytes("{\"SchemaVersion\":2,\"Future\":true}");
        stored=unknown;
        formations.Record(new[] {chunk});
        check(writes==1 && ReferenceEquals(stored,unknown),"Newer formation bytes survive an attempted resurvey");
    }

    private static void Selector(Action<bool,string> check)
    {
        float previousScale = RuntimeEnv.GUIScale;
        RuntimeEnv.GUIScale = 1.25f;
        try { CheckSelector(check); }
        finally { RuntimeEnv.GUIScale = previousScale; }
    }

    private static void CheckSelector(Action<bool,string> check)
    {
        ICoreClientAPI? api=null;
        int fired=0,uploads=0;
        var selected = new List<string>();
        var plates = new List<string>();
        var render=Stub.Create<IRenderAPI>((m,a) => {
            if (m.Name == "GetOrLoadTexture") { plates.Add(((AssetLocation)a![0]!).Path); return 17; }
            return m.Name switch { "get_FrameWidth" => 950, "get_FrameHeight" => 540, _ => null };
        });
        var gui=Stub.Create<IGuiAPI>((m,a) => {
            if (m.Name=="CreateCompo")
            {
                var viewport=ElementBounds.Fixed(0,0,950 / RuntimeEnv.GUIScale,540 / RuntimeEnv.GUIScale).WithParent(ElementBounds.Empty);
                viewport.CalcWorldBounds();
                var bounds=((ElementBounds)a![1]!).WithParent(viewport);
                return Activator.CreateInstance(typeof(GuiComposer), System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic, null, new object[]{api!,bounds,a[0]!},null);
            }
            if (m.Name=="LoadOrUpdateCairoTexture")
            {
                var surface=(Cairo.ImageSurface)a![0]!;
                var texture=(LoadedTexture)a[2]!;
                texture.Width=surface.Width; texture.Height=surface.Height; texture.TextureId=++uploads;
            }
            return null;
        });
        var logger=Stub.Create<ILogger>((_,_)=>null);
        api=Stub.Create<ICoreClientAPI>((m,_)=>m.Name switch {
            "get_Render"=>render,"get_Gui"=>gui,"get_Logger"=>logger,_=>null
        });
        var initial=new WorldspikeSelectorState("winding",.5f,"sedimentary",WorldspikeDial.Stops,"");
        using var dialog=new WorldspikeSelectorDialog(api,initial,selected.Add,()=>fired++);
        var control=dialog.SingleComposer.GetElement("dial");
        MouseEvent At(double x,double y) => new((int)(control.Bounds.renderX+x*control.Bounds.OuterWidth/1016),
            (int)(control.Bounds.renderY+y*control.Bounds.OuterHeight/616),EnumMouseButton.Left,0);
        var down=At(245,382);
        dialog.OnMouseDown(down);
        dialog.OnMouseMove(At(508,180));
        dialog.OnMouseUp(At(508,180));
        control.RenderInteractiveElements(0);
        control.RenderInteractiveElements(0);
        check(down.Handled && control.Bounds.OuterWidth is > 0 and <= 950 && control.Bounds.OuterHeight is > 0 and <= 540 &&
            selected.SequenceEqual(new[]{"special"}) && plates.SequenceEqual(new[]{"textures/gui/worldspike/special.png"}) && uploads==2,
            "At 125% UI scale a drag across the native dial sends one group choice when released");
        dialog.OnMouseDown(At(770,525));
        check(fired==0,"The dial keeps release locked while winding");
        dialog.Update(initial with { Phase="ready", Charge=1, Selected="special", Options=Array.Empty<string>() });
        dialog.OnMouseDown(At(770,525));
        check(fired==0,"A fully wound ram keeps its gear when its group has no result");
        dialog.Update(initial with { Phase="ready", Charge=1, Selected="special" });
        dialog.OnMouseDown(At(770,525)); dialog.OnMouseDown(At(770,525));
        check(fired==1,"A ready, acknowledged group sends exactly one release request");
    }

    private static void Renderer(Action<bool, string> check)
    {
        int previousThread = RuntimeEnv.MainThreadId;
        RuntimeEnv.MainThreadId = Environment.CurrentManagedThreadId;
        try
        {
            var logger = Stub.Create<ILogger>((_, _) => null);
            var world = Stub.Create<IClientWorldAccessor>((method, _) => method.Name == "get_Logger" ? logger : null);
            var registered = new HashSet<IRenderer>();
            var rigs = new List<AnimationUtil>();
            var events = Stub.Create<IClientEventAPI>((method, args) => {
                if (method.Name == "RegisterRenderer" && args![0] is IRenderer visual &&
                    registered.Add(visual) && visual is AnimationUtil rig) rigs.Add(rig);
                if (method.Name == "UnregisterRenderer") registered.Remove((IRenderer)args![0]!);
                return null;
            });
            var meshes = new List<(Shape Shape, MeshData Mesh, Vec3f Rotation)>();
            var clips = new List<JArray>();
            int uploads = 0;
            var render = Stub.Create<IRenderAPI>((method, _) => {
                if (method.Name != "UploadMultiTextureMesh") return null;
                uploads++;
                return new MultiTextureMeshRef(Array.Empty<MeshRef>(), Array.Empty<int>());
            });
            var texture = new TextureAtlasPosition { atlasTextureId = 1, x1 = 0, y1 = 0, x2 = 1, y2 = 1 };
            var textureSource = Stub.Create<ITexPositionSource>((method, _) => method.Name switch {
                "get_Item" => texture, "get_AtlasSize" => new Size2i(256, 256), _ => null,
            });
            var tesselator = Stub.Create<ITesselatorAPI>((method, args) => {
                if (method.Name == "TesselateShape")
                {
                    var shape = (Shape)args![1]!;
                    var metadata = (TesselationMetaData)args[0]!;
                    var mesh = CartographyMeshFixture.Tesselate(metadata, shape);
                    meshes.Add((shape, mesh, metadata.Rotation.Clone()));
                    args[2] = mesh;
                }
                return method.Name == "GetTextureSource" ? textureSource : null;
            });
            var assets = Stub.Create<IAssetManager>((method, args) => {
                if (method.Name != "TryGet") return null;
                string path = Path.Combine(AppContext.BaseDirectory, "runtime-shapes", Path.GetFileName(((AssetLocation)args![0]!).Path));
                var document = JObject.Parse(File.ReadAllText(path));
                clips.Add((JArray)document["animations"]![0]!["keyframes"]!);
                var shape = document.ToObject<Shape>();
                return Stub.Create<IAsset>((assetMethod, _) => assetMethod.Name == "ToObject" ? shape : null);
            });
            var cache = new Dictionary<string, object>();
            var api = Stub.Create<ICoreClientAPI>((method, _) => method.Name switch {
                "get_World" => world, "get_Event" => events, "get_Render" => render, "get_Tesselator" => tesselator,
                "get_Assets" => assets, "get_ObjectCache" => cache, "get_Side" => EnumAppSide.Client, _ => null,
            });
            var owner = new BlockEntityWorldspike { Api = api, Pos = new BlockPos(10, 20, 30, 0) };
            Set(owner, "Block", new BlockGroundSurveyor { Code = new("gearwright:worldspike-east") });
            var poseState = new WorldspikeState { Fitted = true, Selection = "igneous" };
            Set(owner, "state", poseState);
            using (var renderer = new WorldspikeRenderer(owner, api))
            {
                check(uploads == 1 && meshes.Count == 1 && meshes.All(part =>
                    part.Mesh.VerticesCount > 0 && part.Shape.JointsById.Count > 1 &&
                    part.Shape.JointsById.Keys.Max() < GlobalConstants.MaxAnimatedElements),
                    "Worldspike uploads the complete gravity ram in one native mesh within the shader joint limit");
                var nativeType = typeof(AnimationUtil).GetField("renderer")!.FieldType;
                check(registered.Contains(renderer) && registered.Count(nativeType.IsInstanceOfType) == 1,
                    "Worldspike registers each native mesh and one pose driver (" +
                    string.Join(", ", registered.Select(value => value.GetType().Name)) + ")");
                check(rigs.Count == 1 && rigs[0].renderer.rotationDeg.Y == -90,
                    "The east-facing ram turns the rig after its canonical joint transforms");
                var axle = new BEBehaviorMPAxle(new TestShaft { Pos=owner.DrivePosition });
                var connected = new MechanicalNetwork { Valid=true,fullyLoaded=true };
                Set(axle,"network",connected);
                Set(axle,"AxisSign",new[]{0,0,-1});
                Set(owner,"ClientDrive",axle);
                var shaftJoint = meshes[0].Shape.JointsById.Values.Single(j => j.Element.Name=="shaft-0").JointId;
                var wheelJoint = meshes[0].Shape.JointsById.Values.Single(j => j.Element.Name=="shaft-1").JointId;
                bool aligned = true;
                foreach (var (networkAngle, work) in new[]{(.29f,0d),(.91f,0d),(.91f,3582d),(8.1f,3582d),(-.3f,3582d)})
                {
                    connected.AngleRad=networkAngle;
                    poseState.Work=work;
                    renderer.OnRenderFrame(.016f,EnumRenderStage.Opaque);
                    float[] matrices=rigs[0].animator.Matrices;
                    double phase=-axle.AngleRad;
                    aligned &= Math.Abs(matrices[shaftJoint*16+5]-Math.Cos(phase))<1e-5 &&
                        Math.Abs(matrices[shaftJoint*16+6]-Math.Sin(phase))<1e-5 &&
                        Math.Abs(matrices[wheelJoint*16+6]-Math.Sin(networkAngle/4))<1e-5;
                }
                check(aligned,"Rendered input stays flush with the native axle and the meshed wheel stays indexed across a 99.5% charge jump");
                double maxError = 0;
                foreach (var (stop,frame) in WorldspikeDial.Stops.Zip(new[] { 0d, 219.999, 240, 279.5, 285, 299, 300 }))
                {
                    poseState.Selection = stop;
                    double input = (frame - 100) * .39;
                    renderer.Seek(frame, input);
                    for (int part = 0; part < meshes.Count; part++)
                    {
                        var (shape, mesh, bakedRotation) = meshes[part];
                        var util = rigs[part];
                        int first = (int)frame;
                        var a = (JObject)clips[part][first]!["elements"]!;
                        var b = clips[part][Math.Min(first+1, clips[part].Count-1)]!["elements"]!;
                        var pose = (JObject)a.DeepClone();
                        foreach (var target in pose.Properties())
                        foreach (var channel in ((JObject)target.Value).Properties())
                        {
                            string key = channel.Name;
                            if (channel.Value.Type == JTokenType.Boolean) continue;
                            double start = (double)a[target.Name]![key]!;
                            double value = start + (frame-first) * ((double)b[target.Name]![key]! - start);
                            channel.Value = key.StartsWith("rotation", StringComparison.Ordinal) ? value % 360 : value;
                        }
                        pose["selector-lever"]!["rotationY"] = (2-Array.IndexOf(WorldspikeDial.Stops,stop))*180d/WorldspikeDial.Stops.Length;
                        double degrees = input * 180 / Math.PI;
                        for (int i=0;i<4;i++) pose["shaft-"+i]!["rotationX"] = degrees * Math.Pow(-.25,i);
                        pose["lifting-screw"]!["rotationY"] = -degrees/1536;
                        var expected = ModelPoseFixture.NativeCorners(shape, pose, 1);
                        double error = CartographyMeshFixture.ErrorForCorners(shape, mesh,
                            bakedRotation, util.renderer.rotationDeg, util.animator.Matrices, expected, 1);
                        maxError = Math.Max(maxError, error);
                    }
                }
                check(maxError < .0002 && uploads == 1,
                    $"Native vertices follow the signed input and each gear reduction independently of ram travel ({maxError:0.######} model units)");
                poseState.Fitted = false;
                renderer.Seek(300, 0);
                var gearJoint = meshes[0].Shape.JointsById.Values.Single(j => j.Element.Name == "strike-temporal-gear");
                check(rigs[0].animator.Matrices.Skip(gearJoint.JointId*16).Take(12).All(v => Math.Abs(v)<1e-6),
                    "Only the spent insert collapses when the strike finishes");
            }
            check(registered.Count == 0, "Worldspike removes all native renderers on shutdown");
        }
        finally { RuntimeEnv.MainThreadId = previousThread; }
    }

    private static void Worldspike(Action<bool, string> check)
    {
        var motion = new WorldspikeWindingPose();
        motion.Receive(1800.5, true, 1800, 1000);
        check(motion.At(1800, 1000) == 1800 && motion.At(1800, 1250) == 1800.25 &&
            motion.At(1800, 1700) == 1800.5, "The winding pose advances between confirmed work samples and holds on a missing update");
        motion.Receive(1800.5, false, 1800, 1700);
        motion.Receive(1790, true, 1800, 1750);
        check(motion.At(1800, 2500) == 1800.5, "Stalled and stale samples never reverse or advance the ram");
        motion.Reset();
        check(motion.At(620, 2600) == 620, "A reloaded ram starts at saved work without replaying turns");
        var old = new WorldspikeState();
        check(old.Writable && !old.Fitted && old.Work == 0 && old.Report == null,
            "A pre-controller surveyor opens as an inert Worldspike skeleton");
        old.Fitted = true;
        for (int i = 0; i < 36000; i++)
            old.Work = WorldspikeState.AddWork(old.Work, .1, WorldspikeState.ReferenceSpeed, 1);
        check(Math.Abs(old.Work - WorldspikeState.WindSeconds) < .00001 &&
            WorldspikeState.AddWork(120, 1, 2, .01f) == 120 &&
            WorldspikeState.AddWork(120, 1, .05f, 1) == 120 &&
            WorldspikeState.AddWork(120, 1, .5f, 1) == 120.5,
            "High-speed loaded work takes about an hour and neither slow nor weak input can bypass the hoist");
        var tree = new TreeAttribute();
        old.Work = 120.5;
        old.Selection = "stone/rock-slate";
        old.Write(tree);
        tree.GetTreeAttribute(WorldspikeState.Key).SetString("other", "retained");
        var restored = new WorldspikeState(tree[WorldspikeState.Key]);
        restored.Write(tree);
        check(restored.Writable && restored.Fitted && restored.Work == 120.5 && restored.Selection == old.Selection &&
            tree.GetTreeAttribute(WorldspikeState.Key).GetString("other") == "retained",
            "Worldspike schema one preserves partial work, choice and unknown fields on reload");
        var target = new WorldspikeTarget("stone/rock-slate", "stone", "game:block-rock-slate", 100, 110, 120);
        restored.Fitted = false;
        restored.Work = 0;
        restored.Report = new(new BlockPos(104, 80, 100, 0), target, Guid.NewGuid().ToString("N"));
        restored.Write(tree);
        var pending = new WorldspikeState(tree[WorldspikeState.Key]);
        check(pending.Writable && pending.Report?.Id == restored.Report.Id && pending.Report?.Target == target &&
            pending.Report?.Table.Equals(restored.Report.Table) == true && !pending.Fitted,
            "A pending strike retains its marker identity, result and receiving table after reload");
        var future = tree.GetTreeAttribute(WorldspikeState.Key);
        future.SetInt("schemaVersion", 7);
        var refused = new WorldspikeState(future);
        refused.Write(tree);
        check(!refused.Writable && tree.GetTreeAttribute(WorldspikeState.Key).TryGetInt("schemaVersion") == 7 &&
            tree.GetTreeAttribute(WorldspikeState.Key).GetString("other") == "retained",
            "Worldspike refuses and preserves a newer schema");
        var malformed = new WorldspikeState(new StringAttribute("preserve original"));
        malformed.Write(tree);
        check(!malformed.Writable && tree.GetString(WorldspikeState.Key) == "preserve original",
            "Worldspike keeps a malformed original attribute intact");
        check(WorldspikeSurvey.IsPeak(new[] { 0, 1, 0, 1, 7, 6, 0, 1, 0 }, 3, 1, 1) &&
            !WorldspikeSurvey.IsPeak(new[] { 0, 1, 0, 8, 7, 6, 0, 1, 0 }, 3, 1, 1) &&
            WorldspikeSurvey.StructureGroup("trader", "camp") == "merchants" &&
            WorldspikeSurvey.StructureGroup(null, "cottage/undergroundruin") == "ruins" &&
            new WorldspikeMarkerSpacing(new[] { new MapMarkerInfo { X = 6, Y = 200, Z = 8 } }).Excludes(0,0,null) &&
            !new WorldspikeMarkerSpacing(new[] { new MapMarkerInfo { X = 6.01, Z = 8 } }).Excludes(0,0,null),
            "Survey selection recognizes local peaks, generated categories and the marker exclusion radius");
    }

    private static void Placement(Action<bool, string> check)
    {
        var definition = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "runtime-blocktypes", "ground-surveyor.json")));
        var turned = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "runtime-blocktypes", "ground-surveyor-oriented.json")));
        string[] names = { "ground-surveyor", "worldspike-east", "worldspike-south", "worldspike-west" };
        var variants = names.Select((name, i) => new BlockGroundSurveyor {
            Code = new AssetLocation("gearwright", name), BlockId = 10 + i,
            BlockBehaviors = Array.Empty<BlockBehavior>(), CollisionBoxes = Array.Empty<Cuboidf>(),
        }).ToArray();
        for (int i = 0; i < variants.Length; i++)
        {
            var behavior = new BlockBehaviorGroundSurveyorMultiblock(variants[i]);
            behavior.Initialize(new JsonObject((i == 0 ? definition : turned)["behaviors"]![0]!["properties"]!.DeepClone()));
            variants[i].BlockBehaviors = new BlockBehavior[] { behavior };
        }
        var cube = variants[0];
        var placed = new Dictionary<BlockPos, Block>(); var anchor = new BlockPos(30, 80, 30);
        var air = new Block { Replaceable = 10000 }; var part = new BlockMultiblock { BlockId = 20 };
        var chunk = Stub.Create<IWorldChunk>((_, _) => null);
        bool denied = false, unloaded = false, obstructed = false; int writes = 0;
        BlockEntityWorldspike? owner = null;
        BlockEntity? shaft = null;
        IWorldAccessor? world = null;
        var blocks = Stub.Create<IBlockAccessor>((method, args) => {
            var pos = args?.OfType<BlockPos>().FirstOrDefault();
            if (method.Name == "SetBlock")
            {
                writes++;
                int id = (int)args![0]!;
                Block block = variants.FirstOrDefault(variant => variant.Id == id) ?? (Block)part;
                placed[pos!.Copy()] = block;
                if (block is BlockGroundSurveyor)
                {
                    var handling = EnumHandling.PassThrough;
                    block.BlockBehaviors[0].OnBlockPlaced(world!, pos, ref handling);
                }
            }
            return method.Name switch {
                "IsValidPos" => true, "GetChunkAtBlockPos" => unloaded && pos!.Y == 82 ? null : chunk,
                "GetBlock" => placed.GetValueOrDefault(pos!) ?? (obstructed && pos!.Y == 82 ? new Block() : air),
                "GetBlockEntity" => shaft?.Pos.Equals(pos) == true ? shaft : owner?.Pos.Equals(pos) == true ? owner : null,
                _ => null,
            };
        });
        var claims = Stub.Create<ILandClaimAPI>((method, args) => method.Name == "TryAccess" ? !denied : null);
        world = Stub.Create<IWorldAccessor>((method, args) => method.Name switch {
            "get_BlockAccessor" => blocks, "get_Claims" => claims, "GetIntersectingEntities" => Array.Empty<Entity>(),
            "GetBlock" => args![0] is AssetLocation code ? variants.FirstOrDefault(block => block.Code.Equals(code)) ?? (Block)part : part,
            _ => null,
        });
        var entity = new EntityPlayer();
        var player = Stub.Create<IPlayer>((method, _) => method.Name == "get_Entity" ? entity : null);
        var selection = new BlockSelection { Position = anchor, Face = BlockFacing.UP };
        foreach (string problem in new[] { "claim", "unloaded", "obstruction" })
        {
            denied = problem == "claim"; unloaded = problem == "unloaded"; obstructed = problem == "obstruction";
            string failure = "";
            check(!cube.CanPlaceBlock(world, player, selection, ref failure) && writes == 0 && failure != "",
                "Surveyor rejects the entire " + problem + " footprint before writing any cell");
        }
        denied = unloaded = obstructed = false;
        check(cube.DoPlaceBlock(world, player, selection, new ItemStack(cube)) && placed.Count == 27 && writes == 27 &&
            placed.Keys.ToHashSet().SetEquals(BlockGroundSurveyor.Cells().Select(cell => anchor.AddCopy(cell))),
            "Native surveyor multiblock placement occupies exactly its 3x3x3 volume around the bottom centre");
        cube.Sounds = new BlockSounds();
        foreach (var cell in BlockGroundSurveyor.Cells())
            check(ReferenceEquals(cube.MBGetSounds(blocks, new BlockSelection { Position = anchor.AddCopy(cell) }, new ItemStack(cube),
                    new Vec3i(-cell.X, -cell.Y, -cell.Z)), cube.Sounds),
                "Every surveyor part tolerates native sound probes without a hit position");
        var expectedCells = BlockGroundSurveyor.Cells().Select(cell => anchor.AddCopy(cell)).ToHashSet();
        for (int facing = 0; facing < 4; facing++)
        {
            var front = CartographyTableGeometry.Direction(facing, new Vec3d(0, 0, -4));
            entity.Pos.X = anchor.X + .5 + front.X;
            entity.Pos.Z = anchor.Z + .5 + front.Z;
            placed.Clear();
            writes = 0;
            string failure = "";
            check(cube.TryPlaceBlock(world, player, new ItemStack(cube), selection, ref failure) &&
                placed.GetValueOrDefault(anchor) == variants[facing] && writes == 27 && expectedCells.SetEquals(placed.Keys),
                $"Worldspike faces the player from quarter-turn {facing} and still occupies exactly 27 cells");
            check(variants[facing].OnPickBlock(world, anchor).Block == cube,
                $"Worldspike facing {facing} picks the legacy inventory block");
            var input = CartographyTableGeometry.Direction(facing, new Vec3d(-2, 1, 0));
            owner = new BlockEntityWorldspike { Pos = anchor.Copy() };
            Set(owner, "Block", variants[facing]);
            var expectedDrive = anchor.AddCopy((int)input.X, (int)input.Y, (int)input.Z);
            check(owner.DrivePosition.Equals(expectedDrive), $"Worldspike facing {facing} samples its exposed input");
            owner.Api = Stub.Create<ICoreAPI>((method, _) => method.Name == "get_World" ? world : null);
            foreach (var cell in BlockGroundSurveyor.Cells().Where(c => c.X != 0 || c.Y != 0 || c.Z != 0))
                placed[anchor.AddCopy(cell)] = new BlockMultiblock { OffsetInv = new Vec3i(-cell.X, -cell.Y, -cell.Z) };
            shaft = new TestShaft { Pos = expectedDrive };
            ExerciseDrive(check, owner, shaft, placed, false);
            ExerciseDrive(check, owner, shaft, placed, true);
            shaft = null;
            bool CoversControl(double x, double y, double z)
            {
                var control = CartographyTableGeometry.Transform(facing, new Vec3d(x/16-1, y/16, z/16-1));
                int cx = (int)Math.Floor(control.X), cy = (int)Math.Floor(control.Y), cz = (int)Math.Floor(control.Z);
                var boxSet = variants[facing].MBGetSelectionBoxes(blocks, anchor.AddCopy(cx,cy,cz), new Vec3i(-cx,-cy,-cz));
                return boxSet.Any(box => box.X1 <= control.X-cx && control.X-cx <= box.X2 &&
                    box.Y1 <= control.Y-cy && control.Y-cy <= box.Y2 && box.Z1 <= control.Z-cz && control.Z-cz <= box.Z2);
            }
            check(CoversControl(25.3,9.8,2.09) && CoversControl(25.3,9.8,9.11) && CoversControl(27,15.3,5.6)
                && !CoversControl(37.6,16.5,7),
                $"Worldspike facing {facing} can be selected at either ground dial face and at the shared handle");
        }
    }

    private sealed class TestShaft : BlockEntity { }

    private static void ExerciseDrive(Action<bool, string> check, BlockEntityWorldspike owner,
        BlockEntity shaft, Dictionary<BlockPos, Block> placed, bool crank)
    {
        string rotation = owner.DriveFace.Axis == EnumAxis.X ? "we" : "ns";
        BlockAxle axle = crank ? new BlockLateralCrank() : new BlockAxle();
        axle.Code = new AssetLocation((crank ? "gearwright:lateral-crank-" : "game:woodenaxle-") + rotation);
        axle.Variant = new(new Dictionary<string, string> { ["rotation"] = rotation });
        placed[shaft.Pos] = axle;
        Set(shaft, "Block", axle);
        shaft.Behaviors.Clear();
        BEBehaviorMPBase drive = crank ? new BEBehaviorMPLateralCrank(shaft) : new BEBehaviorMPAxle(shaft);
        var network = new MechanicalNetwork { Valid = true, fullyLoaded = true };
        Set(drive, "gearedRatio", 1f); Set(drive, "network", network);
        shaft.Behaviors.Add(drive); network.Join(drive);
        Set(drive, "AxisSign", rotation == "we" ? new[]{-1,0,0} : new[]{0,0,-1});
        if (crank) Set(drive, "phaseOffsetDegrees", 45d);
        TestAxlePhase(check,owner,drive,network);
        var motorEntity = new TestShaft { Pos = shaft.Pos.AddCopy(owner.DriveFace) };
        Set(motorEntity, "Block", new BlockCreativeRotor {
            Variant = new(new Dictionary<string, string> { ["side"] = owner.DriveFace.Code }) });
        var motor = new BEBehaviorMPCreativeRotor(motorEntity);
        Set(motor, "gearedRatio", 1f);
        network.Join(motor);
        var state = new WorldspikeState { Fitted = true, Work = 121 };
        Set(owner, "state", state);
        owner.Wind(.1f);
        check(network.nodes.Count == 3 && network.nodes[owner.Pos].GetTorque(0, 0, out float load) == 0 &&
            load == WorldspikeState.WindingResistance, "Each aligned drive adds one passive winding load");
        // Exercise the native solver at its five-tick interval, without the periodic client broadcast.
        for (int tick = 0; tick < 100; tick++)
        {
            network.ServerTick(.02f, 5 + 40 * tick);
            owner.Wind(.1f);
        }
        check(state.Work > 121.5, $"Default creative motor winds the {axle.Code} on facing {owner.Facing}");
        Set(motor, "powerSetting", 0);
        double stopped = state.Work;
        network.ServerTick(.02f, 5); owner.Wind(.1f);
        check(state.Work == stopped, "Removing motor power holds the ram at its saved height");
        placed[shaft.Pos] = new BlockAxle { Code = new AssetLocation("woodenaxle-" + (rotation == "we" ? "ns" : "we")) };
        owner.Wind(.1f);
        check(!network.nodes.ContainsKey(owner.Pos), "A crosswise replacement drops the load");
        placed[shaft.Pos] = axle;
        owner.Wind(.1f);
        network.fullyLoaded = false; owner.Wind(.1f);
        check(!network.nodes.ContainsKey(owner.Pos), "An unloaded network cannot carry winding load or work");
        network.fullyLoaded = true;
        state.Work = WorldspikeState.WindSeconds - .01;
        network.Speed = 1; network.NetworkTorque = 1; owner.Wind(.1f);
        check(!owner.IsWinding && !network.nodes.ContainsKey(owner.Pos), "A charged ram releases the shaft load");
    }

    private static void TestAxlePhase(Action<bool,string> check, BlockEntityWorldspike owner,
        BEBehaviorMPBase drive, MechanicalNetwork network)
    {
        var source = owner.InputDrive();
        var pose = new WorldspikeDrivePose();
        var localX = owner.DriveFace.Opposite;
        int sign = -(localX.Normali.X + localX.Normali.Z);
        double maximumError = 0;
        drive.GearedRatio = 2;
        foreach (var propagation in new[]{BlockFacing.NORTH,BlockFacing.SOUTH})
        {
            Set(drive,"propagationDir",propagation);
            network.AngleRad = 3.13f;
            double last = pose.Read(source,localX);
            double expectedSign = sign * (drive.IsRotationReversed() ? -1 : 1);
            foreach (float step in new[]{.04f, .09f, 13f, -10f, 0f})
            {
                double old = network.AngleRad;
                network.UpdateAngle(step*10);
                double angle = pose.Read(source,localX);
                double expectedTravel = (network.AngleRad-old)*drive.GearedRatio*expectedSign;
                double shaft = drive.AngleRad + (drive is BEBehaviorMPLateralCrank crank ? crank.PhaseOffsetRadians : 0);
                maximumError=Math.Max(maximumError,Math.Abs(Math.IEEERemainder(angle-sign*shaft,Math.Tau)));
                maximumError=Math.Max(maximumError,Math.Abs(angle-last-expectedTravel));
                last=angle;
            }
            check(pose.Read(null,localX)==last,"Detaching the axle holds the gear train in place");
        }
        check(source==drive && maximumError<.00001,
            $"Worldspike facing {owner.Facing} follows the native {drive.GetType().Name} through reversal, wraps and skipped frames");
        drive.GearedRatio=1;
        Set(drive,"propagationDir",BlockFacing.NORTH);
    }

    private static void Delivery(Action<bool, string> check)
    {
        var source = new BlockPos(100, 80, 100);
        var cube = new BlockGroundSurveyor { Code = new AssetLocation("gearwright:ground-surveyor"), BlockId = 20 };
        var cells = new Dictionary<BlockPos, Block>();
        foreach (var cell in BlockGroundSurveyor.Cells())
            cells[source.AddCopy(cell)] = cell.X == 0 && cell.Y == 0 && cell.Z == 0 ? cube :
                new BlockMultiblock { OffsetInv = new Vec3i(-cell.X, -cell.Y, -cell.Z) };
        var owners = new Dictionary<BlockPos, BlockEntityCartographyTable>();
        var delivered = new List<CartographyTablePacket>();
        bool denied = false, failCommit = false; int saves = 0; long now = 1000;
        var chunk = Stub.Create<IWorldChunk>((method, _) => {
            if (method.Name == "MarkModified") { if (failCommit) throw new InvalidOperationException("fixture commit rejection"); saves++; }
            return null;
        });
        var blocks = Stub.Create<IBlockAccessor>((method, args) => {
            var pos = args?.OfType<BlockPos>().FirstOrDefault();
            return method.Name switch {
                "GetChunkAtBlockPos" => chunk, "get_MapSizeY" => 256,
                "GetBlockEntity" => owners.GetValueOrDefault(pos!),
                "GetBlock" => cells.GetValueOrDefault(pos!) ?? (owners.GetValueOrDefault(pos!)?.Block ?? new Block()), _ => null,
            };
        });
        var claims = Stub.Create<ILandClaimAPI>((method, _) => method.Name == "TryAccess" ? !denied : null);
        var entity = new EntityPlayer(); entity.Pos.X = 100.5; entity.Pos.Y = 81; entity.Pos.Z = 97;
        var actor = Stub.Create<IServerPlayer>((method, _) => method.Name switch {
            "get_Entity" => entity, "get_PlayerUID" => "surveyor-operator", "get_Privileges" => Array.Empty<string>(), _ => null,
        });
        var observer = Stub.Create<IServerPlayer>((method, _) => method.Name switch {
            "get_Entity" => entity, "get_PlayerUID" => "surveyor-observer", "get_Privileges" => Array.Empty<string>(), _ => null,
        });
        var config = new TreeAttribute();
        var logger = Stub.Create<ILogger>((_, _) => null);
        var world = Stub.Create<IServerWorldAccessor>((method, _) => method.Name switch {
            "get_BlockAccessor" => blocks, "get_Claims" => claims, "get_Config" => config,
            "get_Logger" => logger,
            "get_ElapsedMilliseconds" => now, "get_AllOnlinePlayers" => new IPlayer[] { actor, observer }, _ => null,
        });
        var manager = Stub.Create<IWorldManagerAPI>((method, _) => method.Name is "get_MapSizeX" or "get_MapSizeZ" ? 8192 : null);
        var registration = new WorldspikeRegistration();
        var mods = Stub.Create<IModLoader>((m,_) => m.Name == "GetModSystem" ? registration : null);
        var windingPackets = new List<byte[]>();
        var serverNetwork = Stub.Create<IServerNetworkAPI>((m,a) => {
            if (m.Name == "BroadcastBlockEntityPacket") windingPackets.Add((byte[])a![2]!);
            return null;
        });
        var waypoints=(WaypointMapLayer)RuntimeHelpers.GetUninitializedObject(typeof(WaypointMapLayer));
        waypoints.Waypoints=new List<Waypoint>();
        var mapManager=(WorldMapManager)RuntimeHelpers.GetUninitializedObject(typeof(WorldMapManager));
        Set(mapManager,"MapLayers",new List<MapLayer>{waypoints});
        var mapMods=Stub.Create<IModLoader>((m,_)=>m.Name=="GetModSystem"?mapManager:null);
        var api = Stub.Create<ICoreServerAPI>((method, _) => method.Name switch {
            "get_World" => world, "get_WorldManager" => manager, "get_Side" => EnumAppSide.Server, "get_Logger" => logger,
            "get_ModLoader"=>mapMods, _ => null,
        });
        var debugApi = Stub.Create<ICoreServerAPI>((m,_) => m.Name switch {
            "get_World"=>world, "get_Network"=>serverNetwork, "get_ModLoader"=>mods, "get_Side"=>EnumAppSide.Server, _=>null,
        });
        var spike = new BlockEntityWorldspike { Pos=source.Copy(), Api=debugApi };
        Set(spike,"Block",cube);
        var farther = new BlockEntityWorldspike { Pos=source.AddCopy(20,0,0) };
        var otherDimension = new BlockEntityWorldspike { Pos=new BlockPos(100,80,97,1) };
        registration.Track(farther); registration.Track(otherDimension); registration.Track(spike);
        var args = new TextCommandCallingArgs { Caller=new Caller { Player=actor } };
        denied=true;
        check(WorldspikeRegistration.DebugCharge(debugApi,args).ErrorCode=="access" && windingPackets.Count==0,
            "The debug command leaves a protected Worldspike untouched");
        denied=false;
        var response = WorldspikeRegistration.DebugCharge(debugApi,args);
        var saved = new TreeAttribute(); spike.ToTreeAttributes(saved);
        var reloaded = new WorldspikeState(saved[WorldspikeState.Key]);
        check(response.Status==EnumCommandStatus.Success && reloaded.Fitted && reloaded.Work==3582 &&
            windingPackets.Count==1 && BitConverter.ToDouble(windingPackets[0])==3582,
            "Debug charge fits and saves the nearest Worldspike at exactly 99.5% and synchronizes clients");
        Set(spike,"strikeStart",0L);
        check(WorldspikeRegistration.DebugCharge(debugApi,args).ErrorCode=="busy" && windingPackets.Count==1,
            "A debug charge during a strike leaves the report and charge alone");
        registration.Forget(spike);
        check(registration.Nearest(entity.Pos)==farther,"Unloaded Worldspikes and other dimensions are skipped");
        registration.Forget(farther);
        check(WorldspikeRegistration.DebugCharge(debugApi,args).ErrorCode=="missing","The debug command reports an empty dimension");
        bool committedBeforeBroadcast = true;
        var channel = Stub.Create<IServerNetworkChannel>((method, args) => {
            if (method.Name is "SendPacket" or "BroadcastPacket")
            {
                var packet = (CartographyTablePacket)args![0]!; delivered.Add(packet);
                if (packet.Markers?.Table.Length > 0)
                    committedBeforeBroadcast &= owners.Values.Any(owner => owner.Document.Markers.All.Any(pin => pin.Id == packet.Markers.Table[0].Id));
            }
            return null;
        });
        var service = new CartographyTableSystem(); Set(service, "server", api); Set(service, "serverChannel", channel);
        BlockEntityCartographyTable Owner(int x)
        {
            var owner = new BlockEntityCartographyTable { Pos = new BlockPos(x, 80, 100), Api = api };
            Set(owner, "Block", new BlockCartographyTable { Code = new AssetLocation("gearwright:cartography-table-north"), BlockId = 10 });
            owners[owner.Pos] = owner; service.Attach(owner); return owner;
        }
        var near = Owner(104); var far = Owner(112);
        var report = new MapMarkerInfo {
            Id = Guid.NewGuid().ToString("N"), X = 100.5, Y = 80, Z = 100.5,
            Title = "Slate", Text = "Worldspike survey", Icon = "circle", Color = unchecked((int)0xff54c9bd),
        };
        string Deliver() => !BlockGroundSurveyor.CanUse(world, source, actor) ? "unavailable" :
            service.SurveyorTable(source, actor)?.TableMachineMarker(actor, "gearwright:machine:worldspike", report) ?? "no-table";
        var destination = service.SurveyorTable(source, actor)!;
        destination.Rifts = new Rifts.RiftWorkshopSystem();
        check(destination.SurveyorCanDeliver(actor) == "no-rift" && Deliver() == "no-rift" &&
            near.Document.Markers.All.Length == 0 && saves == 0,
            "A dark table refuses a strike and preserves an undelivered report without committing a pin");
        destination.Rifts = null;
        var personal=report.PersonalCopy(actor.PlayerUID,Guid.NewGuid().ToString("N"));
        personal.Position.X+=10;
        waypoints.Waypoints.Add(personal);
        check(Deliver()=="already-marked" && near.Document.Markers.All.Length==0,
            "An unregistered personal waypoint at exactly ten blocks prevents delivery");
        personal.OwningPlayerUid=observer.PlayerUID;
        check(Deliver() == "applied" && near.Document.Markers.All.Length == 1 && far.Document.Markers.All.Length == 0,
            "A Worldspike report reaches only the nearest accessible loaded table");
        check(service.SurveyorTable(source, actor, far.Pos)?.SurveyorDestination.Equals(far.Pos) == true,
            "A saved report can address its original receiving table");
        var marker = near.Document.Markers.All.Single();
        check(committedBeforeBroadcast && saves == 1 && delivered.Count(packet => packet.Markers?.Table.Any(pin => pin.Id == marker.Id) == true) == 2 &&
            near.Document.CenterX == 100.5 && near.Document.CenterZ == 100.5 && near.Document.Scale == 64,
            "Machine delivery commits one document before both viewers receive the shared pin and recenters only the off-screen view at its existing zoom");
        var restored = CartographyTableDocument.Load(near.Document.Serialize());
        check(restored.CanWrite && restored.Markers.All.Single().Id == marker.Id,
            "Machine pins round-trip through the existing schema-one table document");
        check(Deliver() == "unchanged" && saves == 1,
            "Replay of a saved report keeps the same shared pin without another save or duplicate");
        var overlap=report.Copy();
        overlap.Id=Guid.NewGuid().ToString("N");
        overlap.X+=10;
        check(service.SurveyorTable(source,actor)!.TableMachineMarker(actor,"gearwright:machine:worldspike",overlap)=="already-marked" &&
            near.Document.Markers.All.Length==1,"A different report arriving at the ten-block boundary cannot commit a duplicate");
        foreach (var (site, clearance) in new[]{
            (new WorldspikeTarget("stone/rock-whitemarble","stone","game:block-rock-whitemarble",1900,75,500),1000),
            (new WorldspikeTarget("clay/fire","clay","game:item-clay-fire",1900,75,500),50)})
        {
            var prior = WorldspikePins.Create(site, Guid.NewGuid().ToString("N"));
            var visible = prior.PersonalCopy(actor.PlayerUID, prior.Id);
            waypoints.Waypoints.Add(visible);
            var arriving = WorldspikePins.Create(site with { X=site.X+clearance }, Guid.NewGuid().ToString("N"));
            check(service.SurveyorTable(source,actor)!.TableMachineMarker(actor,WorldspikePins.Producer,arriving)=="already-marked" &&
                near.Document.Markers.All.Length==1, $"A new personal {site.Stop} pin within {clearance} blocks prevents a pending report from committing");
            waypoints.Waypoints.Remove(visible);
        }
        var library = near.Document.Markers;
        check(library.PrepareCopy(marker.Id, actor.PlayerUID, Array.Empty<Waypoint>(), out var copy) == "applied" && copy != null &&
            library.PrepareCopy(marker.Id, actor.PlayerUID, new[] { copy! }, out _) == "already-local" &&
            library.PrepareCopy(marker.Id, actor.PlayerUID, Array.Empty<Waypoint>(), out _) == "applied",
            "Machine pins use ordinary personal-copy deduplication and can be recopied after local deletion");
        void Release()
        {
            var next = near.Document.Markers; next.Remove(next.All.Single().Id); near.CommitMarkers(next.Serialize());
            service.Detach(near); service.Attach(near); now += 1001;
        }
        Release();
        check(Deliver() == "applied" && near.Document.Markers.All.Single().Id != marker.Id,
            "A released machine pin can be recreated after context unload and reload");
        denied = true; now += 1001;
        check(Deliver() == "unavailable", "Claim denial across the frame rejects a survey request");
        denied = false; entity.Pos.Dimension = 1;
        check(Deliver() == "unavailable", "Another dimension cannot trigger a normal-world surveyor");
        entity.Pos.Dimension = 0; entity.Pos.X = 1000;
        check(Deliver() == "unavailable", "Distant players cannot trigger the surveyor remotely");
        entity.Pos.X = 100.5;
        var missing = source.AddCopy(1, 2, 1); cells.Remove(missing);
        check(Deliver() == "unavailable", "A missing or replaced frame part cannot send a marker");
        cells[missing] = new BlockMultiblock { OffsetInv = new Vec3i(-1, -2, -1) };
        Release(); byte[] before = near.Document.Serialize(); delivered.Clear(); failCommit = true;
        check(Deliver() == "write-failed" && before.SequenceEqual(near.Document.Serialize()) && delivered.Count == 0,
            "A rejected chunk commit preserves both the old viewport and marker bytes and broadcasts no pin");
        failCommit = false;
        byte[] future = System.Text.Encoding.UTF8.GetBytes("{\"format\":\"gearwright-cartography-table\",\"schemaVersion\":9,\"future\":17}");
        var tree = new TreeAttribute(); near.ToTreeAttributes(tree); tree.SetBytes(CartographyTableDocument.StorageKey, future);
        near.FromTreeAttributes(tree, world); service.Detach(near); service.Attach(near); now += 1001;
        string newerStatus = Deliver();
        check(newerStatus == "read-only" && near.Document.Serialize().SequenceEqual(future),
            $"Machine delivery leaves a newer table schema's original bytes untouched (status: {newerStatus}, writable: {near.Document.CanWrite})");
        owners.Remove(near.Pos); owners.Remove(far.Pos); now += 1001;
        check(Deliver() == "no-table", "Stale or unloaded table contexts are skipped without loading chunks");
    }
}
