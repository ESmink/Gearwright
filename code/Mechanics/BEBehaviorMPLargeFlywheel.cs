using System;
using System.Text;
using Gearwright.Audio;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace Gearwright.Mechanics;

internal sealed class FlywheelAlarm() : ShaftSpeedSetting(FlywheelAlarm.Key)
{
    internal const string Key = "gearwrightFlywheelAlarm";
    internal const double ContactAngle = Math.Tau*3/64;
    private double? previous;
    private long nextStrike;
    protected override void Reset() => previous = null;
    internal bool Engaged(float rpm) => Writable && rpm>0 && rpm<Threshold;

    // One lug trips the hammer just after top dead centre in either direction.
    // Require real travel through the release point. A parked shaft or a
    // reconnect at a different phase must never trigger the bell.
    internal bool Strike(double angle, float rpm, long now)
    {
        if (!Engaged(rpm) || !double.IsFinite(angle)) { previous=null; return false; }
        var last = previous;
        previous = angle;
        if (!last.HasValue || now<nextStrike) return false;
        double travel = Math.IEEERemainder(angle-last.Value,Math.Tau);
        if (Math.Abs(travel) is < .000001 or > .6) return false;
        double before = Math.IEEERemainder(last.Value*Math.Sign(travel)-ContactAngle, Math.Tau);
        if (before>=0 || before+Math.Abs(travel)<0) return false;
        nextStrike = now+1500;
        return true;
    }
}

public sealed class BEBehaviorMPLargeFlywheel : BEBehaviorMPSmallFlywheel
{
    private readonly FlywheelAlarm alarm = new();
    private WheelRenderer? renderer;

    public BEBehaviorMPLargeFlywheel(BlockEntity entity) : base(entity) { }
    protected override float Inertia => FlywheelMath.LargeInertia;
    protected override int Spokes => 6;
    protected override CompositeShape GetShape() => null!;
    public override bool OnTesselation(ITerrainMeshPool pool, ITesselatorAPI tess) => true;
    private float Rpm => Network is { Valid:true } net && float.IsFinite(net.Speed) && float.IsFinite(GearedRatio)
        ? Math.Abs(net.Speed*GearedRatio)*300f/MathF.Tau : 0;

    public override void Initialize(ICoreAPI api, JsonObject properties)
    {
        base.Initialize(api,properties);
        if (api is ICoreClientAPI client)
        {
            renderer = new WheelRenderer(this,client,(BlockLargeFlywheel)Blockentity.Block);
            client.Event.RegisterRenderer(renderer,EnumRenderStage.Opaque,"gearwright-large-flywheel");
        }
    }

    internal void Adjust(IPlayer player)
    {
        if (Api.Side!=EnumAppSide.Server || !CanWriteState || !alarm.Writable) return;
        alarm.Cycle(player.Entity.Controls.ShiftKey);
        Blockentity.MarkDirty(false);
    }

    public override void GetBlockInfo(IPlayer player, StringBuilder sb)
    {
        base.GetBlockInfo(player,sb);
        if (!alarm.Writable) sb.AppendLine(Lang.Get("gearwright:flywheel-bell-readonly"));
        else sb.AppendLine(Lang.Get(alarm.Threshold==0 ? "gearwright:flywheel-bell-off" :
            "gearwright:flywheel-bell-on",alarm.Threshold,Rpm));
    }

    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world)
    {
        base.FromTreeAttributes(tree,world);
        alarm.Read(tree);
        if (!alarm.Writable)
            world.Logger.Error("[Gearwright] Unrecognized or damaged bell setting at {0}. The alarm is disabled and its data is read-only.",Position);
    }

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        base.ToTreeAttributes(tree);
        alarm.Write(tree);
    }

    private void Stop()
    {
        renderer?.Dispose();
        renderer = null;
    }

    public override void OnBlockUnloaded() { Stop(); base.OnBlockUnloaded(); }
    public override void OnBlockRemoved() { Stop(); base.OnBlockRemoved(); }

    private sealed class WheelRenderer : ShaftRigRenderer
    {
        private readonly BEBehaviorMPLargeFlywheel wheel;
        private readonly ICoreClientAPI client;
        private readonly Vec3d bellPosition;
        private ILoadedSound? sound;
        private object? lastNetwork;
        private bool ringing;
        private double turns;
        public override int RenderRange => (int)MachineSoundPolicy.FlywheelBellRange+2;

        internal WheelRenderer(BEBehaviorMPLargeFlywheel wheel, ICoreClientAPI client, BlockLargeFlywheel block)
            : base(wheel.Blockentity,client,block.Model,block.AlongX ? 90 : 0)
        {
            this.wheel = wheel;
            this.client = client;
            bellPosition = wheel.Position.ToVec3d().Add(.5,.5,.5).Add(
                (block.AlongX ? -6.05 : 17.5)/16, 12.0/16, (block.AlongX ? -17.5 : -6.05)/16);
        }

        protected override double Sample(float dt)
        {
            float angle = wheel.Network is { Valid:true } ? wheel.AngleRad : float.NaN;
            if (float.IsFinite(angle)) turns = -angle/Math.Tau;
            float rpm = wheel.CanWriteState && float.IsFinite(angle) ? wheel.Rpm : 0;
            ringing = wheel.alarm.Engaged(rpm);
            // Both the rocker and its sound follow this client's interpolated
            // shaft. An independent server sound packet can arrive mid-lift.
            if (!ReferenceEquals(lastNetwork,wheel.Network) || dt is <0 or >.25f)
                wheel.alarm.Strike(0,0,0);
            lastNetwork = wheel.Network;
            bool hit = wheel.alarm.Strike(turns*Math.Tau,rpm,client.World.ElapsedMilliseconds);
            if (hit || sound!=null) PlayBell(hit);
            return turns;
        }

        private void PlayBell(bool hit)
        {
            var listener = client.World.Player?.Entity;
            float gain = listener!=null && listener.Pos.Dimension==wheel.Position.dimension
                ? MachineSoundPolicy.BellGain(Math.Sqrt(listener.CameraPos.SquareDistanceTo(bellPosition))) : 0;
            if (gain<=0 || (!hit && sound?.IsPlaying!=true))
            {
                ReleaseBell();
                return;
            }
            if (hit)
            {
                ReleaseBell();
                sound = client.World.LoadSound(new SoundParams {
                    Location = new("gearwright:sounds/warning/flywheel-bell.ogg"),
                    Position = bellPosition.ToVec3f(), RelativePosition = false,
                    ShouldLoop = false, DisposeOnFinish = false, Volume = gain,
                    Range = MachineSoundPolicy.FlywheelBellRange,
                    ReferenceDistance = MachineSoundPolicy.FlywheelBellRange-.1f,
                    SoundType = EnumSoundType.Sound
                });
                sound?.Start();
            }
            else sound?.SetVolume(gain);
        }

        private void ReleaseBell()
        {
            sound?.Stop();
            sound?.Dispose();
            sound = null;
        }

        protected override void DisposeResources()
        {
            ReleaseBell();
            base.DisposeResources();
        }

        protected override void Adjust(string name, ElementPose node)
        {
            if (name=="rotor-dog") node.translateY = ringing ? 0 : 2.06f/16;
            if (name=="alarm-rocker" && !ringing) node.degZ = 0;
            if (name=="alarm-selector") node.translateX = (wheel.alarm.Threshold/6-2)*1.14f/16;
        }
    }
}
