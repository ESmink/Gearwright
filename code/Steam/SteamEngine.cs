using System;
using Gearwright.Audio;
using Gearwright.Mechanics;
using Gearwright.Rendering;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace Gearwright.Steam;

public sealed class BlockSteamEngine : BlockAxle
{
    internal bool IsSeparateShaft => Code.FirstCodePart() == "steamshaft";
    public override void OnNeighbourBlockChange(IWorldAccessor world, BlockPos pos, BlockPos neighbor)
    {
        base.OnNeighbourBlockChange(world,pos,neighbor);
        world.BlockAccessor.GetBlockEntity(pos)?.GetBehavior<SteamEngineDrive>()?.RefreshEndWheel();
    }
    public override bool TryPlaceBlock(IWorldAccessor world, IPlayer player, ItemStack stack,
        BlockSelection selection, ref string failureCode)
    {
        BlockFacing? shaft = null;
        foreach (var face in BlockFacing.HORIZONTALS)
        {
            var pos = selection.Position.AddCopy(face);
            if (world.BlockAccessor.GetBlock(pos) is IMechanicalPowerBlock neighbor &&
                neighbor.HasMechPowerConnectorAt(world,pos,face.Opposite,this)) { shaft = face; break; }
        }
        if (shaft == null && IsSeparateShaft)
        {
            foreach (var face in BlockFacing.HORIZONTALS)
                if (world.BlockAccessor.GetBlockEntity(selection.Position.AddCopy(face)) is SteamCylinder existing &&
                    existing.Inlet == face) { shaft = SteamCylinder.RightOf(face); break; }
        }
        shaft ??= BlockFacing.HorizontalFromYaw(player.Entity.Pos.Yaw);
        bool alongX = shaft.Axis == EnumAxis.X;
        var selected = world.GetBlock(CodeWithVariant("rotation",alongX ? "we" : "ns")) as BlockSteamEngine;
        BlockPos cylinder = selection.Position.AddCopy(alongX ? BlockFacing.SOUTH : BlockFacing.EAST);
        if (selected == null || (!IsSeparateShaft && (world.BlockAccessor.GetChunkAtBlockPos(cylinder) == null ||
            !world.Claims.TryAccess(player,cylinder,EnumBlockAccessFlags.BuildOrBreak))) ||
            !selected.CanPlaceBlock(world,player,selection,ref failureCode) ||
            !selected.DoPlaceBlock(world,player,selection,stack)) return false;
        BlockFacing? connected = null;
        foreach (var face in new[] { shaft,shaft.Opposite })
        {
            var pos = selection.Position.AddCopy(face);
            if (world.BlockAccessor.GetBlock(pos) is not IMechanicalPowerBlock neighbor ||
                !neighbor.HasMechPowerConnectorAt(world,pos,face.Opposite,selected)) continue;
            neighbor.DidConnectAt(world,pos,face.Opposite);
            connected ??= face;
        }
        selected.WasPlaced(world,selection.Position,connected);
        return true;
    }
}

public sealed class SteamEngineFootprint : BlockBehaviorMultiblock
{
    public SteamEngineFootprint(Block block) : base(block) { }
    public override void OnBlockRemoved(IWorldAccessor world, BlockPos pos, ref EnumHandling handling)
    {
        var cylinder = pos.AddCopy(block.Variant["rotation"] == "we" ? BlockFacing.SOUTH : BlockFacing.EAST);
        if (world.BlockAccessor.GetChunkAtBlockPos(cylinder) != null &&
            world.BlockAccessor.GetBlock(cylinder) is BlockMultiblock part && part.GetControlBlockPos(cylinder).Equals(pos))
            world.BlockAccessor.SetBlock(0,cylinder);
        world.BlockAccessor.MarkBlockModified(pos);
        handling = EnumHandling.PassThrough;
    }
}

