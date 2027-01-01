using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gearwright.Jonas;
using Gearwright.Rendering;
using Gearwright.Rifts;
using Gearwright.Steam;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;
using static Gearwright.Contracts.PumpRuntimeFixture;

namespace Gearwright.Contracts;

internal static class JonasFixture
{
    private sealed class ShaftHost : BlockEntity { }

    internal static void Run(Action<bool,string> check)
    {
        var logger = Stub.Create<ILogger>((_,_) => null);
        TestRig(check,logger,"empty",false);
        var motion=new ComparatorMotion();
        var source=new object();
        motion.Mount(true,0);
        motion.Update(source,.98,0,false,.125f);
        motion.Update(source,.02,0,false,.125f);
        float Z(string joint)
        {
            var pose=new ElementPose();
            motion.Adjust(joint,pose);
            return pose.degZ;
        }
        check(Math.Abs(motion.Input-1.02)<1e-8 && Math.Abs(Z("gear-axis-0-rotor")-7.2)<.001 &&
            Math.Abs(Z("compound-rotor")-176.4)<.001 && Math.Abs(Z("gear-axis-1-rotor")-91.8)<.001 &&
            Z("output-quill")==0,"The idle reduction unwraps the live axle before dividing, with the clutch open");
        motion.Update(source,.04,.3,true,.125f);
        motion.Update(source,.14,.3,true,.016f);
        check(motion.Coupled && Math.Abs(Z("output-quill")-9)<.001 &&
            Math.Abs(Z("output-clutch")-9)<.001,"A seated clutch follows live travel between server packets");
        motion.Update(source,.14,.32,true,.016f);
        check(Math.Abs(Z("output-quill")-9)<.001,"A late progress packet cannot spin a stationary shaft");
        check(!motion.Update(source,.14,.32,true,.016f),"A stationary comparator reuses its last pose");
        motion.Update(source,.94,.33,true,.016f);
        var gearPose=new ElementPose();
        motion.Adjust("sample-GearLarger1",gearPose);
        check(Math.Abs(Z("output-quill")+9)<.001 && Math.Abs(gearPose.degY-135d/28)<.001,
            "Reversing across zero turns the quarter-speed spindle and its mounted gearbox back");
        motion.Update(source,.74,.33,false,.125f);
        check(!motion.Coupled && Math.Abs(Z("output-quill")+9)<.001 && Math.Abs(Z("gear-axis-0-rotor")+93.6)<.001,
            "Losing the field releases the work while the input gears run");
        motion.Update(null,double.NaN,.33,false,.125f);
        motion.Update(new object(),.1,.33,true,.125f);
        check(Math.Abs(Z("output-quill")+9)<.001,"Replacing a disconnected shaft does not jump the workpiece");
        var items = new Dictionary<string,Item>();
        var anchor = new BlockPos(10,10,10);
        var chunk = Stub.Create<IWorldChunk>((_,_) => null);
        var blocks = new Dictionary<BlockPos,Block>();
        var entities = new Dictionary<BlockPos,BlockEntity>();
        long clock = 0;
        var accessor = Stub.Create<IBlockAccessor>((m,a) => m.Name switch {
            "GetBlock" => blocks.GetValueOrDefault((BlockPos)a![0]!),
            "GetBlockEntity" => entities.GetValueOrDefault((BlockPos)a![0]!),
            "GetChunkAtBlockPos" => chunk, _ => null });
        var world = Stub.Create<IWorldAccessor>((m,a) => m.Name switch {
            "get_BlockAccessor" => accessor, "get_Side" => EnumAppSide.Server,
            "get_Logger" => logger, "get_ElapsedMilliseconds" => clock,
            "GetItem" => items.GetValueOrDefault(a![0]!.ToString()!), _ => null });
        var api = Stub.Create<ICoreAPI>((m,_) => m.Name switch {
            "get_World" => world, "get_Side" => EnumAppSide.Server, "get_Logger" => logger, _ => null });
        var bench = new JonasComparator { Api=api, Pos=anchor };
        foreach (var face in BlockFacing.HORIZONTALS)
        {
            var axis=face.GetCW().Normali;
            check(ComparatorMotion.Project(Math.PI,axis.X,axis.Z,face)==.5 &&
                ComparatorMotion.Project(Math.PI,-axis.X,-axis.Z,face)==-.5,
                "Both axle orientations agree with the input on a comparator facing "+face.Code);
            var name = TablePlacementPreview.Facing(face.Normali.X, face.Normali.Z);
            var block = new BlockJonasComparator { Code=new("gearwright:jonas-comparator-"+name),
                Variant=new(new Dictionary<string,string> { ["facing"]=name }) };
            Set(bench, "Block", block);
            check(bench.Front == face && block.Cells.Length == 4 &&
                anchor.AddCopy(block.Cells[3]).Equals(anchor.AddCopy(face.GetCW()).UpCopy()),
                "Comparator ghost and occupied upper corner agree for "+name);
            blocks.Clear();
            foreach (var cell in block.Cells)
                blocks[anchor.AddCopy(cell)] = new BlockMultiblock { OffsetInv=new Vec3i(-cell.X,-cell.Y,-cell.Z) };
        }
        var fixture = FoundryFixture.Fixture("jonas-comparator-schema1.json");
        check(bench.Load(fixture,world) && bench.Load(bench.Pack(),world) &&
            bench.Pack().GetString("extension")=="retain" && bench.Turns==6.5,
            "Comparator schema 1 preserves partial work and unknown fields");
        bench.Tick(.125f);
        check(bench.Turns==6.5 && bench.Stage==1, "A missing rift holds the blank without advancing");
        var present = new TreeAttribute();
        bench.ToTreeAttributes(present);
        foreach (var kind in new[] { "newer", "bad-progress", "bad-pattern" })
        {
            var raw = (TreeAttribute)present.Clone();
            var doc = raw.GetTreeAttribute(bench.Key);
            if (kind=="newer") doc.SetInt("schemaVersion",2);
            if (kind=="bad-progress") doc.SetDouble("turns",double.NaN);
            if (kind=="bad-pattern") doc.SetString("pattern","alien");
            bench.FromTreeAttributes(raw,world);
            var saved = new TreeAttribute();
            bench.ToTreeAttributes(saved);
            check(!bench.Writable && saved.ToBytes().SequenceEqual(raw.ToBytes()),"Preserve read-only comparator "+kind);
            bench.FromTreeAttributes(present,world);
        }
        var system = new RiftWorkshopSystem();
        var ring = new RiftMachine { Api=api, Pos=anchor.AddCopy(5,0,0) };
        Set(ring,"Block",new BlockRiftMachine { Code=new("gearwright:rift-generator-north"),
            Variant=new(new Dictionary<string,string> { ["facing"]="north" }) });
        for (int i=0;i<100;i++) ring.State.Advance(60,4,.25);
        Set(ring,"Rpm",60f);
        Set(ring,"Forks",4);
        system.Add(ring);
        Set(bench,"rifts",system);
        clock += 500;
        bench.Tick(.125f);
        check(bench.Turns==6.5 && system.Source(anchor)==ring, "A stable ring alone cannot turn the vise");
        var side = bench.Front.GetCCW();
        var shaft = new ShaftHost { Api=api, Pos=anchor.AddCopy(side) };
        var axle = new BlockAxle { Code=new(side.Axis==EnumAxis.X ? "game:woodenaxle-ew" : "game:woodenaxle-ns") };
        Set(shaft,"Block",axle);
        entities[shaft.Pos]=shaft;
        blocks[shaft.Pos]=axle;
        var drive = new BEBehaviorMPAxle(shaft);
        var net = new MechanicalNetwork { Valid=true, fullyLoaded=true, Speed=-1 };
        Set(drive,"network",net);
        Set(drive,"gearedRatio",2f);
        shaft.Behaviors.Add(drive);
        net.Join(drive);
        clock += 500;
        bench.Tick(.125f);
        double progress = bench.Turns;
        check(Math.Abs(progress-6.5-1.25/Math.Tau)<.00001 && net.nodes.ContainsKey(anchor),
            "Reversing the side axle advances by geared turns and loads the network");
        Set(ring,"Forks",3);
        bench.Tick(.125f);
        check(!net.nodes.ContainsKey(anchor) && bench.Turns==progress,"Loss of stabilization releases the drive immediately");
        Set(ring,"Forks",4);
        clock += 500;
        for (int i=0;i<80;i++) bench.Tick(.125f);
        check(bench.Stage==2 && !net.nodes.ContainsKey(anchor),"Restoring the field finishes the held work and releases the shaft");
        foreach (var kind in new[] { "oscillator", "gearbox" })
        {
            Item Add(string code)
            {
                var item = new Item { Code=new(code), ItemId=items.Count+1, MaxStackSize=16 };
                Set(item,"api",api);
                items[code]=item;
                return item;
            }
            var pattern = Add("gearwright:jonas-pattern-"+kind);
            var blank = Add("gearwright:jonas-blank-"+kind);
            var output = Add("game:jonasframes-"+kind+"01");
            bench = new JonasComparator { Api=api, Pos=anchor };
            var hand = new DummySlot(new ItemStack(pattern));
            hand.Itemstack!.Attributes.SetString("owner","retained");
            check(bench.Transfer(hand,false,false) && bench.Pattern=="" && bench.Transfer(hand,false,true) &&
                hand.Empty && bench.Pattern==kind, "Client predicts, server fits "+kind+" pattern once");
            hand.Itemstack = new ItemStack(output);
            check(!bench.Transfer(hand,false,true), "Wrong workpiece stays in hand");
            hand.Itemstack = new ItemStack(blank,2);
            check(bench.Transfer(hand,false,true) && hand.StackSize==1 && !bench.Transfer(hand,false,true),
                "The comparator reserves exactly one blank");
            hand.Itemstack = null;
            check(bench.Transfer(hand,true,true) && hand.Itemstack!.Item==blank &&
                bench.Transfer(hand,false,true), "Sneaking returns the unstarted blank");
            int turns = kind=="gearbox" ? 18 : 12;
            check(!bench.Advance(double.PositiveInfinity) && bench.Advance(turns-.25) &&
                !bench.Transfer(hand,true,true) && bench.Load(bench.Pack(),world) && bench.Stage==1,
                "Partly worked "+kind+" cannot be pulled from the vise");
            check(bench.Advance(.4) && !bench.Advance(.2) && bench.Turns==turns && bench.Load(bench.Pack(),world) &&
                bench.Transfer(hand,false,true) && hand.Itemstack!.Item==output && hand.StackSize==1,
                "Reloaded "+kind+" makes exactly one vanilla Jonas part");
            hand.Itemstack = null;
            check(!bench.Transfer(hand,false,true) && bench.Transfer(hand,true,true) &&
                hand.Itemstack!.Item==pattern && hand.Itemstack!.Attributes.GetString("owner")=="retained",
                "Installed pattern survives a cycle, reload and removal");
            TestRig(check,logger,kind,false);
            TestRig(check,logger,kind,true);
        }
    }

