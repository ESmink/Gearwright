using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Gearwright.Hydraulics;
using Gearwright.Jonas;
using Gearwright.Mechanics;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent.Mechanics;
using Vintagestory.ServerMods.NoObf;
using static Gearwright.Contracts.PumpRuntimeFixture;

namespace Gearwright.Contracts;

// Run the native mesh upload and registration path. Valid joint matrices alone
// cannot prove that the engine is going to draw the mesh.
internal static class AnimatedMeshFixture
{
    private sealed class Entity : BlockEntity { }
    private sealed class Shaft(BlockEntity owner,ICoreClientAPI api,string model)
        : ShaftRigRenderer(owner,api,"block/"+model,0)
    {
        internal double Turns;
        protected override double Sample(float dt) => Turns;
        protected override void Adjust(string name,ElementPose node) { }
    }

    internal static void Run(Action<bool,string> check)
    {
        CheckDriveIcons(check);
        foreach (var model in new[]{"large-flywheel-floor","large-flywheel-hanging","guided-roller","leather-belts"})
        {
            var owner = new Entity { Pos=new BlockPos(4,4,4) };
            Set(owner,"Block",new Block());
            Shaft? shaft = null;
            Verify(owner,api=>shaft=new Shaft(owner,api,model),()=>shaft!.Turns=.25,model,check);
        }
        foreach (var pattern in new[]{"","oscillator","gearbox"})
        {
            var bench = new JonasComparator { Pos=new BlockPos(1,2,3) };
            Set(bench,"Block",new BlockJonasComparator { Variant=new(new Dictionary<string,string>{{"facing","north"}}) });
            Set(bench,"Pattern",pattern);
            if (pattern.Length>0) { Set(bench,"Stage",1); Set(bench,"Turns",4.25); }
            var input = new Entity { Pos=bench.Pos.AddCopy(bench.Front.GetCCW()) };
            Set(input,"Block",new BlockAxle { Code=new("game:woodenaxle-ew") });
            var drive = new BEBehaviorMPAxle(input);
            var network = new MechanicalNetwork { Valid=true, fullyLoaded=true };
            Set(drive,"network",network);
            Set(drive,"gearedRatio",1f);
            Set(drive,"AxisSign",new[]{1,0,0});
            input.Behaviors.Add(drive);
            network.Join(drive);
            // Hold the server progress fixed. Only live axle travel can move the input.
            Verify(bench,api=>{ bench.Api=api; return new ComparatorRenderer(bench,api); },
                ()=>network.AngleRad=1.7f,"Jonas comparator "+(pattern=="" ? "empty" : pattern),check,input);
        }

        var pump = new BlockEntityPassiveFluidPump { Pos=new BlockPos(6,7,8) };
        Set(pump,"Block",new Block());
        Verify(pump,api=>new PassiveFluidPumpRenderer(pump,api),null,"passive pump mechanism",check);
    }

