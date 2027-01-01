using System;
using System.Linq;
using System.Text;
using Gearwright.Audio;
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
    protected override int SchemaVersion => 2;
    private static readonly string[] Inputs = ["game:nugget-hematite","game:nugget-magnetite","game:nugget-limonite","game:charcoal"];
    private readonly ItemStack?[] bins = new ItemStack?[4];
    internal Phase State { get; private set; }
    internal double Elapsed { get; private set; }
    internal double Heat { get; private set; } = 20;
    internal ItemStack? Cargo { get; private set; }
    // The fire and the anvil advance independently. Only the handoff needs both.
    internal Phase Rake { get; private set; }
    internal double RakeElapsed { get; private set; }
    internal ItemStack? Ingot { get; private set; }
    private bool Transferring => State==Phase.Feed || Rake is Phase.Sweep or Phase.Return;
    internal int Ore => (bins[0]?.StackSize ?? 0)+(bins[1]?.StackSize ?? 0)+(bins[2]?.StackSize ?? 0);
    internal int Charcoal => bins[3]?.StackSize ?? 0;
    private string job = "", status = "ore", lineStatus = "";
    private WorkshopCue placement;
    internal bool Heating => Writable && State == Phase.Heating && status == "heating";
    private BlockEntityAnvil? held;
    private RiftWorkshopSystem? rifts;
    private BloomeryRenderer? renderer;
    private long nextPull, nextCheck, nextLine;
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
        if (!Transferring) Release();
    }

    private void ChangeRake(Phase phase, string marker = "")
    {
        Rake = phase;
        RakeElapsed = 0;
        nextCheck = nextLine = 0;
        job = marker;
        if (!Transferring) Release();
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

    internal bool Owns(string? marker) => Rake==Phase.Forging && marker==job;

    internal bool CanCollect(BlockEntityAnvil anvil)
    {
        if (!Writable || Transferring || !AnvilPos.Equals(anvil.Pos) || !Accessible(anvil.Pos) ||
            !BloomeryAnvil.Available(anvil,this)) return false;
        var top = Pos.UpCopy();
        return Accessible(top) && Api.World.BlockAccessor.GetBlock(top) is BlockMultiblock part &&
            part.GetControlBlockPos(top).Equals(Pos);
    }

    internal bool AcceptIngot(ItemStack output,BlockEntityAnvil anvil)
    {
        if (!CanCollect(anvil) || !Reserve(anvil)) return false;
        Ingot = output;
        ChangeRake(Phase.Sweep);
        lineStatus = "sweep";
        MarkDirty();
        return true;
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
        var previous = (State,Rake,status,lineStatus);
        var before = (Elapsed,RakeElapsed,Heat);
        if (State==Phase.Idle) Heat = Math.Max(20,Heat-10*coolingSeconds);
        pending += coolingSeconds;
        coolingSeconds = 0;

        var source = State!=Phase.Idle || Rake is Phase.Sweep or Phase.Return || Ore>=Batch && Charcoal>0
            ? rifts?.Source(Pos) : null;
        status = AdvanceFire(step,source);
        if (now>=nextLine)
        {
            lineStatus = AdvanceLine(step,source);
            if (lineStatus is not ("feed" or "sweep" or "return"))
                nextLine = now+750;
        }
        bool moving = status=="heating" || lineStatus is "feed" or "sweep" or "return";
        if (!moving && !(previous.State==Phase.Feed && State==Phase.Idle)) nextCheck = now+750;

        if (previous != (State,Rake,status,lineStatus) || before != (Elapsed,RakeElapsed,Heat) &&
            (Transferring || pending>=1 || Heat==20 || State==Phase.Heating && Elapsed<=1))
        {
            pending = 0;
            MarkDirty();
        }
    }

    private string AdvanceFire(double step, RiftMachine? source)
    {
        if (State==Phase.Idle)
        {
            if (Ore<Batch) return "ore";
            if (Charcoal==0) return "fuel";
            if (source==null) return "rift";
            StartBatch();
        }
        if (State!=Phase.Heating) return State==Phase.Held ? "held" : "";
        if (source==null) return "rift";
        source.Draw(Pos);
        string result = Fire(step,Api.World);
        if (State==Phase.Held) nextLine = 0;
        return result;
    }

    private string AdvanceLine(double step, RiftMachine? source)
    {
        var world = Api.World;
        var blocks = world.BlockAccessor;
        var at = AnvilPos;
        bool ready = State is Phase.Held or Phase.Feed;
        if (!Accessible(at)) return ready || Rake!=Phase.Idle ? "unloaded" : "";
        var anvil = blocks.GetBlockEntity(at) as BlockEntityAnvil;
        if (Rake==Phase.Forging && anvil?.WorkItemStack?.Attributes.GetString(BloomeryAnvil.Marker)!=job)
            ChangeRake(Phase.Idle); // The player picked it up. The anvil owned the work.
        if (anvil==null || anvil.OwnMetalTier<2) return ready || Rake!=Phase.Idle ? "anvil" : "";
        if (anvil.WorkItemStack is { } work)
        {
            if (work.Item is ItemIronBloom && Rake is Phase.Idle or Phase.Forging)
                return !anvil.CanWorkCurrent ? "cold" : HelveReady(anvil) ? "forging" : "helve";
            return ready || Rake!=Phase.Idle ? "busy" : "";
        }
        if (!ready && Rake==Phase.Idle) return "";
        if (source==null) return "rift";
        if (!BloomeryAnvil.Available(anvil,this)) return "busy";
        if (Rake is Phase.Sweep or Phase.Return)
        {
            if (!Reserve(anvil)) return "busy";
            if (Rake==Phase.Sweep)
            {
                if (!RouteIngot()) return "exit";
                source.Draw(Pos);
                RakeElapsed = Math.Min(SweepSeconds,RakeElapsed+step);
                if (RakeElapsed<SweepSeconds) return "sweep";
                if (!RouteIngot(Ingot!)) return "exit";
                return "return";
            }
            source.Draw(Pos);
            RakeElapsed += step;
            if (RakeElapsed>=ReturnSeconds) ChangeRake(Phase.Idle);
            return Rake==Phase.Idle ? "" : "return";
        }
        if (!HelveReady(anvil)) return "helve";
        if (!RouteIngot()) return "exit";
        if (!Reserve(anvil)) return "busy";
        source.Draw(Pos);
        if (State==Phase.Held) Change(Phase.Feed);
        status = "";
        Elapsed = Math.Min(FeedSeconds,Elapsed+step);
        if (Elapsed<FeedSeconds) return "feed";
        string token = Guid.NewGuid().ToString("N");
        Cargo!.Collectible.SetTemperature(world,Cargo,(float)Heat);
        if (!BloomeryAnvil.Place(anvil,Cargo,token)) return "recipe";
        Cargo = null;
        Change(Phase.Idle);
        ChangeRake(Phase.Forging,token);
        placement.Play(world, at, "cast-drop");
        return "forging";
    }

    private void Delivered()
    {
        Ingot = null;
        ChangeRake(Phase.Return);
    }

    // A null stack probes the route before the helve or rake starts. Revalidate
    // at contact: another player may have filled the pile or changed the floor.
    private bool RouteIngot(ItemStack? ingot = null)
    {
        var exit = Exit;
        var world = Api.World;
        var blocks = world.BlockAccessor;
        if (!Accessible(exit)) return false;
        var target = blocks.GetBlockEntity(exit);
        bool air = target==null && blocks.GetBlock(exit).Id==0;
        var floor = exit.DownCopy();
        if (air && !Accessible(floor)) return false;
        if (air && blocks.GetBlockEntity(floor) is BlockEntityItemFlow below) target = below;
        if (target is BlockEntityItemFlow hopper)
        {
            if (hopper.AcceptFromFaces?.Contains(BlockFacing.UP)!=true || hopper.Inventory.PutLocked) return false;
            if (ingot==null) return true;
            if (!MoldHopper.Store(Api,hopper.Inventory,[ingot],Delivered)) return false;
            hopper.MarkDirty();
            return true;
        }

        var pile = target as BlockEntityGroundStorage;
        if (pile==null)
        {
            if (!air || blocks.GetBlock(floor) is not { Id:>0 } support ||
                world.GetBlock(new AssetLocation("game:groundstorage")) is not BlockGroundStorage storage ||
                !support.CanAttachBlockAt(blocks,storage,floor,BlockFacing.UP)) return false;
            if (ingot==null) return true;
            if (ingot.Collectible.GetBehavior<CollectibleBehaviorGroundStorable>()?.StorageProps is not
                { Layout:EnumGroundStorageLayout.Stacking, StackingCapacity:>0 }) return false;
            blocks.SetBlock(storage.Id,exit);
            if (blocks.GetBlockEntity(exit) is not BlockEntityGroundStorage created)
            {
                if (blocks.GetBlock(exit).Id==storage.Id) blocks.SetBlock(0,exit);
                return false;
            }
            pile = created;
            pile.MeshAngle = Front.Index * GameMath.PIHALF;
            pile.AttachFace = BlockFacing.UP;
        }
        lock (pile.inventoryLock)
        {
            var slot = pile.Inventory[0];
            if (pile.Inventory.PutLocked || pile.IsBurning) return false;
            if (slot.Itemstack is { } stack)
            {
                if (pile.StorageProps?.Layout!=EnumGroundStorageLayout.Stacking ||
                    pile.TotalStackSize>=pile.Capacity || stack.Item?.Code.ToString()!="game:ingot-iron") return false;
                if (ingot==null) return true;
                if (!stack.Equals(world,ingot,GlobalConstants.IgnoredStackAttributes)) return false;
                // Vanilla ground storage blends the temperatures even when a
                // normal inventory merge would reject two differently hot bars.
                var combined = stack.Clone();
                float t = stack.Collectible.GetTemperature(world,stack);
                float incoming = ingot.Collectible.GetTemperature(world,ingot);
                combined.StackSize++;
                combined.Collectible.SetTemperature(world,combined,t+(incoming-t)/combined.StackSize);
                slot.Itemstack = combined;
            }
            else
            {
                if (!air || ingot==null) return false;
                slot.Itemstack = ingot;
            }
            Delivered();
            pile.DetermineStorageProperties(slot);
            pile.LightUpdate(slot.Itemstack);
            slot.MarkDirty();
            pile.MarkDirty(true);
            return true;
        }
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

    protected override bool Migrate(ITreeAttribute doc)
    {
        if (doc.GetInt("schemaVersion")!=1 || doc["phase"] is not IntAttribute { value:>=0 and <=6 } old ||
            doc["elapsed"] is not DoubleAttribute time || doc.HasAttribute("ingot") ||
            doc.HasAttribute("rakePhase") || doc.HasAttribute("rakeElapsed")) return false;
        // A schema-one job occupied either the fire or the anvil, never both.
        var phase = (Phase)old.value;
        bool onAnvil = phase is Phase.Forging or Phase.Sweep or Phase.Return;
        doc.SetInt("rakePhase",onAnvil ? old.value : 0);
        doc.SetDouble("rakeElapsed",onAnvil ? time.value : 0);
        if (onAnvil)
        {
            doc.SetInt("phase",0);
            doc.SetDouble("elapsed",0);
            if (phase==Phase.Sweep && doc["work"] is ITreeAttribute ingot)
            {
                doc["ingot"] = ingot;
                doc.RemoveAttribute("work");
            }
        }
        doc.SetInt("schemaVersion",2);
        return true;
    }

    internal override void Write(ITreeAttribute doc)
    {
        doc.SetInt("phase",(int)State);
        doc.SetDouble("elapsed",Elapsed);
        doc.SetDouble("heat",Heat);
        doc.SetString("job",job);
        doc.SetInt("rakePhase",(int)Rake);
        doc.SetDouble("rakeElapsed",RakeElapsed);
        for (int i=0;i<bins.Length;i++) Store("bin"+i,bins[i]);
        Store("work",Cargo);
        Store("ingot",Ingot);
        void Store(string key, ItemStack? stack)
        {
            if (stack==null) { doc.RemoveAttribute(key); return; }
            var lot = doc.GetTreeAttribute(key)?.Clone() ?? new TreeAttribute();
            lot.SetString("code",stack.Item.Code.ToString());
            lot.SetInt("count",stack.StackSize);
            lot["attributes"] = stack.Attributes.Clone();
            doc[key] = lot;
        }
    }

    internal override bool Read(ITreeAttribute doc,IWorldAccessor world)
    {
        if (doc["phase"] is not IntAttribute { value:>=0 and <=3 } phase ||
            doc["rakePhase"] is not IntAttribute { value:0 or (>=4 and <=6) } rake ||
            doc["elapsed"] is not DoubleAttribute time || !double.IsFinite(time.value) || time.value<0 ||
            doc["rakeElapsed"] is not DoubleAttribute stroke || !double.IsFinite(stroke.value) || stroke.value<0 ||
            doc["heat"] is not DoubleAttribute temp || !double.IsFinite(temp.value) || temp.value is <20 or >1200 ||
            doc["job"] is not StringAttribute token || token.value == null) return false;
        var state = (Phase)phase.value;
        var arm = (Phase)rake.value;
        double max = state switch { Phase.Heating=>FireSeconds, Phase.Feed=>FeedSeconds, _=>0 };
        double strokeMax = arm switch { Phase.Sweep=>SweepSeconds, Phase.Return=>ReturnSeconds, _=>0 };
        if (time.value>max || stroke.value>strokeMax || (state==Phase.Feed && arm!=Phase.Idle) ||
            (arm==Phase.Forging ? !Guid.TryParseExact(token.value,"N",out _) : token.value.Length!=0)) return false;
        var stack = new ItemStack?[6];
        for (int i=0;i<stack.Length;i++)
        {
            string key = i switch { 4=>"work", 5=>"ingot", _=>"bin"+i };
            if (doc[key]==null) continue;
            string expected = i switch { 4=>"game:ironbloom", 5=>"game:ingot-iron", _=>Inputs[i] };
            if (doc[key] is not ITreeAttribute lot || lot["code"] is not StringAttribute id || id.value!=expected ||
                lot["count"] is not IntAttribute { value: >0 } count || count.value>(i>=4 ? 1 : i==3 ? 4 : 40) ||
                lot["attributes"] is not ITreeAttribute attrs || world.GetItem(new AssetLocation(id.value)) is not { } item)
                return false;
            stack[i] = new ItemStack(item,count.value) { Attributes=attrs.Clone() };
        }
        if ((state is Phase.Held or Phase.Feed)!=(stack[4]!=null) || (arm==Phase.Sweep)!=(stack[5]!=null) ||
            stack.Take(3).Sum(s=>s?.StackSize??0)>40) return false;
        Array.Copy(stack,bins,4);
        Cargo = stack[4];
        Ingot = stack[5];
        State = state;
        Rake = arm;
        RakeElapsed = stroke.value;
        Heat = temp.value;
        Elapsed = time.value;
        job = token.value;
        return true;
    }

    protected override void ReadDisplay(ITreeAttribute tree,IWorldAccessor world)
    {
        status = tree.GetString("bloomeryStatus","ore");
        lineStatus = tree.GetString("bloomeryLineStatus","");
        if (!Transferring) Release();
    }
    protected override void WriteDisplay(ITreeAttribute tree)
    {
        tree.SetString("bloomeryStatus",status);
        tree.SetString("bloomeryLineStatus",lineStatus);
    }

    public override void GetBlockInfo(IPlayer player,StringBuilder text)
    {
        if (!Writable) { text.AppendLine(Lang.Get("gearwright:foundry-readonly")); return; }
        text.AppendLine(Lang.Get("gearwright:bloomery-stock",Ore,Charcoal,(int)Heat));
        if (status.Length>0) text.AppendLine(Lang.Get("gearwright:bloomery-"+status,(int)Math.Ceiling(FireSeconds-Elapsed)));
        if (lineStatus.Length>0 && lineStatus!=status) text.AppendLine(Lang.Get("gearwright:bloomery-"+lineStatus));
    }

    internal void SyncHammer()
    {
        if (Writable && Transferring && Api.World.BlockAccessor.GetChunkAtBlockPos(AnvilPos) != null &&
            Api.World.BlockAccessor.GetBlockEntity(AnvilPos) is BlockEntityAnvil anvil) Reserve(anvil);
        else Release();
    }
    public override bool OnTesselation(ITerrainMeshPool pool, ITesselatorAPI tess) => renderer != null;
    public override void OnBlockRemoved() { Release(); renderer?.Dispose(); base.OnBlockRemoved(); }
    public override void OnBlockUnloaded() { Release(); renderer?.Dispose(); base.OnBlockUnloaded(); }
}
