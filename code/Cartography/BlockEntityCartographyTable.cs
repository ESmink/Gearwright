using System;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;

namespace Gearwright.Cartography;

/// <summary>Owns one table's saved document; live map traffic belongs to the cartography service.</summary>
public sealed class BlockEntityCartographyTable : BlockEntity
{
    internal CartographyTableDocument Document { get; private set; } = CartographyTableDocument.Create();
    internal int Facing => CartographyTableGeometry.Facing(Block);
    private IAttribute? preservedNonBytes;
    private bool attached;

    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);
        Attach();
    }

    public override void OnBlockPlaced(ItemStack byItemStack)
    {
        base.OnBlockPlaced(byItemStack);
        if (byItemStack?.Attributes?[CartographyTableDocument.StorageKey] is { } stored)
        {
            ReadState(stored, Api.World);
            Refresh();
        }
        MarkDirty(true);
    }

    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldAccessForResolve)
    {
        base.FromTreeAttributes(tree, worldAccessForResolve);
        ReadState(tree[CartographyTableDocument.StorageKey], worldAccessForResolve);
        if (attached) Refresh();
    }

    private void ReadState(IAttribute? stored, IWorldAccessor world)
    {
        preservedNonBytes = stored != null && stored.GetValue() is not byte[] ? stored.Clone() : null;
        Document = CartographyTableDocument.Load(stored == null ? null : stored.GetValue() as byte[] ?? Array.Empty<byte>());
        if (!Document.CanWrite) world.Logger.Error("[Gearwright] Table at {0}: {1}", Pos, Document.Notice);
    }

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        base.ToTreeAttributes(tree);
        if (preservedNonBytes != null) tree[CartographyTableDocument.StorageKey] = preservedNonBytes.Clone();
        else tree.SetBytes(CartographyTableDocument.StorageKey, Document.Serialize());
    }

    internal void WriteItemState(ItemStack stack)
    {
        if (preservedNonBytes != null) stack.Attributes[CartographyTableDocument.StorageKey] = preservedNonBytes.Clone();
        else stack.Attributes.SetBytes(CartographyTableDocument.StorageKey, Document.Serialize());
    }

    internal void InitializePlacement(IPlayer player, ItemStack stack)
    {
        // An item carrying a saved table is authoritative even when its document is unreadable.
        if (stack.Attributes[CartographyTableDocument.StorageKey] == null && Document.CanWrite)
        {
            Document = Document.WithView(new MapPrototypeSnapshot {
                CenterX = Math.Clamp(player.Entity.Pos.X, 0, 64000000),
                CenterZ = Math.Clamp(player.Entity.Pos.Z, 0, 64000000), Scale = 64,
            });
        }
        Refresh();
        if (Api.Side == EnumAppSide.Server) Api.ModLoader.GetModSystem<CartographyTableSystem>().SelectPlacedSource(this, player);
        MarkDirty(true);
    }

    internal bool CommitMarkers(byte[] validMapMarkerStoreBytes)
    {
        if (!CanCommit()) return false;
        CartographyTableDocument next = Document.WithMarkers(validMapMarkerStoreBytes);
        // Validate the complete bounded document before changing the committed state.
        next.Serialize(); var previous = Document; Document = next;
        try { Api.World.BlockAccessor.GetChunkAtBlockPos(Pos)!.MarkModified(); }
        catch { Document = previous; throw; }
        return true;
    }

    internal bool CommitView(MapPrototypeSnapshot view)
    {
        if (!CanCommit()) return false;
        CartographyTableDocument next = Document.WithView(view);
        next.Serialize(); var previous = Document; Document = next;
        try { Api.World.BlockAccessor.GetChunkAtBlockPos(Pos)!.MarkModified(); }
        catch { Document = previous; throw; }
        return true;
    }

    internal bool CommitMachineMarker(byte[] bytes, MapPrototypeSnapshot view)
    {
        if (!CanCommit()) return false;
        var next = Document.WithMarkers(bytes).WithView(view);
        next.Serialize(); var previous = Document; Document = next;
        try { Api.World.BlockAccessor.GetChunkAtBlockPos(Pos)!.MarkModified(); }
        catch { Document = previous; throw; }
        return true;
    }

    private bool CanCommit() => Document.CanWrite && Api?.Side == EnumAppSide.Server &&
        Api.World.BlockAccessor.GetChunkAtBlockPos(Pos) != null &&
        ReferenceEquals(Api.World.BlockAccessor.GetBlockEntity(Pos), this);

    public override void OnBlockBroken(IPlayer byPlayer)
    {
        Detach(); base.OnBlockBroken(byPlayer);
    }

    public override void OnBlockRemoved()
    {
        Detach(); base.OnBlockRemoved();
    }

    public override void OnBlockUnloaded()
    {
        Detach(); base.OnBlockUnloaded();
    }

    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
    {
        base.GetBlockInfo(forPlayer, dsc);
        if (!Document.CanWrite) dsc.AppendLine(Lang.Get("gearwright:cartography-status-read-only"));
    }

    private void Refresh() { Detach(); Attach(); }
    private void Attach()
    {
        if (attached || Api == null) return;
        Api.ModLoader.GetModSystem<CartographyTableSystem>().Attach(this); attached = true;
    }
    private void Detach()
    {
        if (!attached || Api == null) return;
        attached = false; Api.ModLoader.GetModSystem<CartographyTableSystem>().Detach(this);
    }
}