    // Both drives share one block type but have perpendicular footprints.
    // Resolve the actual ByType properties with the installed game's loader.
    private static void CheckDriveIcons(Action<bool,string> check)
    {
        string source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"runtime-blocktypes","timber-drive.json"));
        var resolve = typeof(RegistryObjectType).GetMethod("solveByType",BindingFlags.Static|BindingFlags.NonPublic)!;
        foreach (var device in new[]{"belt","roller"})
        foreach (var side in BlockFacing.HORIZONTALS)
        {
            string code = $"timberdrive-{device}-{side.Code}";
            var data = JObject.Parse(source);
            var variant = new Vintagestory.API.Datastructures.OrderedDictionary<string,string>
                { ["device"]=device,["facing"]=side.Code };
            resolve.Invoke(null,new object[]{data,code,variant});
            var shape = data.GetValue("shapeInventory",StringComparison.OrdinalIgnoreCase);
            var gui = data.GetValue("guiTransform",StringComparison.OrdinalIgnoreCase)?.ToObject<ModelTransform>();
            bool belt = device=="belt";
            check((string?)shape?["base"]==(belt ? "gearwright:block/leather-belts" : "gearwright:block/guided-roller") &&
                shape?["rotateY"]==null && gui!=null && gui.Origin.X==(belt ? 1f : .5f) &&
                gui.Origin.Z==(belt ? .5f : 1f) && gui.ScaleXYZ.X is >.7f and <.8f,
                code+" resolves to a centered inventory model independently of world orientation");
        }
    }

    internal static void Verify(BlockEntity owner,System.Func<ICoreClientAPI,IRenderer> create,Action? advance,
        string name,Action<bool,string> check,BlockEntity? input=null)
    {
        var log = Stub.Create<ILogger>((_,_)=>null);
        var chunk = Stub.Create<IWorldChunk>((_,_)=>null);
        var access = Stub.Create<IBlockAccessor>((m,a)=>m.Name switch {
            "GetChunkAtBlockPos"=>chunk,
            "GetBlockEntity"=>owner.Pos.Equals(a![0]) ? owner : input?.Pos.Equals(a![0])==true ? input : null,
            "GetBlock"=>input?.Pos.Equals(a![0])==true ? input.Block : null,_=>null
        });
        var world = Stub.Create<IClientWorldAccessor>((m,_)=>m.Name switch {
            "get_BlockAccessor"=>access,"get_Logger"=>log,_=>null
        });
        AnimationUtil? native = null;
        var active = new HashSet<IRenderer>();
        var events = Stub.Create<IClientEventAPI>((m,a)=> {
            if (m.Name=="RegisterRenderer" && a![0] is AnimationUtil util) native=util;
            if (m.Name=="RegisterRenderer" && (EnumRenderStage)a![1]! == EnumRenderStage.Opaque) active.Add((IRenderer)a[0]!);
            if (m.Name=="UnregisterRenderer") active.Remove((IRenderer)a![0]!);
            return null;
        });
        var tex = new TextureAtlasPosition {atlasTextureId=1,x2=1,y2=1};
        var atlas = Stub.Create<ITexPositionSource>((m,_)=>m.Name switch {
            "get_Item"=>tex,"get_AtlasSize"=>new Size2i(256,256),_=>null
        });
        MeshData? mesh = null;
        Shape? uploaded = null;
        var tess = Stub.Create<ITesselatorAPI>((m,a)=> {
            if (m.Name=="TesselateShape")
            {
                uploaded = (Shape)a![1]!;
                a![2] = mesh = CartographyMeshFixture.Tesselate((TesselationMetaData)a[0]!, (Shape)a[1]!);
            }
            return m.Name=="GetTextureSource" ? atlas : null;
        });
        var render = Stub.Create<IRenderAPI>((m,_)=>m.Name=="UploadMultiTextureMesh" ?
            new MultiTextureMeshRef([],[]) : null);
        var assets = Stub.Create<IAssetManager>((m,a)=> {
            if (m.Name!="TryGet") return null;
            var location=((AssetLocation)a![0]!).Path;
            var relative=location.StartsWith("shapes/item/jonas/frames/",StringComparison.Ordinal)
                ? Path.Combine("jonas",Path.GetFileName(location)) : location["shapes/block/".Length..];
            var path=Path.Combine(AppContext.BaseDirectory,"runtime-shapes",relative);
            var shape=Newtonsoft.Json.JsonConvert.DeserializeObject<Shape>(File.ReadAllText(path));
            return Stub.Create<IAsset>((method,_)=>method.Name=="ToObject" ? shape : null);
        });
        var cache = new Dictionary<string,object>();
        var api = Stub.Create<ICoreClientAPI>((m,_)=>m.Name switch {
            "get_World"=>world,"get_Event"=>events,"get_Render"=>render,"get_Tesselator"=>tess,
            "get_Assets"=>assets,"get_ObjectCache"=>cache,"get_Side"=>EnumAppSide.Client,_=>null
        });
        int previous = Vintagestory.API.Config.RuntimeEnv.MainThreadId;
        Vintagestory.API.Config.RuntimeEnv.MainThreadId = Environment.CurrentManagedThreadId;
        try
        {
            using var renderer = create(api);
            void Frame() => renderer.OnRenderFrame(.016f,EnumRenderStage.Opaque);
            if (advance!=null) Frame();
            var registered = native!.renderer;
            bool Ready() => active.Contains(registered) && registered.ShouldRender &&
                mesh!.CustomInts.Values.Take(mesh.VerticesCount).Any(j=>j>0);
            check(Ready(),name+" uploads visible skinned geometry at rest");
            if (name=="guided-roller") CheckRollerFaces(uploaded!,mesh!,check);
            if (advance!=null)
            {
                var rest = (float[])native!.animator.Matrices.Clone();
                advance();
                Frame();
                check(Ready() && !rest.SequenceEqual(native.animator.Matrices),
                    name+" stays visible when its joints move");
            }
            renderer.Dispose();
            check(!active.Contains(registered) && !registered.ShouldRender,name+" retires its native renderer");
        }
        finally { Vintagestory.API.Config.RuntimeEnv.MainThreadId=previous; }
    }

    private static void CheckRollerFaces(Shape shape,MeshData mesh,Action<bool,string> check)
    {
        int vertex = 0, metal = 0;
        void Visit(ShapeElement[] elements)
        {
            foreach (var e in elements)
            {
                int faces = e.FacesResolved?.Count(f=>f?.Enabled==true) ?? 0;
                if (e.Name is string part && (part=="carrier-roll-rod" || part.StartsWith("carrier-roll-journal-") ||
                    part.StartsWith("carrier-roll-spool-") && part.Contains("-ring-")))
                {
                    if (faces!=6) throw new InvalidDataException("Open roller segment "+e.Name);
                    for (int i=0;i<faces;i++)
                    {
                        int uv = 2*(vertex+4*i);
                        float du = mesh.Uv[uv+4]-mesh.Uv[uv], dv = mesh.Uv[uv+5]-mesh.Uv[uv+1];
                        if (!(Math.Abs(du*dv)>0)) throw new InvalidDataException("Collapsed roller texture "+e.Name);
                    }
                    metal++;
                }
                vertex += 4*faces;
                Visit(e.Children ?? []);
            }
        }
        Visit(shape.Elements);
        check(vertex==mesh.VerticesCount && metal==3+4*12,"SDK uploads six textured faces on each roller journal and cap segment");
    }
}
