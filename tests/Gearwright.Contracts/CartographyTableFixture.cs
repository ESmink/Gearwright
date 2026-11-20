using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Gearwright.Cartography;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using static Gearwright.Contracts.PumpRuntimeFixture;

namespace Gearwright.Contracts;

internal static class CartographyTableFixture
{
    internal static void Run(Action<bool, string> check)
    {
        Persistence(check); Geometry(check); Ownership(check); Placement(check); VariantPlacement(check); SoundSelections(check); BlockEntityPersistence(check);
    }

    private static void Persistence(Action<bool, string> check)
    {
        byte[] fixture = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", "cartography-table-schema1.json"));
        var first = CartographyTableDocument.Load(fixture);
        check(first.CanWrite && first.CenterX == 512.5 && first.CenterZ == 768.5 && first.Scale == 128 &&
            first.Markers.All.Single().Title == "Fixture copper", "The oldest table schema loads its independent viewport and marker library");
        var library = first.Markers; library.Remove(library.All.Single().Id);
        var next = first.WithMarkers(library.Serialize()).WithView(new MapPrototypeSnapshot { CenterX = 1024, CenterZ = 2048, Scale = 256 });
        var json = JObject.Parse(Encoding.UTF8.GetString(next.Serialize()));
        check(json["futureTableField"]?["keep"]?.Value<int>() == 23 && json["view"]?["futureViewField"]?["keep"]?.Value<bool>() == true &&
            json["markers"]?["futureLibraryField"]?["keep"]?.Value<bool>() == true,
            "Viewport and marker commits preserve unknown table, view and library fields");
        var again = CartographyTableDocument.Load(CartographyTableDocument.Load(next.Serialize()).Serialize());
        check(again.CanWrite && again.CenterX == 1024 && again.CenterZ == 2048 && again.Scale == 256 && again.Markers.All.Length == 0 &&
            first.Markers.All.Length == 1 && first.CenterX == 512.5,
            "Two independent tables and immutable prior revisions survive a complete save/load/save/load round trip");
        var retained = JObject.Parse(Encoding.UTF8.GetString(first.WithView(new MapPrototypeSnapshot { CenterX = 1, CenterZ = 2 }).Serialize()));
        check(retained["markers"]?["markers"]?[0]?["futureMarkerField"]?["keep"]?.Value<int>() == 17,
            "Changing a table viewport preserves unknown existing marker fields");
        foreach (byte[] invalid in new[] { Array.Empty<byte>(), new byte[] { 0xff }, Encoding.UTF8.GetBytes("{"),
            Encoding.UTF8.GetBytes("{\"format\":\"gearwright-cartography-table\",\"schemaVersion\":2}"),
            Encoding.UTF8.GetBytes("{\"format\":\"gearwright-cartography-table\",\"schemaVersion\":1,\"view\":{\"scale\":0}}"),
            Encoding.UTF8.GetBytes("{\"format\":\"gearwright-cartography-table\",\"schemaVersion\":1,\"schemaVersion\":1}"),
            Encoding.UTF8.GetBytes("{\"format\":\"gearwright-cartography-table\",\"schemaVersion\":1,\"markers\":{\"schemaVersion\":99}}") })
        {
            byte[] original = (byte[])invalid.Clone(); var locked = CartographyTableDocument.Load(invalid);
            var unchanged = locked.WithView(new MapPrototypeSnapshot()).WithMarkers(MapMarkerStore.Create().Serialize());
            check(!locked.CanWrite && unchanged.Serialize().SequenceEqual(original) && invalid.SequenceEqual(original),
                "Malformed and newer table or nested-marker schemas remain byte-exact and reject all commits");
        }
        var missing = CartographyTableDocument.Load(Encoding.UTF8.GetBytes("{\"format\":\"gearwright-cartography-table\",\"schemaVersion\":1}"));
        check(missing.CanWrite && missing.Scale == 64 && missing.Markers.All.Length == 0,
            "Missing optional table fields receive explicit defaults");
        check(MapMarkerStore.StorageKey == "gearwright:cartography-markers" && CartographyTableDocument.StorageKey == "cartographyTableState",
            "A placed table's persistence never consumes or renames the prototype's global marker storage");
    }

