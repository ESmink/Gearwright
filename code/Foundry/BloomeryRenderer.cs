using System;
using Gearwright.Audio;
using Gearwright.Rendering;
using Gearwright.Steam;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using static Gearwright.Foundry.OpeningBloomery;

namespace Gearwright.Foundry;

internal sealed class BloomeryRenderer : BlockEntityRenderer
{
    private readonly OpeningBloomery hearth;
    private readonly ICoreClientAPI client;
    private readonly LocalMachineLoop coals;
    private readonly LocalMachineContacts door, rake;
    internal BloomeryRenderer(OpeningBloomery hearth, ICoreClientAPI client) : base(hearth,client)
    {
        this.hearth = hearth;
        this.client = client;
        coals = new(client, hearth.Pos, "hearth");
        door = new(client, hearth.Pos, "bloom-door", MachineSoundKind.Informational,
            MachineSoundPolicy.InformationalVolume);
        rake = new(client, hearth.Pos.AddCopy(hearth.Front), "bloom-rake", MachineSoundKind.Informational,
            MachineSoundPolicy.InformationalVolume);
    }
    private readonly (AnimationUtil Anim, SteamCrankPose Pose)?[] views = new (AnimationUtil, SteamCrankPose)?[2];
    private int visible = -1;
    private double shown = -1, shownRake = -1;
    private Phase previous, previousRake;
    private float doorFraction;
    public override double RenderOrder => .49;
    public override int RenderRange => 48;

    internal static double Frame(Phase state,double elapsed) => state switch
    {
        Phase.Heating => 16*Math.Max(0,1-elapsed/.6),
        Phase.Held => 0,
        Phase.Feed => 16*Math.Min(1,elapsed/.6),
        Phase.Sweep => 16+32*Math.Min(1,elapsed/SweepSeconds),
        Phase.Return => 48-32*Math.Min(1,elapsed/ReturnSeconds),
        _ => 16
    };

    protected override void RenderFrame(float dt,EnumRenderStage stage)
    {
        hearth.SyncHammer();
        int index = hearth.Heat>=650 ? 1 : 0;
        if (visible!=index)
        {
            if (visible>=0 && views[visible] is { } old) old.Anim.renderer.ShouldRender = false;
            views[index] ??= Create(index==1 ? "hot" : "cold");
            views[index]!.Value.Anim.renderer.ShouldRender = true;
            visible = index;
        }
        coals.Update(dt, hearth.Heating ? .85 : 0);
        door.Update(dt);
        rake.Update(dt);
        double before = shown, beforeRake = shownRake;
        shown = Follow(previous,hearth.State,shown,hearth.Elapsed,dt);
        shownRake = Follow(previousRake,hearth.Rake,shownRake,hearth.RakeElapsed,dt);
        if (hearth.Writable && dt is > 0 and <= .25f)
        {
            if (previous==hearth.State && previous is Phase.Heating or Phase.Feed && before < .25 && shown >= .25)
                door.Trigger();
            if (previousRake==hearth.Rake && previousRake is Phase.Sweep or Phase.Return)
            {
                double contact = previousRake == Phase.Sweep ? SweepSeconds * .52 : ReturnSeconds * .55;
                if (beforeRake < contact && shownRake >= contact) rake.Trigger(previousRake == Phase.Sweep ? 1 : .6);
            }
        }
        previous = hearth.State;
        previousRake = hearth.Rake;
        var (anim,pose) = views[index]!.Value;
        bool sweeping = previousRake is Phase.Sweep or Phase.Return;
        double doors = Frame(previous,shown);
        doorFraction = (float)(doors/16);
        double frame = sweeping ? Frame(previousRake,shownRake) : doors;
        pose.Apply(Math.Min(.9999999,frame/48),anim.animator.TransformationMatrices,
            anim.animator.TransformationMatricesDefaultPose,adjust:sweeping ? SetDoors : null);
        if (hearth.Cargo is { } stack) RenderStack(stack,previous,shown,dt);
        if (hearth.Ingot is { } ingot) RenderStack(ingot,previousRake,shownRake,dt);
    }

    private static double Follow(Phase before,Phase current,double shown,double target,float dt) =>
        shown<0 || before!=current || Math.Abs(shown-target)>.35 ? target :
            shown + Math.Clamp(target-shown,-dt*1.2,dt*1.2);

