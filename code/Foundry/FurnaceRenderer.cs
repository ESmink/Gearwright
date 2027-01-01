using System;
using Gearwright.Rendering;
using Gearwright.Steam;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Gearwright.Foundry;

internal sealed class FurnaceRenderer : BlockEntityRenderer
{
    private readonly CrucibleFurnace owner;
    private readonly ICoreClientAPI client;
    internal FurnaceRenderer(CrucibleFurnace owner, ICoreClientAPI client) : base(owner,client)
    {
        this.owner=owner;
        this.client=client;
    }
    private sealed record Rig(AnimationUtil Animation, SteamCrankPose Pose)
    {
        public void Show(double frame)
        {
            Pose.Apply(frame,Animation.animator.TransformationMatrices,Animation.animator.TransformationMatricesDefaultPose);
            Animation.renderer.ShouldRender=true;
        }
    }

    private Rig? tower, fire;
    private double angle=-1, flicker;
    public override double RenderOrder => .49;
    public override int RenderRange => 48;

    private Rig Create(string name,string code)
    {
        var shape=Shape.TryGet(client,"gearwright:shapes/block/foundry/"+name+".json").Clone();
        var frames=SteamCrankPose.Prepare(shape,code);
        var anim=new AnimationUtil(client,owner.Pos.ToVec3d());
        anim.InitializeShapeAndAnimator("gearwright-crucible-"+Guid.NewGuid().ToString("N"),shape,
            client.Tesselator.GetTextureSource(owner.Block),new Vec3f(),out _);
        anim.renderer.rotationDeg=new Vec3f(0,-owner.Front.Index*90,0);
        anim.animator.CalculateMatrices=false;
        var rig=new Rig(anim,new SteamCrankPose(shape,frames));
        anim.StartAnimation(new AnimationMetaData { Code=code,Animation=code,AnimationSpeed=0,
            EaseInSpeed=10000,EaseOutSpeed=10000,BlendMode=EnumAnimationBlendMode.Average }.Init());
        anim.OnRenderFrame(0,EnumRenderStage.Opaque);
        return rig;
    }

    protected override void RenderFrame(float dt,EnumRenderStage stage)
    {
        tower ??= Create("tower","tap");
        double target=owner.Open ? .999999 : 0;
        double step=Math.Clamp(dt,0,.2f)/.65;
        angle=angle<0 ? target : angle+Math.Clamp(target-angle,-step,step);
        tower.Show(angle);
        if (owner.Burning)
        {
            fire ??= Create("fire","fire");
            flicker=(flicker+step*.36)%1;
            fire.Show(flicker);
        }
        else if (fire!=null) fire.Animation.renderer.ShouldRender=false;
    }

    protected override void DisposeResources()
    {
        tower?.Animation.Dispose();
        fire?.Animation.Dispose();
    }
}
