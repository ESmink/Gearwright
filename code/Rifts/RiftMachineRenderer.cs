using System;
using Gearwright.Audio;
using Gearwright.Cartography;
using Gearwright.Rendering;
using Gearwright.Steam;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace Gearwright.Rifts;

internal sealed class RiftMachineRenderer : BlockEntityRenderer
{
    private readonly RiftMachine machine;
    private readonly ICoreClientAPI client;
    private readonly LocalMachineLoop drive;

    internal RiftMachineRenderer(RiftMachine machine, ICoreClientAPI client)
        : base(machine, client, EnumRenderStage.Opaque, EnumRenderStage.AfterBlit)
    {
        this.machine = machine;
        this.client = client;
        drive = new(client, machine.Pos.UpCopy(), machine.Generator ? "transmission-bearing" : "steam-drive");
    }

    private AnimationUtil? rig;
    private SteamCrankPose? pose;
    private MeshRef? aperture;
    private readonly Matrixf view = new();
    private readonly WorldspikeDrivePose shaftPhase = new();
    private BEBehaviorMPBase? shaft;
    private double turns;
    private long nextSteam, nextShaftLookup;

    internal const string GaugeJoint = "dial-spindle";

    // The enamel scale has seven ticks at 20 RPM intervals, 21 degrees apart.
    internal static float NeedleTravel(float rpm) => float.IsFinite(rpm)
        ? Math.Clamp(Math.Abs(rpm) / RiftState.BreachRpm, 0, 1) * 126f : 0;

    internal double RingTurns(float dt)
    {
        if (machine.Creative) return 0;
        long now = client.World.ElapsedMilliseconds;
        if (now >= nextShaftLookup)
        {
            shaft = machine.Shaft();
            nextShaftLookup = now + 250;
        }
        // Keep whole axle revolutions across the wrap of the native angle.
        // Two external meshes preserve direction, with a 4:1 reduction.
        if (shaft?.Network is { Valid: true } && shaft.AxisSign is { Length: 3 })
            return shaftPhase.Read(shaft, machine.Front.Opposite) / (4 * Math.Tau);
        shaftPhase.Read(null, machine.Front.Opposite);
        return (turns + machine.Rpm * dt / 240) % 1;
    }

    public override double RenderOrder => .06;
    public override int RenderRange => 48;

    private void CreateRig()
    {
        string name = machine.Generator ? "generator" : "running";
        var shape = Shape.TryGet(client, $"gearwright:shapes/block/rift/{name}.json").Clone();
        var frames = SteamCrankPose.Prepare(shape);
        rig = new AnimationUtil(client, machine.Pos.ToVec3d());
        rig.InitializeShapeAndAnimator("gearwright-rift-" + Guid.NewGuid().ToString("N"), shape,
            client.Tesselator.GetTextureSource(machine.Block), new Vec3f(), out _);
        rig.renderer.rotationDeg = new Vec3f(0, -machine.Front.Index * 90, 0);
        rig.animator.CalculateMatrices = false;
        pose = new SteamCrankPose(shape, frames, machine.Generator ? GaugeJoint : null);
        rig.StartAnimation(new AnimationMetaData { Code = "run", Animation = "run", AnimationSpeed = 0,
            EaseInSpeed = 10000, EaseOutSpeed = 10000, BlendMode = EnumAnimationBlendMode.Average }.Init());
        rig.OnRenderFrame(0, EnumRenderStage.Opaque);
    }

    protected override void RenderFrame(float dt, EnumRenderStage stage)
    {
        if (machine.Generator && !machine.State.Broken && machine.Opening > 0) RenderRift(stage);
        if (stage == EnumRenderStage.AfterBlit) return;
        drive.Update(dt, machine.Running && !machine.State.Broken ?
            Math.Clamp(Math.Abs(machine.Rpm) / 60, .4f, 1) : 0);
        if (machine.State.Broken || !machine.Generator && !machine.Running)
        {
            if (rig != null) rig.renderer.ShouldRender = false;
            return;
        }
        if (rig == null) CreateRig();
        rig!.renderer.ShouldRender = true;
        turns = machine.Generator ? RingTurns(dt) : (turns + machine.Rpm * dt / 60) % 1;
        pose!.Apply(turns, rig.animator.TransformationMatrices, rig.animator.TransformationMatricesDefaultPose,
            machine.Generator ? NeedleTravel(machine.Rpm) : 0);
        if (!machine.Generator && client.World.ElapsedMilliseconds >= nextSteam)
        {
            nextSteam = client.World.ElapsedMilliseconds + 85;
            Vent(turns * Math.Tau - machine.Front.Index * Math.PI / 2);
        }
    }

