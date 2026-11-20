using System;
using System.Threading;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Gearwright.Rendering;

/// <summary>Stops orphaned callbacks before they can draw freed or reused GPU resources.</summary>
internal abstract class BlockEntityRenderer : IRenderer
{
    private readonly BlockEntity owner;
    private readonly ICoreClientAPI api;
    private readonly EnumRenderStage[] stages;
    // Renderers are constructed on the render thread, where registration is allowed.
    private readonly int renderThreadId = Environment.CurrentManagedThreadId;
    private int disposed;

    protected BlockEntityRenderer(BlockEntity owner, ICoreClientAPI api, params EnumRenderStage[] stages)
    {
        this.owner = owner;
        this.api = api;
        this.stages = stages.Length == 0 ? new[] { EnumRenderStage.Opaque } : stages;
    }

    public abstract double RenderOrder { get; }
    public abstract int RenderRange { get; }

    public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
    {
        if (Volatile.Read(ref disposed) != 0 || Array.IndexOf(stages, stage) < 0) return;
        // A replacement of the same block type at the same position is a new owner.
        // This also covers missed removal notifications and chunk unload/reload.
        var accessor = api.World.BlockAccessor;
        if (accessor.GetChunkAtBlockPos(owner.Pos) == null ||
            !ReferenceEquals(accessor.GetBlockEntity(owner.Pos), owner))
        {
            Dispose();
            if (accessor.GetChunkAtBlockPos(owner.Pos) != null)
                MachineChunkRedraw.AfterRemoval(api, owner.Pos);
            return;
        }
        RenderFrame(deltaTime, stage);
    }

    protected abstract void RenderFrame(float deltaTime, EnumRenderStage stage);
    protected abstract void DisposeResources();

    public void Dispose()
    {
        // Disable every pass immediately, including callbacks already in a frame snapshot.
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        if (Environment.CurrentManagedThreadId == renderThreadId) Release();
        else api.Event.EnqueueMainThreadTask(Release, "gearwright-renderer-dispose");
    }

    private void Release()
    {
        foreach (EnumRenderStage stage in stages) api.Event.UnregisterRenderer(this, stage);
        DisposeResources();
    }
}
