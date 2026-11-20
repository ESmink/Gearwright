using System;
using Gearwright.Rendering;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Gearwright.Cartography;

/// <summary>Absolute server timing, including bounded reverse playback after manual navigation.</summary>
internal sealed class CartographyTableMotion
{
    private string session = "";
    private long latest, started;
    private CartographyTableWork? work;
    private int duration;
    internal long Sequence { get; private set; }
    internal int Operation { get; private set; }
    internal double Frame { get; private set; }
    internal double U => work?.U ?? .5;
    internal double V => work?.V ?? .5;
    internal string Session => session;

    internal void ResetSession(string value)
    { session = value; latest = Sequence = 0; Operation = 0; work = null; Frame = 0; }

    internal void Receive(CartographyTableWork value, long now)
    {
        if (!value.Valid || value.RigVersion != 1) return;
        if (session != value.Session) ResetSession(value.Session);
        if (value.Sequence <= latest) return;
        latest = Sequence = value.Sequence;
        work = value.Copy(); duration = value.DurationMs; started = now - value.AgeMs;
        Advance(now);
    }

    internal void Advance(long now)
    {
        if (work == null) { Operation = 0; Frame = 0; return; }
        double age = Math.Max(0, now - started);
        if (age >= duration) { Operation = 0; Frame = 0; work = null; return; }
        Operation = work.Operation;
        Frame = work.Retracting ? Math.Max(0, work.ReverseFromFrame - age * CartographyTablePlan.Fps / 1000) :
            age * CartographyTablePlan.Fps / 1000;
    }
}

internal sealed class CartographyTableRenderer : BlockEntityRenderer
{
    private readonly ICoreClientAPI api;
    private readonly AnimationUtil animation;
    private readonly CartographyTableRig rig;
    private readonly CartographyTableMotion motion = new();
    private readonly CartographyTableSoundController sounds;

    internal static void CreateOnMainThread(BlockEntityCartographyTable owner, ICoreClientAPI api,
        Func<bool> stillCurrent, Action<CartographyTableRenderer> attach)
    {
        api.Event.EnqueueMainThreadTask(() => {
            if (!stillCurrent() || api.World is not { } world) return;
            var accessor = world.BlockAccessor;
            if (accessor.GetChunkAtBlockPos(owner.Pos) == null ||
                !ReferenceEquals(accessor.GetBlockEntity(owner.Pos), owner)) return;
            // Native mesh upload is synchronous here. It cannot register a late
            // orphan after an unload or replacement has already disposed us.
            attach(new CartographyTableRenderer(owner, api));
        }, "gearwright-cartography-table-renderer");
    }

    internal CartographyTableRenderer(BlockEntityCartographyTable owner, ICoreClientAPI api) : base(owner, api)
    {
        this.api = api;
        sounds = new(api, owner.Pos, owner.Facing);
        Shape shape = Shape.TryGet(api, "gearwright:shapes/block/cartography-table-mechanism.json").Clone();
        double[] cam = CartographyTableRig.PrepareShape(shape);
        animation = new AnimationUtil(api, owner.Pos.ToVec3d());
        // Skinning and inverse bind matrices use canonical shape coordinates.
        // Baking facing into the mesh rotates vertices away from their pivots.
        animation.InitializeShapeAndAnimator("gearwright-cartography-table-" + Guid.NewGuid().ToString("N"),
            shape, api.Tesselator.GetTextureSource(owner.Block), new Vec3f(), out _);
        animation.renderer.rotationDeg = new Vec3f(0, -owner.Facing * 90, 0);
        rig = new CartographyTableRig(shape, cam);
        // Native registration, atlas, lighting, facing and disposal remain in AnimationUtil.
        // The uploaded mesh and joint IDs are reused for arbitrary waypoint coordinates.
        animation.animator.CalculateMatrices = false;
        animation.StartAnimation(new AnimationMetaData {
            Animation = "register", Code = "register", AnimationSpeed = 0,
            EaseInSpeed = 10000, EaseOutSpeed = 10000, BlendMode = EnumAnimationBlendMode.Average,
        }.Init());
        animation.OnRenderFrame(0, EnumRenderStage.Opaque);
        // Plain AnimationUtil leaves visibility to its caller. Its default
        // OnAnimationsStateChange is a no-op, including at the parked pose.
        animation.renderer.ShouldRender = true;
        ApplyPose();
        api.Event.RegisterRenderer(this, EnumRenderStage.Opaque, "gearwright-cartography-table-work");
    }

    public override double RenderOrder => .49;
    public override int RenderRange => MapPrototypeActivity.RenderRange;
    internal void Receive(CartographyTableWork work)
    {
        long before = motion.Sequence; string session = motion.Session;
        motion.Receive(work, api.World.ElapsedMilliseconds);
        if (before != motion.Sequence || session != motion.Session) sounds.Update(motion);
    }
    internal void ResetSession(string session) { motion.ResetSession(session); sounds.Reset(); }

    private void ApplyPose() => rig.Apply(motion.Frame, motion.U, motion.V,
        animation.animator.TransformationMatrices, animation.animator.TransformationMatricesDefaultPose);

    protected override void RenderFrame(float deltaTime, EnumRenderStage stage)
    {
        motion.Advance(api.World.ElapsedMilliseconds);
        sounds.Update(motion);
        animation.OnRenderFrame(deltaTime, stage);
        ApplyPose();
    }

    protected override void DisposeResources()
    {
        sounds.Dispose();
        animation.renderer.ShouldRender = false;
        animation.Dispose();
    }
}
