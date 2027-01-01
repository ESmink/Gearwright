using System;
using System.Collections.Generic;
using System.Text;
using Gearwright.Audio;
using Gearwright.Cartography;
using Gearwright.Hydraulics;
using Gearwright.Mechanics;
using Gearwright.Steam;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace Gearwright.Rifts;

public sealed class RiftMachine : BlockEntity, IHydraulicNetworkNode
{
    private readonly MechanicalLoadTerminal load;
    private readonly HashSet<BlockPos> work = new();
    private RiftWorkshopSystem? workshop;
    private RiftMachineRenderer? renderer;
    private WorkshopCue fieldCue;
    private ITreeAttribute? frozen;
    private BlockRiftMachine Machine => (BlockRiftMachine)Block;
    internal bool Generator => Machine.Generator;
    internal bool Creative => Machine.Creative;
    internal double Opening => Creative ? frozen == null && !State.Broken ? 1 : 0 : State.Fraction;
    internal BlockFacing Front => Machine.Front;
    internal Vec3d Aperture => CartographyTableGeometry.Transform(Front.Index, new(18.25/16,18.25/16,6.35/16)).Add(Pos.X,Pos.Y,Pos.Z);
    internal RiftState State { get; private set; } = new();
    internal float Rpm { get; private set; }
    internal int Forks { get; private set; }
    internal int Consumers { get; private set; }
    internal bool Running => Rpm != 0 && frozen == null;
    internal bool Supplying => Creative ? Opening > 0 && Assembled() :
        Running && State.Open && Forks >= RiftState.Required && Math.Abs(Rpm) >= RiftState.MinimumRpm;
    public BlockPos Position => Pos;

