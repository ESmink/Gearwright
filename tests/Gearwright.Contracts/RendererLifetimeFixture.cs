using System;
using System.Collections.Generic;
using System.Threading;
using Gearwright.Mechanics;
using Gearwright.Pneumatics;
using Gearwright.Rendering;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using static Gearwright.Contracts.PumpRuntimeFixture;

namespace Gearwright.Contracts;

internal static class RendererLifetimeFixture
{
    public static void Run(Action<bool, string> check)
    {
        foreach (string loss in new[] { "broken", "replaced", "unloaded", "disposed" })
        {
            var scene = new Scene();
            using var renderer = new Probe(scene.Owner, scene.Api, scene.Trace);
            renderer.OnRenderFrame(.016f, EnumRenderStage.Opaque);
            renderer.OnRenderFrame(.016f, EnumRenderStage.OIT);
            check(renderer.Draws == 2, "A live machine renders both hardware and glass");
            switch (loss)
            {
                case "broken": scene.Current = null; break;
                case "replaced": scene.Current = new TestEntity { Pos = scene.Owner.Pos.Copy() }; break;
                case "unloaded": scene.Loaded = false; break;
                default: renderer.Dispose(); break;
            }
            // Simulate callbacks retained by the engine's current-frame snapshot,
            // including a transparent pass after the block disappears mid-frame.
            renderer.OnRenderFrame(.016f, EnumRenderStage.OIT);
            renderer.OnRenderFrame(.016f, EnumRenderStage.Opaque);
            renderer.Dispose(); renderer.Dispose();
            check(renderer.Draws == 2 && renderer.Releases == 1 && scene.Trace.Count == 3 &&
                scene.Trace[0] == "unregister-Opaque" && scene.Trace[1] == "unregister-OIT" && scene.Trace[2] == "release",
                $"{loss}: stale callbacks stop, every pass unregisters before resources are freed, and cleanup runs once");
        }

        var background = new Scene();
        using (var renderer = new Probe(background.Owner, background.Api, background.Trace))
        {
            var thread = new Thread(() => { renderer.Dispose(); renderer.Dispose(); });
            thread.Start(); thread.Join();
            renderer.OnRenderFrame(.016f, EnumRenderStage.Opaque);
            renderer.OnRenderFrame(.016f, EnumRenderStage.OIT);
            check(renderer.Draws == 0 && renderer.Releases == 0 && background.Trace.Count == 0 && background.Pending.Count == 1,
                "Worker-thread teardown immediately disables draws and queues exactly one main-thread cleanup");
            background.Pending.Dequeue()();
            check(renderer.Releases == 1 && background.Trace.Count == 3,
                "Queued teardown unregisters both render stages and releases resources on the render thread");
        }

        BellowsLifecycle(check);
        PneumaticLifecycle(check);
        LateNativeAnimation(check);
        ChunkRedrawBounds(check);
    }

