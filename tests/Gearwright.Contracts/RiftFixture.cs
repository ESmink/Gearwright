using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gearwright.Hydraulics;
using Gearwright.Pneumatics;
using Gearwright.Rifts;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;
using static Gearwright.Contracts.PumpRuntimeFixture;

namespace Gearwright.Contracts;

internal static class RiftFixture
{
    private sealed class ShaftHost : BlockEntity { }

    private sealed class Quad : MeshRef
    {
        public override bool Initialized => true;
    }

    private static void CheckWindow(Action<bool,string> check, RiftMachine ring, IBlockAccessor access)
    {
        var eye = new EntityPlayer();
        eye.Pos.SetPos(ring.Pos.X+.5, ring.Pos.Y, ring.Pos.Z-3);
        var player = Stub.Create<IClientPlayer>((m,_) => m.Name == "get_Entity" ? eye : null);
        var world = Stub.Create<IClientWorldAccessor>((m,_) => m.Name switch {
            "get_Player"=>player, "get_BlockAccessor"=>access, "get_ElapsedMilliseconds"=>1600L, _=>null });
        var frame = new FrameBufferRef { ColorTextureIds=[71], DepthTextureId=83 };
        int draws = 0, uploads = 0;
        var render = Stub.Create<IRenderAPI>((m,_) => {
            if (m.Name == "RenderMesh") draws++;
            if (m.Name == "UploadMesh") { uploads++; return new Quad(); }
            return m.Name switch {
                "get_FrameBuffers" => new List<FrameBufferRef>{ frame }, "get_FrameWidth"=>1200, "get_FrameHeight"=>800,
                "get_CameraMatrixOriginf" or "get_CurrentProjectionMatrix" => Mat4f.Create(), _=>null };
        });
        var sampler = new Dictionary<string,int>();
        float[]? matrix = null;
        var shader = Stub.Create<IShaderProgram>((m,a) => {
            if (m.Name == "BindTexture2D") sampler[(string)a![0]!] = (int)a[1]!;
            if (m.Name == "UniformMatrix" && (string)a![0]! == "modelViewMatrix") matrix = ((float[])a[1]!).ToArray();
            return null;
        });
        var shaders = Stub.Create<IShaderAPI>((m,a) => m.Name == "GetProgramByName" && (string)a![0]! == "rift" ? shader : null);
        var events = Stub.Create<IClientEventAPI>((_,_)=>null);
        var client = Stub.Create<ICoreClientAPI>((m,_) => m.Name switch {
            "get_World"=>world, "get_Render"=>render, "get_Shader"=>shaders, "get_Event"=>events, _=>null });
        using var effect = new RiftMachineRenderer(ring,client);
        effect.OnRenderFrame(.02f,EnumRenderStage.AfterBlit);
        double first = matrix?[12] ?? double.NaN;
        eye.Pos.X += .75;
        frame.ColorTextureIds[0] = 72;
        effect.OnRenderFrame(.02f,EnumRenderStage.AfterBlit);
        check(draws==2 && uploads==1 && sampler.GetValueOrDefault("primaryFb")==72 && sampler.GetValueOrDefault("depthTex")==83 &&
            matrix!=null && Math.Abs(first-matrix[12]-.75)<.00001,
            "The native rift pass follows the camera and samples the latest scene color and depth on a reused ring-plane quad");
    }