    private static BlockCartographyTable Table(int facing = 0) => new() {
        Code = new AssetLocation("gearwright:cartography-table-" + new[] { "north", "east", "south", "west" }[facing]),
        BlockId = 10 + facing, Variant = new(new Dictionary<string, string> { ["facing"] = new[] { "north", "east", "south", "west" }[facing] }),
        BlockBehaviors = Array.Empty<BlockBehavior>(), CollisionBoxes = Array.Empty<Cuboidf>(),
    };

    private static void Geometry(Action<bool, string> check)
    {
        for (int facing = 0; facing < 4; facing++)
        {
            Vec3i[] cells = CartographyTableGeometry.Cells(facing);
            var plane = CartographyTableGeometry.Plane(new BlockPos(0, 0, 0), facing);
            double right = plane.U.X * plane.Normal.Z - plane.U.Z * plane.Normal.X;
            check(cells.Length == 4 && cells.Select(c => c.ToString()).Distinct().Count() == 4 && cells.Min(c => c.Y) == 0 && cells.Max(c => c.Y) == 1 &&
                cells.Max(c => c.X) - cells.Min(c => c.X) == (facing % 2 == 0 ? 1 : 0) &&
                cells.Max(c => c.Z) - cells.Min(c => c.Z) == (facing % 2 == 0 ? 0 : 1),
                $"Facing {facing} occupies exactly two wide by two high by one deep cells");
            check(right > 0 && Math.Abs(plane.U.Dot(plane.V)) < 1e-9,
                $"Facing {facing} gives the paper the front viewer's right and an orthogonal uphill direction");
            var parked = new Vec3d(
                plane.Origin.X + plane.U.X * CartographyTableGeometry.Width / 2 + plane.V.X * 13.9 / 16 + plane.Normal.X * 3.065 / 16,
                plane.Origin.Y + plane.U.Y * CartographyTableGeometry.Width / 2 + plane.V.Y * 13.9 / 16 + plane.Normal.Y * 3.065 / 16,
                plane.Origin.Z + plane.U.Z * CartographyTableGeometry.Width / 2 + plane.V.Z * 13.9 / 16 + plane.Normal.Z * 3.065 / 16);
            check(cells.Any(cell => CartographyTableGeometry.ForPart(facing, new Vec3i(-cell.X, -cell.Y, -cell.Z))
                .Any(box => box.Contains(parked.X - cell.X, parked.Y - cell.Y, parked.Z - cell.Z))),
                $"Facing {facing} includes the raised parked drafting assembly in physical bounds");
            foreach (Vec3i cell in cells)
            {
                var boxes = CartographyTableGeometry.ForPart(facing, new Vec3i(-cell.X, -cell.Y, -cell.Z));
                check(boxes.Length > 0 && boxes.All(box => box.X1 >= 0 && box.Y1 >= 0 && box.Z1 >= 0 &&
                    box.X2 <= 1 && box.Y2 <= 1 && box.Z2 <= 1 && box.X2 > box.X1 && box.Y2 > box.Y1 && box.Z2 > box.Z1),
                    $"Facing {facing} clips nonempty collision and selection bounds into occupied part {cell}");
            }
        }
        var anchorBoxes = CartographyTableGeometry.ForPart(0, new Vec3i());
        check(!anchorBoxes.Any(box => box.Contains(.9, .25, .4)), "The table keeps the central space under its desk open");
    }

