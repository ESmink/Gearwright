using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gearwright.Hydraulics;
using Gearwright.Pneumatics;
using Gearwright.Rifts;
using Gearwright.Steam;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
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

    private static float[] CheckRig(Action<bool,string> check, RiftMachineRenderer effect, RiftMachine ring)
    {
        var axle = ring.Shaft()!;
        var network = axle.Network!;
        var shape = Newtonsoft.Json.JsonConvert.DeserializeObject<Shape>(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "runtime-shapes", "rift", "generator.json")))!;
        var frames = SteamCrankPose.Prepare(shape);
        shape.InitForAnimations(Stub.Create<ILogger>((_,_)=>null), "rift-generator");
        var rig = new SteamCrankPose(shape, frames, RiftMachineRenderer.GaugeJoint);
        float[] matrices = new float[(shape.JointsById.Keys.Max()+1)*16], defaults = new float[matrices.Length];
        double Angle(string name)
        {
            int offset = shape.JointsById.Values.Single(j => j.Element.Name == name).JointId * 16;
            return Math.Atan2(matrices[offset+1], matrices[offset]);
        }
        foreach (var direction in new[] { BlockFacing.NORTH, BlockFacing.SOUTH })
        {
            Set(axle, "propagationDir", direction);
            network.AngleRad = 6.2f;
            double first = effect.RingTurns(.02f);
            network.AngleRad = 6.6f;
            double end = effect.RingTurns(.02f);
            double sign = direction == BlockFacing.SOUTH ? 1 : -1;
            rig.Apply(end, matrices, defaults);
            double ringAngle = Angle("copper-rotor");
            check(Math.Abs(end-first-sign*.1/Math.Tau)<.00001 &&
                Math.Abs(Math.IEEERemainder(Angle("rear-axle") - sign * 6.6, Math.Tau)) < .00001 &&
                Math.Abs(Math.IEEERemainder(4*ringAngle - Angle("rear-axle"), Math.Tau)) < .00001 &&
                Math.Abs(Angle("left-idler") + Angle("rear-axle")) < .00001 &&
                Math.Abs(Angle("input-pinion") + Angle("rear-axle")) < .00001,
                "The supported ring follows the signed axle through a wrap with two gear meshes, " + direction);
        }
        foreach (float speed in new[] {0, 20, -60, 120, 0})
        {
            rig.Apply(.25, matrices, defaults, RiftMachineRenderer.NeedleTravel(speed));
            check(Math.Abs(Angle("dial-spindle") - Math.Abs(speed)*1.05*Math.PI/180)<.00001 &&
                Math.Abs(Angle("copper-rotor") - Math.PI/2)<.00001 && defaults.SequenceEqual(matrices),
                "Gauge updates independently of a stationary ring at " + speed + " RPM");
        }
        network.AngleRad = 0;
        Set(axle, "propagationDir", BlockFacing.NORTH);
        var pivot = shape.Elements.Single(e => e.Name == "copper-rotor").RotationOrigin
            ?? throw new InvalidDataException("The copper rotor needs an explicit pivot.");
        return [(float)pivot[0]/16, (float)pivot[1]/16, (float)pivot[2]/16, 1f];
    }

    private static void CheckWindow(Action<bool,string> check, RiftMachine ring, IBlockAccessor access)
    {
        var eye = new EntityPlayer();
        eye.Pos.SetPos(ring.Pos.X+.5, ring.Pos.Y, ring.Pos.Z-3);
        eye.CameraPos = new Vec3d(ring.Pos.X+.3, ring.Pos.Y+1.6, ring.Pos.Z-4);
        var player = Stub.Create<IClientPlayer>((m,_) => m.Name == "get_Entity" ? eye : null);
        var world = Stub.Create<IClientWorldAccessor>((m,_) => m.Name switch {
            "get_Player"=>player, "get_BlockAccessor"=>access, "get_ElapsedMilliseconds"=>1600L, _=>null });
        var frame = new FrameBufferRef { ColorTextureIds=[71], DepthTextureId=83 };
        int draws = 0, uploads = 0, compiles = 0, scene = -1, textureUnit = -1;
        bool culling = false, blend = true, depthWrite = true;
        var view = Mat4f.Create();
        var frames = new List<FrameBufferRef>{ frame };
        var render = Stub.Create<IRenderAPI>((m,a) => {
            if (m.Name == "GlEnableCullFace") culling = true;
            if (m.Name == "GlDisableCullFace") culling = false;
            if (m.Name == "GlToggleBlend") blend = (bool)a![0]!;
            if (m.Name == "GLDepthMask") depthWrite = (bool)a![0]!;
            if (m.Name == "RenderMesh") draws++;
            if (m.Name == "UploadMesh") { uploads++; return new Quad(); }
            return m.Name switch {
                "get_FrameBuffers" => frames, "get_FrameWidth"=>1200, "get_FrameHeight"=>800,
                "get_CameraMatrixOriginf" => view, "get_CurrentProjectionMatrix" => Mat4f.Create(), _=>null };
        });
        var sampler = new Dictionary<string,int>();
        int creativeTint = -1;
        float[]? matrix = null;
        string? domain = null;
        var shader = Stub.Create<IShaderProgram>((m,a) => {
            if (m.Name == "set_AssetDomain") domain = (string)a![0]!;
            if (m.Name == "Compile") { compiles++; return true; }
            if (m.Name == "Uniform" && (string)a![0]! == "hasScene") scene = (int)a[1]!;
            if (m.Name == "Uniform" && (string)a![0]! == "creative") creativeTint = (int)a[1]!;
            if (m.Name == "BindTexture2D")
            {
                sampler[(string)a![0]!] = (int)a[1]!;
                textureUnit = (int)a[2]!;
            }
            if (m.Name == "UniformMatrix" && (string)a![0]! == "modelViewMatrix") matrix = ((float[])a[1]!).ToArray();
            return null;
        });
        // Simulate a world without the optional natural-rift renderer.
        var programs = new Dictionary<string,IShaderProgram>();
        var shaders = Stub.Create<IShaderAPI>((m,a) => {
            if (m.Name == "NewShaderProgram") return shader;
            if (m.Name == "NewShader") return Stub.Create<IShader>((_,_)=>null);
            if (m.Name == "RegisterFileShaderProgram") programs[(string)a![0]!] = (IShaderProgram)a[1]!;
            if (m.Name == "GetProgramByName") return programs.GetValueOrDefault((string)a![0]!);
            return null;
        });
        ActionBoolReturn? reload = null;
        var events = Stub.Create<IClientEventAPI>((m,a)=>{
            if (m.Name == "add_ReloadShader") reload += (ActionBoolReturn)a![0]!;
            if (m.Name == "remove_ReloadShader") reload -= (ActionBoolReturn)a![0]!;
            return null;
        });
        IClientNetworkChannel effects = null!;
        effects = Stub.Create<IClientNetworkChannel>((m,_)=>m.Name=="RegisterMessageType" ? effects : null);
        var connections = Stub.Create<IClientNetworkAPI>((m,_)=>m.Name=="RegisterChannel" ? effects : null);
        var client = Stub.Create<ICoreClientAPI>((m,_) => m.Name switch {
            "get_Network"=>connections,"get_World"=>world, "get_Render"=>render, "get_Shader"=>shaders, "get_Event"=>events, _=>null });
        var system = new RiftWorkshopSystem();
        system.StartClientSide(client);
        check(domain=="gearwright" && compiles==1 && programs.ContainsKey("gearwrightcontainedrift") && !programs.ContainsKey("rift"),
            "The generator loads its own shader when the world has no wild rifts");
        using var effect = new RiftMachineRenderer(ring,client);
        var rotorPivot = CheckRig(check, effect, ring);
        effect.OnRenderFrame(.02f,EnumRenderStage.AfterBlit);
        double first = matrix?[12] ?? double.NaN;
        programs.Clear();
        check(reload?.Invoke()==true && compiles==2, "Reloading shaders restores the contained opening");
        eye.Pos.X -= 2;
        eye.CameraPos.Add(.75, -.25, 1.5);
        frame.ColorTextureIds[0] = 72;
        effect.OnRenderFrame(.02f,EnumRenderStage.AfterBlit);
        check(creativeTint==0 && scene==1 && draws==2 && uploads==1 && sampler.GetValueOrDefault("primaryFb")==72 && sampler.GetValueOrDefault("depthTex")==83 &&
            matrix!=null && Math.Abs(first-matrix[12]-.75)<.00001 &&
            Math.Abs(matrix[13]-(ring.Aperture.Y-eye.CameraPos.Y))<.00001 &&
            Math.Abs(matrix[14]-(ring.Aperture.Z-eye.CameraPos.Z))<.00001,
            "The rift uses the camera position and samples the latest scene color and depth on a reused ring-plane quad");
        check(!culling && blend && depthWrite && textureUnit == 0,
            "AfterBlit leaves the HUD double-sided, blended and ready to draw on texture unit zero");
        culling = true;
        blend = false;
        sampler.Clear();
        frames.Clear();
        effect.RenderRift(EnumRenderStage.Opaque);
        effect.OnRenderFrame(.02f,EnumRenderStage.AfterBlit);
        check(draws==3 && uploads==1 && scene==0 && sampler.Count==0 && culling && !blend && depthWrite,
            "A missing scene buffer draws a single depth-tested tear without sampling stale textures");
        frames.Add(frame);
        var live = ring.State;
        var fading = RiftState.Read(live.Write())!;
        Set(ring,"State",fading);
        double scale = matrix![0];
        for (int i=0;i<36;i++) fading.Advance(0,4,.25);
        effect.OnRenderFrame(.02f,EnumRenderStage.AfterBlit);
        check(draws==4 && Math.Abs(matrix[0]-scale/2)<.00001, "At a quarter charge the aperture has half its full radius");
        for (int i=0;i<12;i++) fading.Advance(0,4,.25);
        effect.OnRenderFrame(.02f,EnumRenderStage.AfterBlit);
        fading.Advance(120,4,.25);
        effect.OnRenderFrame(.02f,EnumRenderStage.AfterBlit);
        check(draws==4 && fading.Broken, "Closed and breached rings draw no contained rift");
        Set(ring,"State",live);
        var creative = new RiftMachine { Pos=ring.Pos, Api=ring.Api };
        Set(creative,"Block",new BlockRiftMachine { Code=new("gearwright:creative-rift-north"), Variant=ring.Block.Variant });
        using (var preview = new RiftMachineRenderer(creative,client))
        {
            preview.RenderRift(EnumRenderStage.AfterBlit);
            check(draws==5 && creativeTint==1 && preview.RingTurns(.02f)==0 && Math.Abs(matrix[0]-scale)<.00001,
                "The creative rift draws a full pink window with stationary machinery");
        }
        // Compare with the native renderer's block transform, independently of the aperture math.
        var originalVariant = ring.Block.Variant;
        foreach (var face in BlockFacing.HORIZONTALS)
        {
            ring.Block.Variant = new(new Dictionary<string, string> { ["facing"] = face.Code });
            eye.CameraPos.Add(-.45, .2, .15);
            Mat4f.RotateY(view, view, .37f);
            Mat4f.RotateX(view, view, -.13f);
            var model = Mat4f.Create();
            Mat4f.Translate(model, model, (float)(ring.Pos.X-eye.CameraPos.X), (float)(ring.Pos.Y-eye.CameraPos.Y),
                (float)(ring.Pos.Z-eye.CameraPos.Z));
            Mat4f.Translate(model, model, .5f, 0, .5f);
            Mat4f.RotateY(model, model, -face.Index * GameMath.PIHALF);
            Mat4f.Translate(model, model, -.5f, 0, -.5f);
            var center = Mat4f.MulWithVec4(view, Mat4f.MulWithVec4(model, rotorPivot));
            matrix = null;
            effect.OnRenderFrame(.02f, EnumRenderStage.AfterBlit);
            check(matrix != null && Enumerable.Range(0,3).All(i => Math.Abs(center[i]-matrix[12+i]) < .00001),
                "The opening stays on the rotating mesh pivot as the camera moves and turns, facing " + face.Code);
        }
        ring.Block.Variant = originalVariant;
        system.Dispose();
        check(reload==null, "Unloading the client removes the shader reload callback");
    }

    private static void BreachLifecycle(Action<bool,string> check, byte[] document)
    {
        double hours = 100;
        var entity = new EntityPlayer();
        entity.Pos.SetPos(200,10,10);
        var player = Stub.Create<IServerPlayer>((m,_)=>m.Name switch {
            "get_Entity"=>entity, "get_PlayerUID"=>"visitor", _=>null });
        var calendar = Stub.Create<IGameCalendar>((m,_)=>m.Name=="get_TotalHours" ? hours : null);
        var access = Stub.Create<IBlockAccessor>((_,_)=>null);
        var world = Stub.Create<IServerWorldAccessor>((m,_)=>m.Name switch {
            "get_AllOnlinePlayers"=>new IPlayer[]{player}, "get_Calendar"=>calendar, "get_BlockAccessor"=>access, _=>null });
        var save = Stub.Create<ISaveGame>((m,a)=>{
            if (m.Name=="GetData" && (string)a![0]! == RiftBreachAreas.Key) return document;
            if (m.Name=="StoreData" && (string)a![0]! == RiftBreachAreas.Key) document=(byte[])a[1]!;
            return null;
        });
        var manager = Stub.Create<IWorldManagerAPI>((m,_)=>m.Name=="get_SaveGame" ? save : null);
        var callbacks = new Dictionary<string,Delegate>();
        var events = Stub.Create<IServerEventAPI>((m,a)=>{
            if (m.Name.StartsWith("add_")) callbacks[m.Name[4..]]=(Delegate)a![0]!;
            if (m.Name.StartsWith("remove_")) callbacks.Remove(m.Name[7..]);
            return null;
        });
        var remote = new RiftWorkshopSystem();
        int received = 0;
        IServerNetworkChannel channel = null!;
        channel = Stub.Create<IServerNetworkChannel>((m,a)=>{
            if (m.Name=="RegisterMessageType") return channel;
            if (m.Name=="SendPacket")
            {
                received++;
                var data = SerializerUtil.Serialize((RiftBreachSnapshot)a![0]!);
                remote.Receive(SerializerUtil.Deserialize<RiftBreachSnapshot>(data));
            }
            return null;
        });
        var net = Stub.Create<IServerNetworkAPI>((m,_)=>m.Name=="RegisterChannel" ? channel : null);
        var mods = Stub.Create<IModLoader>((_,_)=>null);
        var api = Stub.Create<ICoreServerAPI>((m,_)=>m.Name switch {
            "get_World"=>world, "get_Event"=>events, "get_Network"=>net, "get_ModLoader"=>mods,
            "get_WorldManager"=>manager, _=>null });
        var system = new RiftWorkshopSystem();
        Set(system,"api",api);
        system.StartServerSide(api);
        callbacks["SaveGameLoaded"].DynamicInvoke();
        callbacks["PlayerNowPlaying"].DynamicInvoke(player);
        check(received==1 && remote.Stabilize(1,10,10,10)==1,"A distant player does not receive workshop locations");
        entity.Pos.SetPos(12,10,10);
        system.Tick(1);
        hours=102;
        system.Tick(1);
        callbacks["GameWorldSave"].DynamicInvoke();
        var restored = RiftBreachAreas.Read(document,Stub.Create<ILogger>((_,_)=>null));
        check(received==2 && remote.Stabilize(1,10,10,10)<.1f && restored.TakeWave(102)==null &&
            restored.TakeWave(104)!=null,"Entering the area syncs once and the world save retains the next wave");
        hours=124;
        system.Tick(1);
        callbacks["GameWorldSave"].DynamicInvoke();
        check(received==3 && remote.Stabilize(1,10,10,10)==1 &&
            RiftBreachAreas.Read(document,Stub.Create<ILogger>((_,_)=>null)).Count==0,
            "Expiry clears both the player's stability meter and the world document");
        system.Dispose();
        check(callbacks.Count==0,"Leaving the world releases breach callbacks");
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
        bool chunksLoaded = true;
        var access = Stub.Create<IBlockAccessor>((m,a) => m.Name switch {
            "GetBlock" => blocks.GetValueOrDefault((BlockPos)a![0]!,air),
            "GetBlockEntity" => entities.GetValueOrDefault((BlockPos)a![0]!),
            "GetChunkAtBlockPos" => chunksLoaded ? chunk : null, "GetRainMapHeightAt" => 9, _=>null });
        double hour = 100;
        var calendar = Stub.Create<IGameCalendar>((m,_)=>m.Name switch {
            "get_TotalHours"=>hour, "get_HoursPerDay"=>24f, _=>null });
        var logger = Stub.Create<ILogger>((_,_)=>null);
        var originalAreas = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"fixtures","rift-breaches-schema1.json"));
        BreachLifecycle(check,originalAreas);
        var persisted = RiftBreachAreas.Read(originalAreas,logger);
        check(persisted.TakeWave(101.9)==null && persisted.TakeWave(102)?.Expires==124,
            "A stored rupture resumes on its own two-hour schedule");
        var encoded = persisted.Write()!;
        var roundTrip = JObject.Parse(System.Text.Encoding.UTF8.GetString(encoded));
        var again = RiftBreachAreas.Read(encoded,logger);
        check((string?)roundTrip["extension"]=="retain" && (int?)roundTrip["areas"]![0]!["future"]==42 &&
            again.TakeWave(102)==null && again.TakeWave(104)!=null && again.Expire(124) && again.Count==0,
            "A saved wave keeps its deadline and unknown data without repeating after restart");
        foreach (var bad in new[]{ "{", "{\"schemaVersion\":2,\"areas\":[]}", "{\"schemaVersion\":1,\"areas\":[{}]}" })
        {
            var damaged = RiftBreachAreas.Read(System.Text.Encoding.UTF8.GetBytes(bad),logger);
            damaged.Start(new(1,2,3),100,124);
            check(!damaged.Dirty && damaged.Write()==null,"Newer or damaged breach data remains read-only");
        }
        var random = new Random(42);
        var cues = new List<string>();
        object? RecordSound(AssetLocation cue) { cues.Add(cue.Path); return null; }
        var world = Stub.Create<IWorldAccessor>((m,a)=>m.Name switch {
            "PlaySoundAt"=>RecordSound((AssetLocation)a![0]!),
            "get_BlockAccessor"=>access, "get_Calendar"=>calendar, "get_Side"=>EnumAppSide.Server,
            "get_Logger"=>logger, "get_Rand"=>random, _=>null });
        var api = Stub.Create<ICoreAPI>((m,_)=>m.Name switch { "get_World"=>world,"get_Side"=>EnumAppSide.Server,_=>null });
        var system = new RiftWorkshopSystem();
        var native = new ModSystemRifts { riftsById = new() };
        Set(native,"serverRifts",new List<Rift>());
        Set(system,"api",api);
        Set(system,"vanilla",native);
        RiftMachine Place(bool generator, BlockPos p, bool creative=false)
        {
            var b = new BlockRiftMachine { Code=new(creative ? "gearwright:creative-rift-north" : generator ? "gearwright:rift-generator-north" : "gearwright:rift-stabilizer-north"),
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
        var free = Place(true,new BlockPos(90,10,10),true);
        var edge = free.Pos.AddCopy(24,0,0);
        check(free.Supplying && system.Source(edge)==free && system.Source(edge.EastCopy())==null &&
            !free.CanConnect(BlockFacing.SOUTH), "The creative field works immediately with no steam, shaft or forks");
        free.Draw(edge);
        for (int i=0;i<160;i++) system.Tick(.25f);
        check(free.Supplying && free.Opening==1 && free.State.Turns==0 && !free.Running && !free.InterceptBreak() &&
            native.riftsById.Count==0,"A creative rift neither breaches nor needs simulated power");
        blocks.Remove(free.Pos.UpCopy());
        check(system.Source(edge)==null,"A missing multiblock part disables the creative source");
        system.Remove(free);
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
        Set(drive,"AxisSign",new[] {0,0,-1});
        Set(drive,"propagationDir",BlockFacing.NORTH);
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
        float signedSpeed = ring.Rpm;
        Set(drive,"propagationDir",BlockFacing.SOUTH);
        system.Tick(.25f);
        check(signedSpeed < 0 && ring.Rpm == -signedSpeed && ring.Supplying,
            "Changing propagation reverses the signed shaft speed without dropping an open rift");
        Set(drive,"propagationDir",BlockFacing.NORTH);
        check(system.Source(near)==ring && system.Source(near.EastCopy())==null && system.Source(new BlockPos(10,10,10,1))==null,
            "The field reaches 24 blocks across chunk boundaries in its own dimension");
        var handling = EnumHandling.PassThrough;
        system.PreventNatural(ring.Pos,ref handling);
        check(handling==EnumHandling.PreventDefault && system.Stabilize(.5f,10.5,10.5,10.5)>1,
            "Live forks prevent natural rifts and raise temporal stability without changing the weather");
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
        check(cues.Count(c => c.StartsWith("sounds/machines/rift-open")) == 1 &&
            cues.Count(c => c.StartsWith("sounds/machines/rift-breach")) == 1,
            "One opening and one breach are audible despite continuous drive, a steam interruption and repeated mining");
        check(native.riftsById.Count==4 && native.ServerRifts.Count==4 &&
            native.ServerRifts[0].Position.SquareDistanceTo(ring.Aperture)<.000001 &&
            native.ServerRifts.All(r=>r.Position.SquareDistanceTo(ring.Aperture)<=24*24 && r.DieAtTotalHours>100),
            "A breach registers one real rift in the aperture and three in range despite local suppression");
        check(system.Stabilize(1.4f,10.5,10.5,10.5)<=.051f && system.Stabilize(1,42.5,10.5,10.5)<=.051f &&
            system.Stabilize(1,58.5,10.5,10.5) is >.45f and <.6f && system.Stabilize(1,74.5,10.5,10.5)==1,
            "Severe instability overrides four live forks and fades between 32 and 64 blocks");
        var remote = new RiftWorkshopSystem();
        remote.Receive(RiftBreachSnapshot.From([ring.Pos]));
        check(remote.Stabilize(1,10.5,10.5,10.5)<=.051f,"The client sees the same instability as the server");
        remote.Receive(new RiftBreachSnapshot());
        check(remote.Stabilize(1,10.5,10.5,10.5)==1,"An empty server snapshot clears the effect");
        system.Remove(ring);
        foreach (var fork in entities.Values.OfType<RiftMachine>().Where(m=>!m.Generator)) system.Remove(fork);
        void Until(double target) { hour=target; for (int i=0;i<4;i++) system.Tick(.25f); }
        Until(101.99);
        check(native.riftsById.Count==4,"The breach waits for its first scheduled wave");
        Until(102);
        check(native.riftsById.Count==6 && native.ServerRifts.Skip(4).All(r=>r.DieAtTotalHours==108 &&
            r.Position.SquareDistanceTo(ring.Pos.ToVec3d().Add(.5,.5,.5))<=64*64),
            "Real rifts keep spawning even after every machine is removed");
        chunksLoaded=false;
        Until(110);
        chunksLoaded=true;
        Until(110);
        check(native.riftsById.Count==6,"Unloaded ground is skipped without a catch-up burst");
        Until(123);
        check(native.riftsById.Count==8 && native.ServerRifts.All(r=>r.DieAtTotalHours<=124),
            "Late rifts cannot extend the breach past one game day");
        Until(124);
        Until(130);
        check(native.riftsById.Count==8 && system.Stabilize(1.2f,10.5,10.5,10.5)==1.2f,
            "Stability recovers and rift waves stop after one game day");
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