    private void Vent(double yaw)
    {
        float sin = (float)Math.Sin(yaw), cos = (float)Math.Cos(yaw);
        for (int s = -1; s <= 1; s += 2)
        {
            var at = machine.Pos.ToVec3d().Add(.5+s*(4.47*cos+2.16*sin)/16, 19.95/16, .5+s*(2.16*cos-4.47*sin)/16);
            var particles = new SimpleParticleProperties(1, 2, ColorUtil.ToRgba(126,218,233,233), at, at,
                new Vec3f(s*sin-.04f,.05f,s*cos-.04f), new Vec3f(s*sin+.04f,.14f,s*cos+.04f),
                .56f, -.07f, .06f, .12f, EnumParticleModel.Quad)
            {
                OpacityEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, -225),
                SizeEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, .17f)
            };
            client.World.SpawnParticles(particles);
        }
    }

    internal void RenderRift(EnumRenderStage stage)
    {
        var render = client.Render;
        const int primary = (int)EnumFrameBuffer.Primary;
        var frames = render.FrameBuffers;
        var frame = frames.Count > primary ? frames[primary] : null;
        bool scene = frame is { ColorTextureIds: [> 0, ..], DepthTextureId: > 0 };
        // Without scene textures, keep the same silhouette in the world pass
        // so opaque blocks can still obscure the opening.
        if (scene != (stage == EnumRenderStage.AfterBlit) || render.FrameWidth <= 0 || render.FrameHeight <= 0) return;
        var center = machine.Aperture;
        // Match AnimatableRenderer even when the camera moves independently of the player.
        var camera = client.World.Player.Entity.CameraPos;
        float x = (float)(center.X-camera.X), y = (float)(center.Y-camera.Y), z = (float)(center.Z-camera.Z);
        if (x*x+y*y+z*z > RenderRange*RenderRange) return;
        var shader = client.Shader.GetProgramByName(RiftWorkshopSystem.WindowShader);
        bool native = shader == null || shader.Disposed || shader.LoadError;
        if (native && scene) shader = client.Shader.GetProgramByName("rift");
        if (shader == null || shader.Disposed || shader.LoadError) return;
        aperture ??= render.UploadMesh(QuadMeshUtil.GetQuad());
        var previous = render.CurrentActiveShader;
        previous?.Stop();
        shader.Use();
        render.GLDepthMask(false);
        // AfterBlit already has culling off and standard blending on for the HUD.
        if (!scene)
        {
            render.GlDisableCullFace();
            render.GlToggleBlend(true, EnumBlendMode.Standard);
        }
        try
        {
            float clock = (float)(client.World.ElapsedMilliseconds / 1000d % (Math.Tau * 100));
            float danger = (float)(machine.State.Shortage / RiftState.GraceSeconds);
            float radius = (float)Math.Sqrt(machine.Opening) * (.555f + danger * .012f * MathF.Sin(clock * 10));
            view.Identity().Translate(x,y,z).RotateY(-machine.Front.Index * GameMath.PIHALF)
                .Scale(radius,radius,radius).ReverseMul(render.CameraMatrixOriginf);
            shader.UniformMatrix("projectionMatrix", render.CurrentProjectionMatrix);
            shader.UniformMatrix("modelViewMatrix", view.Values);
            if (native)
            {
                shader.Uniform("worldPos", new Vec4f(x,y,z,0));
                shader.Uniform("rgbaFogIn", render.FogColor);
                shader.Uniform("fogMinIn", render.FogMin);
                shader.Uniform("fogDensityIn", render.FogDensity);
                shader.Uniform("rgbaAmbientIn", render.AmbientColor);
                shader.Uniform("rgbaLightIn", new Vec4f(1,1,1,1));
                shader.Uniform("counterSmooth", clock);
                shader.Uniform("riftIndex", (machine.Pos.X ^ machine.Pos.Z) & 63);
            }
            else
            {
                shader.Uniform("hasScene", scene ? 1 : 0);
                shader.Uniform("creative", machine.Creative ? 1 : 0);
            }
            shader.Uniform("counter", clock);
            shader.Uniform("invFrameSize", 1f / render.FrameWidth, 1f / render.FrameHeight);
            if (scene)
            {
                // Leave texture unit zero active for subsequent GUI drawing.
                shader.BindTexture2D("depthTex", frame!.DepthTextureId, 1);
                shader.BindTexture2D("primaryFb", frame.ColorTextureIds[0], 0);
            }
            render.RenderMesh(aperture);
        }
        finally
        {
            if (!scene)
            {
                render.GlToggleBlend(false, EnumBlendMode.Standard);
                render.GlEnableCullFace();
            }
            render.GLDepthMask(true);
            shader.Stop();
            previous?.Use();
        }
    }

    protected override void DisposeResources()
    {
        drive.Dispose();
        aperture?.Dispose();
        if (rig == null) return;
        rig.renderer.ShouldRender = false;
        rig.Dispose();
    }
}
