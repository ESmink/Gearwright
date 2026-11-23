using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gearwright.Steam;
using Gearwright.Hydraulics;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;
using static Gearwright.Contracts.PumpRuntimeFixture;

namespace Gearwright.Contracts;

internal static class SteamWorkshopFixture
{
    public static void Run(Action<bool,string> check)
    {
        var row = Enumerable.Range(0,4).Select(z => (0,z)).ToArray();
        check(BoilerLayout.Partition(row,false).Single().Area == 4 && BoilerLayout.Partition(row,true).Count() == 4,
            "Four grates form one narrow firebox and four separate kettle shells");
        var square = new[] { (0,0),(1,0),(0,1),(1,1) };
        check(BoilerLayout.Partition(square,true).Single().Area == 4 &&
            BoilerLayout.Partition(square.Take(1),false).Single().Area == 1,"A starter grate works alone and complete squares merge");
        foreach (var (w,d,h,rate,reserve,cold,yield) in new[] {
            (1,1,1,125,25,.6,4000), (2,2,1,100,60,2.0,4800), (2,2,2,75,120,3.6,5400) })
        {
            var r = BoilerRating.For(w,d,h,"copper");
            double use = 1/(24*r.BankDays) + r.CoalForHeat(rate*.00075*(80*4.18+2257),24);
            check(r.Rate == rate && r.Reserve == reserve && Math.Abs(r.ColdHours-cold) < 1e-8 &&
                Math.Abs(r.Rate/use-yield) < 1e-8,"Shape preserves cold start, rated output, reserve and steam per coal");
        }
        var json = JsonObject.FromJson(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"fixtures","steam-workshop-schema1.json")));
        var tree = new TreeAttribute();
        foreach (var key in new[]{"water","temperature","steam","fuel","warmth","progress"}) tree.SetDouble(key,json[key].AsDouble());
        foreach (var key in new[]{"schemaVersion","ports"}) tree.SetInt(key,json[key].AsInt());
        tree.SetString("foreign",json["foreign"].AsString());
        var state = SteamState.Read(tree);
        var saved = (ITreeAttribute)state.Write(); var reload = SteamState.Read(saved);
        check(reload.Writable && reload.Fuel == .875 && reload.Steam == 12.25 && reload.Water == .75 &&
            reload.Ports == 9 && saved.GetString("foreign") == "keep", "Steam schema one preserves contents, both ports and unknown fields");
        check(reload.RadiatorInlet == BlockFacing.EAST && saved.GetInt("schemaVersion")==1,
            "Legacy radiator inlets stay east and unrelated machines keep their original schema");
        foreach (var face in SteamCooker.Inlets)
        {
            var mounted = SteamState.Read(tree);
            mounted.SetRadiatorInlet(face);
            var document = (ITreeAttribute)mounted.Write();
            var again = SteamState.Read(document);
            check(again.Writable && again.RadiatorInlet == face && document.GetInt("schemaVersion")==2 &&
                document.GetString("foreign")=="keep" && again.Fuel==reload.Fuel && again.Warmth==reload.Warmth,
                $"A schema 1 fixture migrates to a {face.Code} inlet and survives reloading");
        }
        foreach (bool draft in new[]{true,false})
        {
            var legacy = tree.Clone();
            legacy.SetBool("draftOpen",draft);
            var fire = SteamState.Read(legacy);
            fire.ConfigureFirebox();
            var document = (ITreeAttribute)fire.Write();
            var again = SteamState.Read(document);
            check(again.Writable && again.Lit == draft && again.Fuel == .875 && !again.HatchOpen &&
                again.HatchFace == BlockFacing.NORTH && document.GetString("foreign") == "keep" &&
                document.GetInt("schemaVersion") == 3, "Existing banked fuel and lit embers survive migration and reload");
            document.SetString("hatchFace","up");
            check(!SteamState.Read(document).Writable && Bytes(SteamState.Read(document).Write()).SequenceEqual(Bytes(document)),
                "Malformed hatch directions are kept read-only");
        }
        foreach (var invalid in new Action<ITreeAttribute>[] { t=>t.SetInt("schemaVersion",2), t=>t.SetString("water","0"),
            t=>t.SetDouble("steam",double.NaN), t=>t.SetInt("ports",3), t=>t.SetInt("schemaVersion",3),
            t=>{t.SetInt("schemaVersion",2); t.SetString("radiatorInlet","up");},
            t=>{t.SetInt("schemaVersion",2); t.SetString("radiatorInlet","unknown");} })
        {
            var t = tree.Clone(); invalid(t);
            var protectedState = SteamState.Read(t);
            check(!protectedState.Writable && Bytes(protectedState.Write()).SequenceEqual(Bytes(t)),
                "Protected steam state survives byte-for-byte");
        }
        check(!SteamState.Read(new StringAttribute("original")).Writable,"Non-tree steam state is protected");
        RunStarter(check);
        const string locale = "gearwright-cooker-fixture";
        string previous = Lang.CurrentLocale, fallback = Lang.DefaultLocale;
        Lang.AvailableLanguages[locale] = Stub.Create<ITranslationService>((method,args) => method.Name switch {
            "Get" or "GetMatching" => args![0]?.ToString(), "HasTranslation" => false, _ => null });
        var property = typeof(Lang).GetProperty(nameof(Lang.CurrentLocale))!;
        try
        {
            property.SetValue(null,locale); Lang.DefaultLocale=locale;
            CookMeal(check);
        }
        finally { property.SetValue(null,previous); Lang.DefaultLocale=fallback; Lang.AvailableLanguages.Remove(locale); }
        HeatAndDrive(check);
        CheckConsumerMeshes(check);
        CheckConsumerPlacement(check);
        CheckModularEngine(check);
        RunCompoundEngine(check);
        CheckCrankSkinning(check);
    }

    private static void CheckCrankSkinning(Action<bool,string> check)
    {
        var entity = new SteamMachine { Pos=new BlockPos(8,8,8) };
        var shaft = new BlockSteamEngine { Code=new("gearwright:steamshaft-we"),
            Variant=new(new Dictionary<string,string>{{"rotation","we"}}) };
        Set(entity,"Block",shaft);
        var drive = new SteamEngineDrive(entity);
        var network = new MechanicalNetwork();
        Set(drive,"network",network); Set(drive,"gearedRatio",1f);
        drive.SetOrientations();
        foreach (var path in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory,"runtime-shapes","steam"),"*.json"))
        {
            var shape = Newtonsoft.Json.JsonConvert.DeserializeObject<Shape>(File.ReadAllText(path))!;
            var frames = SteamCrankPose.Prepare(shape);
            shape.InitForAnimations(Stub.Create<ILogger>((_,_)=>null),"steam-crank");
            var rig = new SteamCrankPose(shape,frames);
            var matrices = new float[(shape.JointsById.Keys.Max()+1)*16];
            var defaults = new float[matrices.Length];
            float[] Sample(float angle)
            {
                network.AngleRad = angle;
                rig.Apply(drive.ModelTurns(BlockFacing.SOUTH),matrices,defaults);
                return (float[])matrices.Clone();
            }
            var rest = Sample(0);
            var forward = Sample(.91f);
            var reverse = Sample(-.91f);
            check(!rest.SequenceEqual(forward) && !forward.SequenceEqual(reverse) &&
                reverse.SequenceEqual(defaults) && rest.SequenceEqual(Sample(0)),
                $"Network rotation, reverse and stop reach the native shader matrices of {Path.GetFileNameWithoutExtension(path)}");
        }
        CheckRenderedShaft(check,entity,drive,network);
    }

    private static void CheckRenderedShaft(Action<bool,string> check,SteamMachine owner,SteamEngineDrive drive,MechanicalNetwork network)
    {
        var log = Stub.Create<ILogger>((_,_)=>null);
        var chunk = Stub.Create<IWorldChunk>((_,_)=>null);
        var access = Stub.Create<IBlockAccessor>((m,a)=>m.Name switch {
            "GetChunkAtBlockPos"=>chunk,"GetBlockEntity"=>owner.Pos.Equals(a![0]) ? owner : null,_=>null
        });
        var world = Stub.Create<IClientWorldAccessor>((m,_)=>m.Name switch {
            "get_BlockAccessor"=>access,"get_Logger"=>log,_=>null
        });
        AnimationUtil? native = null;
        var events = Stub.Create<IClientEventAPI>((m,a)=> {
            if (m.Name=="RegisterRenderer" && a![0] is AnimationUtil util) native=util;
            return null;
        });
        var tex = new TextureAtlasPosition {atlasTextureId=1,x2=1,y2=1};
        var atlas = Stub.Create<ITexPositionSource>((m,_)=>m.Name switch {
            "get_Item"=>tex,"get_AtlasSize"=>new Size2i(256,256),_=>null
        });
        MeshData? mesh = null;
        var tess = Stub.Create<ITesselatorAPI>((m,a)=> {
            if (m.Name=="TesselateShape")
                a![2] = mesh = CartographyMeshFixture.Tesselate((TesselationMetaData)a[0]!, (Shape)a[1]!);
            return m.Name=="GetTextureSource" ? atlas : null;
        });
        var render = Stub.Create<IRenderAPI>((m,_)=>m.Name=="UploadMultiTextureMesh" ?
            new MultiTextureMeshRef([],[]) : null);
        var assets = Stub.Create<IAssetManager>((m,a)=> {
            if (m.Name!="TryGet") return null;
            var path=Path.Combine(AppContext.BaseDirectory,"runtime-shapes","steam",Path.GetFileName(((AssetLocation)a![0]!).Path));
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
            using var renderer = new SteamEngineRenderer(drive,api);
            network.AngleRad=0;
            renderer.OnRenderFrame(.016f,EnumRenderStage.Opaque);
            var rest=(float[])native!.animator.Matrices.Clone();
            network.AngleRad=1.2f;
            renderer.OnRenderFrame(.016f,EnumRenderStage.Opaque);
            check(native.renderer.ShouldRender && mesh!.CustomInts.Values.Take(mesh.VerticesCount).Any(j=>j>0) &&
                !rest.SequenceEqual(native.animator.Matrices),
                "The live metal shaft renderer uploads skinned vertices and changes the matrices used by the native draw pass");
        }
        finally { Vintagestory.API.Config.RuntimeEnv.MainThreadId=previous; }
    }

    private static void CheckModularEngine(Action<bool,string> check)
    {
        var baseline = CylinderRating.For("standard","standard","bronze");
        var quick = CylinderRating.For("short","standard","bronze");
        var slow = CylinderRating.For("long","standard","bronze");
        var wide = CylinderRating.For("standard","wide","iron");
        var clad = CylinderRating.For("standard","wide","ceramic");
        check(quick.FreeSpeed > baseline.FreeSpeed && slow.FreeSpeed < baseline.FreeSpeed &&
            quick.Torque < baseline.Torque && slow.Torque > baseline.Torque &&
            quick.TorqueAt(quick.FreeSpeed,200) == 0, "Throw trades light-load speed for starting torque");
        check(wide.Area > baseline.Area && wide.PressureLimit == 320 && baseline.PressureLimit == 200 &&
            wide.WorkingRate(.275,200) > baseline.WorkingRate(.275,200) &&
            wide.HeatLoss > clad.HeatLoss && wide.HeatingMass < clad.HeatingMass &&
            wide.PressureLimit == clad.PressureLimit, "Bore increases force and demand, while cladding trades warm-up for running economy");
        var receiver = new SteamReceiver();
        double charge = receiver.Headroom(70);
        receiver.Deposit(charge);
        var persisted = SteamState.Read(receiver.State.Write());
        var loaded = new SteamReceiver {State=persisted};
        check(Math.Abs(loaded.Pressure-70)<1e-7 && Math.Abs(loaded.Headroom(70))<1e-7,
            "Receiver pressure and working steam survive save and reload in the steam schema");
        double drawn = loaded.Withdraw(999);
        check(drawn>0 && Math.Abs(drawn+loaded.State.Steam-charge)<1e-8 && loaded.Withdraw(999)==0,
            "Compound delivery conserves the admitted exhaust and stops at atmospheric pressure");
        foreach (var face in BlockFacing.HORIZONTALS)
            check(SteamCylinder.RightOf(face).Axis!=face.Axis &&
                SteamCylinder.RightOf(SteamCylinder.RightOf(face))==face.Opposite,
                $"Receiver and shaft coupling rotate together at the {face.Code} inlet");
        check(Enumerable.Range(0,60).All(i=>Math.Abs(CylinderRating.PowerStroke(i/60d)+
            CylinderRating.PowerStroke(i/60d+.25)-2)<1e-8), "Two equal quartered cylinders smooth the double-acting torque pulses");
    }

    private static void RunCompoundEngine(Action<bool,string> check)
    {
        var nodes = new Dictionary<BlockPos,BlockEntity>();
        var chunk = Stub.Create<IWorldChunk>((_,_)=>null);
        var access = Stub.Create<IBlockAccessor>((m,a)=>m.Name switch {
            "GetChunkAtBlockPos"=>chunk, "GetBlockEntity"=>nodes.GetValueOrDefault((BlockPos)a![0]!),
            "GetBlock"=>nodes.GetValueOrDefault((BlockPos)a![0]!)?.Block, _=>null });
        int vents = 0;
        var world = Stub.Create<IWorldAccessor>((m,_)=> {
            if (m.Name=="SpawnParticles") vents++;
            return m.Name switch {"get_BlockAccessor"=>access,"get_Side"=>EnumAppSide.Server,_=>null};
        });
        var api = Stub.Create<ICoreAPI>((m,_)=>m.Name switch {"get_World"=>world,"get_Side"=>EnumAppSide.Server,_=>null});
        SteamCylinder MakeCylinder(BlockPos pos,string bore)
        {
            var shaft = new SteamMachine {Pos=pos.NorthCopy(),Api=api};
            Set(shaft,"Block",new BlockSteamEngine {Code=new("gearwright:steamshaft-we"),
                Variant=new(new Dictionary<string,string>{{"rotation","we"}})});
            var drive = new SteamEngineDrive(shaft);
            Set(drive,"Api",api);
            shaft.Behaviors.Add(drive);
            nodes.Add(shaft.Pos,shaft);
            var c = new SteamCylinder {Pos=pos,Api=api};
            Set(c,"Block",new BlockCylinderFitting {Code=new($"gearwright:steamcylinder-standard-{bore}-bronze-south"),
                Variant=new(new Dictionary<string,string>{{"stroke","standard"},{"bore",bore},{"jacket","bronze"},{"side","south"}})});
            Set(c,"rating",CylinderRating.For("standard",bore,"bronze"));
            nodes.Add(c.Pos,c);
            c.State.Temperature=100;
            return c;
        }
        var first=MakeCylinder(new BlockPos(8,8,8),"standard");
        var second=MakeCylinder(first.Pos.EastCopy(),"wide");
        var supply=new BlockEntityFluidPipe {Pos=first.Pos.SouthCopy(),Api=api};
        Set(supply,"ports",Enumerable.Repeat(true,6).ToArray());
        nodes.Add(supply.Pos,supply);
        var receiver=new SteamReceiver {Pos=second.Pos.SouthCopy(),Api=api};
        Set(receiver,"Block",new BlockCylinderFitting {Code=new("gearwright:steamreceiver-south"),
            Variant=new(new Dictionary<string,string>{{"side","south"}})});
        nodes.Add(receiver.Pos,receiver);
        check(first.Shaft()!=null && second.Shaft()!=null && SteamCylinder.CompoundPair(world,second,out var hp) &&
            hp==first && !SteamCylinder.CompoundPair(world,first,out _), "A wider right-hand cylinder and a live shaft form one compound pair");
        receiver.Deposit(receiver.Headroom(30));
        double before=receiver.State.Steam;
        supply.CommitPumpTransfer(new(HydraulicCodes.Steam),30,100,0,BlockFacing.NORTH);
        first.Step(.05);
        double filled=receiver.State.Steam;
        check(first.DeliveredTorque(0)>0 && supply.ContentAmountLitres<30 && filled>before && vents==0,
            "The first cylinder pays for live steam and puts its exhaust into the receiver");
        double fresh=supply.ContentAmountLitres;
        second.Step(.05);
        check(second.DeliveredTorque(0)>0 && receiver.State.Steam<filled && supply.ContentAmountLitres==fresh && vents==1,
            "The second piston drives on measured receiver steam and vents through its own exhaust");

        const double speed=.275, hours=.005;
        var network = new MechanicalNetwork { Speed=(float)speed };
        foreach (var c in new[]{first,second})
        {
            var drive = c.Shaft()!;
            Set(drive,"gearedRatio",1f); Set(drive,"network",network);
        }
        double SpecificConsumption(bool compound)
        {
            double steam=0, work=0;
            double charge=HydraulicMath.GasStandardLitresForGaugePressure(200,100);
            for (int tick=0; tick<800; tick++)
            {
                supply.CommitPumpTransfer(new(HydraulicCodes.Steam),charge,100,0,BlockFacing.NORTH);
                first.Step(hours);
                if (compound) second.Step(hours);
                if (tick < 400) continue; // Give the receiver time to settle before measuring.
                steam += charge-supply.ContentAmountLitres;
                work += hours*speed*(first.DeliveredTorque(speed)+(compound ? second.DeliveredTorque(speed) : 0));
            }
            return steam/work;
        }
        double series=SpecificConsumption(true);
        nodes.Remove(receiver.Pos);
        double saving=1-series/SpecificConsumption(false);
        check(saving is > .15 and < .25,
            $"Warm compound drive uses {saving:P1} less live steam per indicated shaft work at 200 kPa and half standard speed");
        nodes.Remove(first.Pos.NorthCopy());
        fresh=supply.ContentAmountLitres;
        first.Step(.05);
        check(first.DeliveredTorque(0)==0 && supply.ContentAmountLitres==fresh,
            "Removing the local crank stops admission and torque while preserving both cylinder blocks");
    }

    private static void CheckConsumerPlacement(Action<bool,string> check)
    {
        BlockPos pos = new(8,8,8);
        var heater = new SteamMachine {Pos=pos};
        var cooker = new SteamCooker {Pos=pos};
        var feed = new BlockEntityFluidPipe {Pos=pos.DownCopy()};
        var block = new BlockSteamMachine {Code=new("gearwright:steamradiator")};
        var stove = new BlockSteamMachine {Code=new("gearwright:steamhotplate")};
        Set(heater,"Block",block); Set(cooker,"Block",stove);
        bool allowed = true;
        var claims = Stub.Create<ILandClaimAPI>((m,_)=> m.Name=="TryAccess" ? allowed : null);
        SteamMachine target = heater;
        var access = Stub.Create<IBlockAccessor>((m,a)=>m.Name=="GetBlockEntity" ?
            (pos.Equals(a![0]) ? (BlockEntity)target : feed.Pos.Equals(a[0]) ? feed : null) : null);
        var world = Stub.Create<IWorldAccessor>((m,_)=>m.Name switch {
            "get_Claims"=>claims,"get_BlockAccessor"=>access,"get_Side"=>EnumAppSide.Server,_=>null });
        var pick = new BlockSelection {Position=pos,Face=BlockFacing.UP};
        Set(feed,"ports",new bool[6]);
        check(block.DoPlaceBlock(world,null!,pick,new(block)) && heater.State.RadiatorInlet==BlockFacing.DOWN &&
            feed.CanConnect(BlockFacing.UP), "Placing a heater on a floor pipe orients its plate and opens the matching pipe port");
        pick.Face=BlockFacing.DOWN;
        string failure = "";
        check(!block.TryPlaceBlock(world,null!,new(block),pick,ref failure) && failure=="gearwright-radiator-mount",
            "A ceiling click explains the wall or floor mount");
        target=cooker;
        pick.Face=BlockFacing.WEST;
        feed.Pos=pos.EastCopy();
        Set(feed,"ports",new bool[6]);
        allowed=false;
        stove.DoPlaceBlock(world,null!,pick,new(stove));
        check(!feed.CanConnect(BlockFacing.WEST), "Placing a cooker beside a protected pipe preserves its port");
        allowed=true;
        stove.DoPlaceBlock(world,null!,pick,new(stove));
        check(feed.CanConnect(BlockFacing.WEST), "Placing the brick cooker against a side pipe opens the mating socket");
    }

    private static void CheckConsumerMeshes(Action<bool,string> check)
    {
        const double x = 4.2/16;
        var source = new MeshData(4,6) { VerticesCount=4 };
        var port = SteamMachine.GrilleOutlet(BlockFacing.DOWN,x);
        source.xyz[0]=(float)port.X; source.xyz[1]=(float)port.Y; source.xyz[2]=(float)port.Z;
        var manager = Stub.Create<ITesselatorManager>((m,_) => m.Name=="GetDefaultBlockMesh" ? source : null);
        MeshData? submitted = null;
        var pool = Stub.Create<ITerrainMeshPool>((m,a) => { if (m.Name=="AddMeshData") submitted=(MeshData)a![0]!; return null; });
        var pieces = new List<string>();
        var asset = Stub.Create<IAsset>((m,_) => m.Name=="ToObject" ? new Shape() : null);
        var assets = Stub.Create<IAssetManager>((m,a) => {
            if (m.Name!="TryGet") return null;
            pieces.Add(((AssetLocation)a![0]!).Path);
            return asset;
        });
        var tess = Stub.Create<ITesselatorAPI>((m,a) => { if (m.Name=="TesselateShape") a![2]=source.Clone(); return null; });
        var pos = new BlockPos(3,3,3);
        var pipe = new BlockEntityFluidPipe {Pos=pos.WestCopy()};
        var chunk = Stub.Create<IWorldChunk>((_,_)=>null);
        var access = Stub.Create<IBlockAccessor>((m,a) => m.Name switch {
            "GetChunkAtBlockPos" => chunk, "GetBlockEntity" => pipe.Pos.Equals(a![0]) ? pipe : null, _ => null });
        var world = Stub.Create<IWorldAccessor>((m,_)=>m.Name=="get_BlockAccessor" ? access : null);
        var client = Stub.Create<ICoreClientAPI>((m,_)=>m.Name switch {
            "get_TesselatorManager"=>manager, "get_Assets"=>assets, "get_World"=>world, "get_Side"=>EnumAppSide.Client, _=>null });
        var heater=new SteamMachine {Api=client, Pos=pos};
        Set(heater,"Block",new Block { Code=new("gearwright:steamradiator") });
        foreach (var face in SteamCooker.Inlets)
        {
            heater.State.SetRadiatorInlet(face);
            heater.OnTesselation(pool,tess);
            var exhaust=SteamMachine.GrilleOutlet(face,x);
            check(submitted != null && exhaust.SquareDistanceTo(submitted.xyz[0],submitted.xyz[1],submitted.xyz[2])<1e-10,
                $"Native {face.Code} heater mesh and its actual exhaust origin coincide");
        }
        var cooker = new SteamCooker {Api=client,Pos=pos};
        Set(cooker,"Block",new Block { Code=new("gearwright:steamhotplate") });
        var ports = new bool[6]; ports[BlockFacing.EAST.Index]=true; Set(pipe,"ports",ports);
        cooker.RefreshSocketMesh();
        cooker.OnTesselation(pool,tess);
        check(pieces.Count(p=>p.EndsWith("hotplate-socket.json"))==1 && pieces.Count(p=>p.EndsWith("hotplate-plug.json"))==4,
            "The client meshes a bolted socket on the working pipe and plugs all four unused cooker faces");
        ports[BlockFacing.EAST.Index]=false;
        pieces.Clear();
        cooker.RefreshSocketMesh();
        cooker.OnTesselation(pool,tess);
        check(pieces.Count(p=>p.EndsWith("hotplate-plug.json"))==5, "Closing the pipe restores the cooker's small plug");
    }
    private static byte[] Bytes(IAttribute value)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        value.ToBytes(writer);
        return stream.ToArray();
    }
    private static void RunStarter(Action<bool,string> check)
    {
        var chunk = Stub.Create<IWorldChunk>((_,_) => null);
        bool loaded = true;
        var smoke = new List<Vec3d>();
        IPlayer? operatorPlayer = null;
        var claims = Stub.Create<ILandClaimAPI>((m,_)=>m.Name == "TryAccess" ? true : null);
        var nodes = new Dictionary<BlockPos,BlockEntity>();
        var access = Stub.Create<IBlockAccessor>((m,a) => m.Name switch {
            "GetChunkAtBlockPos" => loaded ? chunk : null, "GetBlockEntity" => nodes.GetValueOrDefault((BlockPos)a![0]!), _ => null });
        var world = Stub.Create<IWorldAccessor>((m,a) => {
            if (m.Name=="SpawnParticles" && a![0] is SimpleParticleProperties puff) smoke.Add(puff.MinPos);
            return m.Name switch {"get_BlockAccessor"=>access,"get_Side"=>EnumAppSide.Server,
                "get_Claims"=>claims,"PlayerByUid"=>operatorPlayer,_=>null};
        });
        var api = Stub.Create<ICoreAPI>((m,a) => m.Name switch {
            "get_World"=>world,"get_Side"=>EnumAppSide.Server,_=>null });
        var fire = new SteamMachine { Api=api, Pos=new BlockPos(16,16,16) };
        var fireBlock = new BlockBoilerFirebox { Code=new("gearwright:steamfirebox") };
        Set(fire,"Block",fireBlock);
        var actor = new EntityPlayer { World=world };
        actor.Pos.X=16.5; actor.Pos.Y=16; actor.Pos.Z=14;
        var pick = new BlockSelection {Position=fire.Pos,Face=BlockFacing.UP,HitPosition=new(.5,1,.5)};
        operatorPlayer=Stub.Create<IPlayer>((m,_)=>m.Name switch {
            "get_Entity"=>actor,"get_CurrentBlockSelection"=>pick,_=>null
        });
        var kettleBlock = new Block { Code=new("gearwright:steamkettle-copper") };
        kettleBlock.Variant = new(new Dictionary<string,string> { ["finish"]="copper" });
        var kettle = new SteamMachine { Api=api, Pos=fire.Pos.UpCopy() }; Set(kettle,"Block",kettleBlock);
        nodes[fire.Pos]=fire; nodes[kettle.Pos]=kettle;
        check(fireBlock.DoPlaceBlock(world,operatorPlayer,pick,new(fireBlock)) && fire.State.HatchOwner &&
            fire.State.HatchFace==BlockFacing.NORTH, "The first service door faces the player who placed it");
        var map = new Dictionary<(int,int),SteamMachine> { [(16,16)] = fire };
        var bank = new BoilerBank(new(16,16,1,1),map,0);
        fire.State.Fuel=1; kettle.State.Water=1;
        bank.Tick(.1,24);
        check(kettle.State.Temperature==20 && fire.State.Fuel==1 && !bank.Light(fire),
            "Coal stays cold and a closed hatch cannot light it");
        fire.State.HatchOpen=true;
        check(fireBlock.OnTryIgniteBlock(actor,fire.Pos,2)==EnumIgniteState.NotIgnitablePreventDefault,
            "A torch on the outside of the grate cannot start the fire");
        pick.Face=BlockFacing.NORTH;
        var handling=EnumHandling.PassThrough;
        fireBlock.OnTryIgniteBlockOver(actor,fire.Pos,1,ref handling);
        check(!fire.State.Lit && fireBlock.OnTryIgniteBlock(actor,fire.Pos,0)==EnumIgniteState.Ignitable &&
            fireBlock.OnTryIgniteBlock(actor,fire.Pos,2)==EnumIgniteState.IgniteNow,
            "The open hatch accepts the same timed ignition states as a vanilla torch");
        fireBlock.OnTryIgniteBlockOver(actor,fire.Pos,2,ref handling);
        check(fire.State.Lit,"Finishing torch ignition through the hatch commits its first charge");
        fire.State.HatchOpen=false;
        bank = new BoilerBank(new(16,16,1,1),map,0);
        for (int i=1; i<=60; i++) bank.Tick(i/100d,24);
        check(Math.Abs(kettle.State.Temperature-100)<1e-6 && kettle.State.Steam < .00001,
            "One firebox boils its full single copper kettle in 0.6 game hours");
        bank.Tick(.8,24);
        check(Math.Abs(kettle.State.Steam-25)<1e-6 && Math.Abs(kettle.State.Water+25*.00075-1)<1e-6,
            "Starter produces metered steam and conserves water at maximum reserve");
        check(smoke.Count>0 && smoke[^1].DistanceTo(fire.Pos.ToVec3d().Add(.5,2.05,.5))<1e-6 &&
            Math.Abs(kettle.OutletPressure(BlockFacing.WEST)-200)<1e-6,
            "The covered fire smokes at the flue and the free gauge reads its full reserve");
        double before = fire.State.Fuel;
        bank.Tick(1,24);
        check(Math.Abs(before-fire.State.Fuel-.2/(12*24))<1e-8,"Full boiler banks its coal at the ember rate");
        before = fire.State.Fuel; loaded=false; bank.Tick(1.2,24);
        check(fire.State.Fuel == before,"Unloaded chunk boundary suspends burning");
        loaded=true;
        var inlet = new BlockEntityFluidPipe { Api=api, Pos=kettle.Pos.NorthCopy() };
        var outlet = new BlockEntityFluidPipe { Api=api, Pos=kettle.Pos.WestCopy() };
        nodes[inlet.Pos]=inlet; nodes[outlet.Pos]=outlet;
        var allPorts = Enumerable.Repeat(true,6).ToArray();
        Set(inlet,"ports",allPorts); Set(outlet,"ports",allPorts);
        kettle.State.Ports = 1 | (2 << (2*BlockFacing.WEST.Index));
        inlet.CommitPumpTransfer(new(HydraulicCodes.FreshWater),1,20,0,BlockFacing.SOUTH);
        outlet.CommitPumpTransfer(new(HydraulicCodes.Steam),.1,100,0,BlockFacing.WEST);
        fire.State.DraftOpen = false;
        bank.Tick(1.4,24);
        check(Math.Abs(kettle.OutletPressure(BlockFacing.WEST)-HydraulicMath.GasGaugePressure(outlet.ContentAmountLitres,
            outlet.ContentTemperatureC))<1e-8,"A piped gauge follows the delivered steam pressure");
        check(kettle.State.Water == 1 && Math.Abs(inlet.ContentAmountLitres + 25*.00075 - 1) < 1e-8 &&
            Math.Abs(outlet.ContentAmountLitres + kettle.State.Steam - 25.1) < 1e-8 && fire.State.Fuel < before,
            "The closed hatch keeps burning while the kettle fills and exports steam through separate faces");
        var coal = new DummySlot(new ItemStack(new Item { ItemId=2, Code=new("game:charcoal") }));
        var rock = new DummySlot(new ItemStack(new Item { ItemId=3, Code=new("game:stone-granite") }));
        check(!fire.FeedAt(BlockFacing.EAST),"An empty firebox wall has no hopper fitting");
        var chute = new BlockEntityItemFlow { Pos=fire.Pos.EastCopy(), PushFaces=[BlockFacing.WEST] };
        nodes[chute.Pos]=chute;
        check(ReferenceEquals(fire.Inventory.GetAutoPushIntoSlot(BlockFacing.EAST,coal),fire.Inventory[0]) &&
            fire.Inventory.GetAutoPushIntoSlot(BlockFacing.EAST,rock) == null,"Vanilla hopper inventory accepts charcoal and rejects stone");
        chute.PushFaces=[BlockFacing.DOWN];
        check(!fire.FeedAt(BlockFacing.EAST),"Turning the chute away removes the fitting");
        nodes.Remove(chute.Pos);
        fire.State.HatchOwner=true; fire.State.HatchFace=BlockFacing.SOUTH;
        var extension = new SteamMachine { Api=api,Pos=fire.Pos.WestCopy() };
        Set(extension,"Block",fire.Block);
        nodes[extension.Pos]=extension;
        map[(15,16)]=extension;
        var expanded = new BoilerBank(new(15,16,2,1),map,1.4);
        check(fire.AtHatch(BlockFacing.SOUTH) && (extension.Fittings&1)==0,
            "Extending west preserves the original south-facing hatch and adds no second door");
        nodes.Remove(kettle.Pos);
        expanded = new BoilerBank(new(15,16,2,1),map,1.4);
        fire.State.Fuel=1e-7;
        fire.Inventory[0].Itemstack=coal.Itemstack!.Clone();
        fire.Inventory.Api=api;
        smoke.Clear();
        expanded.Tick(1.5,24);
        check(fire.State.Lit && fire.State.Fuel==1 && fire.Inventory[0].Empty && smoke.Count==1 &&
            smoke[0].DistanceTo(fire.Pos.ToVec3d().Add(.5,1.03,.5))<1e-6,
            "An uncovered fire lights the next queued coal and smokes directly above the grate");
        fire.State.Fuel=1e-7; expanded.Tick(1.6,24);
        fire.Inventory[0].Itemstack=coal.Itemstack.Clone();
        expanded.Tick(1.7,24);
        check(!fire.State.Lit && fire.State.Fuel==0 && !fire.Inventory[0].Empty,
            "Adding fresh coal after the last ember dies requires another torch lighting");
        var rectangle = new BoilerRectangle(18,16,4,2);
        var grates = new Dictionary<(int X,int Z),SteamMachine>();
        foreach (var cell in rectangle.Cells())
        {
            var grate = new SteamMachine { Api=api,Pos=new BlockPos(cell.X,16,cell.Z) };
            var vessel = new SteamMachine { Api=api,Pos=grate.Pos.UpCopy() };
            Set(grate,"Block",fireBlock); Set(vessel,"Block",kettleBlock);
            grates[cell]=grate; nodes[grate.Pos]=grate; nodes[vessel.Pos]=vessel;
            grate.State.Lit=true; grate.State.Fuel=1;
        }
        var merged = new BoilerBank(rectangle,grates,2);
        smoke.Clear(); merged.Tick(2.1,24);
        check(smoke.Count==4 && new[]{(19d,16.5),(21d,16.5),(19d,17.5),(21d,17.5)}.All(center =>
            smoke.Any(p=>p.DistanceTo(new Vec3d(center.Item1,18.05,center.Item2))<1e-6)),
            "Eight working fireboxes under one rectangular jacket vent once at each of its four flues");
        foreach (var (cell,grate) in grates) grate.State.Lit = cell==(21,17);
        smoke.Clear(); merged.Tick(2.2,24);
        check(smoke.Count==1 && smoke[0].DistanceTo(new Vec3d(21,18.05,17.5))<1e-6,
            "A single lit firebox exhausts only through its own quarter of a merged kettle");
        var pot = new SteamCooker();
        check(pot.Inventory.Count >= 7 && pot.Inventory[1].Empty && pot.Inventory[2].Empty,
            "Cooking station constructs the native pot, ingredient and output slots");
    }
    private static void CookMeal(Action<bool,string> check)
    {
        var carrot = new Item { ItemId=1,Code=new("game:vegetable-carrot") };
        var raw = new BlockCookingContainer { BlockId=2,Code=new("game:claypot-blue-fired"),
            Attributes=JsonObject.FromJson("{\"storageType\":4,\"cookingContainerSlots\":4}"),
            Variant=new(new Dictionary<string,string>{{"color","blue"},{"type","fired"}}) };
        var cooked = new BlockCookedContainer { BlockId=3,Code=new("game:claypot-blue-cooked") };
        var bowl = new Block { BlockId=4,Code=new("game:claybowl-blue-fired"),
            Attributes=JsonObject.FromJson("{\"mealContainer\":true,\"servingCapacity\":1,\"mealBlockCode\":\"game:claybowl-blue-meal\"}") };
        var served = new BlockMeal { BlockId=5,Code=new("game:claybowl-blue-meal") };
        var recipes = new RecipeRegistrySystem();
        var ingredient = new CookingRecipeIngredient { Code="vegetable",MinQuantity=1,MaxQuantity=2,
            ValidStacks=new[]{new CookingRecipeStack {Code=carrot.Code,ResolvedItemstack=new(carrot)}} };
        Set(recipes,"CookingRecipes",new List<CookingRecipe>{new() { Code="vegetablesoup",IsFood=true,Ingredients=new[]{ingredient} }});
        var loader = Stub.Create<IModLoader>((m,_) => m.Name == "GetModSystem" ? recipes : null);
        var stove = new SteamCooker {Pos=new BlockPos(4,4,4)};
        var pipes = BlockFacing.ALLFACES.Select(face => new BlockEntityFluidPipe {Pos=stove.Pos.AddCopy(face)})
            .ToDictionary(supply => supply.Pos);
        var pipe = pipes[stove.Pos.EastCopy()];
        int exhaust = 0;
        var chunk = Stub.Create<IWorldChunk>((_,_)=>null);
        var access = Stub.Create<IBlockAccessor>((m,a)=> m.Name switch {
            "GetChunkAtBlockPos"=>chunk,"GetBlockEntity"=>stove.Pos.Equals(a![0]) ? (BlockEntity)stove :
                pipes.GetValueOrDefault((BlockPos)a[0]!),_=>null });
        ICoreAPI? api=null;
        var calendar=Stub.Create<IGameCalendar>((m,_)=>m.Name == "get_TotalHours" ? 24d : null);
        var network=Stub.Create<IInventoryNetworkUtil>((_,_)=>null);
        var registry=Stub.Create<IClassRegistryAPI>((m,_)=>m.ReturnType == typeof(IInventoryNetworkUtil) ? network : null);
        var claims=Stub.Create<ILandClaimAPI>((m,_)=> m.Name=="TryAccess" ? true : null);
        var world=Stub.Create<IWorldAccessor>((m,a)=> {
            if (m.Name=="SpawnParticles") exhaust++;
            return m.Name switch {
                "get_Api"=>api,"get_ClassRegistry"=>registry,"get_Claims"=>claims,"get_Calendar"=>calendar,"get_BlockAccessor"=>access,
                "get_Side"=>EnumAppSide.Server,"GetBlock" when Equals(a![0],served.Code)=>served,
                "GetBlock"=>cooked,"GetItem"=>carrot,_=>null };
        });
        api=Stub.Create<ICoreAPI>((m,_)=>m.Name switch {"get_World"=>world,"get_ClassRegistry"=>registry,"get_ModLoader"=>loader,"get_Side"=>EnumAppSide.Server,_=>null});
        Set(ingredient,"world",world); Set(raw,"MaxServingSize",6);
        Set(raw,"api",api); Set(cooked,"api",api); Set(carrot,"api",api); Set(bowl,"api",api); Set(served,"api",api);
        pipe.Api=api; stove.Api=api;
        var cookerBlock = new BlockSteamMachine {Code=new("gearwright:steamhotplate")};
        Set(stove,"Block",cookerBlock);
        ((InventorySmelting)stove.Inventory).pos=stove.Pos;
        stove.Inventory.Api=api;
        var hand = new InventoryGeneric(1,"hand-steam-test",api)[0];
        bool opened = false;
        ItemStack? handedBack = null;
        var manager = Stub.Create<IPlayerInventoryManager>((m,a) => {
            if (m.Name=="OpenInventory") opened = a![0] == stove.Inventory;
            if (m.Name=="TryGiveItemstack") { handedBack=(ItemStack)a![0]!; return true; }
            return m.Name=="get_ActiveHotbarSlot" ? hand : null;
        });
        var actor = new EntityPlayer();
        var player = Stub.Create<IPlayer>((m,_)=> m.Name switch { "get_Entity"=>actor,"get_InventoryManager"=>manager,_=>null });
        var top = new BlockSelection { Position=stove.Pos, Face=BlockFacing.UP, HitPosition=new(.5,.72,.5) };
        check(!stove.Inventory.CanContain(stove.Inventory[3],new DummySlot(new ItemStack(carrot))),
            "The empty cooker cannot accept ingredients into a hidden pot slot");
        foreach (var side in BlockFacing.ALLFACES)
        {
            opened = false;
            check(cookerBlock.OnBlockInteractStart(world,player,new BlockSelection {Position=stove.Pos,Face=side}) && opened,
                $"An empty cooker opens the firepit inventory from {side.Code}");
        }
        hand.Itemstack = new(raw);
        check(cookerBlock.OnBlockInteractStart(world,player,top) && hand.Empty && stove.Inventory[1].Itemstack?.Block==raw,
            "Using the cooker top seats the held vanilla pot");
        check(cookerBlock.OnBlockInteractStart(world,player,top) && opened,"Using the pot from above opens its native inventory");
        stove.Inventory[3].Itemstack=new(carrot,2);
        foreach (var face in BlockFacing.ALLFACES)
        {
            var supply = pipes[stove.Pos.AddCopy(face)];
            supply.Api=api;
            var ports = new bool[6]; ports[face.Opposite.Index]=true; Set(supply,"ports",ports);
            supply.CommitPumpTransfer(new(HydraulicCodes.Steam),1,100,0,face.Opposite);
        }
        check(stove.DrawSteam(10)==5 && pipes[stove.Pos.UpCopy()].ContentAmountLitres==1 &&
            !stove.CanConnect(BlockFacing.UP), "The cooker can combine four side feeds and one floor feed and never consumes from above");
        var bottom = pipes[stove.Pos.DownCopy()];
        bottom.CommitPumpTransfer(new(HydraulicCodes.Steam),4,100,0,BlockFacing.UP);
        pipe.CommitPumpTransfer(new(HydraulicCodes.Steam),4,100,0,BlockFacing.WEST);
        check(stove.DrawSteam(6)==6 && pipe.ContentAmountLitres+bottom.ContentAmountLitres==2,
            "Two supplying pipes pay only the remaining demand");
        bottom.CommitPumpTransfer(new(HydraulicCodes.FreshWater),2,20,0,BlockFacing.UP);
        pipe.CommitPumpTransfer(new(HydraulicCodes.Steam),6,100,0,BlockFacing.WEST);
        stove.Cook(.1,1);
        check(stove.State.Progress==1 && pipe.ContentAmountLitres==0 && exhaust==1,"An active pot pays steam and vents from its jacket");
        var dialogValues = new SyncedTreeAttribute();
        stove.SetDialogValues(dialogValues);
        check(dialogValues.GetInt("quantityCookingSlots")==4 && dialogValues.GetInt("haveCookingContainer")==1 &&
            dialogValues.GetFloat("oreCookingTime")==1 && dialogValues.GetFloat("furnaceTemperature")==100,
            "The standard firepit dialog receives the pot slots, live heat and paid cooking time");
        stove.Cook(.1,1);
        check(stove.State.Progress==1 && stove.Inventory[2].Empty && exhaust==1 && bottom.ContentAmountLitres==2,
            "Interrupted steam preserves ingredients and other fluids and pauses cooking and its exhaust");
        pipe.CommitPumpTransfer(new(HydraulicCodes.Steam),6,100,0,BlockFacing.WEST);
        stove.Cook(.1,1000);
        check(stove.Inventory[2].Itemstack?.Block==cooked && stove.Inventory[1].Empty && stove.Inventory[3].Empty &&
            cooked.GetQuantityServings(world,stove.Inventory[2].Itemstack!)==2 &&
            cooked.GetTemperature(world,stove.Inventory[2].Itemstack!)>=99,
            "The native cooking recipe consumes its ingredients once and produces two hot servings in the cooked pot");
        hand.Itemstack=new(bowl,2);
        check(cookerBlock.OnBlockInteractStart(world,player,top) && hand.StackSize==1 && hand.Itemstack.Block==bowl &&
            handedBack?.Block==served && served.GetQuantityServings(world,handedBack)==1 &&
            cooked.GetQuantityServings(world,stove.Inventory[2].Itemstack!)==1,
            "Using stacked bowls serves one portion through the game's meal container and preserves the other bowl");

        var roasted = new Item {ItemId=7,Code=new("game:redmeat-cooked")};
        var meat = new Item {ItemId=6,Code=new("game:redmeat-raw"),CombustibleProps=new() {
            MeltingPoint=150,MeltingDuration=10,SmeltingType=EnumSmeltType.Cook,SmeltedRatio=1,
            SmeltedStack=new() {ResolvedItemstack=new(roasted)} }};
        Set(meat,"api",api); Set(roasted,"api",api);
        stove.Inventory[2].Itemstack=null;
        hand.Itemstack=new(meat,2);
        actor.Controls.ShiftKey=true;
        check(cookerBlock.OnBlockInteractStart(world,player,top) && hand.StackSize==1 &&
            stove.Inventory[1].Itemstack?.Item==meat && !stove.Inventory.CanContain(stove.Inventory[0],hand),
            "Shift-use adds one raw food through the firepit input and the solid fuel slot rejects it");
        pipe.CommitPumpTransfer(new(HydraulicCodes.Steam),6,100,0,BlockFacing.WEST);
        stove.Cook(.1,1000);
        check(stove.Inventory[2].Itemstack?.Item==roasted && stove.Inventory[1].Empty,
            "An individual food cooks in the native input and output slots without a pot");
    }
    private static void HeatAndDrive(Action<bool,string> check)
    {
        var at = new BlockPos(6, 6, 6);
        var pipe = new BlockEntityFluidPipe { Pos=at.EastCopy() };
        var chunk=Stub.Create<IWorldChunk>((_,_)=>null);
        var part=new BlockMultiblock {OffsetInv=new Vec3i(0,0,-1)};
        var access=Stub.Create<IBlockAccessor>((m,a)=>m.Name switch {
            "GetChunkAtBlockPos"=>chunk,"GetBlockEntity"=>pipe.Pos.Equals(a![0]) ? pipe : null,"GetBlock"=>part,_=>null });
        double date=1;
        var calendar=Stub.Create<IGameCalendar>((m,_)=>m.Name switch {
            "get_HoursPerDay"=>(object)24f,"get_TotalDays"=>date,_=>null });
        OnGetClimateDelegate? climate=null;
        var events=Stub.Create<IEventAPI>((m,a)=>{
            if (m.Name=="add_OnGetClimate") climate=(OnGetClimateDelegate)a![0]!;
            return null;
        });
        int vents = 0;
        var world=Stub.Create<IWorldAccessor>((m,_)=> {
            if (m.Name=="SpawnParticles") vents++;
            return m.Name switch {
                "get_BlockAccessor"=>access,"get_Calendar"=>calendar,"get_Side"=>EnumAppSide.Server,_=>null };
        });
        var api=Stub.Create<ICoreAPI>((m,_)=>m.Name switch {
            "get_World"=>world,"get_Event"=>events,"get_Side"=>EnumAppSide.Server,_=>null });
        pipe.Api=api;
        Set(pipe,"ports",Enumerable.Repeat(true,6).ToArray());
        var radiator=new SteamMachine {Api=api,Pos=at}; Set(radiator,"Block",new Block {Code=new("gearwright:steamradiator")});
        foreach (var inlet in SteamCooker.Inlets)
        {
            radiator.State.SetRadiatorInlet(inlet);
            pipe.Pos=at.AddCopy(inlet);
            pipe.CommitPumpTransfer(new(HydraulicCodes.Steam),2,100,0,inlet.Opposite);
            var local = SteamMachine.GrilleOutlet(inlet,.5);
            double distanceBehindCentre = (inlet.Normali.X*(local.X-.5) + inlet.Normali.Y*(local.Y-.5) +
                inlet.Normali.Z*(local.Z-.5));
            check(BlockFacing.ALLFACES.Count(radiator.CanConnect)==1 && radiator.CanConnect(inlet) &&
                radiator.DrawSteam(2)==2 && Math.Abs(distanceBehindCentre-(.5-4.84/16))<1e-7,
                $"The {inlet.Code}-mounted grille takes steam only behind its plate and vents into the room");
        }
        radiator.State.SetRadiatorInlet(BlockFacing.EAST);
        pipe.Pos=at.EastCopy();
        var room=new Room {Location=new Cuboidi(6,6,6,7,7,7),PosInRoom=new byte[]{255},SkylightCount=4};
        var system=new SteamWorkshopSystem();
        system.Start(api);
        pipe.CommitPumpTransfer(new(HydraulicCodes.Steam),200,100,0,BlockFacing.WEST);
        for (int i=0; i<12; i++)
        {
            date+=.25/24;
            system.HeatRoom(radiator,room,date,.25,24);
        }
        system.PublishClimate();
        float Temperature(BlockPos pos,double queryDate)
        {
            var condition=new ClimateCondition {Temperature=5};
            climate!(ref condition,pos,EnumGetClimateMode.ForSuppliedDate_TemperatureOnly,queryDate);
            return condition.Temperature;
        }
        check(radiator.State.Warmth==10 && Temperature(at,date)==15 && Temperature(at.UpCopy(),date)==15 && vents==12,
            "Native climate queries for low crops, tree canopy and skeps receive the capped greenhouse bonus");
        check(Temperature(at.WestCopy(),date)==5 && Temperature(at,date-1)==5,
            "Adjacent rooms and dates before heating retain their temperatures");
        pipe.CommitPumpTransfer(new(HydraulicCodes.Steam),0,100,0,BlockFacing.WEST);
        system.HeatRoom(radiator,room,date+.25/24,.25,24);
        check(radiator.State.Warmth==9.5 && vents==12,"An interrupted radiator stops venting as the greenhouse cools");
        room.ExitCount=1;
        pipe.CommitPumpTransfer(new(HydraulicCodes.Steam),4,100,0,BlockFacing.WEST);
        system.HeatRoom(radiator,room,date+.5/24,.25,24);
        system.PublishClimate();
        check(Temperature(at,date)==5 && vents==12 && pipe.ContentAmountLitres==4,
            "Opening the greenhouse removes its climate bonus and consumes no steam");
        system.Dispose();

        var engine=new SteamMachine {Api=api,Pos=at};
        Set(engine,"Block",new BlockSteamEngine {Code=new("gearwright:steamengine-we"),
            Variant=new(new Dictionary<string,string>{{"rotation","we"}})});
        var drive=new SteamEngineDrive(engine);
        pipe.Pos=at.AddCopy(engine.CylinderSide).AddCopy(engine.CylinderSide);
        pipe.CommitPumpTransfer(new(HydraulicCodes.Steam),10,100,0,BlockFacing.NORTH);
        engine.Supply=engine.DrawSteam(10)/10;
        check(drive.GetTorque(1,0,out float friction)>friction && pipe.ContentAmountLitres==0,
            "An owned cylinder inlet spends its steam and delivers starting torque to the native shaft");
        engine.Supply=engine.DrawSteam(10)/10;
        check(drive.GetTorque(2,0,out _)==0,"Steam loss stops driving torque");
    }
}