    private static void TestRig(Action<bool,string> check, ILogger logger, string kind, bool mounted)
    {
        Shape Read(string file) => JsonConvert.DeserializeObject<Shape>(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory,"runtime-shapes","jonas",file+".json")))!;
        var source = Read("comparator-"+kind);
        var model = source.Clone();
        if (mounted) ComparatorRenderer.MountWork(model,Read(kind+"01"),kind=="gearbox");
        var frames = SteamCrankPose.Prepare(model,"prove");
        model.InitForAnimations(logger,"jonas-"+kind);
        // AnimationUtil builds these frames even when the mechanical pose
        // controller will supply the final matrices itself.
        model.Animations[0].GenerateAllFrames(model.Elements, model.JointsById);
        int samples = !mounted ? 0 : kind=="gearbox" ? 3 : 2;
        check(frames.Length==97 && source.Animations[0].KeyFrames.Length==97 &&
            model.JointsById.Values.Count(j => j.Element.Name?.StartsWith("sample-")==true)==samples,
            $"The native animator initializes the {kind} rig with {samples} workpiece spindles");
        var pose = new SteamCrankPose(model,frames);
        float[] matrices = new float[(model.JointsById.Keys.Max()+1)*16], defaults = new float[matrices.Length];
        pose.Apply(0,matrices,defaults);
        var rest = matrices.ToArray();
        pose.Apply(.48,matrices,defaults);
        check(!rest.SequenceEqual(matrices) && matrices.All(float.IsFinite) && matrices.SequenceEqual(defaults),
            "Native shader matrices follow loaded "+kind+" work");
        var motion=new ComparatorMotion();
        motion.Mount(kind=="gearbox",0);
        motion.Update(model,.1,0,false,.016f);
        pose.Apply(0,matrices,defaults,adjust:motion.Adjust);
        var idle=matrices.ToArray();
        motion.Update(model,.23,0,false,.016f);
        pose.Apply(0,matrices,defaults,adjust:motion.Adjust);
        bool Changed(string name)
        {
            var id=model.JointsById.Values.Single(j=>j.Element.Name==name).JointId;
            return !matrices.AsSpan(id*16,16).SequenceEqual(idle.AsSpan(id*16,16));
        }
        check(Changed("gear-axis-0-rotor") && Changed("compound-rotor") && Changed("gear-axis-1-rotor") &&
            !Changed("output-quill") && !Changed("brake-shaft-rotor"),
            $"SDK matrices turn all three live shafts with the {kind} jaws parked");
    }
}
