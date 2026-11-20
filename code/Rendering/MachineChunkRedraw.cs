using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace Gearwright.Rendering;

/// <summary>Rebuilds removed machinery after any already queued terrain mesh has landed.</summary>
internal static class MachineChunkRedraw
{
    internal static void AfterRemoval(ICoreAPI? api, BlockPos position, Action? retireAnimation = null)
    {
        if (api is not ICoreClientAPI client) return;
        BlockPos removed = position.Copy();
        // OnBlockRemoved runs before the engine deletes the entity from its chunk.
        // Defer the first request until that removal and the block update finish.
        client.Event.EnqueueMainThreadTask(() =>
        {
            retireAnimation?.Invoke();
            var accessor = client.World.BlockAccessor;
            var visited = new HashSet<(int X, int Y, int Z)>();
            for (int x = -1; x <= 1; x++)
            for (int y = -1; y <= 1; y++)
            for (int z = -1; z <= 1; z++)
            {
                // Bellows and flywheels can extend across a chunk edge or corner.
                BlockPos anchor = removed.AddCopy(x, y, z);
                var key = (Chunk(anchor.X), Chunk(anchor.InternalY), Chunk(anchor.Z));
                if (!visited.Add(key)) continue;
                // The SDK divides block coordinates with integer truncation.
                // A chunk-origin anchor also selects the correct negative chunk.
                anchor.X = key.Item1 * GlobalConstants.ChunkSize;
                anchor.Y = Chunk(anchor.Y) * GlobalConstants.ChunkSize;
                anchor.Z = key.Item3 * GlobalConstants.ChunkSize;
                IWorldChunk? chunk = accessor.GetChunkAtBlockPos(anchor);
                if (chunk == null) continue;
                // MarkBlockDirty redraws the whole chunk. The engine coalesces it
                // with an in-flight rebuild, which may still contain the old mesh.
                accessor.MarkBlockDirty(anchor, () =>
                    client.Event.EnqueueMainThreadTask(() =>
                    {
                        retireAnimation?.Invoke();
                        if (ReferenceEquals(accessor.GetChunkAtBlockPos(anchor), chunk))
                            accessor.MarkBlockDirty(anchor);
                    }, "gearwright-machine-final-redraw"));
            }
        }, "gearwright-machine-removal-redraw");
    }

    private static int Chunk(int coordinate) => (int)Math.Floor(coordinate / (double)GlobalConstants.ChunkSize);
}
