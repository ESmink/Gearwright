using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Gearwright.Cartography;

/// <summary>Worldspike's native multiblock parts forward to its bottom centre.</summary>
public sealed class BlockGroundSurveyor : Block, IMultiBlockColSelBoxes, IMultiBlockInteract
{
    // Model coordinates share the bottom-centre offset used by the two shapes.
    private static Cuboidf Box(float x1, float y1, float z1, float x2, float y2, float z2) =>
        new(x1 / 16 - 1, y1 / 16, z1 / 16 - 1, x2 / 16 - 1, y2 / 16, z2 / 16 - 1);

    private static IEnumerable<Cuboidf> FrameVolumes()
    {
        yield return Box(12, 0, 1, 16, 3.4f, 46);
        yield return Box(37, 0, 1, 41, 3.4f, 46);
        yield return Box(.75f, .45f, 5, 43.5f, 2.4f, 7.3f);
        yield return Box(.75f, .45f, 33, 43.5f, 2.4f, 35.3f);
        yield return Box(16, 1.25f, 3, 38.3f, 2.65f, 9.5f);
        yield return Box(17.4f, 2.4f, 3.78f, 36.6f, 2.76f, 7.42f);
        yield return Box(17.8f, 2.76f, 1.85f, 36.2f, 7, 9.35f);
        yield return Box(18.5f, 7, 1.85f, 35.5f, 9.8f, 9.35f);
        yield return Box(20.5f, 9.8f, 1.85f, 33.5f, 11.8f, 9.35f);
        yield return Box(23.2f, 11.8f, 1.85f, 30.8f, 12.65f, 9.35f);
        // Beyond the fixed rim the two arms converge to a single grip at each detent.
        for (int stop = 0; stop < WorldspikeDial.Stops.Length; stop++)
        {
            float angle = MathF.PI*(stop+.5f)/WorldspikeDial.Stops.Length;
            float dx = MathF.Cos(angle), dy = MathF.Sin(angle);
            float x = 27+12*dx, y = 3.36f+12*dy;
            float w = Math.Abs(dx)*1.55f+dy*.55f, h = dy*1.55f+Math.Abs(dx)*.55f;
            yield return Box(x-w,y-h,5,x+w,y+h,6.2f);
        }
        yield return Box(19.5f, 0, 21, 28.5f, 3, 30);
        yield return Box(10.1f, 42, 27, 41.7f, 46.6f, 32);
        yield return Box(18, 37.5f, 15.5f, 30, 40.8f, 18.5f);
        yield return Box(22, 39, 18.5f, 27, 42.5f, 28.2f);
        foreach (int x in new[] { 13, 39 })
        {
            yield return Box(x-1.6f, 3, 28, x+1.6f, 44, 31.3f);
            for (int step=0; step<4; step++)
                yield return Box(x-1.3f, 3+8.5f*step, 38.6f-3.125f*step,
                    x+1.3f, 11.5f+8.5f*step, 44.3f-3.125f*step);
        }
        foreach (int x in new[] { 19, 29 }) yield return Box(x-.5f, 4.2f, 28.6f, x+.5f, 42.1f, 29.6f);
    }

    private static readonly Cuboidf[] DriveVolumes = {
        Box(0, 21.07f, 21.07f, 6.8f, 26.93f, 26.93f),
        Box(1.5f, 2, 5.6f, 5.4f, 32.3f, 22.4f),
        Box(6, 2, 10, 9.7f, 25, 29),
        Box(10.3f, 2, 2.6f, 13.9f, 19.5f, 21.5f),
        Box(13.6f, 9, 9.4f, 31.6f, 12.1f, 12.6f),
        Box(19.2f, 9.3f, 12.1f, 28.8f, 11.7f, 21.9f),
        Box(22.8f, 3, 15.8f, 25.2f, 37.5f, 18.2f),
        Box(15.6f, 3, 21.5f, 32.4f, 36.3f, 28),
    };
    private static readonly Cuboidf[][][] Boxes = Enumerable.Range(0, 4).Select(BuildBoxes).ToArray();
    private static readonly string[] FacingPaths = { "ground-surveyor", "worldspike-east", "worldspike-south", "worldspike-west" };

    internal int Facing => Code?.Path switch
    {
        "worldspike-east" => 1, "worldspike-south" => 2, "worldspike-west" => 3, _ => 0,
    };

    internal static IEnumerable<Vec3i> Cells()
    {
        for (int y = 0; y < 3; y++)
        for (int z = -1; z <= 1; z++)
        for (int x = -1; x <= 1; x++) yield return new Vec3i(x, y, z);
    }

    public override void OnLoaded(ICoreAPI api) { base.OnLoaded(api); PlacedPriorityInteract = true; }
    private static Cuboidf[] CellBox() => new[] { new Cuboidf(0, 0, 0, 1, 1, 1) };

    private static int CellIndex(int x, int y, int z) => y * 9 + (z + 1) * 3 + x + 1;

