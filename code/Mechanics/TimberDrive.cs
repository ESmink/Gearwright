using System;
using System.Text;
using Gearwright.Audio;
using Gearwright.Cartography;
using Gearwright.Hydraulics;
using Gearwright.Rendering;
using Gearwright.Steam;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent.Mechanics;

namespace Gearwright.Mechanics;

public sealed class TimberDrive : BlockEntityBehavior
{
    internal const string SettingKey = "gearwrightRollerRelease";
    internal const int StatePacket = 2111;
    private readonly RollerGripSetting setting = new();
    private readonly BeltSetting friction = new();
    private readonly MechanicalLoadTerminal first, second;
    private RollerContact contact;
    private DriveMode mode, sent;
    private int direction = 1, sentDirection;
    private byte orientation, sentOrientation, torqueMilli, sentTorque;
    private long nextReading;
    private long nextAxleCheck;
    private long listener, nextAttempt, nextSync, heartbeat, expires;
    private bool changed;
    private DriveRenderer? renderer;
    private Port clientA, clientB;
    private LocalMachineLoop? bearings;
    private BlockTimberDrive Frame => (BlockTimberDrive)Blockentity.Block;
    private DriveMode VisibleMode => Api.Side==EnumAppSide.Client && Api.World.ElapsedMilliseconds>expires
        ? DriveMode.Waiting : mode;

    public TimberDrive(BlockEntity owner) : base(owner)
    {
        first = new(owner);
        second = new(owner);
    }

    public override void Initialize(ICoreAPI api, JsonObject properties)
    {
        base.Initialize(api,properties);
        if (api is ICoreClientAPI client)
        {
            renderer = new DriveRenderer(this,client);
            client.Event.RegisterRenderer(renderer,EnumRenderStage.Opaque,"gearwright-timber-drive");
            bearings = new(client,Pos,"transmission-bearing");
        }
        listener = Blockentity.RegisterGameTickListener(Tick,50);
    }

    internal void Refresh() => nextAttempt=0;

    private BEBehaviorMPBase? Shaft(BlockPos center, BlockFacing side)
    {
        var world = Api.World;
        var blocks = world.BlockAccessor;
        BlockPos at = center.AddCopy(side);
        if (blocks.GetChunkAtBlockPos(at)==null ||
            blocks.GetBlock(at) is not BlockMPBase other ||
            !other.HasMechPowerConnectorAt(world,at,side.Opposite,Frame) ||
            !SteamWorkshopSystem.SameClaim(world,Pos,at)) return null;
        return blocks.GetBlockEntity(at)?.GetBehavior<BEBehaviorMPBase>();
    }

    private readonly record struct Port(BEBehaviorMPBase? Node, BlockFacing Side, bool Ambiguous = false)
    {
        internal MechanicalNetwork? Discover(TimberDrive drive, bool checkAxle)
        {
            if (Node==null) return null;
            // Discovery starts one cell beyond this node. Searching back at
            // the drive can leave the first axle spinning alone beside a crank.
            if (Node.Network is { Valid:true } existing)
            {
                if (!checkAxle || !existing.fullyLoaded || Node.Blockentity.Block is not BlockAxle ||
                    existing.nodes.Count != (existing.nodes.ContainsKey(drive.Pos) ? 2 : 1) ||
                    !existing.nodes.ContainsKey(Node.Position) ||
                    drive.Shaft(Node.Position,Side) is not { } next || next.Network==existing) return existing;
            }
            // The SDK reuses a non-null network even after invalidation.
            else if (Node.Network!=null) Node.LeaveNetwork();
            return Node.CreateJoinAndDiscoverNetwork(Side);
        }

        internal float Ratio(BlockFacing axis)
        {
            if (Node==null) return 0;
            int sign = Node.AxisSign is { Length:3 } v ? v[0]*axis.Normali.X+v[2]*axis.Normali.Z : 1;
            return sign*Node.GearedRatio*(Node.IsRotationReversed() ? -1 : 1);
        }

        internal float Rpm => Node?.Network is { Valid:true } net
            ? Math.Abs(net.Speed*Node.GearedRatio)*300/MathF.Tau : 0;
    }

    private Port Find(bool other)
    {
        var side = other ? Frame.Front.Opposite : Frame.Front;
        BlockPos center = other ? Pos.AddCopy(Frame.Second) : Pos;
        var node = Shaft(center,side);
        if (!Frame.Belt) return new(node,side);
        // Either end of each pulley can take an axle. Never choose silently
        // between two different lines plugged into the same pulley.
        var back = Shaft(center,side.Opposite);
        if (node==null) return new(back,side.Opposite);
        return new(node,side,back!=null && (node.Network==null || !ReferenceEquals(node.Network,back.Network)));
    }

