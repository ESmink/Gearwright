using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gearwright.Audio;
using Gearwright.Cartography;
using Gearwright.Hydraulics;
using Gearwright.Mechanics;
using Gearwright.Steam;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent.Mechanics;
using static Gearwright.Contracts.PumpRuntimeFixture;

namespace Gearwright.Contracts;

internal static class ShaftReserveFixture
{
    private sealed class Entity : BlockEntity { }
    private sealed class Connector : BlockMPBase
    {
        public override bool HasMechPowerConnectorAt(IWorldAccessor world, BlockPos pos, BlockFacing face,
            BlockMPBase? fromBlock) => true;
        public override void DidConnectAt(IWorldAccessor world, BlockPos pos, BlockFacing face) { }
    }

    private static void ConnectedDrives(Action<bool,string> check)
    {
        foreach (bool belt in new[]{false,true})
        foreach (var face in BlockFacing.HORIZONTALS)
        {
            long now = 0;
            bool loaded = true;
            Action<float> solve = null!, hydraulicTick = null!;
            var terrain = new Dictionary<BlockPos,Block>();
            var calendar = Stub.Create<IGameCalendar>((m,_)=>m.Name=="get_TotalHours" ? now/120000d : null);
            var entities = new Dictionary<BlockPos,BlockEntity>();
            var chunk = Stub.Create<IWorldChunk>((_,_)=>null);
            var blocks = Stub.Create<IBlockAccessor>((m,args)=>m.Name switch {
                "GetBlockEntity"=>entities.GetValueOrDefault((BlockPos)args![0]!),
                "GetBlock"=>entities.GetValueOrDefault((BlockPos)args![0]!)?.Block ??
                    terrain.GetValueOrDefault((BlockPos)args[0]!) ?? new Block { BlockMaterial=EnumBlockMaterial.Air },
                "GetChunkAtBlockPos"=>loaded ? chunk : null,
                _=>null
            });
            var water = new Item { Code=new("game:waterportion"), Attributes=JsonObject.FromJson("{\"waterTightContainerProps\":{\"itemsPerLitre\":100}}") };
            var logger = Stub.Create<ILogger>((_,_)=>null);
            var world = Stub.Create<IServerWorldAccessor>((m,_)=>m.Name switch {
                "GetItem"=>water,"get_Logger"=>logger,"get_Calendar"=>calendar,
                "get_BlockAccessor"=>blocks,"get_ElapsedMilliseconds"=>now,_=>null
            });
            var events = Stub.Create<IServerEventAPI>((m,args)=>{
                if (m.Name=="RegisterGameTickListener")
                {
                    if (args![1] is 20) hydraulicTick = (Action<float>)args[0]!;
                    else solve = (Action<float>)args[0]!;
                    return 1L;
                }
                return null;
            });
            DriveMode observed = DriveMode.Waiting;
            byte orientation = 0, indicatedTorque = 0;
            var packets = Stub.Create<IServerNetworkAPI>((m,args)=>{
                if (m.Name=="BroadcastBlockEntityPacket")
                {
                    var packet = (byte[])args![2]!;
                    observed=(DriveMode)packet[1];
                    orientation=packet[3];
                    if (packet is [3,_,_,_,_]) indicatedTorque=packet[4];
                }
                return null;
            });
            var api = Stub.Create<ICoreServerAPI>((m,_)=>m.Name switch {
                "get_World"=>world,"get_Event"=>events,"get_Network"=>packets,"get_Side"=>EnumAppSide.Server,_=>null
            });
            var block = new BlockTimberDrive { Variant=new RelaxedReadOnlyDictionary<string,string>(
                new Dictionary<string,string>{{"device",belt?"belt":"roller"},{"facing",face.Code}}) };
            var owner = new Entity { Api=api,Pos=new BlockPos(4,4,4) };
            Set(owner,"Block",block);
            var drive = new TimberDrive(owner);
            drive.Initialize(api,JsonObject.FromJson("{}"));
            (MechanicalNetwork,BEBehaviorMPLateralCrank) Shaft(BlockPos at,int id)
            {
                var net = new MechanicalNetwork { networkId=id,Valid=true,fullyLoaded=true };
                var manager = new MechanicalPowerMod();
                Set(manager,"serverNwChannel",Stub.Create<IServerNetworkChannel>((_,_)=>null));
                Set(net,"mechanicalPowerMod",manager);
                var entity = new Entity { Api=api,Pos=at };
                Set(entity,"Block",new Connector { Variant=new RelaxedReadOnlyDictionary<string,string>(
                    new Dictionary<string,string>{{"rotation",face.Axis==EnumAxis.X?"we":"ns"}}) });
                var port = new BEBehaviorMPLateralCrank(entity);
                Set(port,"Api",api); Set(port,"gearedRatio",1f); Set(port,"network",net);
                port.SetOrientations();
                entity.Behaviors.Add(port);
                entities.Add(at,entity);
                return (net,port);
            }
            void Tick() { now+=50; solve(.05f); }
            var (a,_) = Shaft(owner.Pos.AddCopy(face),1);
            var tail = owner.Pos.AddCopy(block.Second);
            var (b,port) = Shaft(tail.AddCopy(belt ? face : face.Opposite),2);
            float resistance = .012f;
            int samples = 0;
            b.nodes.Add(tail,Stub.Create<IMechanicalPowerNode>((m,args)=>{
                if (m.Name=="get_GearedRatio") return 1f;
                if (m.Name=="GetTorque") { samples++; args![2]=resistance; return 0f; }
                return null;
            }));
            void Step()
            {
                Tick();
                if (now%100!=0) return;
                a.ServerTick(.02f,now/20);
                b.ServerTick(.02f,now/20);
            }
            a.Speed = .4f;
            Step();
            check(observed==DriveMode.Contact && a.Speed==.4f && b.Speed==0 &&
                a.nodes.ContainsKey(owner.Pos) && b.nodes.ContainsKey(owner.Pos),
                (belt?"Parallel belt":"Inline roller")+" leaves integration to the SDK facing "+face.Code);
            Step();
            check(b.NetworkTorque>resistance && b.Speed>0 && a.Speed<.4f &&
                Math.Abs(a.NetworkResistance-.00016f-b.NetworkTorque)<1e-5,
                "The installed game samples positive drive torque and the matching input load facing "+face.Code);
            if (!belt)
            {
                check(Math.Abs(indicatedTorque/1000f-b.NetworkTorque)<.001,
                    "The live roller readout reports the torque delivered at the drum");
                resistance = 1;
                for (int i=0;i<12;i++) { a.Speed=.4f; Step(); }
                // The test torque alone must not make a marginal overload look
                // startable when the network includes our own last sample.
                resistance = TimberDriveMath.Transfer(.4f,0,1,1,a.nodes.Count,b.nodes.Count,null).Second+.005f;
                int beforeSamples = samples, retries = 0, pulses = 0;
                bool light = true;
                for (int i=0;i<132;i++)
                {
                    a.Speed = .4f;
                    var previous = observed;
                    Step();
                    if (observed==DriveMode.Testing && previous!=observed) retries++;
                    light &= observed is DriveMode.Overload or DriveMode.Testing;
                    if (now%100!=0) continue;
                    if (observed==DriveMode.Testing) pulses++;
                    light &= b.NetworkTorque>0 && b.NetworkTorque<=(observed==DriveMode.Testing ? .02001f : .00201f)
                        && Math.Abs(a.NetworkResistance-.00016f-b.NetworkTorque)<1e-5 && a.Speed<.4f;
                }
                check(light && retries==2 && pulses==8 && samples==beforeSamples+66 && Math.Abs(b.Speed)<=.00001f,
                    "Two short retries and light rubbing charge the input exactly what reaches a locked branch");
                resistance = .012f;
                bool pickup = false;
                for (int i=0;i<100;i++)
                {
                    a.Speed = .4f;
                    Step();
                    pickup |= observed==DriveMode.Pickup && b.Speed>0 && b.Speed<.28f;
                }
                check(pickup && observed==DriveMode.Contact && b.Speed>.28f,
                    "The released branch gains speed under load before the clutch grips");

                // After a hand crank is released the large wheel coasts
                // through the seated roller at less than one RPM.
                var wheel = new BEBehaviorMPLargeFlywheel(new Entity { Pos=tail.UpCopy() });
                Set(wheel,"gearedRatio",1f);
                b.nodes.Add(tail.UpCopy(),wheel);
                resistance = 0;
                foreach (int sense in new[]{1,-1})
                {
                    Set(wheel,"storedSpeed",.012f*sense);
                    a.Speed = b.Speed = 0;
                    for (int i=0;i<30;i++) Step();
                    bool smooth = true;
                    for (int i=0;i<60;i++)
                    {
                        float previous = b.Speed;
                        Step();
                        smooth &= observed==DriveMode.Contact && b.Speed*sense>.008f && a.Speed*sense>.008f &&
                            Math.Abs(b.Speed-previous)<.00025f;
                    }
                    check(smooth,"The roller and both shafts coast smoothly below one RPM facing "+face.Code+" sense "+sense);
                }
                b.nodes.Remove(tail.UpCopy());
            }
            else
            {
                foreach (var level in Enum.GetValues<BeltFriction>())
                {
                    var setting = new TreeAttribute { [BeltSetting.Key] = new TreeAttribute {
                        ["schemaVersion"]=new IntAttribute(1),["friction"]=new IntAttribute((int)level) }};
                    drive.FromTreeAttributes(setting,world);
                    a.Speed=-.6f; b.Speed=1e-6f;
                    resistance=.06f;
                    Step(); Step();
                    check(b.NetworkTorque<0 && (b.Speed<-.001f)==(level!=BeltFriction.Light),
                        "Reverse loaded start respects "+level+" belt friction");
                    a.Speed=0; b.Speed=.4f;
                    Step(); Step();
                    check(a.NetworkTorque>0 && a.Speed>0 && b.NetworkResistance>resistance,
                        "Either pulley can return real torque to the workshop");
                    var wheel = new BEBehaviorMPLargeFlywheel(new Entity { Pos=tail.UpCopy() });
                    Set(wheel,"gearedRatio",1f);
                    b.nodes.Add(tail.UpCopy(),wheel);
                    resistance = 0;
                    b.Speed = 0;
                    for (int i=0;i<600;i++) { a.Speed=.4f; Step(); }
                    float charged = wheel.StoredSpeed;
                    a.Speed=b.Speed=0;
                    float returned = 0;
                    for (int i=0;i<30;i++) { Step(); returned=Math.Max(returned,a.NetworkTorque); }
                    check(charged>.01f && returned>0 && a.Speed>.01f && wheel.StoredSpeed<charged,
                        "A separate large wheel charges and drives a stopped workshop through the "+level+" belt");
                    b.nodes.Remove(tail.UpCopy());
                }
            }
            Set(port,"network",a);
            Tick();
            check(observed==DriveMode.Bypassed && !a.nodes.ContainsKey(owner.Pos) && !b.nodes.ContainsKey(owner.Pos),
                "A bypass detaches both terminals without applying an impulse twice");
            Set(port,"network",b);
            drive.Refresh(); Tick();
            loaded = false;
            float before = a.Speed;
            Tick();
            check(observed==DriveMode.Waiting && a.Speed==before && !a.nodes.ContainsKey(owner.Pos) &&
                !b.nodes.ContainsKey(owner.Pos),"The drive releases both networks at an unloaded cell");
            loaded = true;
            drive.Refresh(); Tick();
            if (!belt)
            {
                // A new wooden axle between the roller and a crank must join
                // the crank's network, even when placed after the drive.
                var (branch,crank) = Shaft(port.Position.AddCopy(face.Opposite),3);
                Set(crank,"propagationDir",face);
                branch.Join(crank);
                var host = new Entity { Api=api,Pos=port.Position };
                Set(host,"Block",new BlockAxle { Code=new(face.Axis==EnumAxis.X ? "game:woodenaxle-we" : "game:woodenaxle-ns") });
                var axle = new BEBehaviorMPAxle(host);
                Set(axle,"Api",api);
                Set(axle,"gearedRatio",1f);
                Set(axle,"AxisSign",face.Axis==EnumAxis.X ? new[]{-1,0,0} : new[]{0,0,-1});
                host.Behaviors.Add(axle);
                entities[host.Pos]=host;
                if (face.Axis==EnumAxis.X)
                {
                    // Simulate the disconnected stub left behind by a saved
                    // build, or an invalid network during a chunk reload.
                    var stub = new MechanicalNetwork { networkId=4,Valid=true,fullyLoaded=true };
                    var manager = new MechanicalPowerMod();
                    Set(manager,"serverNwChannel",Stub.Create<IServerNetworkChannel>((_,_)=>null));
                    Set(stub,"mechanicalPowerMod",manager);
                    axle.JoinNetwork(stub);
                    if (face==BlockFacing.WEST) stub.Valid=false;
                }
                // Vanilla can flag a direction reversal when a newly joined
                // axle inherits its path. Let the server consume it first.
                for (int i=1;i<=24;i++)
                {
                    Tick();
                    if (i%2==0) branch.ServerTick(.02f,i/2*5);
                }
                check(axle.Network==branch && branch.nodes.ContainsKey(host.Pos) && branch.nodes.ContainsKey(owner.Pos),
                    "A wooden axle discovers the crank beyond the roller facing "+face.Code);

                // Match a creative rotor directly on the input, then the two
                // drums, a wooden axle, a crank and a pump under the crank.
                var motorHost = new Entity { Api=api,Pos=owner.Pos.AddCopy(face) };
                var rotorBlock = new BlockCreativeRotor { Variant=new(new Dictionary<string,string>{{"side",face.Code}}) };
                Set(rotorBlock,"powerOutFacing",face.Opposite);
                Set(motorHost,"Block",rotorBlock);
                var motor = new BEBehaviorMPCreativeRotor(motorHost);
                Set(motor,"Api",api); Set(motor,"gearedRatio",1f); Set(motor,"network",a);
                Set(motor,"AxisSign",axle.AxisSign);
                Set(motor,"propagationDir",face.Opposite);
                Set(motor,"speedSetting",10);
                Set(motor,"powerSetting",8);
                motorHost.Behaviors.Add(motor);
                entities[motorHost.Pos]=motorHost;
                a.Join(motor);
                var pump = new BlockEntityReciprocatingPump { Api=api,Pos=crank.Position.DownCopy() };
                Set(pump,"Block",new BlockReciprocatingPump { Code=new("gearwright:reciprocating-pump") });
                var chamber = new TreeAttribute();
                chamber.SetInt("schemaVersion",1);
                chamber.SetString("contentCode",water.Code.ToString());
                chamber.SetString("outputFace",face.Opposite.Code);
                chamber.SetDouble("amountLitres",2);
                chamber.SetDouble("lastVolumeLitres",4.05);
                var position = pump.Pos.Copy();
                pump.FromTreeAttributes(new TreeAttribute { ["gearwrightReciprocatingPump"]=chamber },world);
                pump.Pos=position;
                pump.UsesNetworkSolver=true;
                entities[pump.Pos]=pump;
                var pipe = new BlockEntityFluidPipe { Api=api, Pos=pump.Pos.AddCopy(pump.OutputFace) };
                Set(pipe,"ports",Enumerable.Repeat(true,6).ToArray());
                entities[pipe.Pos]=pipe;
                pipe.ApplySimulationState(water.Code,10,20,2,"running",null,0,new double[6],0);
                pump.SetTransferPort(pump.OutputFace,pipe,0);
                var timing = new PumpTimingSystem();
                timing.Start(api);
                try
                {
                    var front = new WorldspikeDrivePose();
                    var rear = new WorldspikeDrivePose();
                    int tick = 0;
                    void RunFor(int steps)
                    {
                        for (int i=0;i<steps;i++)
                        {
                            now+=20;
                            a.ServerTick(.02f,++tick);
                            branch.ServerTick(.02f,tick);
                            if (tick%5 is 0 or 3) solve(.05f);
                        }
                    }
                    RunFor(300);
                    bool skidding = true, tried = false;
                    float peak = 0;
                    for (int i=0;i<70;i++)
                    {
                        RunFor(5);
                        tried |= observed==DriveMode.Testing;
                        skidding &= observed is DriveMode.Overload or DriveMode.Testing;
                        peak = Math.Max(peak,Math.Abs(branch.Speed));
                    }
                    Console.WriteLine($"[MEASURE] pump {face.Code} {observed} in={a.Speed} out={branch.Speed} peak={peak} pump={pump.ContentAmountLitres}, pipe={pipe.ContentAmountLitres}");
                    check(skidding && tried && peak<.025 && a.Speed>.95 &&
                        Math.Abs(pipe.ContentAmountLitres+pump.ContentAmountLitres-12)<1e-8,
                        "The roller skids over a blocked pump and leaves the creative rotor turning facing "+face.Code);
                    double retained = pump.ContentAmountLitres;
                    pipe.ApplySimulationState(null,0,20,0,"running",null,0,new double[6],0);
                    RunFor(320);
                    Console.WriteLine($"[MEASURE] pickup {face.Code} {observed} in={a.Speed} out={branch.Speed} pipe={pipe.ContentAmountLitres}");
                    check(observed==DriveMode.Contact && Math.Abs(branch.Speed)>.01 && pipe.ContentAmountLitres>.01 &&
                        Math.Abs(pipe.ContentAmountLitres+pump.ContentAmountLitres-retained)<1e-8,
                        "Draining the outlet restarts the entire branch automatically facing "+face.Code);
                    double Front() => front.Read(motor,face.Opposite,(orientation&1)==0 ? 1 : -1);
                    double Rear() => rear.Read(axle,face.Opposite,(orientation&2)==0 ? 1 : -1);
                    double from = Front(), to = Rear(), phase = motor.AngleRad;
                    RunFor(2);
                    double delta = Front()-from;
                    double travel = Math.IEEERemainder(motor.AngleRad-phase,Math.Tau);
                    check(delta*(Rear()-to)>0 && Math.Abs(delta-travel*(face.Axis==EnumAxis.X ?
                        -face.Opposite.Normali.X : -face.Opposite.Normali.Z))<.0001,
                        "The powered drum tracks the rotor shaft and turns with the output facing "+face.Code);
                    // Reuse three independent rigs. West keeps the creative
                    // rotor, east and north start the stock windmill from rest.
                    if (face!=BlockFacing.SOUTH)
                    {
                        BEBehaviorWindmillRotor? wind = null;
                        if (face!=BlockFacing.WEST)
                        {
                            a.Leave(motor);
                            var wood = new BlockWindmillRotor { Variant=new(new Dictionary<string,string>{
                                {"side",face.Code},{"tier","wood"}}) };
                            Set(wood,"powerOutFacing",face.Opposite);
                            Set(motorHost,"Block",wood);
                            wind = new BEBehaviorWindmillRotor(motorHost);
                            Set(wind,"Api",api); Set(wind,"gearedRatio",1f); Set(wind,"network",a);
                            Set(wind,"AxisSign",axle.AxisSign);
                            Set(wind,"propagationDir",face.Opposite);
                            Set(wind,"OutFacingForNetworkDiscovery",face.Opposite);
                            // Installed wooden rotor, five sets of sails, no turbulence,
                            // at the mean strength of the game's medium breeze.
                            Set(wind,"sailLength",5);
                            Set(wind,"powerMul",1f);
                            Set(wind,"windSpeed",.30d);
                            Set(wind,"capableSpeed",.30d);
                            float stall=wind.GetTorque(0,0,out _), running=wind.GetTorque(0,.20f,out _);
                            Console.WriteLine($"[WIND] stall {stall:F3}, moving {running:F3} at speed .20");
                            check(Math.Abs(stall-.375f)<.00001 && Math.Abs(running-.125f)<.00001,
                                "The stock wooden windmill sets the irrigation torque benchmark");
                            Set(wind,"capableSpeed",0d);
                            motorHost.Behaviors.Remove(motor);
                            motorHost.Behaviors.Add(wind);
                            a.Join(wind);
                            a.Speed=branch.Speed=0;
                        }
                        var system = new HydraulicNetworkSystem();
                        try
                        {
                            system.StartServerSide(api);
                            system.RegisterPump(pump);
                            int height = face==BlockFacing.NORTH ? 32 : 6;
                            SprinklerLift(system,api,pump,entities,terrain,motor,wind,drive,height,()=> {
                                RunFor(1);
                                hydraulicTick(.02f);
                                return (observed,a.Speed,branch.Speed);
                            },check);
                        }
                        finally { system.Dispose(); }
                    }
                }
                finally { timing.Dispose(); }
            }
            drive.OnBlockUnloaded();
            check(!a.nodes.ContainsKey(owner.Pos) && !b.nodes.ContainsKey(owner.Pos),"Unload leaves no terminal behind");
        }
    }

