using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gearwright.Foundry;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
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
        var air = new Block { Code = new("game:air") };
        var chunks = Stub.Create<IWorldChunk>((_,_) => null);
        var events = Stub.Create<IEventAPI>((_,_) => null);
        var logger = Stub.Create<ILogger>((_,_) => null);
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
        var axe=new Item { Code=new("game:axehead-copper"), ItemId=7, MaxStackSize=1 };
        var anvil=new Block { Code=new("game:anvil-copper"), BlockId=52, MaxStackSize=1 };
        var items = new[] { copper, nugget, coal, tin, cassiterite, bronze, axe };
        var recipes=new RecipeRegistrySystem();
        Set(recipes,"MetalAlloys",new List<AlloyRecipe> { new() {
            Ingredients=[new() { Code=copper.Code, ResolvedItemstack=new ItemStack(copper), MinRatio=.88f, MaxRatio=.92f },
                         new() { Code=tin.Code, ResolvedItemstack=new ItemStack(tin), MinRatio=.08f, MaxRatio=.12f }],
            Output=new() { Code=bronze.Code, ResolvedItemstack=new ItemStack(bronze) } } });
        var loader=Stub.Create<IModLoader>((m,_)=>m.Name=="GetModSystem"?recipes:null);
        long clock = 2000;
        var world = Stub.Create<IWorldAccessor>((m,a) => m.Name switch {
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
            var raw = (TreeAttribute)good.Clone(); var newer = source.Clone(); newer.SetInt("schemaVersion",2); raw[entity.Key]=newer;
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
        gates.SetInt("closedGates",1); fork.Load(gates,world);
        check(Pour()==0, "A closed fork gate leaves the vessel untouched");
        gates.SetInt("closedGates",0); fork.Load(gates,world);
        unloaded=gutter.Pos; check(Pour()==0,"An unloaded channel interrupts a line"); unloaded=null;
        mold.ContentsLeft=new ItemStack(copper); mold.FillLevelLeft=96;
        check(Pour()==25 && mold.FillLevelLeft==100 && mold.FillLevelRight==21,
            "A gutter feeds a fork and pours only the remaining four units into the first cavity");
        var hopper=Place(mold.Pos.DownCopy(),hopperBlock,new BlockEntityItemFlow { AcceptFromFaces=[BlockFacing.UP] });
        var inventory=new InventoryGeneric(2,"foundry-test",api); Set(hopper,"inventory",inventory);
        var collector = new MoldHopper(hopper); collector.Initialize(api,JsonObject.FromJson("{}"));
        collector.Collect(1);
        check(mold.FillLevelLeft==100 && inventory[0].Empty, "A liquid casting stays in its mold");
        copper.SetTemperature(world,mold.ContentsLeft,80);
        inventory[0].Itemstack=new ItemStack(coal,64); inventory[1].Itemstack=new ItemStack(coal,64);
        collector.Collect(1); check(mold.FillLevelLeft==100,"A full hopper retains the hardened ingot");
        inventory[1].Itemstack=null; collector.Collect(1); collector.Collect(1);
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
        check(tower.Pack().GetInt("units")==75 && mold.FillLevelLeft==25,"The open tap resumes and debits exactly the mold's gain");
        tower.Load(clean,world);
        charge[0].Itemstack=new ItemStack(nugget,18); tower.Tick(1);
        charge[0].Itemstack=new ItemStack(cassiterite,2); tower.Tick(1);
        var packed=tower.Pack();
        check(packed.GetInt("chargeCount")==2 && tower.Load(packed,world), "Unmelted alloy ingredients survive moving the furnace");
        for (int i=0; i<45; i++) tower.Tick(1);
        check(tower.Pack().GetString("metal")=="game:ingot-tinbronze" && tower.Pack().GetInt("units")==100,
            "The native alloy recipe recognizes 18 copper and two cassiterite nuggets");
        foreach (bool disposable in new[] {false,true})
        {
            int capacity=disposable?900:100;
            var toolBlock=new BlockToolMold { Code=new("game:toolmold-blue-fired-"+(disposable?"anvil":"axe")),
                Attributes=JsonObject.FromJson(disposable ? "{drop:{type:'block',code:'anvil-{metal}'}}" : "{drop:{type:'item',code:'axehead-{metal}'}}") };
            var tool=Place(mold.Pos,toolBlock,new BlockEntityToolMold());
            Set(tool,"requiredUnits",capacity); Set(tool,"breaksWhenFilled",disposable); Set(anvil,"api",api);
            check(CastingChannel.Fill(tool,copperStack,capacity,1150)==capacity,"The native tool mold accepts its specified volume");
            copper.SetTemperature(world,tool.MetalContent,70);
            inventory[0].Itemstack=new ItemStack(coal,64); inventory[1].Itemstack=new ItemStack(coal,64);
            collector.Collect(1);
            check(entities.ContainsKey(tool.Pos) && tool.FillLevel==capacity,"A blocked hopper preserves a complete tool casting");
            inventory[0].Itemstack=null; collector.Collect(1);
            check(inventory[0].Itemstack?.Collectible == (disposable ? (CollectibleObject)anvil : axe) && tool.FillLevel==0 &&
                entities.ContainsKey(tool.Pos)!=disposable, "The hopper releases the native casting and respects the mold's reuse rule");
        }
    }
}