public sealed class SteamEngineDrive : BEBehaviorMPBase
{
    private SteamEngineRenderer? renderer;
    private ShaftMotionSound? motionSound;
    internal SteamCylinder? Mounted { get; private set; }
    internal bool Separate => Blockentity.Block is BlockSteamEngine { IsSeparateShaft:true };
    internal void RefreshEndWheel()
    {
        if (Separate && Api != null)
            Mounted = SteamCylinder.AtShaft(Api.World,Position,AlongX);
        renderer?.UpdateShape();
    }
    public SteamEngineDrive(BlockEntity entity) : base(entity) { }
    private bool AlongX => Blockentity.Block.Variant["rotation"] == "we";
    internal double CrankTurns => AngleRad/Math.Tau + ((AlongX ? Position.X : Position.Z) & 3)*.25;
    internal double ModelTurns(BlockFacing inlet) => Separate
        ? LateralCrankMotion.AngleInFrame(CrankTurns*Math.Tau, AlongX ? BlockFacing.WEST : BlockFacing.NORTH,
            SteamCylinder.RightOf(inlet), BlockFacing.UP)/Math.Tau
        : CrankTurns;
    public override void SetOrientations() => AxisSign = AlongX ? new[] {-1,0,0} : new[] {0,0,-1};
    protected override CompositeShape GetShape() => null!;
    public override void Initialize(ICoreAPI api, JsonObject attributes)
    {
        base.Initialize(api,attributes);
        if (api is ICoreClientAPI client)
        {
            void RefreshRenderer()
            {
                if (client.World.BlockAccessor.GetBlockEntity(Position) != Blockentity) return;
                if (renderer == null)
                {
                    renderer = new SteamEngineRenderer(this,client);
                    client.Event.RegisterRenderer(renderer,EnumRenderStage.Opaque,"gearwright-steam-engine");
                }
                RefreshEndWheel();
            }
            client.Event.EnqueueMainThreadTask(RefreshRenderer,"gearwright-steam-drive");
            Blockentity.RegisterGameTickListener(_ => RefreshRenderer(),500);
            // Only the crank owns a voice. A separate cylinder has its own renderer.
            motionSound = new(client, Position, "steam-drive", "piston-return", .25);
            Blockentity.RegisterGameTickListener(UpdateSound, 50);
        }
        else Blockentity.RegisterGameTickListener(Maintain,1000);
    }

    private void UpdateSound(float seconds)
    {
        var network = Network is { Valid: true } && (!Separate || Mounted != null) ? Network : null;
        double angle = network == null ? 0 : Math.Tau * (Separate ? ModelTurns(Mounted!.Inlet) : CrankTurns);
        // The journal reaches either end of the cylinder at a quarter and
        // three quarters of a revolution. The piston moves fastest between them.
        motionSound?.Update(seconds, network, angle, .25 + .75 * Math.Abs(Math.Cos(angle)));
    }
    public override float GetResistance() => Separate && Mounted == null ? .001f : .015f;
    public override float GetTorque(long tick, float speed, out float resistance)
    {
        resistance = GetResistance();
        if (Separate)
        {
            if (Mounted is not { } cylinder || !((SteamMachine)Blockentity).State.Writable ||
                !cylinder.State.Writable || Api.World.BlockAccessor.GetBlockEntity(cylinder.Pos) != cylinder) return 0;
            return (float)(cylinder.DeliveredTorque(speed) * CylinderRating.PowerStroke(CrankTurns)) *
                (IsRotationReversed() ? -1 : 1);
        }
        var machine = (SteamMachine)Blockentity;
        float supply = machine.State.Writable ? (float)machine.Supply : 0;
        return supply * .32f * Math.Clamp(1-Math.Abs(speed)/.55f,0,1) * (IsRotationReversed() ? -1 : 1);
    }
    private void Maintain(float dt)
    {
        if (Separate) RefreshEndWheel();
        var first = AlongX ? BlockFacing.WEST : BlockFacing.NORTH;
        foreach (var face in new[] { first,first.Opposite })
        {
            var pos = Position.AddCopy(face);
            if (Api.World.BlockAccessor.GetBlock(pos) is not IMechanicalPowerBlock mp ||
                !mp.HasMechPowerConnectorAt(Api.World,pos,face.Opposite,(BlockMPBase)Blockentity.Block)) continue;
            var other = Api.World.BlockAccessor.GetBlockEntity(pos)?.GetBehavior<BEBehaviorMPBase>();
            if (other == null) continue;
            if (Network?.Valid != true) { CreateJoinAndDiscoverNetwork(face); return; }
            if (Network != other.Network) tryConnect(face);
        }
        if (Network?.Valid != true) JoinNetwork(manager.CreateNetwork(this));
    }
    public override bool OnTesselation(ITerrainMeshPool mesh, ITesselatorAPI tess)
    {
        base.OnTesselation(mesh,tess);
        return true;
    }
    private void Stop()
    {
        motionSound?.Dispose(); motionSound = null;
        renderer?.Dispose(); renderer = null;
    }
    public override void OnBlockRemoved() { Stop(); base.OnBlockRemoved(); }
    public override void OnBlockUnloaded() { Stop(); base.OnBlockUnloaded(); }
}

