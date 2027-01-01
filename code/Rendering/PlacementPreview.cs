using System.Collections.Generic;
using Gearwright.Foundry;
using Gearwright.Hydraulics;
using Gearwright.Mechanics;
using Gearwright.OreWashing;
using Gearwright.Pneumatics;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Gearwright.Rendering;

/// <summary>Draw the actual table, pipe fittings and supports without creating
/// a temporary block entity or changing the client world.</summary>
public sealed class PlacementPreview : ModSystem, IRenderer
{
    private ICoreClientAPI? client;
    private readonly Dictionary<(int,string,int), MultiTextureMeshRef> meshes = new();
    private readonly record struct Aim(Block Block, BlockPos Position, BlockFacing Face, int Box,
        bool Reverse, bool AlongX, bool Wrench);
    private Aim? previous;
    private long nextCheck;
    private readonly List<(MultiTextureMeshRef Mesh, BlockPos Pos, float Yaw)> parts = new();
    private bool allowed, closing;
    private BlockFacing? edit;
    public double RenderOrder => .99;
    public int RenderRange => 16;

    public override void StartClientSide(ICoreClientAPI api)
    {
        client = api;
        api.Event.RegisterRenderer(this, EnumRenderStage.AfterOIT, "gearwright-placement");
        api.Event.RegisterRenderer(this, EnumRenderStage.AfterFinalComposition, "gearwright-port-indicator");
        api.Event.BlockTexturesLoaded += ClearMeshes;
    }

    public void OnRenderFrame(float dt, EnumRenderStage stage)
    {
        if (client == null) return;
        if (stage == EnumRenderStage.AfterFinalComposition)
        {
            if (previous is { Wrench:true } aim && edit != null) DrawEdit(aim.Position, edit);
            return;
        }
        var world = client.World;
        var player = world.Player;
        var hand = player.InventoryManager.ActiveHotbarSlot.Itemstack;
        var block = hand?.Block;
        bool wrench = BlockFluidPipe.IsWrench(hand);
        if (player.CurrentBlockSelection is not { Face: not null } selected ||
            !wrench && block is not (BlockFluidPipe or BlockIrrigatorPipe or BlockCastingChannel or BlockLargeFlywheel or BlockTimberDrive) &&
            string.IsNullOrEmpty(block?.Attributes?["tablePlacementShape"].AsString()))
        { previous = null; return; }
        var target = wrench ? selected : PneumaticPlacement.Target(world, block!, selected);
        var pos = target.Position;
        if (pos.dimension != player.Entity.Pos.Dimension || world.BlockAccessor.GetChunkAtBlockPos(pos) == null)
        { previous = null; return; }
        if (wrench)
        {
            block = world.BlockAccessor.GetBlock(pos);
            if (block is not (BlockFluidPipe or BlockCastingChannel)) { previous = null; return; }
        }
        else if (block is BlockTimberDrive drive)
        {
            block = drive.Resolve(world,player,target);
            if (block == null) { previous = null; return; }
        }
        else if (block is BlockLargeFlywheel wheel)
        {
            target = target.Clone();
            block = wheel.Resolve(world, player, target);
            if (block == null) { previous = null; return; }
            pos = target.Position;
        }
        else if (block is not (BlockFluidPipe or BlockIrrigatorPipe or BlockCastingChannel))
        {
            block = TablePlacementPreview.Oriented(world, player, block!, pos);
            if (block == null) { previous = null; return; }
        }
        var current = new Aim(block, pos, target.Face, target.SelectionBoxIndex, player.Entity.Controls.ShiftKey,
            block is BlockIrrigatorPipe && BlockIrrigatorPipe.PlacementAlongX(player), wrench);
        if (current != previous || world.ElapsedMilliseconds >= nextCheck)
        {
            previous = current with { Position = pos.Copy() };
            nextCheck = world.ElapsedMilliseconds + 120;
            Plan(current, target);
        }
        if (parts.Count > 0) Draw(pos);
    }

