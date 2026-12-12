using System;
using System.Linq;
using System.Text;
using Gearwright.Rifts;
using Gearwright.Steam;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace Gearwright.Foundry;

public sealed class OpeningBloomery : FoundryEntity
{
    internal enum Phase { Idle = 0, Heating = 1, Held = 2, Feed = 3, Forging = 4, Sweep = 5, Return = 6 }
    internal const int Batch = 20;
    internal const double FireSeconds = 60, FeedSeconds = 1.6, SweepSeconds = 1.2, ReturnSeconds = .9;
    internal override string Key => "gearwrightOpeningBloomery";
    private static readonly string[] Inputs = ["game:nugget-hematite","game:nugget-magnetite","game:nugget-limonite","game:charcoal"];
    private readonly ItemStack?[] bins = new ItemStack?[4];
    internal Phase State { get; private set; }
    internal double Elapsed { get; private set; }
    internal double Heat { get; private set; } = 20;
    internal ItemStack? Cargo { get; private set; }
    internal int Ore => (bins[0]?.StackSize ?? 0)+(bins[1]?.StackSize ?? 0)+(bins[2]?.StackSize ?? 0);
    internal int Charcoal => bins[3]?.StackSize ?? 0;
    private string job = "", status = "ore";
    private BlockEntityAnvil? held;
    private RiftWorkshopSystem? rifts;
    private BloomeryRenderer? renderer;
    private long nextPull, nextCheck;
    private double pending;
    private double coolingSeconds;
    private BlockPos AnvilPos => Pos.AddCopy(Front);
    private BlockPos Exit => AnvilPos.AddCopy(Front);
    private bool Accessible(BlockPos at) => Api.World.BlockAccessor.GetChunkAtBlockPos(at) != null &&
        SteamWorkshopSystem.SameClaim(Api.World,Pos,at);

    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);
        if (api is ICoreClientAPI client)
        {
            renderer = new BloomeryRenderer(this,client);
            client.Event.RegisterRenderer(renderer,EnumRenderStage.Opaque,"gearwright-opening-bloomery");
        }
        else
        {
            rifts = api.ModLoader.GetModSystem<RiftWorkshopSystem>();
            RegisterGameTickListener(Tick,100);
        }
    }

    internal bool Insert(ItemSlot slot, bool commit)
    {
        if (!Writable || slot.Empty || !slot.CanTake()) return false;
        var stack = slot.Itemstack;
        int i = Array.IndexOf(Inputs,stack.Item?.Code.ToString());
        if (i < 0 || bins[i] is { } stored && !stored.Equals(Api.World,stack,GlobalConstants.IgnoredStackAttributes)) return false;
        int n = Math.Min(stack.StackSize, i==3 ? 4-Charcoal : 2*Batch-Ore);
        if (n<=0) return false;
        if (commit)
        {
            var moved = slot.TakeOut(n);
            if (bins[i] is { } existing) existing.StackSize += moved.StackSize;
            else bins[i] = moved;
            slot.MarkDirty();
            MarkDirty();
            nextCheck = 0;
        }
        return true;
    }

    private void Pull(BlockPos at, BlockFacing towards)
    {
        if (!Accessible(at) || Api.World.BlockAccessor.GetBlockEntity(at) is not BlockEntityItemFlow flow ||
            flow.Inventory.TakeLocked || flow.PushFaces?.Contains(towards) != true) return;
        foreach (var slot in flow.Inventory)
            if (Insert(slot,true)) { flow.MarkDirty(); break; }
    }

    internal override bool Interact(IPlayer player, BlockSelection selection)
    {
        var slot = player.InventoryManager.ActiveHotbarSlot;
        bool server = Api.Side == EnumAppSide.Server;
        if (!slot.Empty) return Insert(slot,server);
        if (!player.Entity.Controls.ShiftKey) return false;
        int i = Array.FindIndex(bins,item => item != null);
        if (i < 0) return false;
        if (server)
        {
            slot.Itemstack = bins[i];
            bins[i] = null;
            slot.MarkDirty();
            MarkDirty();
        }
        return true;
    }

    internal bool StartBatch()
    {
        if (!Writable || State != Phase.Idle || Ore < Batch || Charcoal < 1) return false;
        int need = Batch;
        for (int i=0; i<3 && need>0; i++)
        {
            if (bins[i] is not { } lot) continue;
            int take = Math.Min(need,lot.StackSize);
            need -= take;
            lot.StackSize -= take;
            if (lot.StackSize == 0) bins[i] = null;
        }
        if (--bins[3]!.StackSize == 0) bins[3] = null;
        Change(Phase.Heating);
        return true;
    }

    private bool HelveReady(BlockEntityAnvil anvil)
    {
        foreach (var side in new[] { Front.GetCW(),Front.GetCCW() })
        {
            var beam = anvil.Pos.AddCopy(side);
            var toggle = beam.AddCopy(side);
            var stand = toggle.AddCopy(side);
            if (Accessible(beam) && Accessible(toggle) && Accessible(stand) &&
                Api.World.BlockAccessor.GetBlockEntity(stand) is BEHelveHammer h && h.facing == side.Opposite &&
                BloomeryAnvil.Running(h,anvil)) return true;
        }
        return false;
    }

    private void Change(Phase phase)
    {
        State = phase;
        Elapsed = 0;
        nextCheck = 0;
        if (phase != Phase.Forging) job = "";
        if (phase is not (Phase.Feed or Phase.Sweep or Phase.Return)) Release();
    }

    private void Release()
    {
        BloomeryAnvil.Release(held,this);
        held = null;
    }

    internal bool Reserve(BlockEntityAnvil anvil)
    {
        if (held == anvil) return true;
        Release();
        if (!BloomeryAnvil.Hold(anvil,this)) return false;
        held = anvil;
        return true;
    }

    internal bool Owns(BlockEntityAnvil anvil,string marker) =>
        Writable && State == Phase.Forging && marker == job && AnvilPos.Equals(anvil.Pos) && Accessible(anvil.Pos);

    internal void AcceptIngot(ItemStack output,BlockEntityAnvil anvil)
    {
        Cargo = output;
        Change(Phase.Sweep);
        Reserve(anvil);
        status = "sweep";
        MarkDirty();
    }

    internal void Tick(float dt)
    {
        if (!Writable || !float.IsFinite(dt) || dt<=0) return;
        var world = Api.World;
        long now = world.ElapsedMilliseconds;
        double step = Math.Min(.2,dt);
        coolingSeconds = Math.Min(1,coolingSeconds+step);
        if (now < nextCheck) return;
        var top = Pos.UpCopy();
        if (!Accessible(top) || world.BlockAccessor.GetBlock(top) is not BlockMultiblock part ||
            !part.GetControlBlockPos(top).Equals(Pos)) { nextCheck = now+1000; return; }
        if (now>=nextPull)
        {
            nextPull = now+1000;
            Pull(top.UpCopy(),BlockFacing.DOWN);
            Pull(top.AddCopy(Front.Opposite),Front);
        }
        var previous = (State,status);
        var before = (Elapsed,Heat);
        if (State is Phase.Idle or Phase.Forging or Phase.Sweep or Phase.Return)
            Heat = Math.Max(20,Heat-10*coolingSeconds);
        double sinceCheck = coolingSeconds;
        coolingSeconds = 0;
        status = Advance(step);
        bool transfer = State is Phase.Feed or Phase.Sweep or Phase.Return;
        bool changed = previous != (State,status);
        pending += sinceCheck;
        if (changed || before != (Elapsed,Heat) && (transfer || pending>=1 || Heat==20 || State==Phase.Heating && Elapsed<=1))
        {
            pending = 0;
            MarkDirty();
        }
        if (status is "ore" or "fuel" or "rift" or "busy" or "anvil" or "exit" or "unloaded" or "helve" or "cold" or "recipe")
            nextCheck = now+750;
    }

    private string Advance(double step)
    {
        if (State==Phase.Idle)
        {
            if (Ore<Batch) return "ore";
            if (Charcoal==0) return "fuel";
        }
        var world = Api.World;
        var blocks = world.BlockAccessor;
        var at = AnvilPos;
        if (!Accessible(at)) return "unloaded";
        var anvil = blocks.GetBlockEntity(at) as BlockEntityAnvil;
        if (State==Phase.Forging)
        {
            if (anvil?.WorkItemStack?.Attributes.GetString(BloomeryAnvil.Marker) != job)
            {
                // A player took the work or finished it by hand. The anvil owned it.
                Change(Phase.Idle);
                return "idle";
            }
            return !anvil.CanWorkCurrent ? "cold" : HelveReady(anvil) ? "forging" : "helve";
        }
        var source = rifts?.Source(Pos);
        if (source == null) return "rift";
        if (State==Phase.Heating)
        {
            source.Draw(Pos);
            return Fire(step,world);
        }
        if (anvil == null || anvil.OwnMetalTier < 2) return "anvil";
        if (anvil.WorkItemStack != null || !BloomeryAnvil.Available(anvil,this)) return "busy";
        if (State is Phase.Idle or Phase.Held or Phase.Feed && !HelveReady(anvil)) return "helve";
        if (State is Phase.Idle or Phase.Held or Phase.Sweep)
        {
            var exit = Exit;
            if (!Accessible(exit) || blocks.GetBlock(exit).CollisionBoxes?.Length > 0 &&
                blocks.GetBlockEntity(exit) is not BlockEntityItemFlow) return "exit";
        }
        source.Draw(Pos);
        if (State==Phase.Idle)
        {
            StartBatch();
            return "heating";
        }
        if (!Reserve(anvil)) return "busy";
        if (State==Phase.Held) Change(Phase.Feed);
        if (State==Phase.Feed)
        {
            Elapsed = Math.Min(FeedSeconds,Elapsed+step);
            if (Elapsed<FeedSeconds) return "feed";
            string token = Guid.NewGuid().ToString("N");
            Cargo!.Collectible.SetTemperature(world,Cargo,(float)Heat);
            if (!BloomeryAnvil.Place(anvil,Cargo,token)) return "recipe";
            Cargo = null;
            Change(Phase.Forging);
            job = token;
            return "forging";
        }
        if (State==Phase.Sweep)
        {
            Elapsed = Math.Min(SweepSeconds,Elapsed+step);
            if (Elapsed<SweepSeconds) return "sweep";
            var exit = Exit;
            var drop = exit.ToVec3d().Add(.5,blocks.GetBlockEntity(exit) is BlockEntityItemFlow ? 1.05 : .60,.5);
            if (world.SpawnItemEntity(Cargo!,drop,new Vec3d()) == null) return "exit";
            Cargo = null;
            Change(Phase.Return);
            return "return";
        }
        Elapsed += step;
        if (Elapsed>=ReturnSeconds) Change(Phase.Idle);
        return "return";
    }

    internal string Fire(double step,IWorldAccessor world)
    {
        Elapsed = Math.Min(FireSeconds,Elapsed+step);
        Heat = Math.Min(1200,Heat+step*32);
        if (Elapsed<FireSeconds) return "heating";
        if (world.GetItem(new AssetLocation("game:ironbloom")) is not ItemIronBloom bloom) return "recipe";
        Cargo = new ItemStack(bloom);
        bloom.SetTemperature(world,Cargo,(float)Heat);
        Change(Phase.Held);
        return "held";
    }

    internal override void Write(ITreeAttribute doc)
    {
        doc.SetInt("phase",(int)State);
        doc.SetDouble("elapsed",Elapsed);
        doc.SetDouble("heat",Heat);
        doc.SetString("job",job);
        for (int i=0;i<=bins.Length;i++)
        {
            var stack = i==bins.Length ? Cargo : bins[i];
            string key = i==bins.Length ? "work" : "bin"+i;
            if (stack == null) { doc.RemoveAttribute(key); continue; }
            var lot = doc.GetTreeAttribute(key)?.Clone() ?? new TreeAttribute();
            lot.SetString("code",stack.Item.Code.ToString());
            lot.SetInt("count",stack.StackSize);
            lot["attributes"] = stack.Attributes.Clone();
            doc[key] = lot;
        }
    }

    internal override bool Read(ITreeAttribute doc,IWorldAccessor world)
    {
        if (doc["phase"] is not IntAttribute { value: >=0 and <=6 } phase ||
            doc["elapsed"] is not DoubleAttribute time || !double.IsFinite(time.value) || time.value<0 ||
            doc["heat"] is not DoubleAttribute temp || !double.IsFinite(temp.value) || temp.value is <20 or >1200 ||
            doc["job"] is not StringAttribute token || token.value == null) return false;
        var state = (Phase)phase.value;
        double max = state switch { Phase.Heating=>FireSeconds, Phase.Feed=>FeedSeconds,
            Phase.Sweep=>SweepSeconds, Phase.Return=>ReturnSeconds, _=>0 };
        if (time.value>max || (state==Phase.Forging ? !Guid.TryParseExact(token.value,"N",out _) : token.value.Length!=0))
            return false;
        string? required = state switch { Phase.Held or Phase.Feed=>"game:ironbloom",Phase.Sweep=>"game:ingot-iron",_=>null };
        var stack = new ItemStack?[5];
        for (int i=0;i<stack.Length;i++)
        {
            string key = i==4 ? "work" : "bin"+i;
            if (doc[key]==null) continue;
            if (doc[key] is not ITreeAttribute lot || lot["code"] is not StringAttribute id ||
                id.value != (i==4 ? required : Inputs[i]) || string.IsNullOrEmpty(id.value) ||
                lot["count"] is not IntAttribute { value: >0 } count || count.value>(i==4 ? 1 : i==3 ? 4 : 40) ||
                lot["attributes"] is not ITreeAttribute attrs || world.GetItem(new AssetLocation(id.value)) is not { } item)
                return false;
            stack[i] = new ItemStack(item,count.value) { Attributes=attrs.Clone() };
        }
        if ((required!=null)!=(stack[4]!=null) || stack.Take(3).Sum(s=>s?.StackSize??0)>40) return false;
        Array.Copy(stack,bins,4);
        Cargo = stack[4];
        State = state;
        Heat = temp.value;
        Elapsed = time.value;
        job = token.value;
        return true;
    }

    protected override void ReadDisplay(ITreeAttribute tree,IWorldAccessor world)
    {
        status = tree.GetString("bloomeryStatus","ore");
        if (State is not (Phase.Feed or Phase.Sweep or Phase.Return)) Release();
    }
    protected override void WriteDisplay(ITreeAttribute tree) => tree.SetString("bloomeryStatus",status);

    public override void GetBlockInfo(IPlayer player,StringBuilder text)
    {
        if (!Writable) { text.AppendLine(Lang.Get("gearwright:foundry-readonly")); return; }
        text.AppendLine(Lang.Get("gearwright:bloomery-stock",Ore,Charcoal,(int)Heat));
        text.AppendLine(Lang.Get("gearwright:bloomery-"+status,(int)Math.Ceiling(FireSeconds-Elapsed)));
    }

    internal void SyncHammer()
    {
        if (Writable && State is (Phase.Feed or Phase.Sweep or Phase.Return) &&
            Api.World.BlockAccessor.GetChunkAtBlockPos(AnvilPos) != null &&
            Api.World.BlockAccessor.GetBlockEntity(AnvilPos) is BlockEntityAnvil anvil) Reserve(anvil);
        else Release();
    }
    public override bool OnTesselation(ITerrainMeshPool pool, ITesselatorAPI tess) => renderer != null;
    public override void OnBlockRemoved() { Release(); renderer?.Dispose(); base.OnBlockRemoved(); }
    public override void OnBlockUnloaded() { Release(); renderer?.Dispose(); base.OnBlockUnloaded(); }
}