    private static void ChunkRedrawBounds(Action<bool, string> check)
    {
        foreach (BlockPos position in new[] { new BlockPos(15, 15, 15), new BlockPos(31, 31, 31),
            new BlockPos(-1, 31, -1), new BlockPos(31, 31, 31, 1) })
        {
            static (int, int, int) Key(BlockPos p) => (p.X >> 5, p.InternalY >> 5, p.Z >> 5);
            var chunks = new Dictionary<(int, int, int), IWorldChunk>();
            for (int x = -1; x <= 1; x++)
            for (int y = -1; y <= 1; y++)
            for (int z = -1; z <= 1; z++)
                chunks.TryAdd(Key(position.AddCopy(x, y, z)), Stub.Create<IWorldChunk>((_, _) => null));
            var pending = new Queue<Action>();
            var completed = new Queue<Action>();
            var dirty = new List<(int, int, int)>();
            int writes = 0;
            var accessor = Stub.Create<IBlockAccessor>((method, args) =>
            {
                if (method.Name == "GetChunkAtBlockPos") return chunks.GetValueOrDefault(Key((BlockPos)args![0]!));
                if (method.Name == "MarkBlockDirty")
                {
                    BlockPos anchor = (BlockPos)args![0]!;
                    // Match the installed ClientWorldMap.MarkBlockDirty divisions.
                    dirty.Add((anchor.X / 32, anchor.InternalY / 32, anchor.Z / 32));
                    if (args[1] is Action callback) completed.Enqueue(callback);
                }
                if (method.Name is "SetBlock" or "ExchangeBlock" or "RemoveBlockEntity") writes++;
                return null;
            });
            var world = Stub.Create<IClientWorldAccessor>((method, _) => method.Name == "get_BlockAccessor" ? accessor : null);
            var events = Stub.Create<IClientEventAPI>((method, args) =>
            { if (method.Name == "EnqueueMainThreadTask") pending.Enqueue((Action)args![0]!); return null; });
            var api = Stub.Create<ICoreClientAPI>((method, _) => method.Name switch
            { "get_Event" => events, "get_World" => world, _ => null });
            int expected = position.X == 15 ? 1 : 8;
            var replacedChunk = Key(position);
            MachineChunkRedraw.AfterRemoval(api, position);
            position.X += 128; // A caller reusing its BlockPos must not move the repair.
            check(dirty.Count == 0 && pending.Count == 1, "Chunk repair waits until the removal callback returns");
            pending.Dequeue()();
            check(dirty.Count == expected && new HashSet<(int, int, int)>(dirty).Count == expected,
                $"Whole-chunk repair visits exactly {expected} affected chunks once, including negative coordinates and dimensions");
            chunks[replacedChunk] = Stub.Create<IWorldChunk>((_, _) => null);
            while (completed.Count > 0) completed.Dequeue()();
            check(dirty.Count == expected, "The follow-up redraw waits for terrain completion and a main-thread task");
            while (pending.Count > 0) pending.Dequeue()();
            check(dirty.Count == 2 * expected - 1 && completed.Count == 0 && writes == 0,
                "Repair stops after one final redraw per surviving chunk, skips reloaded chunks, and never edits blocks or entities");
            dirty.Clear(); chunks.Clear();
            MachineChunkRedraw.AfterRemoval(api, position);
            pending.Dequeue()();
            check(dirty.Count == 0 && completed.Count == 0, "Removal from an unloaded area schedules no terrain work");
        }
        int serverCalls = 0;
        var server = Stub.Create<ICoreAPI>((_, _) => { serverCalls++; return null; });
        MachineChunkRedraw.AfterRemoval(server, new BlockPos(0, 0, 0));
        check(serverCalls == 0, "Removal redraw never touches the server world or its saved state");
    }

    private static void LateNativeAnimation(Action<bool, string> check)
    {
        int previousMainThread = RuntimeEnv.MainThreadId;
        RuntimeEnv.MainThreadId = Environment.CurrentManagedThreadId;
        try
        {
            var owner = new BlockEntityMechPoweredBellows { Pos = new BlockPos(15, 15, 15) };
            var scene = new Scene(owner);
            var animation = new BlockEntityAnimationUtil(scene.Api, owner);
            Set(owner, "animUtil", animation);
            AnimatableRenderer? late = null;
            Exception? initializationError = null;
            var thread = new Thread(() =>
            {
                try
                {
                    late = new AnimatableRenderer(scene.Api, owner.Pos.ToVec3d(), new Vec3f(), null!,
                        new() { ["bellowing"] = new AnimationMetaData() }, new MeshData(4, 6), EnumRenderStage.Opaque);
                }
                catch (Exception exception) { initializationError = exception; }
            });
            thread.Start(); thread.Join();
            if (initializationError != null) throw initializationError;
            animation.renderer = late!;
            Action upload = scene.Pending.Dequeue();
            animation.Dispose();
            MachineChunkRedraw.AfterRemoval(scene.Api, owner.Pos, () => LargeBellowsSystem.RetireLegacyAnimation(owner));
            scene.Current = null;
            scene.Pending.Dequeue()(); // Removal happens before the pending GPU upload.
            upload();
            check(late!.ShouldRender && scene.Active.Contains(late),
                "SDK reproduction: a queued native animation upload can register a visible renderer after disposal");

            // A replacement at the same position must keep its own animation.
            var replacement = new BlockEntityMechPoweredBellows { Api = scene.Api, Pos = owner.Pos.Copy() };
            var replacementAnimation = new BlockEntityAnimationUtil(scene.Api, replacement);
            Set(replacement, "animUtil", replacementAnimation);
            var replacementRenderer = new AnimatableRenderer(scene.Api, replacement.Pos.ToVec3d(), new Vec3f(), null!,
                new() { ["bellowing"] = new AnimationMetaData() }, new MeshData(4, 6), EnumRenderStage.Opaque);
            replacementAnimation.renderer = replacementRenderer;
            scene.Current = replacement;
            scene.Retessellated.Dequeue()();
            scene.Pending.Dequeue()();
            check(!late.ShouldRender && !scene.Active.Contains(late) && scene.DirtyRequests == 2,
                "Post-removal terrain completion retires the resurrected native renderer and requests a fresh whole-chunk rebuild");
            check(replacementRenderer.ShouldRender && scene.Active.Contains(replacementRenderer),
                "Delayed cleanup targets the retired bellows, preserving a replacement's native animation");
            replacementAnimation.Dispose();
        }
        finally { RuntimeEnv.MainThreadId = previousMainThread; }
    }