internal sealed class SteamEngineRenderer : BlockEntityRenderer
{
    private readonly ICoreClientAPI client;
    private AnimationUtil? animation;
    private SteamCrankPose? pose;
    private SteamEngineDrive? drive;
    private readonly SteamCylinder? cylinder;
    private string? currentShape;
    private BlockFacing? modelSide;
    public SteamEngineRenderer(SteamEngineDrive drive, ICoreClientAPI api) : base(drive.Blockentity,api)
    {
        this.drive = drive;
        client = api;
        UpdateShape();
    }
    public SteamEngineRenderer(SteamCylinder cylinder, ICoreClientAPI api) : base(cylinder,api)
    {
        this.cylinder = cylinder;
        client = api;
        UpdateShape();
    }
    internal void UpdateShape()
    {
        string name;
        BlockFacing side;
        var owner = cylinder as BlockEntity ?? drive!.Blockentity;
        if (cylinder != null)
        {
            drive = cylinder.Shaft();
            side = cylinder.Inlet;
            name = "cylinder-" + cylinder.ProfileCode;
        }
        else
        {
            bool alongX = owner.Block.Variant["rotation"] == "we";
            side = alongX ? BlockFacing.SOUTH : BlockFacing.EAST;
            if (drive!.Separate)
            {
                var fitted = drive.Mounted;
                side = fitted?.Inlet ?? side;
                name = "shaft-" + (fitted?.Stroke ?? "bare");
            }
            else
            {
                var next = client.World.BlockAccessor.GetBlock(owner.Pos.AddCopy(alongX ? BlockFacing.EAST : BlockFacing.NORTH));
                name = next == owner.Block ? "engine-inline" : "engine";
            }
        }
        if (name == currentShape && modelSide == side) return;
        currentShape = name;
        modelSide = side;
        DisposeResources();
        animation = new AnimationUtil(client,owner.Pos.ToVec3d());
        var shape = Shape.TryGet(client,"gearwright:shapes/block/steam/"+name+".json").Clone();
        var samples = SteamCrankPose.Prepare(shape);
        animation.InitializeShapeAndAnimator("gearwright-steam-"+Guid.NewGuid().ToString("N"),shape,
            client.Tesselator.GetTextureSource(owner.Block),new Vec3f(),out _);
        // Keep the crank and trunnion pivots in the same coordinates as the skinned vertices.
        animation.renderer.rotationDeg = new Vec3f(0,(BlockFacing.SOUTH.Index-side.Index)*90,0);
        animation.animator.CalculateMatrices = false;
        pose = new SteamCrankPose(shape,samples);
        animation.StartAnimation(new AnimationMetaData { Animation="run", Code="run", AnimationSpeed=0,
            EaseInSpeed=10000, EaseOutSpeed=10000, BlendMode=EnumAnimationBlendMode.Average }.Init());
        animation.OnRenderFrame(0,EnumRenderStage.Opaque);
        animation.renderer.ShouldRender = true;
        RenderFrame(0,EnumRenderStage.Opaque);
    }
    public override double RenderOrder => .49;
    public override int RenderRange => 48;
    protected override void RenderFrame(float dt, EnumRenderStage stage)
    {
        if (animation == null || pose == null) return;
        pose.Apply(drive?.ModelTurns(modelSide!) ?? 0,animation.animator.TransformationMatrices,
            animation.animator.TransformationMatricesDefaultPose);
    }
    protected override void DisposeResources()
    {
        if (animation == null) return;
        animation.renderer.ShouldRender = false;
        animation.Dispose();
        animation = null;
        pose = null;
    }
}
