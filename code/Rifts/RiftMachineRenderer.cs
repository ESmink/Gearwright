using System;
using Gearwright.Rendering;
using Gearwright.Steam;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Gearwright.Rifts;

internal sealed class RiftMachineRenderer : BlockEntityRenderer
{
    private readonly RiftMachine machine;
    private readonly ICoreClientAPI client;

    internal RiftMachineRenderer(RiftMachine machine, ICoreClientAPI client)
        : base(machine, client, EnumRenderStage.Opaque, EnumRenderStage.AfterBlit)
    {
        this.machine = machine;
        this.client = client;
    }

    private AnimationUtil? rig;
    private SteamCrankPose? pose;
    private MeshRef? aperture;
    private readonly Matrixf view = new();
    private double turns;
    private long nextSteam;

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
        pose = new SteamCrankPose(shape, frames);
        rig.StartAnimation(new AnimationMetaData { Code = "run", Animation = "run", AnimationSpeed = 0,
            EaseInSpeed = 10000, EaseOutSpeed = 10000, BlendMode = EnumAnimationBlendMode.Average }.Init());
        rig.OnRenderFrame(0, EnumRenderStage.Opaque);
    }

    protected override void RenderFrame(float dt, EnumRenderStage stage)
    {
        if (stage == EnumRenderStage.AfterBlit)
        {
            if (machine.State.Turns > 0) RenderRift();
            return;
        }
        if (machine.State.Broken || !machine.Generator && !machine.Running)
        {
            if (rig != null) rig.renderer.ShouldRender = false;
            return;
        }
        if (rig == null) CreateRig();
        rig!.renderer.ShouldRender = true;
        turns = (turns + machine.Rpm * dt / (machine.Generator ? -240 : 60)) % 1;
        pose!.Apply(turns, rig.animator.TransformationMatrices, rig.animator.TransformationMatricesDefaultPose);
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

    private void RenderRift()
    {
        // Use the game's live color and depth targets at the same stage as natural rifts.
        // Keep the quad on the ring plane so it narrows when viewed from the side.
        var render = client.Render;
        var center = machine.Aperture;
        var player = client.World.Player.Entity.Pos;
        float x = (float)(center.X-player.X), y = (float)(center.Y-player.Y), z = (float)(center.Z-player.Z);
        if (x*x+y*y+z*z > RenderRange*RenderRange || render.FrameBuffers.Count == 0) return;
        var shader = client.Shader.GetProgramByName("rift");
        if (shader == null || shader.Disposed) return;
        var frame = render.FrameBuffers[(int)EnumFrameBuffer.Primary];
        aperture ??= render.UploadMesh(QuadMeshUtil.GetQuad());
        var previous = render.CurrentActiveShader;
        previous?.Stop();
        shader.Use();
        render.GLDepthMask(false);
        render.GlDisableCullFace();
        try
        {
            float clock = (float)(client.World.ElapsedMilliseconds / 1000d % (Math.Tau * 100));
            float danger = (float)(machine.State.Shortage / RiftState.GraceSeconds);
            float radius = (float)Math.Sqrt(machine.State.Fraction) * (.52f + danger * .035f * MathF.Sin(clock * 10));
            view.Identity().Translate(x,y,z).RotateY(-machine.Front.Index * GameMath.PIHALF)
                .Scale(radius,radius,radius).ReverseMul(render.CameraMatrixOriginf);
            shader.UniformMatrix("projectionMatrix", render.CurrentProjectionMatrix);
            shader.UniformMatrix("modelViewMatrix", view.Values);
            shader.Uniform("worldPos", new Vec4f(x,y,z,0));
            shader.Uniform("rgbaFogIn", render.FogColor);
            shader.Uniform("fogMinIn", render.FogMin);
            shader.Uniform("fogDensityIn", render.FogDensity);
            shader.Uniform("rgbaAmbientIn", render.AmbientColor);
            shader.Uniform("rgbaLightIn", new Vec4f(1,1,1,1));
            shader.Uniform("counter", clock);
            shader.Uniform("counterSmooth", clock);
            shader.Uniform("riftIndex", (machine.Pos.X ^ machine.Pos.Z) & 63);
            shader.Uniform("invFrameSize", 1f / render.FrameWidth, 1f / render.FrameHeight);
            shader.BindTexture2D("primaryFb", frame.ColorTextureIds[0], 0);
            shader.BindTexture2D("depthTex", frame.DepthTextureId, 1);
            render.RenderMesh(aperture);
        }
        finally
        {
            render.GlEnableCullFace();
            render.GLDepthMask(true);
            shader.Stop();
            previous?.Use();
        }
    }

    protected override void DisposeResources()
    {
        aperture?.Dispose();
        if (rig == null) return;
        rig.renderer.ShouldRender = false;
        rig.Dispose();
    }
}