    private static void SprinklerLift(HydraulicNetworkSystem system,ICoreServerAPI api,
        BlockEntityReciprocatingPump pump,Dictionary<BlockPos,BlockEntity> entities,
        Dictionary<BlockPos,Block> terrain,BEBehaviorMPCreativeRotor motor,BEBehaviorWindmillRotor? wind,TimberDrive drive,
        int height,Func<(DriveMode Mode,float Supply,float Output)> tick,
        Action<bool,string> check)
    {
        var pipes = new List<BlockEntityFluidPipe>();
        var sprinklers = new List<BlockEntityFluidPipe>();
        BlockEntityFluidPipe Pipe(BlockPos pos,BlockFacing from,BlockFacing? to,HydraulicFaceAddon addon=HydraulicFaceAddon.None)
        {
            var pipe = new BlockEntityFluidPipe { Api=api,Pos=pos };
            Set(pipe,"Block",new Block { Code=new("gearwright:fluid-pipe-copper") });
            var tree = new TreeAttribute();
            tree.SetInt("posx",pos.X); tree.SetInt("posy",pos.Y); tree.SetInt("posz",pos.Z);
            var state = new TreeAttribute();
            state.SetInt("schemaVersion",7);
            state.SetInt("port-"+from.Index,1);
            if (to!=null) state.SetInt("port-"+to.Index,1);
            if (addon!=HydraulicFaceAddon.None) state.SetInt("addon-"+BlockFacing.DOWN.Index,(int)addon);
            tree["gearwrightHydraulics"]=state;
            pipe.FromTreeAttributes(tree,api.World);
            entities[pos]=pipe;
            pipes.Add(pipe);
            system.Register(pipe);
            if (pipe.HasSprinkler) sprinklers.Add(pipe);
            return pipe;
        }
        var forward = pump.OutputFace;
        var back = forward.Opposite;
        var intake = Pipe(pump.Pos.AddCopy(back),forward,null,HydraulicFaceAddon.PipeNozzle);
        terrain[intake.Pos.DownCopy()] = new Block { Code=new("game:water-still-7"),
            BlockMaterial=EnumBlockMaterial.Air, MatterState=EnumMatterState.Liquid, LiquidCode="water",LiquidLevel=7,
            Attributes=JsonObject.FromJson("{\"waterTightContainerProps\":{\"whenFilled\":{\"stack\":{\"type\":\"item\",\"code\":\"game:waterportion\"}}}}") };
        var outlet = Pipe(pump.Pos.AddCopy(forward),back,BlockFacing.UP);
        for (int i=1;i<=height;i++)
            Pipe(outlet.Pos.UpCopy(i),BlockFacing.DOWN,i==height ? forward : BlockFacing.UP);
        for (int i=1;i<=7;i++)
            Pipe(outlet.Pos.UpCopy(height).Add(i*forward.Normali.X,0,i*forward.Normali.Z),back,i==7 ? null : forward,
                i%3==1 ? HydraulicFaceAddon.Sprinkler : HydraulicFaceAddon.None);
        double Stored() => pipes.Sum(p=>p.ContentAmountLitres)+pump.ContentAmountLitres;
        void SetGrip(int percent)
        {
            var state = new TreeAttribute();
            state.SetInt("schemaVersion",2);
            state.SetInt("gripPercent",percent);
            drive.FromTreeAttributes(new TreeAttribute { [TimberDrive.SettingKey]=state },api.World);
        }
        (double FullFraction,double Litres,int Slipping,double Pressure,int Pauses,int Faults) Measure(int speed, int percent)
        {
            if (wind==null) Set(motor,"speedSetting",speed);
            else Set(wind,"windSpeed",speed/100d);
            SetGrip(percent);
            for (int i=0;i<500;i++) tick();
            int full=0, slipping=0;
            double initial=Stored(), supplied=0, pressureSum=0;
            const int duration=1500;
            double peakTorque=0,low=double.PositiveInfinity;
            int pauses=0,faults=0;
            for (int i=0;i<duration;i++)
            {
                var current = tick();
                double pressure = sprinklers.Min(p=>p.CurrentPressure);
                low=Math.Min(low,pressure);
                peakTorque=Math.Max(peakTorque,wind?.Network.NetworkResistance??0);
                // In these rigs the crank network turns in the negative
                // direction. Count reversals as well as stops under load.
                if(-current.Output<.01f) pauses++;
                if(outlet.NetworkStatusCode!="running") faults++;
                pressureSum+=pressure;
                supplied-=intake.GetNozzleFlowRate(BlockFacing.DOWN)*.02;
                if (pressure>=HydraulicMath.FullSprinklerPressure) full++;
                if (current.Mode==DriveMode.Overload) slipping++;
            }
            double used = initial+supplied-Stored();
            Console.WriteLine($"[IRRIGATION] rise {height} speed {speed} grip {percent}% pressure {pressureSum/duration:F1} low {low:F1} full {full}/{duration} used {used:F2} L slip {slipping}");
            if (wind!=null) Console.WriteLine($"[WIND] peak load {peakTorque:F3} pauses {pauses} rejected steps {faults}");
            // Three heads at 480 L/day each can consume at most 15 litres
            // in 30 seconds with this 48-minute day.
            check(used is >0 and <=15.00001 && pipes.All(p=>p.NetworkStatusCode=="running"),
                "Sprinklers only consume the water supplied to the solved circuit");
            return ((double)full/duration,used,slipping,pressureSum/duration,pauses,faults);
        }
        // Fill a dry riser with an actual infinite source at ground level.
        if(wind!=null)
        {
            int firstFull=-1;
            int primeSeconds = height==32 ? 690 : 250;
            for (int i=0;i<primeSeconds*50;i++)
            {
                tick();
                if (firstFull<0 && sprinklers.All(p=>p.CurrentPressure>=HydraulicMath.FullSprinklerPressure))
                    firstFull=i+1;
            }
            Console.WriteLine($"[WIND] {height}-block lift first reaches full strength after {firstFull*.02:F1} s");
            var steady=Measure(30,80);
            check(sprinklers.Count==3 && firstFull>0 && steady.FullFraction==1 && steady.Litres>14.99 &&
                steady.Slipping==0 && steady.Pauses==0 && steady.Faults==0,
                $"One windmill fills a dry {height}-block lift and keeps all three heads at pressure through intake");
            if(height==32)
            {
                var loose=Measure(30,20);
                var tight=Measure(30,100);
                check(tight.Pressure>loose.Pressure*2 && tight.Litres>loose.Litres+3 && tight.Slipping==0,
                    "Tightening the roller restores pressure and useful flow on the tall lift");
            }
            var lull=Measure(25,80);
            var breeze=Measure(35,80);
            check(lull.Litres>13 && lull.Slipping==0 && lull.Faults==0 && breeze.Litres>14.9 && breeze.Faults==0,
                "The windmill follows lighter and stronger wind without tripping the roller");
            if(height==6)
            {
                Set(wind,"windSpeed",.30d);
                Enable(false);
                for(int i=0;i<1000;i++) tick();
                var capped=tick();
                Console.WriteLine($"[WIND] capped {capped} {outlet.CurrentPressure:F1} kPa");
                check(capped.Mode is DriveMode.Overload or DriveMode.Testing && capped.Supply>.27 &&
                    Math.Abs(capped.Output)<.025,"The blocked pump leaves the windmill turning");
                Enable(true);
                var resumed=Measure(30,80);
                check(resumed.Litres>14.5 && resumed.Slipping==0,"Wind power restarts the reopened branch");
            }
            return;
        }
        for (int i=0;i<7000;i++) tick();
        var normal=Measure(10,80);
        check(sprinklers.Count==3 && normal.FullFraction>.80 && normal.Litres>13 && normal.Slipping==0,
            "A dry six-block riser sustains three full-pressure sprinklers at normal grip");
        var slower=Measure(5,80);
        var weak=Measure(4,20);
        var strong=Measure(4,100);
        check(slower.FullFraction>.90 && slower.Litres>14 && strong.Litres>14 && strong.Pressure>weak.Pressure*1.5 &&
            strong.Pauses==0 && weak.Pauses>0,
            "Increasing grip maintains smooth travel and raises pressure even near full sprinkler flow");
        SetGrip(100);
        Set(motor,"speedSetting",10);
        void Enable(bool on)
        {
            foreach (var pipe in sprinklers)
            {
                var tree = new TreeAttribute();
                pipe.ToTreeAttributes(tree);
                tree.GetTreeAttribute("gearwrightHydraulics").SetInt("addon-"+BlockFacing.DOWN.Index,
                    on ? (int)HydraulicFaceAddon.Sprinkler : 0);
                pipe.FromTreeAttributes(tree,api.World);
            }
        }
        Enable(false);
        for (int i=0;i<600;i++) tick();
        var stopped=tick();
        check(stopped.Mode is DriveMode.Overload or DriveMode.Testing && stopped.Supply>.95 &&
            Math.Abs(stopped.Output)<.025,"Closing all outlets protects the powertrain even at maximum grip");
        Enable(true);
        var restarted=Measure(10,100);
        check(restarted.FullFraction>.75 && restarted.Litres>12,
            "Opening the three sprinklers restarts the full, pressurised branch automatically");
    }

