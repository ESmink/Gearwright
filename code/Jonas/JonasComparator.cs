using System;
using System.Text;
using Gearwright.Foundry;
using Gearwright.Mechanics;
using Gearwright.Rifts;
using Gearwright.Steam;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace Gearwright.Jonas;

public sealed class JonasComparator : FoundryEntity
{
    internal override string Key => "gearwrightJonasComparator";
    internal string Pattern { get; private set; } = "";
    internal int Stage { get; private set; } // 0 empty jaws, 1 reserved blank, 2 finished part
    internal double Turns { get; private set; }
    internal int RequiredTurns => Pattern=="gearbox" ? 18 : 12;
    internal double Progress => Stage==2 ? 1 : Turns/RequiredTurns;
    internal bool Working => Writable && Stage==1 && status=="working";
    private ITreeAttribute patternAttributes = new TreeAttribute(), blankAttributes = new TreeAttribute();
    private string status="pattern";
    private readonly MechanicalLoadTerminal load;
    private RiftWorkshopSystem? rifts;
    private ComparatorRenderer? renderer;
    private long nextCheck;
    public JonasComparator() => load = new(this,.035f);

    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);
        if (api is ICoreClientAPI client)
        {
            renderer = new(this,client);
            client.Event.RegisterRenderer(renderer,EnumRenderStage.Opaque,"gearwright-jonas-comparator");
        }
        else
        {
            rifts = api.ModLoader.GetModSystem<RiftWorkshopSystem>();
            RegisterGameTickListener(Tick,125);
        }
    }

    private bool Assembled()
    {
        foreach (var cell in ((BlockJonasComparator)Block).Cells)
        {
            if (cell.X==0 && cell.Y==0 && cell.Z==0) continue;
            var at=Pos.AddCopy(cell);
            if (Api.World.BlockAccessor.GetChunkAtBlockPos(at)==null || !SteamWorkshopSystem.SameClaim(Api.World,Pos,at) ||
                Api.World.BlockAccessor.GetBlock(at) is not BlockMultiblock part || !part.GetControlBlockPos(at).Equals(Pos))
                return false;
        }
        return true;
    }

    internal BEBehaviorMPBase? InputShaft()
    {
        var side=Front.GetCCW();
        var pos=Pos.AddCopy(side);
        var blocks=Api.World.BlockAccessor;
        if (blocks.GetChunkAtBlockPos(pos)==null || blocks.GetBlock(pos) is not BlockAxle axle ||
            !axle.IsOrientedTo(side)) return null;
        return blocks.GetBlockEntity(pos)?.GetBehavior<BEBehaviorMPBase>();
    }

    internal void Tick(float seconds)
    {
        if (!Writable || Stage!=1) { load.LeaveNetwork(); return; }
        var world=Api.World;
        if (world.ElapsedMilliseconds<nextCheck) return;
        var side=Front.GetCCW();
        var pos=Pos.AddCopy(side);
        if (!Assembled()) { Wait("frame"); return; }
        var source=rifts?.Source(Pos);
        if (source==null) { Wait("rift"); return; }
        if (InputShaft() is not { Network: { Valid:true, fullyLoaded:true } net } shaft ||
            !SteamWorkshopSystem.SameClaim(world,Pos,pos) ||
            !net.nodes.TryGetValue(pos,out var node) || !ReferenceEquals(shaft,node) ||
            !float.IsFinite(net.Speed) || !float.IsFinite(shaft.GearedRatio) || net.Speed*shaft.GearedRatio==0 ||
            !load.Attach(net))
        { Wait("shaft"); return; }
        load.GearedRatio=Math.Abs(shaft.GearedRatio);
        load.WorkResistance = Progress is >=.19 and <.89 ? (Pattern=="gearbox" ? .12f : .07f) : 0;
        if (!Advance(Math.Abs((double)net.Speed*shaft.GearedRatio)*5/Math.Tau*Math.Clamp(seconds,0,.25f))) return;
        source.Draw(Pos);
        if (Stage==2) load.LeaveNetwork();
        status=Stage==2 ? "ready" : "working";
        MarkDirty();
    }

    internal bool Advance(double amount)
    {
        if (Stage!=1 || !double.IsFinite(amount) || amount<=0) return false;
        Turns=Math.Min(RequiredTurns,Turns+amount);
        if (Turns>=RequiredTurns) Stage=2;
        return true;
    }
    private void Wait(string reason)
    {
        load.LeaveNetwork();
        nextCheck=Api.World.ElapsedMilliseconds+500;
        if (status==reason) return;
        status=reason;
        MarkDirty();
    }

    internal override bool Interact(IPlayer player,BlockSelection selection) => Writable && Assembled() &&
        Transfer(player.InventoryManager.ActiveHotbarSlot,player.Entity.Controls.ShiftKey,Api.Side==EnumAppSide.Server);

    internal bool Transfer(ItemSlot hand,bool remove,bool commit)
    {
        if (!Writable) return false;
        if (hand.Empty)
        {
            bool takePattern=Stage==0 && remove && Pattern.Length!=0;
            bool takeBlank=Stage==1 && Turns==0 && remove;
            if (!takePattern && !takeBlank && Stage!=2) return false;
            string code=takePattern ? "gearwright:jonas-pattern-"+Pattern : takeBlank ? "gearwright:jonas-blank-"+Pattern :
                "game:jonasframes-"+Pattern+"01";
            if (Api.World.GetItem(new AssetLocation(code)) is not { } item) return false;
            if (!commit) return true;
            var result=new ItemStack(item);
            if (takePattern) { result.Attributes=patternAttributes.Clone(); Pattern=""; patternAttributes=new TreeAttribute(); }
            if (takeBlank) result.Attributes=blankAttributes.Clone();
            hand.Itemstack=result;
            Stage=0; Turns=0; blankAttributes=new TreeAttribute();
        }
        else
        {
            if (Stage!=0 || !hand.CanTake()) return false;
            var code=hand.Itemstack.Item?.Code;
            if (code?.Domain!="gearwright") return false;
            bool pattern=Pattern.Length==0;
            string kind=code.Path switch {
                "jonas-pattern-oscillator" when pattern=>"oscillator", "jonas-pattern-gearbox" when pattern=>"gearbox",
                _ when !pattern && code.Path=="jonas-blank-"+Pattern=>Pattern, _=>"" };
            if (kind=="") return false;
            if (!commit) return true;
            var one=hand.TakeOut(1);
            if (pattern) { Pattern=kind; patternAttributes=one.Attributes.Clone(); }
            else { Stage=1; blankAttributes=one.Attributes.Clone(); }
        }
        status=Stage==1 ? "shaft" : Pattern.Length==0 ? "pattern" : "blank";
        hand.MarkDirty(); nextCheck=0; MarkDirty(true);
        return true;
    }

    internal override void Write(ITreeAttribute doc)
    {
        doc.SetString("pattern",Pattern); doc.SetInt("stage",Stage); doc.SetDouble("turns",Turns);
        doc["patternAttributes"]=patternAttributes.Clone(); doc["blankAttributes"]=blankAttributes.Clone();
    }
    internal override bool Read(ITreeAttribute doc,IWorldAccessor world)
    {
        if (doc["pattern"] is not StringAttribute { value:"" or "gearbox" or "oscillator" } pattern ||
            doc["stage"] is not IntAttribute { value:>=0 and <=2 } stage || doc["turns"] is not DoubleAttribute turns ||
            !double.IsFinite(turns.value) || turns.value<0 || (pattern.value=="" && stage.value!=0) ||
            doc["patternAttributes"] is not (null or ITreeAttribute) || doc["blankAttributes"] is not (null or ITreeAttribute))
            return false;
        int limit=pattern.value=="gearbox" ? 18 : 12;
        if (stage.value==0 && turns.value!=0 || stage.value==1 && turns.value>=limit ||
            stage.value==2 && turns.value!=limit) return false;
        Pattern=pattern.value; Stage=stage.value; Turns=turns.value;
        patternAttributes=doc.GetTreeAttribute("patternAttributes")?.Clone() ?? new TreeAttribute();
        blankAttributes=doc.GetTreeAttribute("blankAttributes")?.Clone() ?? new TreeAttribute();
        status=Stage==2 ? "ready" : Stage==1 ? "shaft" : Pattern=="" ? "pattern" : "blank";
        return true;
    }
    protected override void ReadDisplay(ITreeAttribute tree,IWorldAccessor world) => status=tree.GetString("jonasStatus",status);
    protected override void WriteDisplay(ITreeAttribute tree) => tree.SetString("jonasStatus",status);
    public override void GetBlockInfo(IPlayer player,StringBuilder text)
    {
        if (!Writable) { text.AppendLine(Lang.Get("gearwright:jonas-readonly")); return; }
        if (Pattern.Length>0) text.AppendLine(Lang.Get("gearwright:item-jonas-pattern-"+Pattern));
        text.AppendLine(status=="blank"
            ? Lang.Get("gearwright:jonas-blank", Lang.Get("gearwright:item-jonas-blank-"+Pattern))
            : Lang.Get("gearwright:jonas-"+status,(int)(Progress*100)));
    }
    public override bool OnTesselation(ITerrainMeshPool pool,ITesselatorAPI tess) =>
        renderer!=null;
    public override void OnBlockRemoved() { load.LeaveNetwork(); renderer?.Dispose(); base.OnBlockRemoved(); }
    public override void OnBlockUnloaded() { load.LeaveNetwork(); renderer?.Dispose(); base.OnBlockUnloaded(); }
}