    private void Plan(Aim aim, BlockSelection target)
    {
        parts.Clear();
        closing = false;
        edit = null;
        var world = client!.World;
        var blocks = world.BlockAccessor;
        var player = world.Player;
        var pos = aim.Position;
        var block = aim.Block;
        string failure = "";
        if (block is BlockCastingChannel)
        {
            const string foundry="gearwright:block/foundry/";
            void Arm(BlockPos at,BlockFacing face)
            {
                Part(block,at,foundry+"gutter-arm",face);
                if (!CastingChannel.IsMold(blocks.GetBlockEntity(at.AddCopy(face)))) return;
                Part(block,at,foundry+"gutter-open",face);
                Part(block,at,foundry+"mold-lip",face);
            }
            if (aim.Wrench)
            {
                if (blocks.GetBlockEntity(pos) is not CastingChannel channel) return;
                edit=channel.Selected(target,aim.Reverse);
                closing=channel.Has(edit);
                allowed=channel.Writable && PipePlacement.MayBuild(world,player,pos);
                Arm(pos,edit);
                return;
            }
            var gutter=BlockCastingChannel.Plan(world,player,target);
            allowed=PipePlacement.MayBuild(world,player,pos) && block.CanPlaceBlock(world,player,target,ref failure)
                && BlockCastingChannel.MayJoin(world,player,pos,gutter.Mates);
            Part(block,pos,foundry+"gutter-center");
            foreach (var face in BlockFacing.HORIZONTALS)
            {
                if ((gutter.Ports & 1<<face.Index)!=0) Arm(pos,face);
                else Part(block,pos,foundry+"gutter-cap",face);
                if ((gutter.Mates & 1<<face.Index)!=0) Arm(pos.AddCopy(face),face.Opposite);
            }
            return;
        }
        if (aim.Wrench)
        {
            if (blocks.GetBlockEntity(pos) is not BlockEntityFluidPipe pipe) return;
            edit = BlockFluidPipe.WrenchFace(pipe, target, aim.Reverse);
            closing = pipe.IsPortEnabled(edit);
            allowed = PipePlacement.MayBuild(world, player, pos) && pipe.CanTogglePort(edit, out _);
            Part(block, pos, "gearwright:block/fluid-pipe-arm", edit);
            return;
        }
        if (block is BlockTimberDrive drive)
        {
            allowed = drive.Accessible(world,player,pos) && drive.CanPlaceBlock(world,player,target,ref failure);
            Part(drive,pos,"gearwright:"+drive.Model,yaw: -drive.Front.Index * GameMath.PIHALF);
            return;
        }
        if (block is BlockLargeFlywheel wheel)
        {
            allowed = wheel.Accessible(world,player,pos) && wheel.CanPlaceBlock(world,player,target,ref failure);
            Part(wheel,pos,"gearwright:"+wheel.Model,yaw: wheel.AlongX ? GameMath.PIHALF : 0);
            return;
        }
        if (block is not (BlockFluidPipe or BlockIrrigatorPipe))
        {
            allowed = TablePlacementPreview.Accessible(world, player, block, pos) &&
                block.CanPlaceBlock(world, player, target, ref failure);
            var model = block.Attributes["tablePlacementShape"].AsString();
            if (string.IsNullOrEmpty(model)) return;
            if (block is BlockShakingTable table && table.InitialMirror(world, pos)) model += "-mirrored";
            Part(block, pos, model, yaw: -BlockFacing.FromCode(block.Variant["facing"]).Index * GameMath.PIHALF);
            return;
        }
        var plan = block is BlockFluidPipe ? BlockFluidPipe.Placement(world, player, target) :
            BlockIrrigatorPipe.Placement(blocks, pos, aim.AlongX);
        allowed = PipePlacement.MayBuild(world, player, pos) && block.CanPlaceBlock(world, player, target, ref failure) &&
            plan.Validate(world, player, pos, ref failure);
        foreach (var face in BlockFacing.ALLFACES)
        {
            if ((plan.Mates & PipePlacement.Bit(face)) == 0) continue;
            var mate = pos.AddCopy(face);
            Part(blocks.GetBlock(mate), mate, "gearwright:block/fluid-pipe-arm", face.Opposite);
        }
        if (block is BlockFluidPipe)
        {
            Part(block, pos, "gearwright:block/fluid-pipe-center");
            foreach (var face in BlockFacing.ALLFACES)
                Part(block, pos, (plan.Ports & PipePlacement.Bit(face)) != 0 ?
                    "gearwright:block/fluid-pipe-arm" : "gearwright:block/fluid-pipe-cap", face);
            return;
        }
        allowed &= BlockIrrigatorPipe.HasValidSupportPlan(blocks, pos, aim.AlongX, out var supports);
        Part(block, pos, "gearwright:block/irrigator-pipe-body", yaw: aim.AlongX ? GameMath.PIHALF : 0);
        var first = aim.AlongX ? BlockFacing.WEST : BlockFacing.NORTH;
        foreach (var end in new[] { first, first.Opposite })
        {
            Part(block, pos, (plan.Connected & PipePlacement.Bit(end)) != 0 ?
                "gearwright:block/irrigator-pipe-connection" : "gearwright:block/irrigator-pipe-endpoint", end);
            if ((supports & (end == first ? IrrigatorSupportPlanner.NegativeSupport : IrrigatorSupportPlanner.PositiveSupport)) != 0)
                Part(block, pos, "gearwright:block/irrigator-pipe-support", end);
        }
    }

