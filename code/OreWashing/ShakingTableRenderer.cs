using System;
using Gearwright.Audio;
using Gearwright.Rendering;
using Gearwright.Steam;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace Gearwright.OreWashing;

internal sealed class ShakingTableRenderer : BlockEntityRenderer
{
    private readonly ShakingTable table;
    private readonly ICoreClientAPI client;
    private readonly (AnimationUtil Anim, SteamCrankPose Pose)?[] views = new (AnimationUtil, SteamCrankPose)?[4];
    private int visible = -1;
    private BEBehaviorMPBase? drive;
    private long nextDriveCheck;
    private double turns;
    private StrokeCrossing stroke;
    private readonly LocalMachineContacts wash;

    internal ShakingTableRenderer(ShakingTable table, ICoreClientAPI client) : base(table, client)
    {
        this.table = table;
        this.client = client;
        wash = new(client, table.Pos, "wash-stroke");
    }
    public override double RenderOrder => .49;
    public override int RenderRange => 48;
    protected override void RenderFrame(float dt, EnumRenderStage stage)
    {
        int index = (table.Mirrored ? 2 : 0) + (table.Washing ? 1 : 0);
        if (visible != index)
        {
            if (visible >= 0 && views[visible] is { } old) old.Anim.renderer.ShouldRender = false;
            string mode = table.Washing ? "wet" : "dry";
            views[index] ??= Create(table.Mirrored ? mode+"-mirrored" : mode);
            views[index]!.Value.Anim.renderer.ShouldRender = true;
            visible = index;
            nextDriveCheck = 0;
            stroke = default;
        }
        if (client.World.ElapsedMilliseconds >= nextDriveCheck)
        {
            nextDriveCheck = client.World.ElapsedMilliseconds + 300;
            drive = table.Shaft();
        }
        wash.Update(dt);
        if (drive?.Network is { Valid: true } && drive.AxisSign is { Length: 3 } axis)
        {
            // Reflecting across the shaft leaves its world rotation axis unchanged.
            var rear = table.Table.Aisle.Opposite.Normali;
            turns = drive.AngleRad * (axis[0]*rear.X + axis[2]*rear.Z) / Math.Tau;
            if (stroke.Advance(dt, table.Writable && table.Washing, turns, .25)) wash.Trigger();
        }
        else stroke = default;
        var (anim, pose) = views[index]!.Value;
        pose.Apply(turns, anim.animator.TransformationMatrices, anim.animator.TransformationMatricesDefaultPose);
    }

    private (AnimationUtil, SteamCrankPose) Create(string mode)
    {
        var shape = Shape.TryGet(client, $"gearwright:shapes/block/shaking-table-{mode}.json").Clone();
        var samples = SteamCrankPose.Prepare(shape, "wash");
        var anim = new AnimationUtil(client, table.Pos.ToVec3d());
        anim.InitializeShapeAndAnimator("gearwright-wash-"+Guid.NewGuid().ToString("N"), shape,
            client.Tesselator.GetTextureSource(table.Block), new Vec3f(), out _);
        anim.renderer.rotationDeg = new Vec3f(0, -table.Table.Aisle.Index*90, 0);
        anim.animator.CalculateMatrices = false;
        var pose = new SteamCrankPose(shape, samples);
        anim.StartAnimation(new AnimationMetaData { Code="wash", Animation="wash", AnimationSpeed=0,
            EaseInSpeed=10000, EaseOutSpeed=10000, BlendMode=EnumAnimationBlendMode.Average }.Init());
        anim.OnRenderFrame(0, EnumRenderStage.Opaque);
        return (anim, pose);
    }
    protected override void DisposeResources()
    {
        wash.Dispose();
        foreach (var view in views)
            if (view is { } v) { v.Anim.renderer.ShouldRender = false; v.Anim.Dispose(); }
    }
}
