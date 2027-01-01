using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Gearwright.Audio;
using Gearwright.Hydraulics;
using Gearwright.Steam;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Gearwright.Foundry;

public sealed class CastingChannel : FoundryEntity
{
    internal override string Key => "gearwrightCastingChannel";
    protected override int SchemaVersion => 2;
    // Even a single tile with three double molds can supply 30 frames
    // between furnace ticks (6 cavities x 30 units).
    internal const int PerTile = 200, Limit = 64;
    private int closedGates, ports = -1;
    private int displayUnits, displayCapacity, flowing;
    private WorkshopCue gateCue, pourCue;
    private Item? metal;
    private int units, temperature = 20;
    private double cooling;
    private long nextCheck;
    private long listener;
    private int cursor;
    private readonly HashSet<CastingChannel> shown = [];
    internal int Units => units;
    internal override bool PackOnDrop => closedGates!=0 || Template.Any(entry =>
        entry.Key is not ("schemaVersion" or "closedGates" or "ports" or "units" or "temperature" or "metal"));
    private int Legacy => Block?.Variant["style"]=="fork" ? 15 : 11;
    private int Ports => ports<0 ? Legacy : ports;
    private int Bit(BlockFacing face) => 1 << ((face.Index-Front.Index+4)%4);
    internal bool Has(BlockFacing face) => !face.IsVertical && (Ports & Bit(face))!=0;
    private bool Open(BlockFacing face) => Has(face) && (closedGates & Bit(face))==0;
    internal void Configure(int requested)
    {
        ports=0;
        foreach (var face in BlockFacing.HORIZONTALS)
            if ((requested & 1<<face.Index)!=0) ports|=Bit(face);
        Refresh();
    }
    internal void SetPort(BlockFacing face,bool enabled)
    {
        if (!Writable || face.IsVertical) return;
        ports=enabled ? Ports | Bit(face) : Ports & ~Bit(face);
        closedGates &= ~Bit(face);
        Refresh();
    }