    private void Part(Block block, BlockPos pos, string model, BlockFacing? fromNorth = null, float yaw = 0)
    {
        var key = (block.BlockId, model, fromNorth?.Index ?? -1);
        if (!meshes.TryGetValue(key, out var mesh))
        {
            var location = new AssetLocation(model).WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json");
            if (Shape.TryGet(client!, location) is not { } shape) return;
            client!.Tesselator.TesselateShape(block, shape, out var data, new Vec3f());
            if (fromNorth != null) HydraulicPipeMesh.RotateNorthPart(data, fromNorth);
            mesh = client.Render.UploadMultiTextureMesh(data);
            meshes.Add(key, mesh);
        }
        parts.Add((mesh, pos, yaw));
    }

    private void Draw(BlockPos anchor)
    {
        var render = client!.Render;
        var camera = client.World.Player.Entity.CameraPos;
        var shader = render.PreparedStandardShader(anchor.X, anchor.Y, anchor.Z);
        render.GlToggleBlend(true, EnumBlendMode.Standard);
        render.GLDepthMask(false);
        try
        {
            shader.AlphaTest = .01f;
            shader.RgbaTint = !allowed && edit != null ? new Vec4f(1,.63f,.08f,.65f) :
                closing || !allowed ? new Vec4f(1,.20f,.17f,.64f) : new Vec4f(.55f,1,.85f,.55f);
            shader.ViewMatrix = render.CameraMatrixOriginf;
            shader.ProjectionMatrix = render.CurrentProjectionMatrix;
            float scale = edit != null ? 1.055f : 1;
            foreach (var (mesh, pos, yaw) in parts)
            {
                shader.ModelMatrix = new Matrixf().Identity().Translate(pos.X+.5-camera.X, pos.Y+.5-camera.Y, pos.Z+.5-camera.Z)
                    .RotateY(yaw).Scale(scale,scale,scale).Translate(-.5f,-.5f,-.5f).Values;
                render.RenderMultiTextureMesh(mesh, "tex");
            }
        }
        finally { shader.Stop(); render.GLDepthMask(true); render.GlToggleBlend(false); }
    }

    // Keep an explicit +, minus or cross legible even when the pipe is boxed in.
    private void DrawEdit(BlockPos pos, BlockFacing face)
    {
        var n = face.Normali;
        var u = face.IsHorizontal ? face.GetCW().Normali : BlockFacing.EAST.Normali;
        var v = face.IsHorizontal ? BlockFacing.UP.Normali : BlockFacing.NORTH.Normali;
        int color = !allowed ? unchecked((int)0xff3bbaff) : closing ? unchecked((int)0xff534cff) : unchecked((int)0xff95ff69);
        void Stroke(float a, float b)
        {
            float x = .5f + .54f*n.X, y = .5f + .54f*n.Y, z = .5f + .54f*n.Z;
            float dx = .115f*(a*u.X+b*v.X), dy = .115f*(a*u.Y+b*v.Y), dz = .115f*(a*u.Z+b*v.Z);
            client!.Render.RenderLine(pos, x-dx,y-dy,z-dz,x+dx,y+dy,z+dz,color);
        }
        if (!allowed) { Stroke(1,1); Stroke(1,-1); }
        else { Stroke(1,0); if (!closing) Stroke(0,1); }
    }

    private void ClearMeshes()
    {
        foreach (var mesh in meshes.Values) mesh.Dispose();
        meshes.Clear();
        parts.Clear();
        previous = null;
    }

    public override void Dispose()
    {
        if (client != null)
        {
            client.Event.UnregisterRenderer(this, EnumRenderStage.AfterOIT);
            client.Event.UnregisterRenderer(this, EnumRenderStage.AfterFinalComposition);
            client.Event.BlockTexturesLoaded -= ClearMeshes;
        }
        ClearMeshes();
        base.Dispose();
    }
}
