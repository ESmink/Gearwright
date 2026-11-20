using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Gearwright.Cartography;
using Newtonsoft.Json;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using static Gearwright.Contracts.PumpRuntimeFixture;

namespace Gearwright.Contracts;

/// <summary>Native upload/visibility and owner lifecycle, beyond the joint-matrix tests.</summary>
internal static class CartographyRendererFixture
{
    internal static void Run(Action<bool, string> check)
    {
        int previousThread = RuntimeEnv.MainThreadId;
        RuntimeEnv.MainThreadId = Environment.CurrentManagedThreadId;
        try
        {
            for (int facing = 0; facing < 4; facing++)
            {
                var shape = JsonConvert.DeserializeObject<Shape>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
                    "runtime-shapes", "cartography-table-mechanism.json")))!;
                var owner = new BlockEntityCartographyTable { Pos = new BlockPos(10, 20, 30) };
                BlockEntity? current = owner;
                var chunk = Stub.Create<IWorldChunk>((_, _) => null);
                var accessor = Stub.Create<IBlockAccessor>((method, _) => method.Name switch {
                    "GetChunkAtBlockPos" => chunk, "GetBlockEntity" => current, _ => null,
                });
                long now = 1000;
                var logger = Stub.Create<ILogger>((_, _) => null);
                var world = Stub.Create<IClientWorldAccessor>((method, _) => method.Name switch {
                    "get_BlockAccessor" => accessor, "get_Logger" => logger, "get_ElapsedMilliseconds" => now, _ => null,
                });
                var active = new HashSet<(IRenderer, EnumRenderStage)>();
                var pending = new Queue<Action>();
                var events = Stub.Create<IClientEventAPI>((method, args) => {
                    if (method.Name == "RegisterRenderer") active.Add(((IRenderer)args![0]!, (EnumRenderStage)args[1]!));
                    if (method.Name == "UnregisterRenderer") active.Remove(((IRenderer)args![0]!, (EnumRenderStage)args[1]!));
                    if (method.Name == "EnqueueMainThreadTask") pending.Enqueue((Action)args![0]!);
                    return null;
                });
                int uploads = 0;
                MeshData? uploaded = null;
                var render = Stub.Create<IRenderAPI>((method, _) => {
                    if (method.Name != "UploadMultiTextureMesh") return null;
                    uploads++; return new MultiTextureMeshRef(Array.Empty<MeshRef>(), Array.Empty<int>());
                });
                var texture = new TextureAtlasPosition { atlasTextureId = 1, x1 = 0, y1 = 0, x2 = 1, y2 = 1 };
                var textureSource = Stub.Create<ITexPositionSource>((method, _) => method.Name switch {
                    "get_Item" => texture, "get_AtlasSize" => new Size2i(256, 256), _ => null,
                });
                Vec3f? bakedRotation = null;
                var tesselator = Stub.Create<ITesselatorAPI>((method, args) => {
                    if (method.Name == "TesselateShape")
                    {
                        var metadata = (TesselationMetaData)args![0]!;
                        bakedRotation = metadata.Rotation.Clone();
                        uploaded = CartographyMeshFixture.Tesselate(metadata, (Shape)args[1]!);
                        args[2] = uploaded;
                    }
                    return method.Name == "GetTextureSource" ? textureSource : null;
                });
                var asset = Stub.Create<IAsset>((method, _) => method.Name == "ToObject" ? shape : null);
                var assets = Stub.Create<IAssetManager>((method, _) => method.Name == "TryGet" ? asset : null);
                var cache = new Dictionary<string, object>();
                var api = Stub.Create<ICoreClientAPI>((method, _) => method.Name switch {
                    "get_World" => world, "get_Event" => events, "get_Render" => render, "get_Tesselator" => tesselator,
                    "get_Assets" => assets, "get_ObjectCache" => cache, "get_Side" => EnumAppSide.Client, _ => null,
                });
                owner.Api = api;
                Set(owner, "Block", new BlockCartographyTable { Code = new("gearwright:cartography-table-north"),
                    Variant = new(new Dictionary<string, string> { ["facing"] = new[] { "north", "east", "south", "west" }[facing] }) });
                CartographyTableRenderer? created = null;
                CartographyTableRenderer.CreateOnMainThread(owner, api, () => true, value => created = value);
                check(created == null && uploads == 0, "Table attachment defers native mesh creation until the main-thread task");
                pending.Dequeue()();
                var controller = created!;
                var util = (AnimationUtil)typeof(CartographyTableRenderer).GetField("animation", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(controller)!;
                check(uploads == 1 && active.Contains((util.renderer, EnumRenderStage.Opaque)) && util.renderer.ShouldRender,
                    $"Facing {facing} enables the uploaded native moving-parts mesh immediately at rest");
                controller.OnRenderFrame(.016f, EnumRenderStage.Opaque);
                double restError = CartographyMeshFixture.Error(shape, uploaded!, bakedRotation!, util.renderer.rotationDeg,
                    util.animator.Matrices, 0, .5, .5, facing);
                check(restError < .0002, $"Facing {facing} native parked mesh stays assembled (maximum vertex error {restError:0.######} model units)");
                var parked = (float[])util.animator.Matrices.Clone();
                controller.Receive(new CartographyTableWork { Session = Guid.NewGuid().ToString("N"), Sequence = 1,
                    Operation = 1, RigVersion = 1, U = .2, V = .8, Scale = 64 });
                now += 300; controller.OnRenderFrame(.016f, EnumRenderStage.Opaque);
                double workError = CartographyMeshFixture.Error(shape, uploaded!, bakedRotation!, util.renderer.rotationDeg,
                    util.animator.Matrices, 9, .2, .8, facing);
                check(workError < .0002, $"Facing {facing} native working mesh follows the actual waypoint rig (maximum vertex error {workError:0.######} model units)");
                check(util.renderer.ShouldRender && !parked.SequenceEqual(util.animator.Matrices) && uploads == 1,
                    "Committed waypoint motion stays visible and changes joints without uploading another mesh");
                double cycleError = 0; long sequence = 1;
                foreach (var target in new[] { (.5, .5), (0d, 1d), (1d, 1d), (0d, 0d), (1d, 0d), (.5, 1d) })
                {
                    var plan = new CartographyTablePlan(target.Item1, target.Item2);
                    long started = now;
                    controller.Receive(new CartographyTableWork { Session = Guid.NewGuid().ToString("N"), Sequence = ++sequence,
                        Operation = 1, RigVersion = 1, U = plan.U, V = plan.V, Scale = 64 });
                    foreach (double nominalFrame in new[] {
                        plan.Segments[0].Frames + plan.Segments[1].Frames * .5,
                        plan.Segments.Take(5).Sum(value => value.Frames) + 2.5,
                        plan.Segments.Take(6).Sum(value => value.Frames) + 1d,
                        plan.Segments.Take(8).Sum(value => value.Frames) + 2.5, plan.Frames - 2.5,
                    })
                    {
                        long age = (long)Math.Round(nominalFrame * 1000 / CartographyTablePlan.Fps);
                        now = started + age;
                        controller.OnRenderFrame(.016f, EnumRenderStage.Opaque);
                        cycleError = Math.Max(cycleError, CartographyMeshFixture.Error(shape, uploaded!, bakedRotation!,
                            util.renderer.rotationDeg, util.animator.Matrices,
                            age * CartographyTablePlan.Fps / 1000d, plan.U, plan.V, facing));
                    }
                }
                check(cycleError < .0002 && uploads == 1,
                    $"Facing {facing} checks every native mesh vertex through six waypoint cycles without rebuilding (maximum error {cycleError:0.######} model units)");
                current = new BlockEntityCartographyTable { Pos = owner.Pos.Copy() };
                controller.OnRenderFrame(.016f, EnumRenderStage.Opaque);
                controller.Dispose();
                check(!util.renderer.ShouldRender && !active.Any(pair => ReferenceEquals(pair.Item1, controller) || ReferenceEquals(pair.Item1, util.renderer)),
                    "Retiring a replaced table unregisters its own native moving-parts renderer");
                int previousUploads = uploads;
                CartographyTableRenderer.CreateOnMainThread(owner, api, () => true, _ => check(false, "A stale owner cannot create a renderer"));
                while (pending.Count > 0) pending.Dequeue()();
                check(uploads == previousUploads, "Replacing a table before its queued initialization prevents any late native upload");
                current = owner;
                CartographyTableRenderer.CreateOnMainThread(owner, api, () => false, _ => check(false, "An obsolete attachment generation cannot create a renderer"));
                while (pending.Count > 0) pending.Dequeue()();
                check(uploads == previousUploads, "A repeated attachment invalidates its older renderer-initialization task");
                var replacement = new BlockEntityCartographyTable { Api = api, Pos = owner.Pos.Copy() };
                Set(replacement, "Block", owner.Block); current = replacement;
                CartographyTableRenderer? replacementRenderer = null;
                CartographyTableRenderer.CreateOnMainThread(replacement, api, () => true, value => replacementRenderer = value);
                pending.Dequeue()();
                var replacementUtil = (AnimationUtil)typeof(CartographyTableRenderer).GetField("animation", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(replacementRenderer)!;
                controller.OnRenderFrame(.016f, EnumRenderStage.Opaque);
                check(replacementUtil.renderer.ShouldRender && active.Contains((replacementUtil.renderer, EnumRenderStage.Opaque)),
                    "Old-owner cleanup leaves the replacement table's native mechanism visible");
                replacementRenderer!.Dispose();
            }
        }
        finally { RuntimeEnv.MainThreadId = previousThread; }
    }
}