    private void Tick(float seconds)
    {
        long now = Api.World.ElapsedMilliseconds;
        if (Api is not ICoreServerAPI server)
        {
            clientA = Find(false);
            clientB = Find(true);
            double radians = Math.Max(clientA.Rpm,clientB.Rpm)*Math.Tau/60;
            bearings?.Update(seconds,MachineMotionAudio.Gain(radians));
            return;
        }
        if (now>=nextAttempt) Solve(now,seconds);
        if (changed && now>=nextSync)
        {
            first.Network?.broadcastData();
            second.Network?.broadcastData();
            nextSync = now+150;
            changed = false;
        }
        if (sent!=mode || sentOrientation!=orientation || sentDirection!=direction ||
            mode!=DriveMode.Waiting && now>=heartbeat || sentTorque!=torqueMilli && now>=nextReading)
        {
            // This live pose is deliberately transient. A player entering
            // tracking range also receives it while a branch is held open.
            byte sign = (byte)(direction>0 ? 1 : 0);
            server.Network.BroadcastBlockEntityPacket(Pos,StatePacket,Frame.Belt
                ? new byte[]{2,(byte)mode,sign,orientation}
                : new byte[]{3,(byte)mode,sign,orientation,torqueMilli});
            sentTorque = torqueMilli;
            nextReading = now+250;
            sentOrientation = orientation;
            sent = mode;
            sentDirection = direction;
            heartbeat = now+1000;
        }
    }

    private void Solve(long now, float seconds)
    {
        void Idle(DriveMode state)
        {
            Detach();
            mode = state;
            orientation = 0;
            nextAttempt = now+500;
        }
        var tail = Pos.AddCopy(Frame.Second);
        if (!setting.Writable || !friction.Writable || !(seconds is >0 and <=.25f) ||
            Api.World.BlockAccessor.GetChunkAtBlockPos(tail)==null ||
            !SteamWorkshopSystem.SameClaim(Api.World,Pos,tail))
        { Idle(DriveMode.Waiting); return; }

        Port left = Find(false), right = Find(true);
        if (left.Ambiguous || right.Ambiguous) { Idle(DriveMode.Ambiguous); return; }
        if (left.Node==null || right.Node==null) { Idle(DriveMode.Waiting); return; }
        bool checkAxle = now>=nextAxleCheck;
        if (checkAxle) nextAxleCheck = now+500;
        var a = left.Discover(this,checkAxle);
        var b = right.Discover(this,checkAxle);
        if (a is not { Valid:true, fullyLoaded:true } || b is not { Valid:true, fullyLoaded:true } ||
            a.DirectionHasReversed || b.DirectionHasReversed)
        { Idle(DriveMode.Waiting); return; }
        if (ReferenceEquals(a,b)) { Idle(DriveMode.Bypassed); return; }
        float ra = left.Ratio(Frame.Front.Opposite), rb = right.Ratio(Frame.Front.Opposite);
        float input = a.Speed*ra, output = b.Speed*rb;
        if (ra==0 || rb==0 || !float.IsFinite(input) || !float.IsFinite(output))
        { Idle(DriveMode.Waiting); return; }
        if (!ReferenceEquals(first.Network,a) || !ReferenceEquals(second.Network,b)) Detach();
        if (!first.Attach(a) || !second.Attach(b)) { Idle(DriveMode.Waiting); return; }

        // Send the two shaft signs in the same model frame as the solver.
        // Network speeds on the client are magnitudes, even on a reversed line.
        orientation = (byte)((ra<0 ? 1 : 0) | (rb<0 ? 2 : 0));
        if (Math.Abs(input)>.003f) direction = Math.Sign(input);
        // A piston can rock a fraction of a turn backwards under pressure.
        // Limiting the roller to the tiny momentum of that recoil prevents
        // it from ever overcoming the sustained pressure. Request the
        // at-rest force on both drums, still braking the recoil first.
        bool recoil = !Frame.Belt && input*output<0 && Math.Abs(output)<.003f;
        var torque = TimberDriveMath.Transfer(a.Speed,recoil ? 0 : b.Speed,ra,rb,a.nodes.Count,b.nodes.Count,
            Frame.Belt ? friction.Level : null,setting.Limit);
        var previous = mode;
        if (Frame.Belt) mode = DriveMode.Contact;
        else
        {
            contact.Advance(input,output,seconds,b.AngleRad*(double)rb);
            // A loaded piston can pause or rock as the line feeds its outlets.
            // Check the hydraulic step only when we would otherwise release.
            if (previous is DriveMode.Contact or DriveMode.Pickup && contact.Mode==DriveMode.Overload &&
                Math.Abs(input)>.003f && OutletFlowing(b))
                contact.ResolveLoad(true);
            if (contact.CheckLoad)
            {
                // A trapped piston can kick back. Predict the available
                // start torque at rest, independent of that recoil.
                float available = TimberDriveMath.Transfer(a.Speed,0,ra,rb,a.nodes.Count,b.nodes.Count,null,setting.Limit).Second;
                contact.ResolveLoad(CanStart(b,available,Math.Sign(input)*Math.Sign(rb),second));
            }
            mode = contact.Mode;
            if (mode!=DriveMode.Contact)
                torque = Math.Abs(input)>.003f ? torque.WithGrip(contact.Engagement) : default;
            // Undo network gearing to show torque at the roller itself.
            torqueMilli = (byte)Math.Clamp(MathF.Round(Math.Abs(torque.Second/rb)*1000),0,250);
        }
        first.SetTransfer(torque.First);
        second.SetTransfer(torque.Second);
        changed |= mode!=previous || torque!=default;
    }

