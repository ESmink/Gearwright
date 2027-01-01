using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using Newtonsoft.Json.Linq;
using Gearwright.Foundry;
using Gearwright.Rifts;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;
using static Gearwright.Contracts.PumpRuntimeFixture;
using static Gearwright.Foundry.OpeningBloomery;

namespace Gearwright.Contracts;

internal static class BloomeryFixture
{
    private static ITreeAttribute LoadFixture(string name)
    {
        var doc = FoundryFixture.Fixture(name);
        var json = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"fixtures",name)));
        foreach (string key in new[] {"work","ingot"})
        {
            if (json[key] is not JObject input) continue;
            var lot = new TreeAttribute();
            lot.SetString("code",(string)input["code"]!);
            lot.SetInt("count",(int)input["count"]!);
            lot.SetString("extension",(string)input["extension"]!);
            var attrs = new TreeAttribute();
            attrs.SetString("lot",(string)input["attributes"]!["lot"]!);
            lot["attributes"]=attrs;
            doc[key]=lot;
        }
        return doc;
    }

    internal static void Run(Action<bool,string> check)
    {
        long clock = 0;
        var entities = new Dictionary<BlockPos,BlockEntity>();
        var blocks = new Dictionary<BlockPos,Block>();
        var air = new Block { Code=new("game:air"), CollisionBoxes=[] };
        var storage = new BlockGroundStorage { Code=new("game:groundstorage"),BlockId=36,
            CollisionBoxes=[new Cuboidf(0,0,0,1,.125f,1)] };
        Action<int,BlockPos>? placeStorage=null;
        var chunk = Stub.Create<IWorldChunk>((_,_)=>null);
        BlockPos? unloaded = null;
        var access = Stub.Create<IBlockAccessor>((m,a)=>{
            if (m.Name=="SetBlock") placeStorage!((int)a![0]!, (BlockPos)a[1]!);
            return m.Name switch {
            "GetBlockEntity"=>entities.GetValueOrDefault((BlockPos)a![0]!),
            "GetBlock"=>blocks.GetValueOrDefault((BlockPos)a![0]!,air),
            "GetChunkAtBlockPos"=>Equals(unloaded,a![0]) ? null : chunk,
            _=>null }; });
        var bloom = new ItemIronBloom { ItemId=1,Code=new("game:ironbloom"),
            Attributes=JsonObject.FromJson("{requiresAnvilTier:2,workableTemperature:700}") };
        var iron = new Item { ItemId=2,Code=new("game:ingot-iron") };
        var storable = new CollectibleBehaviorGroundStorable(iron);
        Set(storable,"StorageProps",new GroundStorageProperties { Layout=EnumGroundStorageLayout.Stacking,
            StackingCapacity=64, CbScaleYByLayer=.125f, CollisionBox=new Cuboidf(0,0,0,1,.125f,1) });
        iron.CollectibleBehaviors=[storable];
        var ore = new Item { ItemId=3,Code=new("game:nugget-hematite") };
        var coal = new Item { ItemId=4,Code=new("game:charcoal") };
        var extra = new Item { ItemId=5,Code=new("game:nugget-limonite") };
        Item[] items = [bloom,iron,ore,coal,extra];
        var recipes = new RecipeRegistrySystem();
        var recipe = new SmithingRecipe { RecipeId=17, Enabled=true, Code=new("game:ironingot"),
            Ingredient=new() { Code=bloom.Code,ResolvedItemStack=new ItemStack(bloom),Quantity=1 },
            Output=new() { Code=iron.Code,ResolvedItemstack=new ItemStack(iron),StackSize=1 },
            Voxels=new bool[16,6,16] };
        for (int x=4;x<11;x++) for (int y=0;y<2;y++) for (int z=6;z<9;z++) recipe.Voxels[x,y,z]=true;
        Set(recipes,"SmithingRecipes",new List<SmithingRecipe>{recipe});
        var loader = Stub.Create<IModLoader>((m,_)=>m.Name=="GetModSystem"?recipes:null);
        var calendar = Stub.Create<IGameCalendar>((m,_)=>m.Name=="get_TotalHours"?15d:null);
        var logger = Stub.Create<ILogger>((_,_)=>null);
        var registry = Stub.Create<IClassRegistryAPI>((_,_)=>null);
        var events = Stub.Create<IEventAPI>((_,_)=>null);
        var random = new Random(7);
        var drops = new List<EntityItem>();
        EntityItem Spawn(ItemStack stack,Vec3d pos)
        {
            var e = new EntityItem { Itemstack=stack };
            e.Pos.SetPos(pos);
            drops.Add(e);
            return e;
        }
        var world = Stub.Create<IWorldAccessor>((m,a)=>m.Name switch {
            "get_BlockAccessor"=>access,"get_Side"=>EnumAppSide.Server,"get_Calendar"=>calendar,
            "get_Rand"=>random,"get_Logger"=>logger,"get_ElapsedMilliseconds"=>clock,"get_ClassRegistry"=>registry,
            "GetItem"=>items.FirstOrDefault(i=>i.Code.Equals(a![0])),
            "GetBlock" when storage.Code.Equals(a![0])=>storage,
            "SpawnItemEntity"=>Spawn((ItemStack)a![0]!, (Vec3d)a[1]!), _=>null });
        var api = Stub.Create<ICoreAPI>((m,_)=>m.Name switch {
            "get_World"=>world,"get_Side"=>EnumAppSide.Server,"get_ModLoader"=>loader,"get_Logger"=>logger,
            "get_Event"=>events,"get_ClassRegistry"=>registry,_=>null });
        foreach (var item in items) Set(item,"api",api);
        T Place<T>(BlockPos pos,Block block,T be) where T:BlockEntity
        {
            be.Pos=pos; be.Api=api; Set(be,"Block",block); Set(block,"api",api);
            blocks[pos]=block; entities[pos]=be;
            return be;
        }
        var p = new BlockPos(10,10,10);
        var exit=p.NorthCopy(2);
        var floor = new Block { Code=new("game:floor"), BlockId=25 };
        floor.SideSolid[BlockFacing.UP.Index]=true;
        blocks[exit.DownCopy()]=floor;
        placeStorage=(id,at)=>{
            if (id==0) { blocks.Remove(at); entities.Remove(at); return; }
            if (id!=storage.Id || !exit.Equals(at)) throw new InvalidOperationException("Unexpected pile position");
            var pile=Place(at,storage,new BlockEntityGroundStorage());
            pile.Inventory.Api=api;
        };
        var tower = Place(p,new BlockOpeningBloomery { Code=new("gearwright:opening-bloomery-north"),
            Variant=new(new Dictionary<string,string>{{"facing","north"}}) },new OpeningBloomery());
        blocks[p.UpCopy()] = new BlockMultiblock { OffsetInv=new Vec3i(0,-1,0) };
        var sweep=LoadFixture("opening-bloomery-sweep-schema1.json");
        check(tower.Load(sweep,world) && tower.Load(tower.Pack(),world) && tower.Pack().GetInt("schemaVersion")==2 &&
            tower.State==Phase.Idle && tower.Rake==Phase.Sweep && tower.RakeElapsed==.6 &&
            tower.Ingot?.Attributes.GetString("lot")=="west" && tower.Pack().GetTreeAttribute("ingot").GetString("extension")=="retain" &&
            sweep.HasAttribute("work"),"Migration moves the loaded rake and its exact stroke and preserves the original");
        var concurrent=LoadFixture("opening-bloomery-schema2.json");
        check(tower.Load(concurrent,world) && tower.Load(tower.Pack(),world) && tower.State==Phase.Heating &&
            tower.Elapsed==23.5 && tower.Rake==Phase.Sweep && tower.RakeElapsed==.6 && tower.Ingot?.Item==iron,
            "A firing charge and an outgoing ingot have independent saved clocks");
        var doc = LoadFixture("opening-bloomery-schema1.json");
        check(tower.Load(doc,world) && tower.Load(tower.Pack(),world) && tower.Pack().GetString("extension")=="retain",
            "The original bloomery document round-trips with unknown fields");
        var bad = doc.Clone(); bad.SetInt("schemaVersion",3);
        var missing = doc.Clone(); missing.SetInt("phase",(int)Phase.Sweep);
        check(!tower.Load(bad,world) && !tower.Load(missing,world) && tower.State==Phase.Idle,
            "A future schema or sweep without a real ingot cannot replace working state");
        var damaged=concurrent.Clone(); damaged.SetDouble("rakeElapsed",double.NaN);
        foreach (var invalid in new[] {bad,missing,damaged})
        {
            var other=new OpeningBloomery { Api=api,Pos=p };
            var saved=new TreeAttribute { [other.Key]=invalid };
            byte[] original=saved.ToBytes();
            other.FromTreeAttributes(saved,world);
            other.Tick(.1f);
            var rewritten=new TreeAttribute();
            other.ToTreeAttributes(rewritten);
            check(!other.Writable && original.SequenceEqual(rewritten.ToBytes()),"Unreadable bloomery work stays byte-identical and read-only");
        }
        var source = new RiftWorkshopSystem();
        var ring = Place(p.AddCopy(5,0,0),new BlockRiftMachine { Code=new("gearwright:rift-generator-north") },new RiftMachine());
        Set(ring,"Rpm",60f); Set(ring,"Forks",4);
        for (int i=0;i<97;i++) ring.State.Advance(60,4,.25);
        source.Add(ring);
        Set(tower,"rifts",source);
        var anvilBlock = new BlockAnvil { Code=new("game:anvil-iron") };
        Set(anvilBlock,"MetalTier",3);
        var anvil = Place(p.NorthCopy(),anvilBlock,new BlockEntityAnvil());
        var hammer = Place(anvil.Pos.EastCopy(3),new Block(),new BEHelveHammer { facing=BlockFacing.WEST });
        var toggle = new BEBehaviorMPToggle(hammer);
        var net = new MechanicalNetwork { Valid=true,fullyLoaded=true,Speed=0 };
        Set(toggle,"network",net); Set(toggle,"gearedRatio",1f);
        Set(hammer,"targetAnvil",anvil); Set(hammer,"mptoggle",toggle); Set(hammer,"hammerStack",new ItemStack(iron));
        InventoryGeneric Pipe(BlockPos pos,BlockFacing face,Item item,int count)
        {
            var chute = Place(pos,new Block(),new BlockEntityItemFlow { PushFaces=[face] });
            var inv = new InventoryGeneric(1,"feed-"+item.ItemId,api);
            inv[0].Itemstack = new ItemStack(item,count); Set(chute,"inventory",inv);
            return inv;
        }
        var hopper = Pipe(p.UpCopy(2),BlockFacing.DOWN,ore,19);
        var fuel = Pipe(p.UpCopy().SouthCopy(),BlockFacing.NORTH,coal,5);
        void RunTicks(int n) { for (int i=0;i<n;i++) { clock+=100; tower.Tick(.1f); } }
        RunTicks(20);
        check(tower.Ore==19 && tower.Charcoal==4 && fuel[0].StackSize==1 && tower.Heat==20 &&
            BloomeryRenderer.Frame(tower.State,0)==16,"A partial batch accepts automatic inputs but leaves the doors open and fuel untouched");
        hopper[0].Itemstack=new ItemStack(extra,2);
        RunTicks(20);
        check(tower.Ore==1 && tower.State==Phase.Heating && tower.Elapsed>0,"A stopped helve does not delay ignition");
        net.Speed=1; RunTicks(30);
        check(tower.State==Phase.Heating && tower.Ore==1 && tower.Charcoal+fuel[0].StackSize==4 &&
            fuel[0].Empty && BloomeryRenderer.Frame(tower.State,tower.Elapsed)==0,
            "Two types of iron make one full charge with one charcoal and close the paired doors");
        Set(ring,"Rpm",0f);
        double before=tower.Elapsed;
        RunTicks(20);
        check(tower.Elapsed==before && tower.Load(tower.Pack(),world) && tower.Elapsed==before,
            "Loss of the rift and a reload preserve the firing progress");
        Set(ring,"Rpm",60f);
        net.Speed=0; RunTicks(610);
        check(tower.State==Phase.Held && tower.Cargo?.Item==bloom && tower.Heat==1200 && tower.Load(tower.Pack(),world),
            "The completed hot bloom waits for the helve without a second charge");
        unloaded=anvil.Pos; net.Speed=1; RunTicks(25);
        check(tower.State==Phase.Held && anvil.WorkItemStack==null,"An unloaded anvil cannot receive work");
        unloaded=null;
        var integration = new BloomeryAnvil();
        integration.Start(api);
        RunTicks(8);
        check(tower.State==Phase.Feed && hammer.Angle>.18f && tower.Load(tower.Pack(),world),
            "The side hammer stays raised during the transfer and the actual bloom survives reload");
        Set(hammer,"obstructed",true);
        double parked = tower.Elapsed;
        RunTicks(15);
        check(tower.Elapsed==parked && anvil.WorkItemStack==null && tower.Cargo?.Item==bloom,
            "An obstruction during handoff holds the real bloom at the same point on the chute");
        Set(hammer,"obstructed",false);
        RunTicks(26);
        check(tower.Rake==Phase.Forging && anvil.WorkItemStack?.Item==bloom && anvil.SelectedRecipeId==17 &&
            tower.Cargo==null && anvil.CanWorkCurrent,"The actual iron bloom and its native smithing voxels move onto the anvil once");
        if (tower.Rake!=Phase.Forging) { integration.Dispose(); return; }
        void FinishBloom()
        {
            for (int i=0;i<400 && anvil.WorkItemStack!=null;i++) anvil.OnHelveHammerHit();
        }
        hopper[0].Itemstack=new ItemStack(ore,39);
        net.Speed=0;
        RunTicks(100);
        check(tower.State==Phase.Heating && tower.Elapsed>5 && tower.Rake==Phase.Forging &&
            tower.Load(tower.Pack(),world) && tower.Ore==20 && tower.Charcoal==3,
            "The next charge fires while the first bloom is still on a stopped helve");
        RunTicks(640);
        check(tower.State==Phase.Held && tower.Cargo?.Item==bloom && tower.Heat==1200 && tower.Ore==20 &&
            tower.Charcoal==3 && anvil.WorkItemStack?.Item==bloom,"One hot bloom waits without consuming a third charge");
        net.Speed=1;
        FinishBloom();
        check(anvil.WorkItemStack==null && tower.Rake==Phase.Sweep && tower.Ingot?.Item==iron && drops.Count==0,
            "Vanilla helve hits finish the real ingot and give it exclusively to the rake");
        blocks[exit]=new Block { BlockId=25,CollisionBoxes=[new Cuboidf(0,0,0,1,1,1)] };
        RunTicks(20);
        check(tower.Load(tower.Pack(),world) && tower.Ingot?.Item==iron && tower.Cargo?.Item==bloom && drops.Count==0,
            "A blocked outlet retains the finished ingot and hot bloom across a reload");
        blocks.Remove(exit);
        blocks.Remove(exit.DownCopy());
        RunTicks(20);
        check(tower.Ingot?.Item==iron && !blocks.ContainsKey(exit),"Air without a floor cannot support a pile");
        blocks[exit.DownCopy()]=floor;
        RunTicks(70);
        check(entities.GetValueOrDefault(exit) is BlockEntityGroundStorage { TotalStackSize:1,Capacity:64 } &&
            tower.Rake==Phase.Forging && tower.Ingot==null && tower.State==Phase.Heating &&
            tower.Ore==0 && tower.Charcoal==2 && anvil.WorkItemStack?.Item==bloom && drops.Count==0,
            "The rake starts a real ingot pile, feeds the waiting bloom and starts the next charge");
        if (entities.GetValueOrDefault(exit) is not BlockEntityGroundStorage pile) { integration.Dispose(); return; }
        var reheated=anvil.WorkItemStack!;
        bloom.SetTemperature(world,reheated,300);
        RunTicks(10);
        check(!anvil.CanWorkCurrent && tower.State==Phase.Heating,"Cold work does not stall the fire");
        Set(anvil,"workItemStack",null!);
        RunTicks(12);
        reheated.Attributes.RemoveAttribute(BloomeryAnvil.Marker);
        bloom.SetTemperature(world,reheated,1150);
        Set(anvil,"workItemStack",reheated);
        check(BloomeryAnvil.Finish(anvil,Stub.Create<IPlayer>((_,_)=>null)),"A hand hammer keeps vanilla completion");
        FinishBloom();
        double firing=tower.Elapsed;
        RunTicks(40);
        check(pile.TotalStackSize==2 && tower.Elapsed>firing+3 && tower.Rake==Phase.Idle && drops.Count==0,
            "A manually replaced hot bloom joins the existing pile while the third charge continues");
        RunTicks(630);
        check(anvil.WorkItemStack?.Item==bloom && tower.Ore==0 && tower.Charcoal==2,"The third bloom feeds exactly once");
        FinishBloom();
        pile.Inventory[0].Itemstack!.StackSize=64;
        RunTicks(30);
        check(tower.Ingot?.Item==iron && pile.TotalStackSize==64 && drops.Count==0,"A full ground stack blocks the rake");
        var output=Pipe(exit,BlockFacing.DOWN,iron,1);
        ((BlockEntityItemFlow)entities[exit]).AcceptFromFaces=[BlockFacing.UP];
        output.PutLocked=true;
        RunTicks(20);
        check(tower.Ingot?.Item==iron && output[0].StackSize==1,"A locked hopper cannot take the ingot");
        output.PutLocked=false;
        output[0].Itemstack=null;
        RunTicks(60);
        check(output[0].StackSize==1 && output[0].Itemstack!.Item==iron && tower.Ingot==null &&
            tower.State==Phase.Idle && tower.Rake==Phase.Idle && drops.Count==0,"A reopened hopper takes one hot ingot directly");
        output[0].Itemstack=null;
        var manual=new ItemStack(bloom);
        bloom.SetTemperature(world,manual,1100);
        Set(anvil,"workItemStack",bloom.TryPlaceOn(manual,anvil)!);
        anvil.SelectedRecipeId=recipe.RecipeId;
        FinishBloom();
        RunTicks(40);
        check(output[0].Itemstack?.Item==iron && tower.Charcoal==2 && anvil.WorkItemStack==null &&
            tower.Rake==Phase.Idle && drops.Count==0,"A fresh player-loaded bloom uses the rake without a furnace job or more fuel");
        integration.Dispose();
    }
}