    private static void BellowsLifecycle(Action<bool, string> check)
    {
        foreach (string loss in new[] { "broken", "removed", "unloaded" })
        {
            var scene = new Scene();
            Set(scene.Owner, "Block", new Block { Code = new("gearwright:automatic-bellow-north"),
                Variant = new(new Dictionary<string, string> { ["side"] = "north" }) });
            var bellows = new BEBehaviorLargeBellows(scene.Owner);
            scene.Owner.Behaviors.Add(bellows);
            bellows.Initialize(scene.Api, JsonObject.FromJson("{}"));
            IRenderer first = scene.Registered[0];
            bellows.Initialize(scene.Api, JsonObject.FromJson("{}"));
            check(scene.Active.Count == 1 && !scene.Active.Contains(first),
                "Reinitializing the Automatic Bellow releases its previous renderer before registering the replacement");
            first.OnRenderFrame(.016f, EnumRenderStage.Opaque);
            IRenderer current = scene.Registered[1];
            switch (loss)
            {
                case "broken": scene.Owner.OnBlockBroken(); break;
                case "removed": scene.Owner.OnBlockRemoved(); break;
                default: scene.Owner.OnBlockUnloaded(); break;
            }
            check(scene.Active.Count == 0, $"Automatic Bellow {loss} immediately unregisters its moving model");
            current.OnRenderFrame(.016f, EnumRenderStage.Opaque);
            scene.Owner.OnBlockRemoved(); scene.Owner.OnBlockUnloaded();
            check(scene.Trace.Count == 2, "Repeated entity lifecycle notifications do not dispose the same renderer twice");
        }
    }

    private static void PneumaticLifecycle(Action<bool, string> check)
    {
        foreach (bool accumulator in new[] { false, true })
        foreach (string loss in new[] { "broken", "removed", "unloaded" })
        {
            BlockEntity owner = accumulator ? new BlockEntityPneumaticAirIntake() : new BlockEntityPneumaticTransport();
            owner.Pos = new BlockPos(0, 0, 0);
            Set(owner, "Block", new Block { Code = new(accumulator
                ? "gearwright:pneumatic-accumulator" : "gearwright:pneumatic-sender") });
            var scene = new Scene(owner);
            owner.Initialize(scene.Api);
            IRenderer first = scene.Registered.FindLast(renderer => renderer is PneumaticRenderer)!;
            owner.Initialize(scene.Api);
            check(scene.Active.Count == 2 && !scene.Active.Contains(first),
                "Reinitializing a pneumatic machine retains one model and one shared airflow renderer");
            first.OnRenderFrame(.016f, EnumRenderStage.Opaque);
            first.OnRenderFrame(.016f, EnumRenderStage.OIT);
            IRenderer current = scene.Registered.FindLast(renderer => renderer is PneumaticRenderer)!;
            switch (loss)
            {
                case "broken": owner.OnBlockBroken(); break;
                case "removed": owner.OnBlockRemoved(); break;
                default: owner.OnBlockUnloaded(); break;
            }
            check(scene.Active.Count == 0,
                $"Pneumatic {(accumulator ? "Accumulator" : "Sender")} {loss} releases hardware, glass and the last airflow owner");
            current.OnRenderFrame(.016f, EnumRenderStage.Opaque);
            current.OnRenderFrame(.016f, EnumRenderStage.OIT);
            int unregisters = scene.Trace.Count;
            owner.OnBlockRemoved(); owner.OnBlockUnloaded();
            check(scene.Trace.Count == unregisters, "Repeated pneumatic lifecycle callbacks do not release resources twice");
        }
    }

