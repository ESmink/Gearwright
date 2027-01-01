using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gearwright.Foundry;
using Gearwright.Steam;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using static Gearwright.Contracts.PumpRuntimeFixture;

namespace Gearwright.Contracts;

internal static class FoundryFixture
{
    internal static ITreeAttribute Fixture(string filename)
    {
        var doc = new TreeAttribute();
        foreach (var pair in JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", filename))).Properties())
        {
            switch (pair.Value.Type)
            {
                case JTokenType.Float: doc.SetDouble(pair.Name,(double)pair.Value); break;
                case JTokenType.Integer: doc.SetInt(pair.Name,(int)pair.Value); break;
                case JTokenType.Boolean: doc.SetBool(pair.Name,(bool)pair.Value); break;
                case JTokenType.String: doc.SetString(pair.Name,(string)pair.Value!); break;
            }
        }
        return doc;
    }

    internal static void Run(Action<bool,string> check)
    {
        Placement(check);
        var air = new Block { Code = new("game:air") };
        var chunks = Stub.Create<IWorldChunk>((_,_) => null);
        var events = Stub.Create<IEventAPI>((_,_) => null);
        var logger = Stub.Create<ILogger>((_,_) => null);
        foreach (var (name,code) in new[] { ("tower","tap"), ("fire","fire") })
        {
            var file=Path.Combine(AppContext.BaseDirectory,"runtime-shapes","foundry",name+".json");
            var model=Newtonsoft.Json.JsonConvert.DeserializeObject<Shape>(File.ReadAllText(file))!.Clone();
            var frames=SteamCrankPose.Prepare(model,code);
            model.InitForAnimations(logger,name);
            model.Animations[0].GenerateAllFrames(model.Elements,model.JointsById);
            var pose=new SteamCrankPose(model,frames);
            float[] matrices=new float[(model.JointsById.Keys.Max()+1)*16],defaults=new float[matrices.Length];
            pose.Apply(0,matrices,defaults);
            var rest=matrices.ToArray();
            pose.Apply(.48,matrices,defaults);
            check(!rest.SequenceEqual(matrices) && matrices.All(float.IsFinite) && matrices.SequenceEqual(defaults),
                "The native animator generates moving joint matrices for the crucible "+code);
        }
        var registry = Stub.Create<IClassRegistryAPI>((_,_) => null);
        var calendar = Stub.Create<IGameCalendar>((m,_) => m.Name == "get_TotalHours" ? 15d : null);
        var blocks = new Dictionary<BlockPos,Block>();
        var entities = new Dictionary<BlockPos,BlockEntity>();
        BlockPos? unloaded = null;
        var accessor = Stub.Create<IBlockAccessor>((m,a) => m.Name switch {
            "GetBlockEntity" => entities.GetValueOrDefault((BlockPos)a![0]!),
            "SetBlock" when (int)a![0]! == 0 => entities.Remove((BlockPos)a[1]!) && blocks.Remove((BlockPos)a[1]!),
            "GetBlock" => blocks.GetValueOrDefault((BlockPos)a![0]!,air),
            "GetChunkAtBlockPos" => Equals(unloaded, a![0]) ? null : chunks,
            _ => null });
        var copper = new Item { Code=new("game:ingot-copper"), ItemId=1, MaxStackSize=16, Attributes=JsonObject.FromJson("{}") };
        var nugget = new Item { Code=new("game:nugget-nativecopper"), ItemId=2, MaxStackSize=128, Attributes=JsonObject.FromJson("{}") };
        var coal = new Item { Code=new("game:charcoal"), ItemId=3, MaxStackSize=64, CombustibleProps=new() { BurnTemperature=1300, BurnDuration=55 } };
        copper.CombustibleProps = new() { MeltingPoint=1084, SmeltedRatio=1, SmeltedStack=new() {ResolvedItemstack=new ItemStack(copper),StackSize=1} };
        nugget.CombustibleProps = new() { MeltingPoint=1084, SmeltedRatio=20, SmeltedStack=copper.CombustibleProps.SmeltedStack };
        var tin=new Item { Code=new("game:ingot-tin"), ItemId=4, CombustibleProps=new() {MeltingPoint=232} };
        var cassiterite=new Item { Code=new("game:nugget-cassiterite"), ItemId=5, MaxStackSize=128, CombustibleProps=new() {
            MeltingPoint=232, SmeltedRatio=20, SmeltedStack=new() { ResolvedItemstack=new ItemStack(tin), StackSize=1 } } };
        var bronze=new Item { Code=new("game:ingot-tinbronze"), ItemId=6, CombustibleProps=new() { MeltingPoint=950 } };
        var bits=new Item { Code=new("game:metalbit-tinbronze"),ItemId=8,MaxStackSize=128,CombustibleProps=new() {
            SmeltedRatio=20,MeltingPoint=950,SmeltedStack=new() { ResolvedItemstack=new ItemStack(bronze),StackSize=1 } } };
        var axe=new Item { Code=new("game:axehead-copper"), ItemId=7, MaxStackSize=1 };
        var anvil=new Block { Code=new("game:anvil-copper"), BlockId=52, MaxStackSize=1 };
        var items = new[] { copper, nugget, coal, tin, cassiterite, bronze, axe, bits };
        var recipes=new RecipeRegistrySystem();
        Set(recipes,"MetalAlloys",new List<AlloyRecipe> { new() {
            Ingredients=[new() { Code=copper.Code, ResolvedItemstack=new ItemStack(copper), MinRatio=.88f, MaxRatio=.92f },
                         new() { Code=tin.Code, ResolvedItemstack=new ItemStack(tin), MinRatio=.08f, MaxRatio=.12f }],
            Output=new() { Code=bronze.Code, ResolvedItemstack=new ItemStack(bronze) } } });
        var loader=Stub.Create<IModLoader>((m,_)=>m.Name=="GetModSystem"?recipes:null);
        long clock = 2000;
        var sounds = new List<string>();
        var refunds = new List<ItemStack>();
        EntityItem RecordRefund(ItemStack stack) { refunds.Add(stack); return new EntityItem {Itemstack=stack}; }
        object? RecordSound(AssetLocation sound) { sounds.Add(sound.Path); return null; }
        var world = Stub.Create<IWorldAccessor>((m,a) => m.Name switch {
            "PlaySoundAt" => RecordSound((AssetLocation)a![0]!),
            "SpawnItemEntity" => RecordRefund((ItemStack)a![0]!),
            "get_BlockAccessor" => accessor, "get_Side" => EnumAppSide.Server, "get_Logger" => logger, "get_Calendar" => calendar,
            "get_ElapsedMilliseconds" => clock, "get_ClassRegistry"=>registry,
            "GetBlock" when Equals(a![0],anvil.Code) => anvil,
            "GetItem" => items.FirstOrDefault(i => a![0] is int id ? i.ItemId == id : i.Code.ToString() == a[0]!.ToString()),
            _ => null });
        var api = Stub.Create<ICoreAPI>((m,_) => m.Name switch { "get_World"=>world, "get_Event"=>events, "get_Side"=>EnumAppSide.Server,
            "get_Logger"=>logger, "get_ClassRegistry"=>registry, "get_ModLoader"=>loader, _=>null });
        foreach (var item in items) Set(item,"api",api);
        T Place<T>(BlockPos pos, Block block, T entity) where T : BlockEntity
        {
            entity.Api = api; entity.Pos = pos; Set(entity,"Block",block); Set(block,"api",api);
            entities[pos] = entity; blocks[pos] = block;
            return entity;
        }
        var towerPos = new BlockPos(10,8,10);
        var tower = Place(towerPos, new BlockCrucibleFurnace { Code=new("gearwright:crucible-furnace-north"),
            Variant=new(new Dictionary<string,string>{{"facing","north"}}) }, new CrucibleFurnace());
        blocks[towerPos.UpCopy()] = new BlockMultiblock { OffsetInv=new Vec3i(0,-1,0) };
        CastingChannel Channel(BlockPos pos, string style, string facing) => Place(pos, new BlockCastingChannel {
            Code=new($"gearwright:casting-channel-{style}-{facing}"), Variant=new(new Dictionary<string,string>{{"style",style},{"facing",facing}}) }, new CastingChannel());
        var gutter = Channel(towerPos.EastCopy(), "gutter", "north");
        var fork = Channel(gutter.Pos.EastCopy(), "fork", "east");
        var fixture = Fixture("crucible-furnace-schema1.json");
        var gates = Fixture("casting-channel-schema1.json");
        foreach (var (entity,source) in new (FoundryEntity,ITreeAttribute)[] { (tower,fixture),(fork,gates) })
        {
            check(entity.Load(source,world) && entity.Load(entity.Pack(),world) && entity.Pack().GetString("futureNote")=="retain",
                "Schema 1 survives loading, saving and reloading "+entity.Key);
            var good = new TreeAttribute(); entity.ToTreeAttributes(good);
            var raw = (TreeAttribute)good.Clone(); var newer = source.Clone(); newer.SetInt("schemaVersion",entity.Pack().GetInt("schemaVersion")+1); raw[entity.Key]=newer;
            entity.FromTreeAttributes(raw,world); var saved=new TreeAttribute(); entity.ToTreeAttributes(saved);
            check(!entity.Writable && saved.ToBytes().SequenceEqual(raw.ToBytes()),"A future "+entity.Key+" is byte-preserved");
            entity.FromTreeAttributes(good,world);
        }
        var bad = fixture.Clone(); bad.SetDouble("burnSeconds",double.NaN);
        check(!tower.Load(bad,world), "Malformed heat state is rejected");
        gates.SetInt("closedGates",0); fork.Load(gates,world);
        var moldBlock=new BlockIngotMold { Code=new("game:ingotmold-blue-fired"), BlockId=51, Attributes=JsonObject.FromJson("{}") };
        var mold=Place(fork.Pos.EastCopy(),moldBlock,new BlockEntityIngotMold { QuantityMolds=2, RequiredUnits=100,
            MoldLeft=new ItemStack(moldBlock), MoldRight=new ItemStack(moldBlock) });
        var hopperBlock=new BlockHopper { Code=new("game:hopper") };
        var seat=new MoldSeat(hopperBlock); var handling=EnumHandling.PassThrough;
        hopperBlock.BlockBehaviors=[seat];
        var placer=new EntityPlayer();
        placer.Controls.ShiftKey=true;
        var hand=new DummySlot(new ItemStack(moldBlock));
        var manager=Stub.Create<IPlayerInventoryManager>((m,_)=>m.Name=="get_ActiveHotbarSlot"?hand:null);
        var player=Stub.Create<IPlayer>((m,_)=>m.Name switch { "get_Entity"=>placer, "get_InventoryManager"=>manager, _=>null });
        var select=new BlockSelection { Position=mold.Pos.DownCopy(), Face=BlockFacing.UP };
        check(!seat.OnBlockInteractStart(world,player,select,ref handling) && handling==EnumHandling.PreventSubsequent &&
            hopperBlock.CanAttachBlockAt(accessor,moldBlock,select.Position,BlockFacing.UP),
            "Sneak-place yields to the fired mold and the native hopper passes its top support check");
        handling=EnumHandling.PassThrough;
        check(seat.CanAttachBlockAt(accessor,moldBlock,mold.Pos.DownCopy(),BlockFacing.UP,ref handling) &&
            !seat.CanAttachBlockAt(accessor,moldBlock,mold.Pos.DownCopy(),BlockFacing.EAST,ref handling) &&
            !seat.CanAttachBlockAt(accessor,air,mold.Pos.DownCopy(),BlockFacing.UP,ref handling), "Only a mold on the hopper's top receives support");
        var copperStack=new ItemStack(copper);
        int Pour() => CastingChannel.Pour(world,towerPos,BlockFacing.EAST,copperStack,25,1150);
        void Steps(int count) { for (int i=0;i<count;i++) { clock+=34; gutter.Tick(.034f); } }
        var loaded=Fixture("casting-channel-schema2.json");
        check(fork.Load(loaded,world) && fork.Load(fork.Pack(),world) && fork.Units==87 &&
            fork.Pack().GetString("futureNote")=="retain","The shared gutter balance and extensions survive reload");
        check(fork.PackDrop().GetInt("units")==0,"A mined gutter cannot carry a second copy of its refundable bath");
        loaded.SetInt("ports",17);
        check(!fork.Load(loaded,world) && fork.Units==87,"Invalid port bits cannot replace a live bath");
        gates.SetInt("closedGates",1); fork.Load(gates,world);
        check(Pour()==25 && gutter.Units==25,"Closed outlets can hold liquid in the shared tank");
        Steps(2);
        check(mold.FillLevelLeft==0 && gutter.Units==25,"A closed mold gate passes no metal");
        gates.SetInt("closedGates",0); fork.Load(gates,world);
        unloaded=gutter.Pos; check(Pour()==0,"An unloaded channel interrupts a line"); unloaded=null;
        check(sounds.Count == 0, "Closed and unloaded casting routes make no pour sound");
        mold.ContentsLeft=new ItemStack(copper); mold.FillLevelLeft=96;
        clock+=400; Steps(1);
        check(mold.FillLevelLeft==97 && mold.FillLevelRight==1 && gutter.Units==23,
            "Both cavities receive one unit per server frame, with an exact debit");
        Steps(20);
        check(gutter.Units==0 && mold.FillLevelLeft==100 && mold.FillLevelRight==21,
            "A full cavity stops taking metal and the remaining units drain to its neighbor");
        var hopper=Place(mold.Pos.DownCopy(),hopperBlock,new BlockEntityItemFlow { AcceptFromFaces=[BlockFacing.UP] });
        var inventory=new InventoryGeneric(2,"foundry-test",api); Set(hopper,"inventory",inventory);
        var collector = new MoldHopper(hopper); collector.Initialize(api,JsonObject.FromJson("{}"));
        collector.Collect(1);
        check(mold.FillLevelLeft==100 && inventory[0].Empty, "A liquid casting stays in its mold");
        copper.SetTemperature(world,mold.ContentsLeft,80);
        inventory[0].Itemstack=new ItemStack(coal,64); inventory[1].Itemstack=new ItemStack(coal,64);
        collector.Collect(1); check(mold.FillLevelLeft==100,"A full hopper retains the hardened ingot");
        check(sounds.Count == 1 && sounds[0].StartsWith("sounds/machines/cast-pour"),
            "One mold pour is audible across the whole route and blocked collection stays silent");
        inventory[1].Itemstack=null; collector.Collect(1); collector.Collect(1);
        check(sounds.Count == 2 && sounds[1].StartsWith("sounds/machines/cast-drop"),
            "Only a committed casting transfer gives the hopper contact");
        check(inventory[1].StackSize==1 && mold.FillLevelLeft==0 && mold.FillLevelRight==21 &&
            Math.Abs(copper.GetTemperature(world,inventory[1].Itemstack)-80)<1, "The hopper takes one hardened ingot at its actual temperature");
        bool released=false;
        check(!MoldHopper.Store(api,inventory,[new ItemStack(copper,15),new ItemStack(coal)],()=>released=true) &&
            !released && inventory[1].StackSize==1,"A multi-stack casting waits until every output fits");
        var clean=new CrucibleFurnace().Pack(); tower.Load(clean,world);
        var crown=Place(towerPos.UpCopy(2),hopperBlock,new BlockEntityItemFlow { PushFaces=[BlockFacing.DOWN] });
        var charge=new InventoryGeneric(1,"foundry-charge",api); charge[0].Itemstack=new ItemStack(nugget,20); Set(crown,"inventory",charge);
        var stoker=Place(towerPos.WestCopy(),hopperBlock,new BlockEntityItemFlow { PushFaces=[BlockFacing.EAST] });
        var fuel=new InventoryGeneric(1,"foundry-fuel",api); fuel[0].Itemstack=new ItemStack(coal,2); Set(stoker,"inventory",fuel);
        for (int i=0; i<45; i++) { clock+=1000; tower.Tick(1); }
        var held=tower.Pack();
        check(held.GetInt("units")==100 && held.GetString("metal")=="game:ingot-copper" && !held.GetBool("tapOpen") &&
            charge[0].Empty && fuel[0].StackSize==1,$"Twenty crown-fed nuggets smelt into exactly one ingot using the side stoker (vessel {held.GetInt("temperature")} °C, {held.GetInt("units")} units, feed {charge[0].StackSize}, fuel {fuel[0].StackSize})");
        held.SetBool("tapOpen",true); tower.Load(held,world);
        unloaded=fork.Pos; tower.Tick(1); check(tower.Pack().GetInt("units")==100,"An interrupted open tap retains its entire bath");
        unloaded=null; clock+=4000; tower.Tick(1);
        check(tower.Pack().GetInt("units")==0 && gutter.Units==100 && mold.FillLevelLeft==0,
            "The open tap resumes into a single shared bath");
        var neighbor=Place(gutter.Pos.NorthCopy(),moldBlock,new BlockEntityIngotMold { QuantityMolds=1,RequiredUnits=100,
            MoldLeft=new ItemStack(moldBlock) });
        Steps(8);
        check(mold.FillLevelLeft==8 && mold.FillLevelRight==29 && neighbor.FillLevelLeft==8 && gutter.Units==76,
            "One frame feeds every connected mold including a double mold");
        var second=Place(fork.Pos.SouthCopy(),new BlockCrucibleFurnace { Code=new("gearwright:crucible-furnace-west"),
            Variant=new(new Dictionary<string,string>{{"facing","west"}}) }, new CrucibleFurnace());
        check(Pour()==0 && gutter.Units==76,"Two spouts cannot refill the same line");
        entities.Remove(second.Pos); blocks.Remove(second.Pos);
        gutter.SetPort(BlockFacing.EAST,false);
        Steps(2);
        check(gutter.Units==74 && neighbor.FillLevelLeft==10 && mold.FillLevelLeft==8,
            "Closing an arm separates a branch without duplicating its metal");
        var hit=new BlockSelection { Position=gutter.Pos,Face=BlockFacing.NORTH,SelectionBoxIndex=1 };
        check(gutter.Selected(hit,false)==BlockFacing.NORTH && gutter.Selected(hit,true)==BlockFacing.SOUTH,
            "The wrench selects an arm and sneak targets its opposite");
        placer.Controls.ShiftKey=false;
        var extend=BlockCastingChannel.Plan(world,player,new BlockSelection { Position=fork.Pos,Face=BlockFacing.EAST });
        check((extend.Mates & 1<<BlockFacing.WEST.Index)!=0 && (extend.Ports & 1<<BlockFacing.EAST.Index)==0,
            "Placement extends the clicked gutter without attaching an unrelated nearby mold");
        gutter.SetPort(BlockFacing.EAST,true);
        check(gutter.Load(gutter.Pack(),world) && gutter.Units==74,"Partial drain and edited ports survive reloading");
        var shut=tower.Pack(); shut.SetBool("tapOpen",false); tower.Load(shut,world);
        var cooled=gutter.Pack(); cooled.SetInt("temperature",1084); gutter.Load(cooled,world);
        gutter.Tick(1);
        check(gutter.Units==0 && refunds.Count==1 && refunds[0].Item==nugget && refunds[0].StackSize==14,
            "A cooled 74-unit channel refunds fourteen copper nuggets");
        tower.Load(clean,world);
        charge[0].Itemstack=new ItemStack(nugget,18); tower.Tick(1);
        charge[0].Itemstack=new ItemStack(cassiterite,2); tower.Tick(1);
        var packed=tower.Pack();
        check(packed.GetInt("chargeCount")==2 && tower.Load(packed,world), "Unmelted alloy ingredients survive moving the furnace");
        for (int i=0; i<45; i++) tower.Tick(1);
        check(tower.Pack().GetString("metal")=="game:ingot-tinbronze" && tower.Pack().GetInt("units")==100,
            "The native alloy recipe recognizes 18 copper and two cassiterite nuggets");
        check(tower.PackDrop().GetInt("units")==0,"Refunded liquid stays out of dropped furnace state");
        tower.OnBlockRemoved();
        check(refunds.Count==2 && refunds[1].Item==bits && refunds[1].StackSize==20,
            "Removing a furnace returns equivalent metal bits for alloys without nuggets");
        var recovery=new CastingRecovery(mold);
        recovery.Initialize(api,JsonObject.FromJson("{}"));
        mold.Behaviors.Add(recovery);
        var oldTracking=new TreeAttribute { [CastingRecovery.Key]=Fixture("casting-mold-schema1.json") };
        recovery.FromTreeAttributes(oldTracking,world);
        var savedTracking=new TreeAttribute();
        recovery.ToTreeAttributes(savedTracking);
        recovery.FromTreeAttributes(savedTracking,world);
        check(savedTracking.GetTreeAttribute(CastingRecovery.Key).GetString("futureNote")=="retain",
            "Mold recovery keeps unknown data over a reload");
        mold.FillLevelLeft=19;
        copper.SetTemperature(world,mold.ContentsLeft,1150);
        recovery.Check(false);
        check(refunds.Count==2 && mold.FillLevelLeft==19,"Liquid partial metal can still be topped up");
        copper.SetTemperature(world,mold.ContentsLeft,700);
        check(!mold.IsHardenedLeft && !mold.IsLiquidLeft,"A warm partial ingot is already solid before collection");
        recovery.Check(false);
        recovery.Check(false);
        check(refunds.Count==3 && refunds[2].Item==nugget && refunds[2].StackSize==3 &&
            mold.ContentsLeft==null && mold.FillLevelLeft==0 && mold.FillLevelRight==29,
            "A solid partial casting refunds once and leaves an untracked hand pour alone");
        var future=(TreeAttribute)oldTracking.Clone();
        future.GetTreeAttribute(CastingRecovery.Key).SetInt("schemaVersion",2);
        recovery.FromTreeAttributes(future,world); recovery.ToTreeAttributes(savedTracking);
        check(!recovery.Writable && CastingChannel.Fill(mold,copperStack,2,1150)==0 &&
            savedTracking.ToBytes().SequenceEqual(future.ToBytes()),"Newer mold tracking is read-only and preserved");
        recovery.FromTreeAttributes(oldTracking,world);
        mold.FillLevelLeft=99; mold.ContentsLeft=new ItemStack(copper);
        check(CastingChannel.Fill(mold,copperStack,2,1150)==2,"Filling registers each side for recovery");
        copper.SetTemperature(world,mold.ContentsLeft,80);
        recovery.Check(false);
        check(mold.FillLevelLeft==100 && refunds.Count==3,"A finished ingot stays available for normal collection");
        recovery.OnBlockRemoved();
        check(mold.FillLevelRight==0 && mold.FillLevelLeft==100 && refunds.Count==4 && refunds[^1].StackSize==6,
            "Removing a mold recovers the hot cavity without duplicating a cold ingot");
        foreach (bool disposable in new[] {false,true})
        {
            int capacity=disposable?900:100;
            var toolBlock=new BlockToolMold { Code=new("game:toolmold-blue-fired-"+(disposable?"anvil":"axe")),
                Attributes=JsonObject.FromJson(disposable ? "{drop:{type:'block',code:'anvil-{metal}'}}" : "{drop:{type:'item',code:'axehead-{metal}'}}") };
            var tool=Place(mold.Pos,toolBlock,new BlockEntityToolMold());
            Set(tool,"requiredUnits",capacity); Set(tool,"breaksWhenFilled",disposable); Set(anvil,"api",api);
            var tracking=new CastingRecovery(tool);
            tracking.Initialize(api,JsonObject.FromJson("{}"));
            tool.Behaviors.Add(tracking);
            int prior=refunds.Count;
            for (int i=0;i<16;i++) CastingChannel.Fill(tool,copperStack,1,1150);
            copper.SetTemperature(world,tool.MetalContent,700);
            tracking.Check(false);
            check(tool.FillLevel==0 && tool.MetalContent==null && refunds.Count==prior+1 &&
                refunds[^1].Item==nugget && refunds[^1].StackSize==3,
                "A solid partial tool casting returns whole nuggets and its mold can fill again");
            check(Enumerable.Range(0,capacity).Sum(_=>CastingChannel.Fill(tool,copperStack,capacity,1150))==capacity,
                "The native tool mold accepts its specified volume at one unit per frame");
            copper.SetTemperature(world,tool.MetalContent,70);
            inventory[0].Itemstack=new ItemStack(coal,64); inventory[1].Itemstack=new ItemStack(coal,64);
            collector.Collect(1);
            check(entities.ContainsKey(tool.Pos) && tool.FillLevel==capacity,"A blocked hopper preserves a complete tool casting");
            inventory[0].Itemstack=null; collector.Collect(1);
            check(inventory[0].Itemstack?.Collectible == (disposable ? (CollectibleObject)anvil : axe) && tool.FillLevel==0 &&
                entities.ContainsKey(tool.Pos)!=disposable, "The hopper releases the native casting and respects the mold's reuse rule");
        }

        // A wide reservoir can take an entire anvil charge on the first frame
        // at melting temperature. It must last the full 900 server frames.
        var start=new BlockPos(25,8,10);
        var lineTower=Place(start,tower.Block,new CrucibleFurnace());
        blocks[start.UpCopy()]=new BlockMultiblock { OffsetInv=new Vec3i(0,-1,0) };
        var open=clean.Clone(); open.SetBool("tapOpen",true); lineTower.Load(open,world);
        var feed=Place(start.UpCopy(2),hopperBlock,new BlockEntityItemFlow { PushFaces=[BlockFacing.DOWN] });
        var burner=Place(start.WestCopy(),hopperBlock,new BlockEntityItemFlow { PushFaces=[BlockFacing.EAST] });
        charge[0].Itemstack=new ItemStack(copper,9); Set(feed,"inventory",charge);
        fuel[0].Itemstack=new ItemStack(coal,1); Set(burner,"inventory",fuel);
        var inlet=Channel(start.EastCopy(),"gutter","north");
        var end=inlet;
        for (int i=1;i<5;i++) end=Channel(end.Pos.EastCopy(),"gutter","north");
        var large=Place(end.Pos.EastCopy(),new BlockToolMold { Code=new("game:toolmold-blue-fired-anvil"),
            Attributes=JsonObject.FromJson("{drop:{type:'block',code:'anvil-{metal}'}}") },new BlockEntityToolMold());
        Set(large,"requiredUnits",900);
        int initialRefunds=refunds.Count;
        for (int secondIndex=0;secondIndex<70;secondIndex++)
        {
            lineTower.Tick(1);
            for (int frame=0;frame<30;frame++) { clock+=34; inlet.Tick(1f/30); }
        }
        check(large.FillLevel==900 && inlet.Units==0 && refunds.Count==initialRefunds &&
            lineTower.Pack().GetInt("units")==0 && fuel[0].Empty && charge[0].Empty,
            $"A cold start with the lever open casts an anvil through five gutters ({large.FillLevel}/900 units)");
    }

    private static void Placement(Action<bool,string> check)
    {
        foreach (var name in new[] { "crucible-furnace", "opening-bloomery", "casting-channel" })
        {
            var asset = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "runtime-blocktypes", name+".json")));
            var groups = asset["variantgroups"]!;
            var styles = name=="casting-channel" ? groups[0]!["states"]!.Values<string>() : new[] { "" };
            foreach (var style in styles)
            {
                var variants = new List<FoundryBlock>();
                foreach (string front in groups.Last!["states"]!.Values<string>().OfType<string>())
                {
                    FoundryBlock value = name switch {
                        "crucible-furnace" => new BlockCrucibleFurnace(),
                        "opening-bloomery" => new BlockOpeningBloomery(),
                        _ => new BlockCastingChannel()
                    };
                    var parts = new Dictionary<string,string>();
                    if (!string.IsNullOrEmpty(style)) parts["style"]=style;
                    parts["facing"]=front;
                    value.Variant=new(parts);
                    value.Code=new("gearwright",asset["code"]+"-"+string.Join("-",parts.Values));
                    value.BlockId=variants.Count+1;
                    value.CollisionBoxes=[new Cuboidf(0,0,0,1,1,1)];
                    value.BlockBehaviors=[];
                    if (value is FoundryTower)
                    {
                        var footprint=new ProcessVatFootprint(value);
                        footprint.Initialize(new JsonObject(asset["behaviors"]![0]!["properties"]!.DeepClone()));
                        value.BlockBehaviors=[footprint];
                    }
                    variants.Add(value);
                }
                foreach (var face in BlockFacing.HORIZONTALS)
                foreach (bool blocked in new[] {false,true})
                {
                    var origin=new BlockPos(10,10,10);
                    var placed=new Dictionary<BlockPos,Block>();
                    var chunk=Stub.Create<IWorldChunk>((_,_)=>null);
                    var air=new Block { Replaceable=10000 };
                    var solid=new Block { Replaceable=0 };
                    var top=new BlockMultiblock { BlockId=100,OffsetInv=new Vec3i(0,-1,0) };
                    IWorldAccessor? world=null;
                    var access=Stub.Create<IBlockAccessor>((m,args)=>{
                        var pos=args?.OfType<BlockPos>().FirstOrDefault();
                        if (m.Name=="SetBlock")
                        {
                            Block target=variants.FirstOrDefault(b=>b.BlockId==(int)args![0]!) ?? (Block)top;
                            placed[pos!.Copy()]=target;
                            var handling=EnumHandling.PassThrough;
                            foreach (var behavior in target.BlockBehaviors ?? [])
                                behavior.OnBlockPlaced(world!,pos,ref handling);
                        }
                        return m.Name switch {
                            "IsValidPos"=>true,"GetChunkAtBlockPos"=>chunk,
                            "GetBlock"=>blocked && pos!.Equals(origin.UpCopy()) ? solid : placed.GetValueOrDefault(pos!) ?? air,
                            _=>null };
                    });
                    var claims=Stub.Create<ILandClaimAPI>((m,_)=>m.Name=="TryAccess" ? true : null);
                    world=Stub.Create<IWorldAccessor>((m,args)=>m.Name switch {
                        "get_BlockAccessor"=>access,"get_Claims"=>claims,"GetIntersectingEntities"=>Array.Empty<Entity>(),
                        "GetBlock" when args![0] is AssetLocation code=>code.Path.StartsWith("multiblock-",StringComparison.Ordinal)
                            ? (Block)top : variants.FirstOrDefault(b=>b.Code.Equals(code)), _=>null });
                    var actor=new EntityPlayer();
                    actor.Pos.X=origin.X+.5+face.Normali.X*3;
                    actor.Pos.Z=origin.Z+.5+face.Normali.Z*3;
                    var player=Stub.Create<IPlayer>((m,_)=>m.Name=="get_Entity" ? actor : null);
                    string failure="";
                    var held=variants[0];
                    bool ok=held.TryPlaceBlock(world,player,new ItemStack(held),
                        new BlockSelection { Position=origin,Face=BlockFacing.UP },ref failure);
                    bool tower=held is FoundryTower;
                    check(tower && blocked ? !ok && placed.Count==0 && failure=="notenoughspace" :
                        ok && placed.GetValueOrDefault(origin)?.Variant["facing"]==face.Code &&
                        placed.Count==(tower ? 2 : 1) && (!tower || placed.GetValueOrDefault(origin.UpCopy())==top),
                        $"{held.Code} places facing {face.Code} with {(blocked?"occupied":"clear")} headroom ({failure})");
                }
            }
        }
    }
}
