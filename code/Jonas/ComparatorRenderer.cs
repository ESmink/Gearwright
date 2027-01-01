using System;
using Gearwright.Audio;
using Gearwright.Rendering;
using Gearwright.Steam;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace Gearwright.Jonas;

internal sealed class ComparatorRenderer : BlockEntityRenderer
{
    private readonly JonasComparator bench;
    private readonly ICoreClientAPI client;
    private readonly LocalMachineContacts drive, brake;
    private readonly Action<string,ElementPose> adjust;
    internal ComparatorRenderer(JonasComparator bench, ICoreClientAPI client) : base(bench,client)
    {
        this.bench = bench;
        this.client = client;
        adjust = motion.Adjust;
        drive = new(client, bench.Pos, "comparator-drive");
        brake = new(client, bench.Pos, "comparator-brake", MachineSoundKind.Informational,
            MachineSoundPolicy.InformationalVolume);
    }

    private AnimationUtil? animation;
    private SteamCrankPose? pose;
    private readonly ComparatorMotion motion = new();
    private BEBehaviorMPBase? shaft;
    private long nextShaftCheck;
    private (string Pattern,bool Work) previous;
    private double shown, from, target, elapsed;
    public override double RenderOrder => .49;
    public override int RenderRange => 48;

    protected override void RenderFrame(float dt,EnumRenderStage stage)
    {
        drive.Update(dt);
        brake.Update(dt);
        var view=(bench.Pattern,bench.Stage!=0);
        bool newRig=previous!=view;
        if (newRig)
        {
            ReleaseRig();
            previous=view;
            shown=from=target=bench.Progress;
            elapsed=0;
            motion.Mount(bench.Pattern=="gearbox",shown);
            Create();
        }
        if (animation==null || pose==null) return;
        // Spread each 125 ms server step over the interval. Never extrapolate
        // past the last confirmed turn if the shaft stalls or the field drops.
        if (target!=bench.Progress)
        {
            target=bench.Progress;
            from=target<shown || target-shown>.1 ? target : shown;
            elapsed=0;
        }
        double before = shown;
        elapsed=Math.Min(.125,elapsed+Math.Max(0,dt));
        shown=from+(target-from)*(elapsed/.125);
        if (client.World.ElapsedMilliseconds>=nextShaftCheck)
        {
            nextShaftCheck=client.World.ElapsedMilliseconds+125;
            shaft=bench.InputShaft();
        }
        double input=double.NaN;
        if (shaft?.Network is { Valid:true } && shaft.AxisSign is { Length:3 } axis)
            input=ComparatorMotion.Project(shaft.AngleRad,axis[0],axis[2],bench.Front);
        double spindle=motion.Spindle;
        if (!motion.Update(shaft,input,shown,bench.Working,dt) && !newRig) return;
        if (bench.Writable && bench.Stage != 0)
        {
            var (seat, gear) = ComparatorAudio.Crossings(before,shown,spindle,motion.Spindle,dt);
            if (seat) brake.Trigger();
            if (gear) drive.Trigger();
        }
        pose.Apply(Math.Min(shown,.99999999),animation.animator.TransformationMatrices,
                   animation.animator.TransformationMatricesDefaultPose,adjust:adjust);
    }

    private void Create()
    {
        string kind=bench.Pattern.Length==0 ? "empty" : bench.Pattern;
        var shape=Shape.TryGet(client,$"gearwright:shapes/block/jonas/comparator-{kind}.json").Clone();
        if (bench.Stage!=0)
        {
            var sample=Shape.TryGet(client,$"game:shapes/item/jonas/frames/{bench.Pattern}01.json");
            if (sample!=null) MountWork(shape,sample,bench.Pattern=="gearbox");
        }
        var frames=SteamCrankPose.Prepare(shape,"prove");
        animation=new AnimationUtil(client,bench.Pos.ToVec3d());
        animation.InitializeShapeAndAnimator("gearwright-comparator-"+Guid.NewGuid().ToString("N"),shape,
            client.Tesselator.GetTextureSource(bench.Block),new Vec3f(),out _);
        animation.renderer.rotationDeg=new Vec3f(0,-bench.Front.Index*90,0);
        animation.animator.CalculateMatrices=false;
        pose=new SteamCrankPose(shape,frames);
        animation.StartAnimation(new AnimationMetaData { Code="prove",Animation="prove",AnimationSpeed=0,
            EaseInSpeed=10000,EaseOutSpeed=10000,BlendMode=EnumAnimationBlendMode.Average }.Init());
        animation.OnRenderFrame(0,EnumRenderStage.Opaque);
        animation.renderer.ShouldRender = true;
    }

    private static ShapeElement Joint(string name,double[] origin,ShapeElement[] children) =>
        new() { Name=name, From=origin, To=(double[])origin.Clone(), RotationOrigin=(double[])origin.Clone(), Children=children };

    // Fit a private copy of the installed game's item and turn the individual teeth on
    // their native shafts. The live pose controller uses these same pivots.
    internal static void MountWork(Shape benchShape,Shape itemShape,bool gearbox)
    {
        var sample=itemShape.Clone();
        foreach (var texture in sample.Textures) benchShape.Textures[texture.Key]=texture.Value;
        bool IsSpindle(string? name) => gearbox ? name is "GearLarger1" or "GearLarger26" or "GearLarger30" :
                                                 name is "GearA1" or "GearA5";
        void Mount(ShapeElement[] elements)
        {
            for (int i=0;i<elements.Length;i++)
            {
                var part=elements[i];
                if (!IsSpindle(part.Name) || part.RotationOrigin is not {Length:3} origin ||
                    part.From is not {Length:3} || part.To is not {Length:3})
                { if (part.Children!=null) Mount(part.Children); continue; }
                part.From=[part.From[0]-origin[0],part.From[1]-origin[1],part.From[2]-origin[2]];
                part.To=[part.To[0]-origin[0],part.To[1]-origin[1],part.To[2]-origin[2]];
                part.RotationOrigin=[0,0,0];
                elements[i]=Joint("sample-"+part.Name,origin,[part]);
            }
        }
        Mount(sample.Elements);
        var center=Joint("centre-work",[-8,0,-8],sample.Elements);
        var mount=Joint("native-workpiece",[17.55,gearbox ? 14.30 : 14.16,8],[center]);
        mount.RotationY=90;
        benchShape.Elements=[..benchShape.Elements,mount];
        // Vintage Story interpolates all three rotation components together.
        // These runtime joints bypass the shape compiler's zero filling.
        static AnimationKeyFrameElement Spin(double y=0, double z=0) =>
            new() { RotationX=0, RotationY=y, RotationZ=z };
        foreach (var key in benchShape.Animations[0].KeyFrames)
        {
            double drive=key.Elements["output-quill"].RotationZ ?? 0;
            if (gearbox)
            {
                double angle=-drive*ComparatorMotion.DiscRatio;
                key.Elements["sample-GearLarger1"]=Spin(y:angle);
                key.Elements["sample-GearLarger26"]=Spin(y:-angle);
                key.Elements["sample-GearLarger30"]=Spin(y:angle);
            }
            else
            {
                double rock=48*Math.Sin(drive*Math.PI/180);
                key.Elements["sample-GearA1"]=Spin(z:rock);
                key.Elements["sample-GearA5"]=Spin(z:-2*rock);
            }
        }
    }
    protected override void DisposeResources()
    {
        drive.Dispose();
        brake.Dispose();
        ReleaseRig();
    }
    private void ReleaseRig()
    {
        if (animation!=null) { animation.renderer.ShouldRender=false; animation.Dispose(); }
        animation=null; pose=null;
    }
}