    internal static void Run(Action<bool,string> check)
    {
        var fixture = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"fixtures","rift-generator-schema1.json")));
        var original = new TreeAttribute();
        foreach (var f in fixture.Properties())
        {
            if (f.Value.Type == JTokenType.Integer) original.SetInt(f.Name, (int)f.Value);
            if (f.Value.Type == JTokenType.Float) original.SetDouble(f.Name, (double)f.Value);
            if (f.Value.Type == JTokenType.Boolean) original.SetBool(f.Name, (bool)f.Value);
            if (f.Value.Type == JTokenType.String) original.SetString(f.Name, (string)f.Value!);
        }
        var saved = RiftState.Read(original)!.Write();
        var state = RiftState.Read(saved)!;
        check(saved.GetString("extension") == "retain" && state.Open && state.Shortage == 27.5,
            "Schema 1 preserves an open rift and the remaining shortage grace through reload");
        for (int i=0; i<9; i++) state.Advance(20,3,.25);
        check(!state.Broken && state.Advance(20,3,.25) && !state.BreakOpen() && RiftState.Read(state.Write())!.Broken,
            "Three forks cause exactly one breach at 30 seconds and the wreck persists");
        state = RiftState.Read(original)!;
        state.Advance(20,4,.25);
        check(state.Shortage == 0 && state.Open, "Restoring a fourth fork relieves the shortage");
        for (int i=0; i<47; i++) state.Advance(0,0,.25);
        check(state.Turns > 0 && state.Turns < 1 && !state.Broken, "A stopped ring fades even if steam is lost");
        state.Advance(0,0,.25);
        check(state.Turns == 0 && !state.BreakOpen(), "A closed ring is safe to mine");
        var slow = new RiftState();
        var fast = new RiftState();
        for (int i=0; i<240; i++) { slow.Advance(12,4,.25); fast.Advance(-24,4,.25); }
        check(Math.Abs(slow.Fraction-.5) < .00001 && fast.Fraction > .99999 && slow.BreakOpen(),
            "Rotation direction is immaterial, double speed halves opening time, and mining a forming rift breaches it");
        check(new RiftState().Advance(-120,4,.25) && !new RiftState().Advance(119,4,.25),
            "Runaway speed can breach a fully protected machine during startup");

        var blocks = new Dictionary<BlockPos,Block>();
        var entities = new Dictionary<BlockPos,BlockEntity>();
        var chunk = Stub.Create<IWorldChunk>((_,_)=>null);
        var air = new Block { Code=new("game:air"), Replaceable=10000 };
        var access = Stub.Create<IBlockAccessor>((m,a) => m.Name switch {
            "GetBlock" => blocks.GetValueOrDefault((BlockPos)a![0]!,air),
            "GetBlockEntity" => entities.GetValueOrDefault((BlockPos)a![0]!),
            "GetChunkAtBlockPos" => chunk, "GetRainMapHeightAt" => 9, _=>null });
        var calendar = Stub.Create<IGameCalendar>((m,_)=>m.Name=="get_TotalHours" ? 100d : null);
        var logger = Stub.Create<ILogger>((_,_)=>null);
        var random = new Random(42);
        var world = Stub.Create<IWorldAccessor>((m,a)=>m.Name switch {
            "get_BlockAccessor"=>access, "get_Calendar"=>calendar, "get_Side"=>EnumAppSide.Server,
            "get_Logger"=>logger, "get_Rand"=>random, _=>null });
        var api = Stub.Create<ICoreAPI>((m,_)=>m.Name switch { "get_World"=>world,"get_Side"=>EnumAppSide.Server,_=>null });
        var system = new RiftWorkshopSystem();
        var native = new ModSystemRifts { riftsById = new() };
        Set(native,"serverRifts",new List<Rift>());
        Set(system,"api",api);
        Set(system,"vanilla",native);
        RiftMachine Place(bool generator, BlockPos p)
        {
            var b = new BlockRiftMachine { Code=new(generator ? "gearwright:rift-generator-north" : "gearwright:rift-stabilizer-north"),
                Variant=new(new Dictionary<string,string>{{"facing","north"}}) };
            var machine = new RiftMachine { Pos=p, Api=api };
            Set(machine,"Block",b);
            Set(machine,"workshop",system);
            entities[p] = machine;
            blocks[p] = b;
            foreach (var c in b.Cells.Skip(1))
                blocks[p.AddCopy(c)] = new BlockMultiblock { OffsetInv = new Vec3i(-c.X,-c.Y,-c.Z) };
            system.Add(machine);
            return machine;
        }
        var ring = Place(true,new BlockPos(10,10,10));
        var pipes = new List<BlockEntityFluidPipe>();
        // All four share one side, including two on different floors and one across a chunk edge.
        Vec3i[] offsets = [new(6,0,0), new(4,3,0), new(4,-3,0), new(4,0,-4)];
        foreach (var offset in offsets)
        {
            var fork = Place(false,ring.Pos.AddCopy(offset));
            var pipe = new BlockEntityFluidPipe { Api=api, Pos=fork.Pos.SouthCopy() };
            Set(pipe,"ports",Enumerable.Repeat(true,6).ToArray());
            entities[pipe.Pos]=pipe;
            pipes.Add(pipe);
            check(pipe.IsConnected(BlockFacing.NORTH) && !fork.CanConnect(BlockFacing.NORTH), "Only the rear pipe feeds a fork");
            pipe.CommitPumpTransfer(new(HydraulicCodes.FreshWater),16,100,0,BlockFacing.NORTH);
            fork.FeedSteam(.25f);
            check(!fork.Running && pipe.ContentAmountLitres==16, "Liquid water cannot turn the fork");
            pipe.CommitPumpTransfer(new(HydraulicCodes.Steam),5,100,0,BlockFacing.NORTH);
            fork.FeedSteam(.25f);
            check(!fork.Running && pipe.ContentAmountLitres==5, "Low pressure cannot power a fork");
            pipe.CommitPumpTransfer(new(HydraulicCodes.Steam),40,100,0,BlockFacing.NORTH);
        }

        var shaft = new ShaftHost { Api=api, Pos=ring.Pos.SouthCopy() };
        var axle = new BlockAxle { Code=new("game:woodenaxle-ns") };
        Set(shaft,"Block",axle);
        entities[shaft.Pos]=shaft;
        blocks[shaft.Pos]=axle;
        var drive = new BEBehaviorMPAxle(shaft);
        var net = new MechanicalNetwork { Valid=true,fullyLoaded=true,Speed=1 };
        Set(drive,"network",net);
        Set(drive,"gearedRatio",1f);
        shaft.Behaviors.Add(drive);
        net.Join(drive);
        for (int i=0;i<122;i++) system.Tick(.25f);
        check(ring.Supplying && ring.Forks==4 && pipes.All(p=>Math.Abs(p.ContentAmountLitres - (40 - 122*.0625)) < .00001),
            "Four pressure-fed forks on one side at different heights open the ring and consume metered steam");
        var near = ring.Pos.AddCopy(24,0,0);
        CheckWindow(check,ring,access);
        check(system.Source(near)==ring && system.Source(near.EastCopy())==null && system.Source(new BlockPos(10,10,10,1))==null,
            "The field reaches 24 blocks across chunk boundaries in its own dimension");
        var handling = EnumHandling.PassThrough;
        system.PreventNatural(ring.Pos,ref handling);
        var climate = new ClimateCondition { Rainfall=.2f };
        system.Humidify(ref climate,ring.Pos,EnumGetClimateMode.NowValues,0);
        check(handling==EnumHandling.PreventDefault && climate.Rainfall>.59f && system.Stabilize(.5f,10.5,10.5,10.5)>1,
            "Live forks prevent natural rifts and increase current humidity and stability");
        system.Humidify(ref climate,ring.Pos,EnumGetClimateMode.WorldGenValues,0);
        check(climate.Rainfall<.61f, "World generation climate stays independent of nearby steam");
        var load = net.nodes[ring.Pos];
        load.GetTorque(0,1,out float idle);
        ring.Draw(near); ring.Draw(near); ring.Draw(near.WestCopy());
        system.Tick(.25f);
        load.GetTorque(1,1,out float working);
        system.Tick(.25f);
        load.GetTorque(2,1,out float rested);
        check(working > idle && Math.Abs(working-idle-.08f)<.00001 && rested == idle,
            "Each active consumer adds shaft friction once, released when work stops");
        var network = new PneumaticNetworkSystem();
        Set(network,"rifts",system);
        var host = new BlockEntityPneumaticTransport { Api=api, Pos=near };
        Set(host,"Block",new Block { Code=new("gearwright:pneumatic-sender") });
        check(network.Powered(host), "A sender can work at the edge of a live field");
        using var transport = new PneumaticTransportFixture.Rig();
        Set(transport.System, "rifts", system);
        transport.Fill(8);
        for (int i=0; i<100 && transport.Sender.State.Cargo == null; i++) transport.Step();
        transport.Step();
        double progress = transport.Sender.State.Progress;
        check(transport.Sender.State.Cargo != null && progress > 0, "A loaded sender advances with air and rift power");
        pipes[0].CommitPumpTransfer(new(HydraulicCodes.Steam),1,100,0,BlockFacing.NORTH);
        system.Tick(.25f);
        check(ring.Forks==3 && !ring.Supplying && !network.Powered(host) && host.Status=="no-rift",
            "Losing steam pauses temporal work before the breach countdown completes");
        Set(host,"Block",new Block { Code=new("gearwright:pneumatic-tube") });
        check(network.Powered(host), "Glass tubes still use air alone");
        for (int i=0; i<20; i++) transport.Step();
        transport.Reload();
        check(transport.Total==8 && transport.Sender.State.Progress==progress && transport.Sender.State.Cargo != null,
            "An interrupted sender holds its parcel at the exact stroke through a reload");
        pipes[0].CommitPumpTransfer(new(HydraulicCodes.Steam),30,100,0,BlockFacing.NORTH);
        system.Tick(.25f);
        for (int i=0; i<200; i++) transport.Step();
        check(transport.Total==8 && transport.Target.Inventory[0].StackSize==8,
            "Resumed transport delivers once after the fourth fork recovers");
        check(ring.InterceptBreak() && ring.State.Broken && !net.nodes.ContainsKey(ring.Pos) && !ring.InterceptBreak(),
            "The first mining attempt leaves a disconnected wreck and the second permits the normal working drop");
        check(native.riftsById.Count==4 && native.ServerRifts.Count==4 &&
            native.ServerRifts[0].Position.SquareDistanceTo(ring.Aperture)<.000001 &&
            native.ServerRifts.All(r=>r.Position.SquareDistanceTo(ring.Aperture)<=24*24 && r.DieAtTotalHours>100),
            "A breach registers one real rift in the aperture and three in range despite local suppression");
        foreach (var fork in entities.Values.OfType<RiftMachine>().Where(m=>!m.Generator)) system.Remove(fork);
        handling = EnumHandling.PassThrough;
        system.PreventNatural(ring.Pos,ref handling);
        check(handling==EnumHandling.PassThrough, "Unloaded forks cannot inhibit natural rifts");
        var lone = Place(false,new BlockPos(31,24,31));
        var supply = new BlockEntityFluidPipe { Api=api, Pos=lone.Pos.SouthCopy() };
        Set(supply,"ports",Enumerable.Repeat(true,6).ToArray());
        entities[supply.Pos]=supply;
        supply.CommitPumpTransfer(new(HydraulicCodes.Steam),40,100,0,BlockFacing.NORTH);
        system.Tick(.25f);
        bool Protected(BlockPos at)
        {
            var result = EnumHandling.PassThrough;
            system.PreventNatural(at,ref result);
            return result == EnumHandling.PreventDefault;
        }
        foreach (var face in BlockFacing.ALLFACES)
            check(Protected(lone.Pos.AddCopy(face,6)) && !Protected(lone.Pos.AddCopy(face,7)),
                "Steam protection reaches exactly six blocks toward " + face.Code);
        check(Protected(lone.Pos.AddCopy(2,4,4)) && !Protected(lone.Pos.AddCopy(1,0,6)),
            "Diagonal range uses the same six-block sphere as generator support");
        foreach (Action<ITreeAttribute> damage in new Action<ITreeAttribute>[] {
            d=>d.SetInt("schemaVersion",2),d=>d.SetDouble("turns",double.NaN),d=>d.SetBool("broken",true),d=>d.SetInt("shortage",1) })
        {
            var tree = new TreeAttribute();
            var bad = saved.Clone(); damage(bad); tree[RiftState.Key]=bad;
            ring.FromTreeAttributes(tree,world);
            var output = new TreeAttribute(); ring.ToTreeAttributes(output);
            check(ring.InterceptBreak() && output.ToBytes().SequenceEqual(tree.ToBytes()), "Malformed and future rift data stay read-only");
        }
    }
}