    private static Cuboidf[][] BuildBoxes(int facing)
    {
        var volumes = FrameVolumes().Concat(DriveVolumes).Select(volume => {
            var a = CartographyTableGeometry.Transform(facing, new Vec3d(volume.X1, volume.Y1, volume.Z1));
            var b = CartographyTableGeometry.Transform(facing, new Vec3d(volume.X2, volume.Y2, volume.Z2));
            return new Cuboidf((float)Math.Min(a.X, b.X), volume.Y1, (float)Math.Min(a.Z, b.Z),
                (float)Math.Max(a.X, b.X), volume.Y2, (float)Math.Max(a.Z, b.Z));
        }).ToArray();
        var boxes = new Cuboidf[27][];
        foreach (var cell in Cells())
        {
            var parts = new List<Cuboidf>();
            foreach (var volume in volumes)
            {
                float x1 = Math.Max(volume.X1 - cell.X, 0), x2 = Math.Min(volume.X2 - cell.X, 1);
                float y1 = Math.Max(volume.Y1 - cell.Y, 0), y2 = Math.Min(volume.Y2 - cell.Y, 1);
                float z1 = Math.Max(volume.Z1 - cell.Z, 0), z2 = Math.Min(volume.Z2 - cell.Z, 1);
                if (x1 < x2 && y1 < y2 && z1 < z2) parts.Add(new(x1, y1, z1, x2, y2, z2));
            }
            boxes[CellIndex(cell.X, cell.Y, cell.Z)] = parts.ToArray();
        }
        return boxes;
    }

    private Cuboidf[] Collision(IBlockAccessor accessor, BlockPos controller, int x, int y, int z)
    {
        if (x is < -1 or > 1 || y is < 0 or > 2 || z is < -1 or > 1) return Array.Empty<Cuboidf>();
        return Boxes[Facing][CellIndex(x, y, z)];
    }

    public override Cuboidf[] GetSelectionBoxes(IBlockAccessor accessor, BlockPos pos) => Collision(accessor, pos, 0, 0, 0);
    public override Cuboidf[] GetCollisionBoxes(IBlockAccessor accessor, BlockPos pos) => Collision(accessor, pos, 0, 0, 0);
    public Cuboidf[] MBGetSelectionBoxes(IBlockAccessor accessor, BlockPos pos, Vec3i offset) => MBGetCollisionBoxes(accessor, pos, offset);
    public Cuboidf[] MBGetCollisionBoxes(IBlockAccessor accessor, BlockPos pos, Vec3i offset) =>
        Collision(accessor, pos.AddCopy(offset), -offset.X, -offset.Y, -offset.Z);

