using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace Gearwright.Foundry;

/// <summary>Track only cavities actually fed by a casting gutter. The native
/// mold remains the sole owner of its metal and its completed castings.</summary>
public sealed class CastingRecovery(BlockEntity owner) : BlockEntityBehavior(owner)
{
    internal const string Key="gearwrightCastingMold";
    private int sides;
    private ITreeAttribute? template;
    private IAttribute? frozen;
    private long listener;
    private long nextUpdate;
    internal bool Writable => frozen==null;

    public override void Initialize(ICoreAPI api, JsonObject properties)
    {
        base.Initialize(api,properties);
        Listen();
    }
    private void Listen()
    {
        if (Api?.Side==EnumAppSide.Server && Writable && sides!=0 && listener==0)
            listener=Blockentity.RegisterGameTickListener(_=>Check(false),1000);
    }
    internal void Filled(int side)
    {
        if (!Writable) return;
        sides |= 1<<side;
        Listen();
    }
    // Keep every debit durable, but batch client redraws across a pour.
    // Always publish the final unit, including a partial at the end of a run.
    internal void UpdatePour(ILiquidMetalSink sink,bool final)
    {
        long now=Api.World.ElapsedMilliseconds;
        if (final || now>=nextUpdate)
        {
            nextUpdate=now+250;
            sink.OnPourOver();
        }
        else Api.World.BlockAccessor.GetChunkAtBlockPos(Pos)?.MarkModified();
    }

    internal void Check(bool removed)
    {
        if (Api?.Side!=EnumAppSide.Server || !Writable || sides==0) return;
        int previous=sides;
        for (int i=0;i<2;i++)
        {
            if ((sides & 1<<i)==0) continue;
            bool right=i==1;
            ItemStack? content;
            bool full,hardened,shattered,liquid;
            int units;
            if (Blockentity is BlockEntityIngotMold pair)
            {
                if (pair.BeingChiseled && !removed) continue;
                content=right ? pair.ContentsRight : pair.ContentsLeft;
                units=right ? pair.FillLevelRight : pair.FillLevelLeft;
                full=right ? pair.IsFullRight : pair.IsFullLeft;
                shattered=right ? pair.ShatteredRight : pair.ShatteredLeft;
                hardened=(full || shattered) && content!=null && (right ? pair.IsHardenedRight : pair.IsHardenedLeft);
                liquid=!full && !shattered && content!=null && (right ? pair.IsLiquidRight : pair.IsLiquidLeft);
            }
            else if (Blockentity is BlockEntityToolMold tool && !right)
            {
                if (tool.BeingChiseled && !removed) continue;
                content=tool.MetalContent;
                units=tool.FillLevel;
                full=tool.IsFull;
                shattered=tool.Shattered;
                hardened=(full || shattered) && content!=null && tool.IsHardened;
                liquid=!full && !shattered && content!=null && tool.IsLiquid;
            }
            else { sides &= ~(1<<i); continue; }

            if (content?.Item==null || units<=0 || hardened)
            {
                sides &= ~(1<<i);
                continue;
            }
            // Partial pours solidify before vanilla's colder collection threshold.
            // A full casting or shattered salvage belongs to the native mold
            // unless removal would destroy it before it can drop.
            if (!removed && (liquid || full || shattered)) continue;
            Item? metal=content.Item;
            if (!metal.Code.Path.StartsWith("ingot-",System.StringComparison.Ordinal)) continue;
            CastingMetal.Refund(Api.World,Pos,ref metal,ref units);
            if (Blockentity is BlockEntityIngotMold mold)
            {
                if (right) { mold.FillLevelRight=units; if (units==0) mold.ContentsRight=null; }
                else { mold.FillLevelLeft=units; if (units==0) mold.ContentsLeft=null; }
            }
            else if (Blockentity is BlockEntityToolMold single)
            {
                single.FillLevel=units;
                if (units==0) single.MetalContent=null;
            }
            if (units==0) sides &= ~(1<<i);
        }
        if (!removed && sides!=previous) Blockentity.MarkDirty(true);
        if (!removed && sides==0 && listener!=0)
        {
            Blockentity.UnregisterGameTickListener(listener);
            listener=0;
        }
    }

    public override void OnBlockRemoved()
    {
        Check(true);
        base.OnBlockRemoved();
    }
    public override void FromTreeAttributes(ITreeAttribute tree,IWorldAccessor world)
    {
        base.FromTreeAttributes(tree,world);
        frozen=null;
        template=null;
        sides=0;
        if (tree[Key]==null) return;
        if (tree[Key] is not ITreeAttribute doc || doc["schemaVersion"] is not IntAttribute {value:1} ||
            doc["sides"] is not IntAttribute {value:>=0 and <=3} tracked)
        {
            frozen=tree[Key].Clone();
            world.Logger.Error("[Gearwright] Unrecognized casting recovery data at {0}. Gutter filling paused.",Pos);
            return;
        }
        template=doc.Clone();
        sides=tracked.value;
        Listen();
    }
    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        base.ToTreeAttributes(tree);
        if (frozen!=null) { tree[Key]=frozen.Clone(); return; }
        if (template==null && sides==0) return;
        var doc=template?.Clone() ?? new TreeAttribute();
        doc.SetInt("schemaVersion",1);
        doc.SetInt("sides",sides);
        tree[Key]=doc;
    }
}