    private static bool OutletFlowing(MechanicalNetwork branch)
    {
        foreach (var node in branch.nodes.Values)
            if (node is BEBehaviorMPLateralCrank crank)
                foreach (var device in crank.AttachedDevices)
                    if (device is BlockEntityReciprocatingPump { OutletFlowing:true }) return true;
        return false;
    }

    // Replace our last sampled contribution with the projected start torque.
    // Calling GetTorque again could run a motor or discharge a flywheel twice.
    internal static bool CanStart(MechanicalNetwork branch,float transfer,int sign,MechanicalLoadTerminal? terminal = null)
    {
        double net = branch.NetworkTorque - (terminal?.SampledTorque ?? 0) + transfer;
        double resistance = branch.NetworkResistance - (terminal?.SampledBrake ?? 0);
        foreach (var node in branch.nodes.Values)
        {
            if (node is not BEBehaviorMPLateralCrank crank) continue;
            foreach (var device in crank.AttachedDevices)
            {
                double ratio = crank.DeviceTravel(device,1);
                double angle = crank.DeviceAngle(device);
                // Project a short stroke. Trapped water may have pushed
                // the crank back off compression while the clutch was open.
                double travel = Math.Clamp(ratio*sign*.08,-.12,.12);
                net += ratio*(device is BlockEntityReciprocatingPump pump
                    ? pump.SampleStartTorque(angle,travel)
                    : device.SampleReciprocatingTorque(angle,travel,.2));
                // Include any increase from rest for directional loads such
                // as a bellows on its compression stroke.
                double extra = device.SampleReciprocatingLoad(angle,travel,.2) -
                    device.SampleReciprocatingLoad(angle,0,.2);
                resistance += Math.Abs(ratio)*Math.Max(0,extra);
            }
        }
        return double.IsFinite(net) && double.IsFinite(resistance) &&
            sign*net>resistance+1e-6;
    }

    public override void OnReceivedServerPacket(int packetid,byte[] data)
    {
        base.OnReceivedServerPacket(packetid,data);
        if (Api.Side!=EnumAppSide.Client || packetid!=StatePacket ||
            data is not ([2, <=(byte)DriveMode.Pickup, <=1, <=3] or
                         [3, <=(byte)DriveMode.Pickup, <=1, <=3, <=250])) return;
        torqueMilli = data.Length==5 ? data[4] : (byte)0;
        orientation = data[3];
        mode = (DriveMode)data[1];
        direction = data[2]==1 ? 1 : -1;
        expires = Api.World.ElapsedMilliseconds+2500;
    }

    internal void Adjust(IPlayer player)
    {
        if (Api.Side!=EnumAppSide.Server || !setting.Writable || !friction.Writable) return;
        if (Frame.Belt) friction.Cycle(player.Entity.Controls.ShiftKey);
        else setting.Cycle(player.Entity.Controls.ShiftKey);
        Blockentity.MarkDirty(false);
        Refresh();
    }