    public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack stack, BlockSelection selection,
        ref string failureCode)
    {
        int facing = Facing;
        if (byPlayer?.Entity is { } player)
        {
            double dx = player.Pos.X - selection.Position.X - .5;
            double dz = player.Pos.Z - selection.Position.Z - .5;
            facing = Math.Abs(dx) > Math.Abs(dz) ? (dx > 0 ? 1 : 3) : (dz > 0 ? 2 : 0);
        }
        if (world.GetBlock(new AssetLocation(Code.Domain, FacingPaths[facing])) is not BlockGroundSurveyor placed)
        { failureCode = "notenoughspace"; return false; }
        return placed.CanPlaceBlock(world, byPlayer!, selection, ref failureCode) &&
            placed.PlaceValidated(world, byPlayer!, selection, stack);
    }

    public override bool CanPlaceBlock(IWorldAccessor world, IPlayer byPlayer, BlockSelection selection, ref string failureCode)
    {
        if (selection.Position.dimension != 0) { failureCode = "gearwright-surveyor-normal-world"; return false; }
        foreach (var cell in Cells())
        {
            var pos = selection.Position.AddCopy(cell);
            if (!world.BlockAccessor.IsValidPos(pos) || world.BlockAccessor.GetChunkAtBlockPos(pos) == null ||
                !world.BlockAccessor.GetBlock(pos).IsReplacableBy(this)) { failureCode = "notenoughspace"; return false; }
            if (byPlayer != null && !world.Claims.TryAccess(byPlayer, pos, EnumBlockAccessFlags.BuildOrBreak))
            { failureCode = "claimed"; return false; }
            if (world.GetIntersectingEntities(pos, CellBox(), entity => entity.IsInteractable).Length > 0)
            { failureCode = "entityintersecting"; return false; }
        }
        return base.CanPlaceBlock(world, byPlayer, selection, ref failureCode);
    }

    public override bool DoPlaceBlock(IWorldAccessor world, IPlayer byPlayer, BlockSelection selection, ItemStack stack)
    {
        string failure = "";
        return CanPlaceBlock(world, byPlayer, selection, ref failure) && PlaceValidated(world, byPlayer, selection, stack);
    }

    private bool PlaceValidated(IWorldAccessor world, IPlayer byPlayer, BlockSelection selection, ItemStack stack) =>
        base.DoPlaceBlock(world, byPlayer, selection, stack);

    public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos) =>
        new(world.GetBlock(new AssetLocation(Code.Domain, FacingPaths[0])) ?? this);

    public override void OnBlockBroken(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1)
    {
        if (Cells().Any(cell => world.BlockAccessor.GetChunkAtBlockPos(pos.AddCopy(cell)) == null ||
            byPlayer != null && !world.Claims.TryAccess(byPlayer, pos.AddCopy(cell), EnumBlockAccessFlags.BuildOrBreak))) return;
        base.OnBlockBroken(world, pos, byPlayer, dropQuantityMultiplier);
    }

    internal static bool CanUse(IWorldAccessor world, BlockPos controller, IPlayer player)
    {
        if (player.Entity == null) return false;
        var eye = player.Entity.Pos.XYZ.AddCopy(player.Entity.LocalEyePos);
        if (!double.IsFinite(eye.X) || !double.IsFinite(eye.Y) || !double.IsFinite(eye.Z)) return false;
        double x = Math.Clamp(eye.X, controller.X - 1d, controller.X + 2d);
        double y = Math.Clamp(eye.Y, controller.Y, controller.Y + 3d);
        double z = Math.Clamp(eye.Z, controller.Z - 1d, controller.Z + 2d);
        return eye.SquareDistanceTo(x, y, z) <= 36 && CanAccessFrame(world, controller, player, EnumBlockAccessFlags.Use);
    }

    internal static bool CanAccessFrame(IWorldAccessor world, BlockPos controller, IPlayer player, EnumBlockAccessFlags access)
    {
        if (controller.dimension != 0 || player.Entity?.Pos.Dimension != controller.dimension ||
            world.BlockAccessor.GetChunkAtBlockPos(controller) == null ||
            world.BlockAccessor.GetBlock(controller) is not BlockGroundSurveyor) return false;
        return Cells().All(cell => {
            var pos = controller.AddCopy(cell);
            if (world.BlockAccessor.GetChunkAtBlockPos(pos) == null || !world.Claims.TryAccess(player, pos, access)) return false;
            return pos.Equals(controller) || world.BlockAccessor.GetBlock(pos) is BlockMultiblock part && part.GetControlBlockPos(pos).Equals(controller);
        });
    }

    public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer player, BlockSelection selection)
    {
        if (world.Side != EnumAppSide.Server || player is not IServerPlayer actor) return true;
        var pos = selection.Position;
        if (!CanUse(world, pos, actor)) return true;
        // Existing prototype placements predate the controller entity.
        if (world.BlockAccessor.GetBlockEntity(pos) == null)
        {
            world.BlockAccessor.SpawnBlockEntity("GearwrightWorldspike", pos);
            world.BlockAccessor.GetBlockEntity(pos)?.MarkDirty(true);
        }
        (world.BlockAccessor.GetBlockEntity(pos) as BlockEntityWorldspike)?.Interact(actor);
        return true;
    }

    private static BlockSelection ControllerSelection(BlockSelection selection, Vec3i offset)
    {
        var copy = selection.Clone(); copy.Position = selection.Position.AddCopy(offset);
        copy.HitPosition = selection.HitPosition?.AddCopy(-offset.X, -offset.Y, -offset.Z); return copy;
    }
    public bool MBDoPartialSelection(IWorldAccessor world, BlockPos pos, Vec3i offset) => true;
    public bool MBOnBlockInteractStart(IWorldAccessor world, IPlayer player, BlockSelection selection, Vec3i offset) =>
        OnBlockInteractStart(world, player, ControllerSelection(selection, offset));
    public bool MBOnBlockInteractStep(float seconds, IWorldAccessor world, IPlayer player, BlockSelection selection, Vec3i offset) => false;
    public void MBOnBlockInteractStop(float seconds, IWorldAccessor world, IPlayer player, BlockSelection selection, Vec3i offset) { }
    public bool MBOnBlockInteractCancel(float seconds, IWorldAccessor world, IPlayer player, BlockSelection selection, EnumItemUseCancelReason reason, Vec3i offset) => false;
    public ItemStack MBOnPickBlock(IWorldAccessor world, BlockPos pos, Vec3i offset) => OnPickBlock(world, pos.AddCopy(offset));
    public WorldInteraction[] MBGetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer player, Vec3i offset) =>
        GetPlacedBlockInteractionHelp(world, ControllerSelection(selection, offset), player);
    public BlockSounds MBGetSounds(IBlockAccessor accessor, BlockSelection selection, ItemStack stack, Vec3i offset) =>
        GetSounds(accessor, ControllerSelection(selection, offset), stack);
}

public sealed class BlockBehaviorGroundSurveyorMultiblock : BlockBehaviorMultiblock
{
    public BlockBehaviorGroundSurveyorMultiblock(Block block) : base(block) { }
    public override void OnBlockRemoved(IWorldAccessor world, BlockPos pos, ref EnumHandling handling)
    {
        foreach (var cell in BlockGroundSurveyor.Cells())
        {
            var partPos = pos.AddCopy(cell);
            if (partPos.Equals(pos) || world.BlockAccessor.GetChunkAtBlockPos(partPos) == null) continue;
            if (world.BlockAccessor.GetBlock(partPos) is BlockMultiblock part && part.GetControlBlockPos(partPos).Equals(pos))
                world.BlockAccessor.SetBlock(0, partPos);
        }
        world.BlockAccessor.MarkBlockModified(pos); handling = EnumHandling.PassThrough;
    }
}