    public RiftMachine() => load = new(this, .04f);
    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);
        workshop = api.ModLoader.GetModSystem<RiftWorkshopSystem>();
        workshop.Add(this);
        if (api is ICoreClientAPI client)
        {
            renderer = new(this, client);
            client.Event.RegisterRenderer(renderer, EnumRenderStage.Opaque, "gearwright-rift-drive");
            if (Generator) client.Event.RegisterRenderer(renderer, EnumRenderStage.AfterBlit, "gearwright-contained-rift");
        }
    }

    private bool Accessible(BlockPos at) => Api.World.BlockAccessor.GetChunkAtBlockPos(at) != null &&
        SteamWorkshopSystem.SameClaim(Api.World, Pos, at);
    private bool Assembled()
    {
        var access = Api.World.BlockAccessor;
        if (Pos.dimension != 0 || access.GetChunkAtBlockPos(Pos) == null || !ReferenceEquals(access.GetBlockEntity(Pos),this)) return false;
        foreach (var cell in Machine.Cells)
        {
            if (cell.X == 0 && cell.Y == 0 && cell.Z == 0) continue;
            var at = Pos.AddCopy(cell);
            if (!Accessible(at) || access.GetBlock(at) is not BlockMultiblock part || !part.GetControlBlockPos(at).Equals(Pos)) return false;
        }
        return true;
    }

    public bool CanConnect(BlockFacing face) => !Generator && frozen == null && face == Front.Opposite && Accessible(Pos.AddCopy(face));
    public void SetNetworkState(AssetLocation? code, double pressure, string state, BlockFacing? flow) { }

    internal void FeedSteam(float seconds)
    {
        var at = Pos.AddCopy(Front.Opposite);
        float speed = 0;
        if (CanConnect(Front.Opposite) && Assembled() &&
            Api.World.BlockAccessor.GetBlockEntity(at) is BlockEntityFluidPipe { CanWriteState: true } pipe &&
            pipe.CanConnect(Front) && PipeContent.IsSteam(pipe.CurrentContentCode))
        {
            double pressure = HydraulicMath.GasGaugePressure(pipe.ContentAmountLitres,pipe.ContentTemperatureC);
            if (pressure >= 20)
            {
                double demand = seconds * .25;
                if (pipe.ContentAmountLitres >= demand && SteamMachine.Take(pipe, HydraulicCodes.Steam, demand, Front) >= demand)
                    speed = (float)Math.Round(Math.Clamp(pressure * .6, 12, 90));
            }
        }
        if (Rpm == speed) return;
        bool changed = Running != (speed > 0);
        Rpm = speed;
        MarkDirty(changed);
    }

    internal BEBehaviorMPBase? Shaft()
    {
        var at = Pos.AddCopy(Front.Opposite);
        var access = Api.World.BlockAccessor;
        return Accessible(at) && access.GetBlock(at) is BlockAxle axle && axle.IsOrientedTo(Front)
            ? access.GetBlockEntity(at)?.GetBehavior<BEBehaviorMPBase>() : null;
    }

    private float ShaftSpeed()
    {
        if (Assembled() && Shaft() is { Network: { Valid: true, fullyLoaded: true } net } drive &&
            net.nodes.TryGetValue(Pos.AddCopy(Front.Opposite), out var node) && ReferenceEquals(node,drive) &&
            float.IsFinite(net.Speed) && float.IsFinite(drive.GearedRatio) && load.Attach(net))
        {
            load.GearedRatio = Math.Abs(drive.GearedRatio);
            var rear = Front.Opposite.Normali;
            int sign = drive.AxisSign is { Length: 3 } a && a[0]*rear.X + a[2]*rear.Z < 0 ? -1 : 1;
            return (float)(net.Speed * (double)drive.GearedRatio * sign *
                (drive.IsRotationReversed() ? -1 : 1) * 300 / Math.Tau);
        }
        load.LeaveNetwork();
        return 0;
    }

    internal void Draw(BlockPos consumer)
    {
        if (!Creative) work.Add(consumer.Copy());
    }

    internal void Drive(float seconds, int count)
    {
        if (frozen != null || State.Broken) { Disconnect(); return; }
        var before = (Rpm, Forks, Consumers, State.Turns, State.Shortage);
        Rpm = ShaftSpeed();
        Forks = count;
        bool wasOpen = State.Open;
        if (State.Advance(Rpm, count, seconds)) { Breach(); return; }
        if (!wasOpen && State.Open) fieldCue.Play(Api.World, Pos.UpCopy(), "rift-open", 3000);
        Consumers = Supplying ? work.Count : 0;
        work.Clear();
        load.WorkResistance = Consumers * .04f;
        if (before != (Rpm, Forks, Consumers, State.Turns, State.Shortage)) MarkDirty();
    }

    internal bool InterceptBreak()
    {
        if (frozen != null) return true;
        if (Creative || !Generator || State.Turns <= 0) return false;
        if (Api.Side == EnumAppSide.Server && State.BreakOpen()) Breach();
        return true;
    }

    private void Breach()
    {
        Disconnect();
        MarkDirty(true);
        workshop!.Breach(this);
        fieldCue.Play(Api.World, Pos.UpCopy(), "rift-breach");
    }

    private void Disconnect()
    {
        load.LeaveNetwork();
        load.WorkResistance = Rpm = 0;
        Consumers = Forks = 0;
        work.Clear();
    }

    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world)
    {
        var state = RiftState.Read(tree[RiftState.Key]);
        if (state == null)
        {
            frozen = tree.Clone();
            world.Logger.Error("[Gearwright] Unknown or malformed rift machine at {0}. Preserving read-only data.", Pos);
            return;
        }
        bool wasRunning = Running, wreck = State.Broken;
        frozen = null;
        base.FromTreeAttributes(tree, world);
        State = state;
        if (world.Side == EnumAppSide.Client)
        {
            Rpm = tree.GetFloat("riftRpm");
            Forks = tree.GetInt("riftForks");
            Consumers = tree.GetInt("riftConsumers");
            if (!Generator && Running != wasRunning) workshop?.PublishSteam();
            if (Api != null && (wreck != State.Broken || !Generator && Running != wasRunning))
                world.BlockAccessor.MarkBlockDirty(Pos);
        }
    }

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        if (frozen != null) { foreach (var pair in frozen) tree[pair.Key] = pair.Value.Clone(); return; }
        base.ToTreeAttributes(tree);
        tree[RiftState.Key] = State.Write();
        tree.SetFloat("riftRpm", Rpm);
        tree.SetInt("riftForks", Forks);
        tree.SetInt("riftConsumers", Consumers);
    }

    public override void GetBlockInfo(IPlayer player, StringBuilder text)
    {
        base.GetBlockInfo(player, text);
        if (frozen != null) { text.AppendLine(Lang.Get("gearwright:rift-readonly")); return; }
        if (!Generator)
        {
            text.AppendLine(Lang.Get(Running ? "gearwright:rift-steaming" : "gearwright:rift-steam", Rpm));
            return;
        }
        if (State.Broken) { text.AppendLine(Lang.Get("gearwright:rift-wreck")); return; }
        if (Creative) { text.AppendLine(Lang.Get("gearwright:rift-creative")); return; }
        text.AppendLine(Lang.Get("gearwright:rift-drive", Math.Abs(Rpm), State.Fraction * 100, Forks));
        var status = Supplying ? "live" : Math.Abs(Rpm) < RiftState.MinimumRpm ? State.Turns > 0 ? "closing" : "idle" :
            State.Open ? "danger" : "forming";
        text.AppendLine(Lang.Get("gearwright:rift-" + status, Consumers, Math.Ceiling(RiftState.GraceSeconds - State.Shortage)));
    }

    public override bool OnTesselation(ITerrainMeshPool pool, ITesselatorAPI tess)
    {
        if (renderer == null) return false;
        if (!State.Broken) return Generator || Running;
        var wreck = Shape.TryGet((ICoreClientAPI)Api, "gearwright:shapes/block/rift/wreck.json");
        tess.TesselateShape(Block, wreck, out var mesh, new Vec3f());
        mesh.Rotate(new Vec3f(.5f,.5f,.5f), 0, -Front.Index*GameMath.PIHALF, 0);
        pool.AddMeshData(mesh);
        return true;
    }

    private void Release()
    {
        workshop?.Remove(this);
        workshop = null;
        Disconnect();
        renderer?.Dispose();
        renderer = null;
    }
    public override void OnBlockRemoved() { Release(); base.OnBlockRemoved(); }
    public override void OnBlockUnloaded() { Release(); base.OnBlockUnloaded(); }
}
