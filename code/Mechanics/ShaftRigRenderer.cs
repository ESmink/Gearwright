using System;
using Gearwright.Rendering;
using Gearwright.Steam;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Gearwright.Mechanics;

// The neighbouring shaft supplies the angles. Only the small selector and trip
// movements need an independent pose on top of the authored mechanical clip.
internal abstract class ShaftRigRenderer : BlockEntityRenderer
{
    private readonly BlockEntity owner;
    private readonly ICoreClientAPI client;
    private readonly string model;
    private readonly float yaw;
    private readonly Action<string,ElementPose> adjust;
    private AnimationUtil? rig;
    private SteamCrankPose? pose;

    protected ShaftRigRenderer(BlockEntity owner, ICoreClientAPI client, string model, float yaw) : base(owner,client)
    {
        this.owner = owner;
        this.client = client;
        this.model = model;
        this.yaw = yaw;
        adjust = Adjust;
    }

    public override double RenderOrder => .06;
    public override int RenderRange => 48;
    protected abstract double Sample(float dt);
    protected abstract void Adjust(string name, ElementPose node);

    protected override void RenderFrame(float dt, EnumRenderStage stage)
    {
        if (rig == null)
        {
            var shape = Shape.TryGet(client, "gearwright:shapes/"+model+".json").Clone();
            var frames = SteamCrankPose.Prepare(shape);
            rig = new AnimationUtil(client,owner.Pos.ToVec3d());
            rig.InitializeShapeAndAnimator("gearwright-shaft-"+Guid.NewGuid().ToString("N"),shape,
                client.Tesselator.GetTextureSource(owner.Block),new Vec3f(),out _);
            rig.renderer.rotationDeg = new Vec3f(0,yaw,0);
            rig.animator.CalculateMatrices = false;
            pose = new SteamCrankPose(shape,frames);
            rig.StartAnimation(new AnimationMetaData { Code="run", Animation="run", AnimationSpeed=0,
                EaseInSpeed=10000, EaseOutSpeed=10000, BlendMode=EnumAnimationBlendMode.Average }.Init());
            rig.OnRenderFrame(0,EnumRenderStage.Opaque);
            // Plain AnimationUtil registers the mesh before the clip starts.
            // It leaves visibility to us, including for a stationary shaft.
            rig.renderer.ShouldRender = true;
        }
        pose!.Apply(Sample(dt),rig.animator.TransformationMatrices,rig.animator.TransformationMatricesDefaultPose,
            adjust:adjust);
    }

    protected override void DisposeResources()
    {
        if (rig == null) return;
        rig.renderer.ShouldRender = false;
        rig.Dispose();
    }
}