    private void Refresh()
    {
        nextCheck=0;
        MarkDirty(true);
        foreach (var face in BlockFacing.HORIZONTALS)
        {
            var pos=Pos.AddCopy(face);
            if (Api.World.BlockAccessor.GetChunkAtBlockPos(pos)!=null)
                Api.World.BlockAccessor.MarkBlockDirty(pos);
        }
    }

    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);
        Listen();
    }
    private void Listen()
    {
        if (Api?.Side==EnumAppSide.Server && Writable && units>0 && listener==0)
            listener=RegisterGameTickListener(Tick,33);
    }
    private void SleepIfDry()
    {
        if (units!=0) return;
        cooling=0;
        if (listener==0) return;
        UnregisterGameTickListener(listener);
        listener=0;
    }
    public override void OnBlockRemoved()
    {
        if (Writable && Api?.Side==EnumAppSide.Server)
        {
            ClearLine();
            CastingMetal.Refund(Api.World,Pos,ref metal,ref units);
        }
        base.OnBlockRemoved();
    }
    public override void OnBlockUnloaded()
    {
        if (Api?.Side==EnumAppSide.Server) ClearLine();
        listener=0;
        base.OnBlockUnloaded();
    }

    protected override bool Migrate(ITreeAttribute doc)
    {
        if (doc.GetInt("schemaVersion")!=1 || doc.HasAttribute("ports") || doc.HasAttribute("units") ||
            doc.HasAttribute("temperature") || doc.HasAttribute("metal")) return false;
        doc.SetInt("ports",Legacy);
        doc.SetInt("units",0);
        doc.SetInt("temperature",20);
        doc.SetString("metal","");
        doc.SetInt("schemaVersion",2);
        return true;
    }

    internal override bool Read(ITreeAttribute doc,IWorldAccessor world)
    {
        if (doc["closedGates"] is not IntAttribute { value: >=0 and <=15 } mask ||
            doc["ports"] is not IntAttribute { value: >=0 and <=15 } layout ||
            doc["units"] is not IntAttribute { value: >=0 and <=PerTile*Limit } amount ||
            doc["temperature"] is not IntAttribute { value: >=20 and <=10000 } temp ||
            doc["metal"] is not StringAttribute id || id.value==null) return false;
        var item=id.value.Length==0 ? null : world.GetItem(new AssetLocation(id.value));
        if (amount.value==0 ? id.value.Length!=0 : item?.Code.Path.StartsWith("ingot-",StringComparison.Ordinal)!=true ||
            item.CombustibleProps?.MeltingPoint is null or <=0) return false;
        closedGates=mask.value;
        ports=layout.value;
        units=amount.value;
        temperature=temp.value;
        metal=item;
        return true;
    }
    internal override void Write(ITreeAttribute doc)
    {
        doc.SetInt("closedGates",closedGates);
        doc.SetInt("ports",Ports);
        doc.SetInt("units",units);
        doc.SetInt("temperature",temperature);
        doc.SetString("metal",metal?.Code.ToString() ?? "");
    }
    internal override ITreeAttribute PackDrop()
    {
        var doc=Pack();
        doc.SetInt("units",0);
        doc.SetString("metal","");
        doc.SetInt("temperature",20);
        return doc;
    }
    protected override void ReadDisplay(ITreeAttribute tree,IWorldAccessor world)
    {
        if (world.Side!=EnumAppSide.Client) return;
        flowing=tree.GetInt("castingFlow");
        displayUnits=tree.GetInt("castingTotal");
        displayCapacity=tree.GetInt("castingCapacity");
    }
    protected override void WriteDisplay(ITreeAttribute tree)
    {
        tree.SetInt("castingFlow",flowing);
        tree.SetInt("castingTotal",displayUnits);
        tree.SetInt("castingCapacity",displayCapacity);
    }

    internal BlockFacing Selected(BlockSelection hit, bool reverse)
    {
        var side=hit.Face;
        if (hit.SelectionBoxIndex>0)
        {
            int index=hit.SelectionBoxIndex;
            foreach (var face in BlockFacing.HORIZONTALS)
                if (Has(face) && --index==0) { side=face; break; }
        }
        if (side.IsVertical)
        {
            double x=(hit.HitPosition?.X ?? .5)-.5,z=(hit.HitPosition?.Z ?? .5)-.5;
            side=Math.Abs(x)>Math.Abs(z) ? (x>0 ? BlockFacing.EAST : BlockFacing.WEST) :
                (z>0 ? BlockFacing.SOUTH : BlockFacing.NORTH);
        }
        return reverse ? side.Opposite : side;
    }
    internal override bool Interact(IPlayer player,BlockSelection selection)
    {
        var slot=player.InventoryManager.ActiveHotbarSlot;
        bool wrench=BlockFluidPipe.IsWrench(slot.Itemstack);
        if (!slot.Empty && !wrench) return false;
        var side=Selected(selection,wrench && player.Entity.Controls.ShiftKey);
        if (wrench)
        {
            if (!PipePlacement.MayBuild(Api.World,player,Pos)) return false;
            if (Api.Side==EnumAppSide.Server) SetPort(side,!Has(side));
        }
        else
        {
            if (!Has(side) || !IsMold(Api.World.BlockAccessor.GetBlockEntity(Pos.AddCopy(side)))) return false;
            if (Api.Side==EnumAppSide.Server)
            {
                closedGates ^= Bit(side);
                Refresh();
            }
        }
        if (Api.Side==EnumAppSide.Server) gateCue.Play(Api.World,Pos,"cast-gate");
        return true;
    }

    internal static bool IsMold(BlockEntity? entity) => entity is BlockEntityIngotMold or BlockEntityToolMold &&
        MoldSeat.Supports(entity.Block);
    private sealed class Line
    {
        internal readonly List<CastingChannel> Tiles=[];
        internal readonly List<(CastingChannel Channel,BlockFacing Face,BlockEntity Mold)> Outlets=[];
        internal readonly HashSet<BlockPos> Furnaces=[];
        internal CastingChannel? Bath;
    }

    // Only the inlet tile owns the liquid. The connected capacity and every
    // outlet read that same balance. A split cannot clone the reservoir.
    private Line? Trace()
    {
        var world=Api.World;
        var blocks=world.BlockAccessor;
        var line=new Line();
        var seen=new HashSet<BlockPos> { Pos };
        var molds=new HashSet<BlockPos>();
        line.Tiles.Add(this);
        for (int i=0;i<line.Tiles.Count;i++)
        {
            var tile=line.Tiles[i];
            if (tile.units>0)
            {
                if (line.Bath!=null) return null;
                line.Bath=tile;
            }
            foreach (var face in BlockFacing.HORIZONTALS)
            {
                if (!tile.Open(face)) continue;
                var at=tile.Pos.AddCopy(face);
                if (seen.Contains(at)) continue;
                if (blocks.GetChunkAtBlockPos(at)==null) return null;
                if (!SteamWorkshopSystem.SameClaim(world,Pos,at)) continue;
                var next=blocks.GetBlockEntity(at);
                if (next is CastingChannel { Writable:true } other && other.Open(face.Opposite))
                {
                    if (line.Tiles.Count>=Limit) return null;
                    seen.Add(at);
                    line.Tiles.Add(other);
                }
                else if (next is CrucibleFurnace { Writable:true } source && source.Spout==face.Opposite)
                    line.Furnaces.Add(at);
                else if (IsMold(next) && molds.Add(at))
                    line.Outlets.Add((tile,face,next!));
            }
        }
        return line;
    }

    internal static int Pour(IWorldAccessor world,BlockPos furnace,BlockFacing emission,ItemStack metal,int budget,float temperature)
    {
        var at=furnace.AddCopy(emission);
        if (budget<=0 || !float.IsFinite(temperature) || temperature>10000 ||
            metal.Item?.CombustibleProps is not { MeltingPoint:>0 } props || temperature<props.MeltingPoint ||
            world.BlockAccessor.GetChunkAtBlockPos(at)==null || !SteamWorkshopSystem.SameClaim(world,furnace,at) ||
            world.BlockAccessor.GetBlockEntity(at) is not CastingChannel { Writable:true } first ||
            !first.Open(emission.Opposite) || first.Trace() is not { } line ||
            line.Furnaces.Count!=1 || !line.Furnaces.Contains(furnace) ||
            line.Bath!=null && line.Bath!=first || first.metal!=null && first.metal!=metal.Item ||
            CastingMetal.RefundItem(world,metal.Item)==null) return 0;
        int moved=Math.Min(budget,line.Tiles.Count*PerTile-first.units);
        if (moved<=0) return 0;
        first.temperature=(int)Math.Round((first.units*first.temperature+moved*(double)temperature)/(first.units+moved));
        first.units+=moved;
        first.metal=metal.Item;
        first.nextCheck=0;
        first.Listen();
        first.MarkDirty();
        return moved;
    }

    private void Display(int total,int capacity,int faces)
    {
        if ((displayUnits,displayCapacity,flowing)==(total,capacity,faces)) return;
        bool redraw=(displayUnits>0)!=(total>0) || flowing!=faces;
        (displayUnits,displayCapacity,flowing)=(total,capacity,faces);
        if (redraw) MarkDirty(true);
        else if (Api.World.ElapsedMilliseconds>=nextDisplay)
        {
            nextDisplay=Api.World.ElapsedMilliseconds+250;
            MarkDirty();
        }
    }
    private long nextDisplay;
    private void ClearLine()
    {
        foreach (var channel in shown)
            if (Api.World.BlockAccessor.GetChunkAtBlockPos(channel.Pos)!=null &&
                ReferenceEquals(Api.World.BlockAccessor.GetBlockEntity(channel.Pos),channel))
                channel.Display(0,0,0);
        shown.Clear();
    }

    // The bath stays in contact with the hot crucible through an open slide.
    // Only the inlet exchanges heat. More branches cannot multiply the heat.
    private int InletTemperature()
    {
        var world=Api.World;
        int heat=20;
        foreach (var face in BlockFacing.HORIZONTALS)
        {
            if (!Open(face)) continue;
            var pos=Pos.AddCopy(face);
            if (world.BlockAccessor.GetChunkAtBlockPos(pos)==null ||
                world.BlockAccessor.GetBlockEntity(pos) is not CrucibleFurnace furnace ||
                furnace.Spout!=face.Opposite || !SteamWorkshopSystem.SameClaim(world,Pos,pos)) continue;
            if (heat!=20) return 20;
            heat=furnace.SpoutTemperature;
        }
        return heat;
    }

    internal void Tick(float dt)
    {
        if (!Writable || units==0 || metal==null || !float.IsFinite(dt) || dt<=0) return;
        var world=Api.World;
        long now=world.ElapsedMilliseconds;
        cooling+=Math.Min(1,dt);
        if (cooling>=1)
        {
            cooling-=1;
            temperature+=Math.Clamp(InletTemperature()-temperature,-2,2);
            if (temperature<metal.CombustibleProps.MeltingPoint)
            {
                CastingMetal.Refund(world,Pos,ref metal,ref units);
                ClearLine();
                SleepIfDry();
                MarkDirty(true);
                return;
            }
            MarkDirty();
        }
        if (now<nextCheck) return;
        if (Trace() is not { } line)
        {
            ClearLine();
            nextCheck=now+500;
            return;
        }
        int before=units;
        var stack=new ItemStack(metal);
        var active=new Dictionary<CastingChannel,int>();
        // One server simulation frame, one unit per cavity. Rotate the first
        // outlet so the last few units do not always go to the near end.
        int count=line.Outlets.Count;
        for (int i=0;i<count && units>0;i++)
        {
            var (channel,face,mold)=line.Outlets[(cursor+i)%count];
            int moved=Fill(mold,stack,units,temperature);
            if (moved==0) continue;
            units-=moved;
            int bit=1<<face.Index;
            active[channel]=active.GetValueOrDefault(channel)|bit;
            if ((channel.flowing & bit)==0) channel.pourCue.Play(world,mold.Pos,"cast-pour",900);
        }
        cursor=count>0 ? (cursor+1)%count : 0;
        if (units==0) { metal=null; SleepIfDry(); }
        if (units==before) nextCheck=now+350;
        else world.BlockAccessor.GetChunkAtBlockPos(Pos)?.MarkModified();
        foreach (var tile in shown)
            if (!line.Tiles.Contains(tile) && ReferenceEquals(world.BlockAccessor.GetBlockEntity(tile.Pos),tile))
                tile.Display(0,0,0);
        shown.Clear();
        foreach (var tile in line.Tiles)
        {
            tile.Display(units,line.Tiles.Count*PerTile,units>0 ? active.GetValueOrDefault(tile) : 0);
            if (units>0) shown.Add(tile);
        }
    }

    internal static int Fill(BlockEntity mold, ItemStack metal,int amount,float temperature)
    {
        if (amount<=0 || mold is not ILiquidMetalSink sink || !sink.CanReceive(metal)) return 0;
        var recovery=mold.GetBehavior<CastingRecovery>();
        if (recovery is { Writable:false }) return 0;
        int moved=0;
        bool complete=false;
        void One(int side)
        {
            int left=1;
            sink.ReceiveLiquidMetal(metal,ref left,temperature);
            if (left==0) { moved++; recovery?.Filled(side); }
        }
        if (mold is BlockEntityIngotMold ingots && !ingots.BeingChiseled)
        {
            bool original=ingots.IsRightSideSelected;
            try
            {
                for (int i=0;i<Math.Min(ingots.QuantityMolds,2) && moved<amount;i++)
                {
                    ingots.IsRightSideSelected=i==1;
                    if (ingots.SelectedMold==null || ingots.SelectedShattered || ingots.SelectedIsFull) continue;
                    One(i);
                    complete |= ingots.SelectedIsFull;
                }
            }
            finally { ingots.IsRightSideSelected=original; }
        }
        else if (mold is BlockEntityToolMold { BeingChiseled:false, Shattered:false, IsFull:false } tool)
        {
            sink.BeginFill(new Vec3d(.5,.5,.5));
            One(0);
            complete=tool.IsFull;
        }
        if (moved>0)
        {
            if (recovery==null) sink.OnPourOver();
            else recovery.UpdatePour(sink,complete || moved==amount);
        }
        return moved;
    }

    public override bool OnTesselation(ITerrainMeshPool pool,ITesselatorAPI tess)
    {
        if (Api is not ICoreClientAPI client) return false;
        Mesh(client,Block,pool,tess,"gutter-center",BlockFacing.NORTH);
        foreach (var face in BlockFacing.HORIZONTALS)
        {
            Mesh(client,Block,pool,tess,Has(face) ? "gutter-arm" : "gutter-cap",face);
            if (!Has(face)) continue;
            if (displayUnits>0 && Open(face)) Mesh(client,Block,pool,tess,"stream",face);
            if (!IsMold(client.World.BlockAccessor.GetBlockEntity(Pos.AddCopy(face)))) continue;
            Mesh(client,Block,pool,tess,Open(face) ? "gutter-open" : "gutter-closed",face);
            Mesh(client,Block,pool,tess,"mold-lip",face);
            if ((flowing & 1<<face.Index)!=0) Mesh(client,Block,pool,tess,"mold-stream",face);
        }
        if (displayUnits>0) Mesh(client,Block,pool,tess,"pool",Front);
        return true;
    }
    public override void GetBlockInfo(IPlayer player,StringBuilder text)
    {
        if (!Writable) { text.AppendLine(Lang.Get("gearwright:foundry-readonly")); return; }
        text.AppendLine(displayUnits==0 ? Lang.Get("gearwright:channel-dry") :
            Lang.Get("gearwright:channel-volume",displayUnits,displayCapacity));
        foreach (var face in BlockFacing.HORIZONTALS)
            if (Has(face) && IsMold(Api.World.BlockAccessor.GetBlockEntity(Pos.AddCopy(face))))
                text.AppendLine(Lang.Get(Open(face) ? "gearwright:channel-open" : "gearwright:channel-closed",
                    Lang.Get("game:facing-"+face.Code)));
    }
}