    // The second half of the transfer clip has the doors fully open. Scale
    // only their travel and pinion angle while the rake runs below the fire.
    private void SetDoors(string name,ElementPose pose)
    {
        if (name is "left" or "right") pose.translateX *= doorFraction;
        if (name=="gate-bearing-pinion") pose.degZ *= doorFraction;
    }

    private (AnimationUtil,SteamCrankPose) Create(string name)
    {
        var shape = Shape.TryGet(client,$"gearwright:shapes/block/foundry/bloomery-{name}.json").Clone();
        var frames = SteamCrankPose.Prepare(shape,"transfer");
        var anim = new AnimationUtil(client,hearth.Pos.ToVec3d());
        anim.InitializeShapeAndAnimator("gearwright-bloomery-"+Guid.NewGuid().ToString("N"),shape,
            client.Tesselator.GetTextureSource(hearth.Block),new Vec3f(),out _);
        anim.renderer.rotationDeg = new Vec3f(0,-hearth.Front.Index*90,0);
        anim.animator.CalculateMatrices = false;
        var pose = new SteamCrankPose(shape,frames);
        anim.StartAnimation(new AnimationMetaData { Code="transfer",Animation="transfer",AnimationSpeed=0,
            EaseInSpeed=10000, EaseOutSpeed=10000, BlendMode=EnumAnimationBlendMode.Average }.Init());
        anim.OnRenderFrame(0,EnumRenderStage.Opaque);
        return (anim,pose);
    }

    internal static (float Z,float Y,float Pitch) WorkPosition(Phase phase,double seconds)
    {
        if (phase == Phase.Sweep)
        {
            float t = (float)Math.Clamp(seconds/SweepSeconds,0,1);
            float shift = Math.Max(0,10.93f*t-5.63f);
            return (-8-shift,10,0);
        }
        float u = (float)Math.Clamp((seconds-.6)/(FeedSeconds-.6),0,1);
        float z = 5.79f-13.79f*u*u;
        float tilt = Math.Clamp((z+7)/2.12f,0,1);
        float y = z>=-4.88f ? 11.62f+(z+4.88f)*.46f : 10+1.62f*Math.Clamp(z+8,0,1);
        return (z,y,-MathF.Atan(.46f)*tilt);
    }

    private void RenderStack(ItemStack stack,Phase phase,double seconds,float dt)
    {
        var pos = hearth.Pos;
        var camera = client.World.Player.Entity.CameraPos;
        var (z,y,pitch) = WorkPosition(phase,seconds);
        bool iron = phase==Phase.Sweep;
        float scale = iron ? 1f : .72f;
        var model = new Matrixf().Identity().Translate(pos.X+.5-camera.X,pos.Y-camera.Y,pos.Z+.5-camera.Z)
            .RotateY(-hearth.Front.Index*GameMath.PIHALF).Translate(0,y/16,(z-8)/16)
            .RotateX(pitch).RotateY(iron ? GameMath.PIHALF : 0).Scale(scale,scale,scale).Translate(-.5f,0,-.5f);
        var info = client.Render.GetItemStackRenderInfo(new DummySlot(stack),EnumItemRenderTarget.Ground,dt);
        if (info?.ModelRef == null) return;
        var shader = client.Render.PreparedStandardShader(pos.X,pos.Y,pos.Z,new Vec4f(1,1,1,1));
        try
        {
            shader.ViewMatrix = client.Render.CameraMatrixOriginf;
            shader.ProjectionMatrix = client.Render.CurrentProjectionMatrix;
            shader.ModelMatrix = model.Values;
            float temp = iron ? stack.Collectible.GetTemperature(client.World,stack) : (float)hearth.Heat;
            float glow = Math.Clamp((temp-500)/700,0,1);
            shader.ExtraGlow = (int)(glow*220);
            shader.RgbaGlowIn = new Vec4f(1,.32f*glow,.035f,glow);
            client.Render.RenderMultiTextureMesh(info.ModelRef,"tex");
        }
        finally { shader.Stop(); }
    }

    protected override void DisposeResources()
    {
        coals.Dispose();
        door.Dispose();
        rake.Dispose();
        foreach (var view in views)
            if (view is { } v) { v.Anim.renderer.ShouldRender = false; v.Anim.Dispose(); }
    }
}