    public override void GetBlockInfo(IPlayer player,StringBuilder sb)
    {
        if (!setting.Writable) { sb.AppendLine(Lang.Get("gearwright:roller-readonly")); return; }
        if (!friction.Writable) { sb.AppendLine(Lang.Get("gearwright:belt-readonly")); return; }
        if (Frame.Belt)
            sb.AppendLine(Lang.Get("gearwright:belt-friction-"+(int)friction.Level));
        else
        {
            sb.AppendLine(Lang.Get("gearwright:overrunning-input-face",Lang.Get("game:facing-"+Frame.Front.Code)));
            sb.AppendLine(Lang.Get("gearwright:roller-grip",setting.Percent));
            sb.AppendLine(Lang.Get("gearwright:roller-torque",
                VisibleMode==DriveMode.Waiting ? 0 : torqueMilli/1000f,setting.Limit));
        }
        string status = VisibleMode switch {
            DriveMode.Contact when Frame.Belt => "belt-connected",
            DriveMode.Contact when torqueMilli>=MathF.Round(setting.Limit*1000) => "roller-limit",
            DriveMode.Contact => "roller-contact",
            DriveMode.Reserve => "roller-reserve",
            DriveMode.Overload => "roller-overload",
            DriveMode.Testing => "roller-testing",
            DriveMode.Pickup => "roller-pickup",
            DriveMode.Ambiguous => "belt-ambiguous",
            DriveMode.Bypassed => "controlled-clutch-bypassed",
            _ => "timber-waiting"
        };
        sb.AppendLine(Lang.Get("gearwright:"+status));
        sb.AppendLine(Lang.Get("gearwright:timber-speeds",Find(false).Rpm,Find(true).Rpm));
    }

    public override void FromTreeAttributes(ITreeAttribute tree,IWorldAccessor world)
    {
        base.FromTreeAttributes(tree,world);
        setting.Read(tree);
        friction.Read(tree);
        if (!setting.Writable) world.Logger.Error("[Gearwright] Unrecognized or damaged roller setting at {0}. Drive disabled, original data retained.",Pos);
        if (!friction.Writable) world.Logger.Error("[Gearwright] Unrecognized or damaged belt friction at {0}. Drive disabled, original data retained.",Pos);
    }

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        base.ToTreeAttributes(tree);
        if (!Frame.Belt || setting.Present) setting.Write(tree);
        if (Frame.Belt || friction.Present) friction.Write(tree);
    }

    public override bool OnTesselation(ITerrainMeshPool pool, ITesselatorAPI tess) => true;

    private void Detach()
    {
        first.LeaveNetwork();
        second.LeaveNetwork();
        changed = false;
        contact = default;
        torqueMilli = 0;
    }

    private void Stop()
    {
        Detach();
        if (listener!=0) Blockentity.UnregisterGameTickListener(listener);
        listener = 0;
        renderer?.Dispose();
        renderer = null;
        bearings?.Dispose();
        bearings = null;
    }

    public override void OnBlockUnloaded() { Stop(); base.OnBlockUnloaded(); }
    public override void OnBlockRemoved()
    {
        Stop();
        base.OnBlockRemoved();
        MachineChunkRedraw.AfterRemoval(Api,Pos);
    }

    private sealed class DriveRenderer : ShaftRigRenderer
    {
        private readonly TimberDrive drive;
        private readonly WorldspikeDrivePose left = new(), right = new();
        private double a,b;
        private RollerMotion roller;

        internal DriveRenderer(TimberDrive drive, ICoreClientAPI client)
            : base(drive.Blockentity,client,drive.Frame.Model,-90*drive.Frame.Front.Index) => this.drive=drive;

        protected override double Sample(float dt)
        {
            double previousA = a, previousB = b;
            var axis = drive.Frame.Front.Opposite;
            var mode = drive.VisibleMode;
            bool known = mode is DriveMode.Contact or DriveMode.Overload or DriveMode.Reserve
                or DriveMode.Testing or DriveMode.Pickup;
            int Sign(int bit) => !known ? 0 : (drive.orientation & bit)!=0 ? -1 : 1;
            a = left.Read(drive.clientA.Node,axis,Sign(1));
            b = right.Read(drive.clientB.Node,axis,Sign(2));
            // Equal pulleys. Two shaft turns carry a splice once around the loop.
            if (drive.Frame.Belt) return (a+b)/(4*Math.Tau);
            roller.Advance(mode,drive.direction,a-previousA,b-previousB,dt);
            return 0;
        }

        protected override void Adjust(string name,ElementPose node)
        {
            switch (name)
            {
                case "front": node.degZ = (float)(a%Math.Tau*180/Math.PI); break;
                case "rear": node.degZ = (float)(b%Math.Tau*180/Math.PI); break;
                case "carrier":
                    node.degY = roller.Yaw;
                    node.translateY = 13.72f*.46f*MathF.Tan(Math.Abs(roller.Yaw)*MathF.PI/180)/16;
                    break;
                case "carrier-roll": node.degZ = (float)(roller.Angle*180/Math.PI); break;
            }
        }
    }
}