    private static void Ownership(Action<bool, string> check)
    {
        var table = Table(); var anchor = new BlockPos(10, 10, 10);
        var blocks = new Dictionary<BlockPos, Block> { [anchor] = table };
        var chunk = Stub.Create<IWorldChunk>((_, _) => null);
        var host = new BlockEntityCartographyTable { Pos = anchor };
        Set(host, "Block", table);
        var removed = new List<BlockPos>();
        var accessor = Stub.Create<IBlockAccessor>((method, args) => {
            BlockPos? pos = args?.OfType<BlockPos>().FirstOrDefault();
            if (method.Name == "SetBlock") { removed.Add(pos!.Copy()); blocks.Remove(pos); }
            return method.Name switch { "GetChunkAtBlockPos" => chunk, "GetBlock" => blocks.GetValueOrDefault(pos!) ?? new Block(),
                "GetBlockEntity" => pos!.Equals(anchor) ? host : null, _ => null };
        });
        var world = Stub.Create<IWorldAccessor>((m, _) => m.Name == "get_BlockAccessor" ? accessor : null);
        BlockPos owned = anchor.AddCopy(1, 0, 0), foreign = anchor.AddCopy(0, 1, 0), replaced = anchor.AddCopy(1, 1, 0);
        blocks[owned] = new BlockMultiblock { OffsetInv = new Vec3i(-1, 0, 0) };
        blocks[foreign] = new BlockMultiblock { OffsetInv = new Vec3i(0, 0, 1) };
        blocks[replaced] = new Block { BlockId = 99 };
        check(BlockCartographyTable.IsOwnedPart(accessor, owned, anchor) && !BlockCartographyTable.IsOwnedPart(accessor, foreign, anchor) &&
            !BlockCartographyTable.IsOwnedPart(accessor, replaced, anchor) && ReferenceEquals(BlockCartographyTable.Resolve(accessor, owned), host),
            "Part resolution accepts the controller's verified part and rejects foreign or replaced cells");
        var handling = EnumHandling.PassThrough;
        new BlockBehaviorCartographyMultiblock(table).OnBlockRemoved(world, anchor, ref handling);
        check(removed.Count == 1 && removed[0].Equals(owned) && blocks.ContainsKey(foreign) && blocks.ContainsKey(replaced),
            "Removing a table clears only its own parts and preserves another controller and an unrelated replacement");
    }

    private static void Placement(Action<bool, string> check)
    {
        for (int facing = 0; facing < 4; facing++)
        foreach (string blocked in new[] { "clear", "claim", "unloaded", "occupied", "entity", "outside", "dimension" })
        {
            var table = Table(facing); var anchor = new BlockPos(10, 10, 10);
            if (blocked == "dimension") anchor.dimension = 1;
            BlockPos affected = anchor.AddCopy(CartographyTableGeometry.Cells(facing)[3]);
            var chunk = Stub.Create<IWorldChunk>((_, _) => null); int writes = 0;
            var air = new Block { Replaceable = 10000 }; var solid = new Block { Replaceable = 0 };
            var accessor = Stub.Create<IBlockAccessor>((method, args) => {
                BlockPos? pos = args?.OfType<BlockPos>().FirstOrDefault();
                if (method.Name == "SetBlock") writes++;
                bool hit = pos?.Equals(affected) == true;
                return method.Name switch { "IsValidPos" => !(hit && blocked == "outside"),
                    "GetChunkAtBlockPos" => hit && blocked == "unloaded" ? null : chunk,
                    "GetBlock" => hit && blocked == "occupied" ? solid : air, _ => null };
            });
            var claims = Stub.Create<ILandClaimAPI>((m, a) => m.Name == "TryAccess" ? !(blocked == "claim" && ((BlockPos)a![1]!).Equals(affected)) : null);
            var player = Stub.Create<IPlayer>((_, _) => null);
            var world = Stub.Create<IWorldAccessor>((m, a) => m.Name switch { "get_BlockAccessor" => accessor, "get_Claims" => claims,
                "GetIntersectingEntities" => blocked == "entity" && ((BlockPos)a![0]!).Equals(affected) ? new Entity[] { new EntityPlayer() } : Array.Empty<Entity>(), _ => null });
            string failure = "";
            bool allowed = table.CanPlaceBlock(world, player, new BlockSelection { Position = anchor }, ref failure);
            check(blocked == "clear" ? allowed && writes == 0 : !allowed && writes == 0 && failure != "",
                $"Facing {facing} validates the complete {blocked} footprint before writing any blocks");
        }
    }

