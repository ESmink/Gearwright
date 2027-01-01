using System;
using Gearwright.Audio;
using Gearwright.Rendering;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace Gearwright.Steam;

internal sealed class ProcessVatRenderer : BlockEntityRenderer
{
    private readonly ProcessVat vat;
    private readonly ICoreClientAPI client;
    private (AnimationUtil Animation, SteamCrankPose Pose)? rig;
    private BEBehaviorMPBase? shaft;
    private long nextLookup;
    private double turns;
    private StrokeCrossing stroke;
    private readonly LocalMachineContacts stir;
    internal ProcessVatRenderer(ProcessVat vat, ICoreClientAPI client) : base(vat, client)
    {
        this.vat = vat;
        this.client = client;
        stir = new(client, vat.Pos.UpCopy(), "vat-stir");
    }
    private (AnimationUtil, SteamCrankPose) CreateRig()
    {
        var shape = Shape.TryGet(client, "gearwright:shapes/block/process-vat.json").Clone();
        var frames = SteamCrankPose.Prepare(shape, "stir");
        var animation = new AnimationUtil(client, vat.Pos.ToVec3d());
        animation.InitializeShapeAndAnimator("gearwright-vat-" + Guid.NewGuid().ToString("N"), shape,
            client.Tesselator.GetTextureSource(vat.Block), new Vec3f(), out _);
        animation.renderer.rotationDeg = new Vec3f(0, -vat.Front.Index * 90, 0);
        animation.animator.CalculateMatrices = false;
        var pose = new SteamCrankPose(shape, frames);
        animation.StartAnimation(new AnimationMetaData { Code = "stir", Animation = "stir", AnimationSpeed = 0,
            EaseInSpeed = 10000, EaseOutSpeed = 10000, BlendMode = EnumAnimationBlendMode.Average }.Init());
        animation.OnRenderFrame(0, EnumRenderStage.Opaque);
        animation.renderer.ShouldRender = true;
        return (animation, pose);
    }
    public override double RenderOrder => .49;
    public override int RenderRange => 48;
    protected override void RenderFrame(float dt, EnumRenderStage stage)
    {
        if (client.World.ElapsedMilliseconds >= nextLookup)
        {
            nextLookup = client.World.ElapsedMilliseconds + 300;
            shaft = vat.Shaft();
        }
        stir.Update(dt);
        if (shaft?.Network is { Valid: true } && shaft.AxisSign is { Length: 3 } axis)
        {
            var rear = vat.Front.Opposite.Normali;
            turns = shaft.AngleRad * (axis[0]*rear.X + axis[2]*rear.Z) / Math.Tau;
            if (stroke.Advance(dt, vat.Stirring, turns, 0)) stir.Trigger();
        }
        else stroke = default;
        var (animation, pose) = rig ??= CreateRig();
        pose.Apply(turns, animation.animator.TransformationMatrices, animation.animator.TransformationMatricesDefaultPose);
    }
    protected override void DisposeResources()
    {
        stir.Dispose();
        if (rig is not { } view) return;
        view.Animation.renderer.ShouldRender = false;
        view.Animation.Dispose();
    }
}