    private sealed class Probe : BlockEntityRenderer
    {
        private readonly List<string> trace;
        public int Draws, Releases;
        public Probe(BlockEntity owner, ICoreClientAPI api, List<string> trace)
            : base(owner, api, EnumRenderStage.Opaque, EnumRenderStage.OIT) => this.trace = trace;
        public override double RenderOrder => .5;
        public override int RenderRange => 48;
        protected override void RenderFrame(float deltaTime, EnumRenderStage stage) => Draws++;
        protected override void DisposeResources() { Releases++; trace.Add("release"); }
    }

    private sealed class TestEntity : BlockEntity { }

    private sealed class Scene
    {
        public readonly BlockEntity Owner;
        public BlockEntity? Current;
        public bool Loaded = true;
        public readonly List<string> Trace = new();
        public readonly Queue<Action> Pending = new();
        public readonly Queue<Action> Retessellated = new();
        public int DirtyRequests;
        public readonly List<IRenderer> Registered = new();
        public readonly HashSet<IRenderer> Active = new();
        public readonly ICoreClientAPI Api;

        public Scene(BlockEntity? owner = null)
        {
            Owner = owner ?? new TestEntity { Pos = new BlockPos(0, 0, 0) };
            Current = Owner;
            int renderThread = Environment.CurrentManagedThreadId;
            IWorldChunk chunk = Stub.Create<IWorldChunk>((_, _) => null);
            var accessor = Stub.Create<IBlockAccessor>((method, args) =>
            {
                if (method.Name == "GetBlockEntity") return Current;
                if (method.Name == "GetChunkAtBlockPos") return Loaded ? chunk : null;
                if (method.Name == "MarkBlockDirty")
                {
                    DirtyRequests++;
                    if (args![1] is Action callback) Retessellated.Enqueue(callback);
                }
                return null;
            });
            var world = Stub.Create<IClientWorldAccessor>((method, _) => method.Name switch
            { "get_BlockAccessor" => accessor, _ => null });
            var events = Stub.Create<IClientEventAPI>((method, args) =>
            {
                if (method.Name == "EnqueueMainThreadTask") { Pending.Enqueue((Action)args![0]!); return null; }
                if (method.Name == "RegisterGameTickListener") return 1L;
                if (method.Name is "RegisterRenderer" or "UnregisterRenderer")
                {
                    if (Environment.CurrentManagedThreadId != renderThread)
                        throw new InvalidOperationException("Engine renderer registration is main-thread only.");
                    var renderer = (IRenderer)args![0]!;
                    if (method.Name == "RegisterRenderer") { Registered.Add(renderer); Active.Add(renderer); }
                    else { Active.Remove(renderer); Trace.Add("unregister-" + args[1]); }
                }
                return null;
            });
            var render = Stub.Create<IRenderAPI>((method, _) => method.Name == "UploadMultiTextureMesh"
                ? new MultiTextureMeshRef(Array.Empty<MeshRef>(), Array.Empty<int>()) : null);
            Api = Stub.Create<ICoreClientAPI>((method, _) => method.Name switch
            { "get_World" => world, "get_Event" => events, "get_Render" => render, "get_Side" => EnumAppSide.Client, _ => null });
            Owner.Api = Api;
        }
    }
}