    private static void VariantPlacement(Action<bool, string> check)
    {
        var asset = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "runtime-blocktypes", "cartography-table.json")));
        string[] names = { "north", "east", "south", "west" };
        var variants = Enumerable.Range(0, 4).Select(Table).ToArray();
        var behaviors = new BlockBehaviorCartographyMultiblock[4];
        for (int index = 0; index < 4; index++)
        {
            behaviors[index] = new BlockBehaviorCartographyMultiblock(variants[index]);
            behaviors[index].Initialize(new JsonObject(asset["behaviors"]![0]!["propertiesByType"]!["*-" + names[index]]!.DeepClone()));
            variants[index].BlockBehaviors = new BlockBehavior[] { behaviors[index] };
        }
        for (int facing = 0; facing < 4; facing++)
        foreach (int held in Enumerable.Range(0, 4))
        {
            var anchor = new BlockPos(20, 10, 20);
            var placed = new Dictionary<BlockPos, Block>();
            var chunk = Stub.Create<IWorldChunk>((_, _) => null);
            var air = new Block { Replaceable = 10000 };
            var part = new BlockMultiblock { BlockId = 100 };
            IWorldAccessor? world = null;
            var accessor = Stub.Create<IBlockAccessor>((method, args) => {
                BlockPos? pos = args?.OfType<BlockPos>().FirstOrDefault();
                if (method.Name == "SetBlock")
                {
                    int id = (int)args![0]!;
                    Block block = variants.FirstOrDefault(value => value.BlockId == id) ?? (Block)part;
                    placed[pos!.Copy()] = block;
                    if (block is BlockCartographyTable)
                    {
                        var handling = EnumHandling.PassThrough;
                        behaviors[Array.IndexOf(variants, block)].OnBlockPlaced(world!, pos, ref handling);
                    }
                }
                return method.Name switch { "IsValidPos" => true, "GetChunkAtBlockPos" => chunk,
                    "GetBlock" => placed.GetValueOrDefault(pos!) ?? air, _ => null };
            });
            var entity = new EntityPlayer();
            Vec3d front = CartographyTableGeometry.Direction(facing, new Vec3d(0, 0, -4));
            entity.Pos.X = anchor.X + .5 + front.X; entity.Pos.Z = anchor.Z + .5 + front.Z;
            var player = Stub.Create<IPlayer>((method, _) => method.Name == "get_Entity" ? entity : null);
            var claims = Stub.Create<ILandClaimAPI>((method, _) => method.Name == "TryAccess" ? true : null);
            world = Stub.Create<IWorldAccessor>((method, args) => {
                if (method.Name == "GetBlock" && args![0] is AssetLocation code)
                {
                    return variants.FirstOrDefault(value => value.Code.Equals(code)) ??
                        (code.Path.StartsWith("multiblock-", StringComparison.Ordinal) ? (Block)part : null);
                }
                return method.Name switch { "get_BlockAccessor" => accessor, "get_Claims" => claims,
                    "GetIntersectingEntities" => Array.Empty<Entity>(), _ => null };
            });
            string failure = "";
            bool success = variants[held].TryPlaceBlock(world, player, new ItemStack(variants[held]),
                new BlockSelection { Position = anchor, Face = BlockFacing.UP }, ref failure);
            check(success && failure == "" && placed.GetValueOrDefault(anchor) == variants[facing],
                $"Held {names[held]} table places facing {names[facing]} through its full dashed asset ID (failure: {failure})");
            var expected = CartographyTableGeometry.Cells(facing).Select(cell => anchor.AddCopy(cell)).ToHashSet();
            check(success && placed.Count == 4 && expected.SetEquals(placed.Keys),
                $"Native multiblock behavior places exactly the four {names[facing]} table cells");
            check(variants[facing].GetDrops(world, anchor, player).Single().Block == variants[0] &&
                variants[facing].OnPickBlock(world, anchor).Block == variants[0],
                $"Facing {names[facing]} drops and picks the full canonical cartography-table-north item");
        }
    }

    private static void SoundSelections(Action<bool, string> check)
    {
        for (int facing = 0; facing < 4; facing++)
        {
            var table = Table(facing); table.Sounds = new BlockSounds();
            var controller = new BlockPos(20, 10, 20);
            var accessor = Stub.Create<IBlockAccessor>((method, args) => method.Name == "GetBlock" &&
                args![0] is BlockPos pos && pos.Equals(controller) ? table : null);
            foreach (var cell in CartographyTableGeometry.Cells(facing).Skip(1))
            foreach (Vec3d? hit in new Vec3d?[] { null, new(.2, .4, .6) })
            {
                var part = new BlockMultiblock { OffsetInv = new Vec3i(-cell.X, -cell.Y, -cell.Z) };
                var position = controller.AddCopy(cell);
                var selection = new BlockSelection { Position = position, HitPosition = hit!, Face = BlockFacing.UP };
                var original = selection.Clone();
                try
                {
                    BlockSounds sounds = part.GetSounds(accessor, selection);
                    check(ReferenceEquals(sounds, table.Sounds) && selection.Position.Equals(original.Position) &&
                        (hit == null ? selection.HitPosition == null : selection.HitPosition.Equals(original.HitPosition)),
                        $"Facing {facing} forwards native multiblock sound lookup with {(hit == null ? "no hit point" : "a hit point")} without changing its caller");
                }
                catch (NullReferenceException)
                { check(false, "Native sound lookup with a partial selection must not crash inside the table"); }
            }
        }
    }

    private static void BlockEntityPersistence(Action<bool, string> check)
    {
        var host = new BlockEntityCartographyTable { Pos = new BlockPos(1, 2, 3) };
        Set(host, "Block", Table()); int saved = 0, broadcasts = 0;
        var logger = Stub.Create<ILogger>((_, _) => null);
        var chunk = Stub.Create<IWorldChunk>((m, _) => { if (m.Name == "MarkModified") saved++; return null; });
        bool loaded = true, owner = true;
        var accessor = Stub.Create<IBlockAccessor>((m, _) => {
            if (m.Name == "MarkBlockEntityDirty") broadcasts++;
            return m.Name switch { "GetChunkAtBlockPos" => loaded ? chunk : null, "GetBlockEntity" => owner ? host : null, _ => null };
        });
        var world = Stub.Create<IWorldAccessor>((m, _) => m.Name switch { "get_Logger" => logger, "get_BlockAccessor" => accessor, _ => null });
        host.Api = Stub.Create<ICoreAPI>((m, _) => m.Name switch { "get_World" => world, "get_Side" => EnumAppSide.Server, _ => null });
        check(host.CommitView(new MapPrototypeSnapshot { CenterX = 20, CenterZ = 30, Scale = 128 }) && saved == 1 && broadcasts == 0,
            "A live viewport commit marks its owning chunk for saving without broadcasting the marker document");
        var savedTree = new TreeAttribute(); host.ToTreeAttributes(savedTree);
        var loadedHost = new BlockEntityCartographyTable { Pos = host.Pos.Copy() }; Set(loadedHost, "Block", Table());
        loadedHost.FromTreeAttributes(savedTree, world);
        ItemStack[] drops = Table().GetDrops(world, host.Pos, null!);
        var picked = Table().MBOnPickBlock(world, host.Pos.AddCopy(1, 0, 0), new Vec3i(-1, 0, 0));
        var carried = CartographyTableDocument.Load(drops.Single().Attributes.GetBytes(CartographyTableDocument.StorageKey));
        check(loadedHost.Document.CenterX == 20 && carried.CenterZ == 30 && carried.Scale == 128 &&
            picked.Attributes.GetBytes(CartographyTableDocument.StorageKey).SequenceEqual(host.Document.Serialize()),
            "The block tree, single dropped table and part pick-block all retain the same independent saved viewport");
        owner = false;
        check(!host.CommitView(new MapPrototypeSnapshot()) && saved == 1, "A replaced table cannot commit state through a retained reference");
        owner = true; loaded = false;
        check(!host.CommitMarkers(MapMarkerStore.Create().Serialize()) && saved == 1, "An unloaded table cannot commit markers");
        loaded = true;
        foreach (IAttribute value in new IAttribute[] { new StringAttribute("unsupported-attribute"), new TreeAttribute() })
        {
            var tree = new TreeAttribute(); tree[CartographyTableDocument.StorageKey] = value;
            host.FromTreeAttributes(tree, world);
            var output = new TreeAttribute(); host.ToTreeAttributes(output);
            var item = new ItemStack(Table()); host.WriteItemState(item);
            check(!host.Document.CanWrite && output[CartographyTableDocument.StorageKey].Equals(world, value) &&
                item.Attributes[CartographyTableDocument.StorageKey].Equals(world, value) && !host.CommitView(new MapPrototypeSnapshot()),
                "Malformed non-byte table attributes survive block saves and item drops unchanged with writes disabled");
        }
        byte[] future = Encoding.UTF8.GetBytes("{\"format\":\"gearwright-cartography-table\",\"schemaVersion\":9,\"future\":17}");
        var futureTree = new TreeAttribute(); futureTree.SetBytes(CartographyTableDocument.StorageKey, future);
        host.FromTreeAttributes(futureTree, world);
        var pick = new ItemStack(Table()); host.WriteItemState(pick);
        check(pick.Attributes.GetBytes(CartographyTableDocument.StorageKey).SequenceEqual(future),
            "A newer table document retains its original bytes when the block becomes an item");
    }
}