    private static void Drives(Action<bool,string> check)
    {
        var beltFixture = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"fixtures","belt-friction-schema1.json")));
        const string frictionKey = "gearwrightBeltFriction";
        var tension = new BeltSetting();
        tension.Read(new TreeAttribute());
        check(tension.Writable && tension.Level==BeltFriction.Normal,"Older belts load at normal friction");
        var beltTree = new TreeAttribute { [frictionKey] = new TreeAttribute {
            ["schemaVersion"] = new IntAttribute((int)beltFixture["schemaVersion"]!),
            ["friction"] = new IntAttribute((int)beltFixture["friction"]!),
            ["extension"] = new StringAttribute((string)beltFixture["extension"]!) } };
        tension.Read(beltTree);
        tension.Cycle(false);
        var beltSaved = new TreeAttribute();
        tension.Write(beltSaved);
        var beltReloaded = new BeltSetting();
        beltReloaded.Read(beltSaved);
        check(beltReloaded.Level==BeltFriction.Light && beltSaved.GetTreeAttribute(frictionKey).GetString("extension")=="retain",
            "Wrench wraps from firm to light, retaining future fields on reload");
        beltReloaded.Cycle(true);
        check(beltReloaded.Level==BeltFriction.Firm,"Sneak reverses the friction setting");
        foreach (var bad in new IAttribute[]{new StringAttribute("raw"),new TreeAttribute { ["schemaVersion"]=new IntAttribute(2) },
            new TreeAttribute { ["schemaVersion"]=new IntAttribute(1),["friction"]=new IntAttribute(3) }})
        {
            var broken = new TreeAttribute { [frictionKey]=bad };
            beltReloaded.Read(broken); beltReloaded.Cycle(false);
            var result = new TreeAttribute();
            beltReloaded.Write(result);
            check(!beltReloaded.Writable && broken.ToBytes().SequenceEqual(result.ToBytes()),
                "Unreadable belt settings are preserved byte for byte");
        }
        const string key = TimberDrive.SettingKey;
        var fixture = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"fixtures","roller-release-schema1.json")));
        var original = new TreeAttribute { [key] = new TreeAttribute {
            ["schemaVersion"] = new IntAttribute((int)fixture["schemaVersion"]!),
            ["thresholdRpm"] = new IntAttribute((int)fixture["thresholdRpm"]!),
            ["extension"] = new StringAttribute((string)fixture["extension"]!) } };
        var expected = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"fixtures","roller-grip-schema2.json")));
        var release = new RollerGripSetting();
        check(release.Percent==80 && release.Limit==.2f,"New rollers start at 80 percent grip");
        release.Read(original);
        var saved = new TreeAttribute();
        release.Write(saved);
        var loaded = new RollerGripSetting();
        loaded.Read(saved);
        var migrated = saved.GetTreeAttribute(key);
        check(loaded.Writable && loaded.Percent==(int)expected["gripPercent"]! &&
            migrated.GetInt("schemaVersion")==2 && migrated.GetInt("thresholdRpm")==18 &&
            original.GetTreeAttribute(key).GetInt("schemaVersion")==1 && migrated.GetString("extension")=="retain",
            "The original roller migrates to grip without changing its RPM record or extensions");
        foreach (int percent in new[]{20,100,80,60,40})
        {
            loaded.Cycle(true);
            loaded.Write(saved);
            loaded.Read(saved);
            check(loaded.Percent==percent && saved.GetTreeAttribute(key).GetString("extension")=="retain",
                "Reverse wrench adjustment persists "+percent+" percent grip");
        }
        loaded.Cycle(false);
        check(loaded.Percent==60,"A normal wrench adjustment increases grip");
        foreach (var value in new[]{new TreeAttribute { ["schemaVersion"]=new IntAttribute(2) },
            new TreeAttribute { ["schemaVersion"]=new IntAttribute(2),["gripPercent"]=new IntAttribute(0) },
            new TreeAttribute { ["schemaVersion"]=new IntAttribute(2),["gripPercent"]=new IntAttribute(65) },
            new TreeAttribute { ["schemaVersion"]=new IntAttribute(3),["gripPercent"]=new IntAttribute(20) },
            new TreeAttribute { ["schemaVersion"]=new IntAttribute(1),["thresholdRpm"]=new IntAttribute(-1) }})
        {
            var broken = new TreeAttribute { [key]=value };
            loaded.Read(broken); loaded.Cycle(false);
            var result = new TreeAttribute();
            loaded.Write(result);
            check(!loaded.Writable && broken.ToBytes().SequenceEqual(result.ToBytes()),
                "A damaged or newer roller remains read-only");
        }

        static float Rpm(float speed) => speed*MathF.Tau/300;
        static (float First,float Second) Step(float a,float b,float ra,float rb,int na,int nb,BeltFriction? belt)
        {
            var torque = TimberDriveMath.Transfer(a,b,ra,rb,na,nb,belt);
            return (a+torque.First/MathF.Pow(na,.25f),b+torque.Second/MathF.Pow(nb,.25f));
        }
        foreach (int dir in new[] {-1,1})
        {
            var light = new RollerContact();
            light.Advance(dir*Rpm(4),dir*Rpm(4),.05f);
            check(light.Mode==DriveMode.Contact,"A slow unloaded branch has no RPM cutoff");
            foreach (int percent in new[]{20,40,60,80,100})
            {
                float cap = percent/400f;
                var transfer = TimberDriveMath.Transfer(2*dir,0,-2,3,16,16,null,cap);
                check(Math.Abs(transfer.First/2+dir*cap)<1e-6 && Math.Abs(transfer.Second/3+dir*cap)<1e-6,
                    "Grip limits the same contact force on both geared shafts at "+percent+" percent");
            }
            var stalled = new RollerContact();
            float supply = .4f*dir;
            stalled.Advance(supply,supply,.05f);
            for (int i=0;i<4;i++) stalled.Advance(supply,0,.05f);
            check(stalled.Mode==DriveMode.Overload && stalled.Engagement is >0 and <.02f,
                "A stationary output leaves a small drag in either direction");
            for (int i=0;i<59;i++)
            {
                stalled.Advance(supply,0,.05f);
                if (stalled.Mode!=DriveMode.Overload || stalled.CheckLoad) throw new InvalidDataException("Early stall retry");
            }
            for (int i=0;i<9;i++) stalled.Advance(supply,0,.05f);
            check(stalled.CheckLoad && stalled.Mode==DriveMode.Testing && stalled.Engagement==.1f,
                "A skid tests the branch briefly at a tenth of normal torque");
            stalled.ResolveLoad(false);
            check(stalled.Mode==DriveMode.Overload,"An unsafe branch stays in slip");
            for (int i=0;i<60;i++) stalled.Advance(supply,0,.05f);
            check(stalled.CheckLoad,"The next test follows three seconds later");
            stalled.ResolveLoad(true);
            stalled.Advance(supply,-supply,.05f);
            check(stalled.Mode==DriveMode.Pickup && stalled.Engagement<.2f,"Recoil cannot give a false catch");
            for (int i=0;i<14;i++) stalled.Advance(supply,supply*.75f,.05f);
            check(stalled.Mode==DriveMode.Contact,"A freed branch restarts automatically in either direction");

            var motion = new RollerMotion();
            float dt = 1f/60;
            double turn = dir*Math.PI*dt;
            for (int i=0;i<90;i++) motion.Advance(DriveMode.Contact,dir,turn,turn,dt);
            bool level = Math.Abs(motion.Velocity+dir*Math.Tau)<.001;
            for (int i=0;i<180;i++)
            {
                double old = motion.Velocity;
                motion.Advance(i<156 ? DriveMode.Overload : DriveMode.Testing,dir,turn,0,dt);
                level &= motion.Yaw==0 && motion.Velocity*dir<0 && Math.Abs(motion.Velocity-old)<.6;
                if (i==155) level &= Math.Abs(motion.Velocity) is >1 and <2;
            }
            check(level && Math.Abs(motion.Velocity)>2.5,"The weighted spindle slows in place and rubs faster on a retry");
            for (int i=0;i<60;i++) motion.Advance(DriveMode.Waiting,dir,turn,0,dt);
            check(motion.Yaw*dir>11,"A missing shaft still lifts the roller");

            var belt = Step(.4f*dir,0,1,1,4,4,BeltFriction.Normal);
            check(belt.First*dir>.34f && belt.Second*dir is >0 and <.06f,"A belt starts the idle side gradually");
            for (int i=0;i<80;i++) belt = Step(belt.First,belt.Second,1,1,4,4,BeltFriction.Normal);
            check(Math.Abs(belt.First-belt.Second)<.001f && Math.Abs(belt.First+ belt.Second-.4f*dir)<.00001f,
                "Equal loads settle at their shared speed without creating momentum");
        }
        foreach (float a in new[]{-.35f,0,.18f,.6f})
        foreach (float b in new[]{-.52f,-.2f,0,.24f})
        foreach (float ratio in new[]{-3f,.25f,1f,2f})
        foreach (var belt in new BeltFriction?[]{null,BeltFriction.Light,BeltFriction.Normal,BeltFriction.Firm})
        {
            var step = Step(a,b,ratio,1,16,1,belt);
            if (2*step.First*step.First + step.Second*step.Second > 2*a*a+b*b+1e-6 ||
                Math.Abs(step.First*ratio-step.Second)>Math.Abs(a*ratio-b)+1e-6 ||
                (step.First*ratio-step.Second)*(a*ratio-b)<-1e-6)
                throw new InvalidDataException("Added energy or overshot synchronization through gearing");
        }
        check(true,"Reflected torque respects shaft orientation, gear ratio and network inertia");
        foreach (var model in new[]{"leather-belts","guided-roller"})
        {
            var shape = JsonConvert.DeserializeObject<Shape>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
                "runtime-shapes",model+".json")))!;
            var frames = SteamCrankPose.Prepare(shape);
            shape.InitForAnimations(Stub.Create<ILogger>((_,_)=>null),model);
            var rig = new SteamCrankPose(shape,frames);
            int size = 16*(shape.JointsById.Keys.Max()+1);
            var matrices = new float[size]; var defaults = new float[size];
            int Offset(string joint) => 16*shape.JointsById.Values.Single(p=>p.Element.Name==joint).JointId;
            for (int i=0;i<128;i++)
            {
                rig.Apply(i/128d,matrices,defaults,adjust:(name,pose)=>{
                    if(name=="front") pose.degZ=90;
                    if(name=="rear") pose.degZ=0;
                });
                if (Math.Abs(matrices[Offset("front")+1]-1)>.00001 || Math.Abs(matrices[Offset("rear")+1])>.00001 ||
                    !matrices.All(float.IsFinite)) throw new InvalidDataException("Linked or invalid drum transforms");
            }
            check(true,"The SDK poses each shaft independently on "+model);
        }
    }

    internal static void Run(Action<bool,string> check)
    {
        Drives(check);
        foreach (float ratio in new[]{1f, 3f})
        foreach (float sign in new[]{1f, -1f})
        {
            var net = new MechanicalNetwork { Valid=true,fullyLoaded=true,Speed=.015f*sign/ratio };
            var manager = new MechanicalPowerMod();
            Set(manager,"serverNwChannel",Stub.Create<IServerNetworkChannel>((_,_)=>null));
            Set(net,"mechanicalPowerMod",manager);
            var wheel = new BEBehaviorMPLargeFlywheel(new Entity { Pos=new BlockPos(5,5,5) });
            Set(wheel,"gearedRatio",ratio);
            Set(wheel,"storedSpeed",.012f*sign);
            net.Join(wheel);
            float previous = net.Speed*ratio*sign;
            bool smooth = true;
            for (int i=1;i<=20;i++)
            {
                net.ServerTick(.02f,5*i);
                float current = net.Speed*ratio*sign;
                smooth &= current>0 && current<=previous+.00001f;
                previous = current;
            }
            check(smooth && previous<.012f,"A slowly turning wheel settles without oscillating at ratio "+ratio);
        }
        ConnectedDrives(check);
        AnimatedMeshFixture.Run(check);
        var original = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"fixtures","large-flywheel-schema1.json")));
        var settings = new TreeAttribute();
        foreach (var f in original.Properties())
            if (f.Value.Type == JTokenType.Integer) settings.SetInt(f.Name,(int)f.Value);
            else settings.SetString(f.Name,(string)f.Value!);
        var source = new TreeAttribute { [FlywheelAlarm.Key]=settings };
        check(MachineSoundPolicy.BellGain(1) is >0 and <.5f &&
            MachineSoundPolicy.BellGain(45)>0 && MachineSoundPolicy.BellGain(60)==0 &&
            MachineSoundPolicy.WarningRange==20,"Only the quieter flywheel bell reaches sixty blocks");
        var bell = new FlywheelAlarm();
        check(!bell.Engaged(2), "New governors ship disarmed");
        bell.Read(source);
        var saved = new TreeAttribute();
        bell.Write(saved);
        var loaded = new FlywheelAlarm();
        loaded.Read(saved);
        check(loaded.Threshold==12 && saved.GetTreeAttribute(FlywheelAlarm.Key).GetString("extension")=="retain",
            "The oldest governor setting preserves its threshold and unknown data through reload");
        check(!bell.Engaged(0) && bell.Engaged(11.9f) && !bell.Engaged(12) && !bell.Engaged(13),
            "Only nonzero speed strictly below the setting raises the hammer");
        foreach (int sign in new[]{-1,1})
        {
            var governor = new FlywheelAlarm();
            governor.Read(source);
            int Count(int turns, float speed) => Enumerable.Range(0,turns*120+1)
                .Count(i=>governor.Strike(sign*(i*Math.Tau/120%Math.Tau),speed,i*50L));
            check(Count(3,10)==3 && Count(3,12)==0 && Count(3,0)==0,
                "Three physical turns ring three times below the limit and stop at rest, direction "+sign);
            check(!governor.Strike(.25,7,50000) && !governor.Strike(.25,7,53000),
                "A frozen shaft cannot retrigger even with a stale speed");
        }
        loaded.Cycle(true); loaded.Cycle(true);
        check(loaded.Threshold==0,"Reverse adjustment disables the bell");
        loaded.Cycle(true);
        check(loaded.Threshold==24,"Reverse adjustment wraps to the highest division");
        foreach (IAttribute bad in new IAttribute[] { new StringAttribute("raw"),new TreeAttribute(),
            new TreeAttribute { ["schemaVersion"]=new IntAttribute(2) },
            new TreeAttribute { ["schemaVersion"]=new IntAttribute(1),["thresholdRpm"]=new IntAttribute(7) } })
        {
            var damaged = new TreeAttribute { [FlywheelAlarm.Key]=bad };
            loaded.Read(damaged); loaded.Cycle(false);
            var result = new TreeAttribute(); loaded.Write(result);
            check(!loaded.Writable && !loaded.Engaged(3) && result.ToBytes().SequenceEqual(damaged.ToBytes()),
                "Unrecognized governor data stays byte-identical and silent");
        }

        check(Math.Abs(FlywheelMath.RevolutionsPerMinute(.5f)-150/Math.Tau)<.00001,"RPM includes the game's angle divisor");
        foreach (int direction in new[]{-1,1})
        {
            var a = FlywheelMath.Exchange(0,.35f*direction);
            var b = FlywheelMath.Exchange(0,.35f*direction,FlywheelMath.LargeInertia);
            check(a.Resistance==b.Resistance && Math.Abs(a.StoredSpeed-6*b.StoredSpeed)<1e-6,
                "Sixfold inertia charges at one sixth the rate at equal torque");
            var coast = FlywheelMath.Exchange(.35f*direction,0,FlywheelMath.LargeInertia);
            check(coast.Torque*direction>0 && Math.Abs(coast.StoredSpeed)<.35f && Math.Abs(coast.StoredSpeed)>.34f,
                "Returning energy to a stopped branch draws down the wheel");
        }
        foreach (bool hanging in new[]{false,true})
        {
            foreach (bool along in new[]{false,true})
            for (int i=-2; i<=2; i++)
            for (int y=-2; y<=2; y++)
            {
                var cell = new Vec3i(along ? 0 : i,y,along ? i : 0);
                var boxes = BlockLargeFlywheel.Bounds(along,hanging,cell);
                if (boxes.Length==0 || boxes.Any(b => b.X1<0 || b.X2>1 || b.Y1<0 || b.Y2>1 || b.Z1<0 || b.Z2>1))
                    throw new InvalidDataException("A flywheel cell is unreachable or exceeds its block.");
            }
            string mount = hanging ? "hanging" : "floor";
            var shape = JsonConvert.DeserializeObject<Shape>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
                "runtime-shapes","large-flywheel-"+mount+".json")))!;
            var frames = SteamCrankPose.Prepare(shape);
            shape.InitForAnimations(Stub.Create<ILogger>((_,_)=>null),mount);
            var rig = new SteamCrankPose(shape,frames);
            int size = 16*(shape.JointsById.Keys.Max()+1);
            var matrices = new float[size]; var defaults = new float[size];
            int Offset(string joint) => 16*shape.JointsById.Values.Single(p=>p.Element.Name==joint).JointId;
            rig.Apply(.25,matrices,defaults);
            int rotor = Offset("rotor");
            check(Math.Abs(matrices[rotor+1]-1)<.00001 && defaults.SequenceEqual(matrices),
                "The "+mount+" rotor tracks the axle on the SDK skin");
            rig.Apply(.25,matrices,defaults,adjust:(name,pose)=>{if(name=="alarm-selector") pose.translateX=1.14f/16;});
            check(Math.Abs(matrices[Offset("alarm-selector")+12]-1.14/16)<.00001,
                "Wrench adjustment remains visible while the wheel is stationary");
            foreach (int sign in new[]{-1,1})
            {
                var governor = new FlywheelAlarm();
                governor.Read(source);
                int hammer = Offset("alarm-rocker");
                double contact = FlywheelAlarm.ContactAngle;
                bool raised = false, synchronized = false;
                for (int i=0;i<60;i++)
                {
                    double angle = sign*(contact+(i-30)*.003);
                    rig.Apply(angle/Math.Tau,matrices,defaults);
                    if (i==30) governor.Read(source); // ordinary momentum update
                    bool hit = governor.Strike(angle,10,i*3);
                    bool lifted = Math.Abs(matrices[hammer+1])>1e-5;
                    if (hit && (!raised || lifted)) throw new InvalidDataException("Strike missed the skirt");
                    synchronized |= hit && i==30;
                    raised = lifted;
                }
                check(synchronized,"Rendered "+mount+" hammer hits on the sound frame, direction "+sign);
            }
        }
    }
}
