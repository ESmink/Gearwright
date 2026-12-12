using System;
using System.Collections.Generic;
using System.Linq;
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
    internal static void Run(Action<bool,string> check)
    {
        long clock = 0;
        var entities = new Dictionary<BlockPos,BlockEntity>();
        var blocks = new Dictionary<BlockPos,Block>();
        var air = new Block { Code=new("game:air"), CollisionBoxes=[] };
        var chunk = Stub.Create<IWorldChunk>((_,_)=>null);
        BlockPos? unloaded = null;
        var access = Stub.Create<IBlockAccessor>((m,a)=>m.Name switch {
            "GetBlockEntity"=>entities.GetValueOrDefault((BlockPos)a![0]!),
            "GetBlock"=>blocks.GetValueOrDefault((BlockPos)a![0]!,air),
            "GetChunkAtBlockPos"=>Equals(unloaded,a![0]) ? null : chunk,
            _=>null });
        var bloom = new ItemIronBloom { ItemId=1,Code=new("game:ironbloom"),
            Attributes=JsonObject.FromJson("{requiresAnvilTier:2,workableTemperature:700}") };
        var iron = new Item { ItemId=2,Code=new("game:ingot-iron") };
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
        var tower = Place(p,new BlockOpeningBloomery { Code=new("gearwright:opening-bloomery-north"),
            Variant=new(new Dictionary<string,string>{{"facing","north"}}) },new OpeningBloomery());
        blocks[p.UpCopy()] = new BlockMultiblock { OffsetInv=new Vec3i(0,-1,0) };
        var doc = FoundryFixture.Fixture("opening-bloomery-schema1.json");
        check(tower.Load(doc,world) && tower.Load(tower.Pack(),world) && tower.Pack().GetString("extension")=="retain",
            "The original bloomery document round-trips with unknown fields");
        var bad = doc.Clone(); bad.SetInt("schemaVersion",2);
        var missing = doc.Clone(); missing.SetInt("phase",(int)Phase.Sweep);
        check(!tower.Load(bad,world) && !tower.Load(missing,world) && tower.State==Phase.Idle,
            "A future schema or sweep without a real ingot cannot replace working state");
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
        check(tower.Ore==21 && tower.State==Phase.Idle && tower.Charcoal==4,"A stopped side helve prevents ignition");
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
        check(tower.State==Phase.Forging && anvil.WorkItemStack?.Item==bloom && anvil.SelectedRecipeId==17 &&
            tower.Cargo==null && anvil.CanWorkCurrent,"The actual iron bloom and its native smithing voxels move onto the anvil once");
        if (tower.State!=Phase.Forging) { integration.Dispose(); return; }
        for (int i=0;i<400 && anvil.WorkItemStack!=null;i++) anvil.OnHelveHammerHit();
        integration.Dispose();
        check(anvil.WorkItemStack==null && tower.State==Phase.Sweep && tower.Cargo?.Item==iron && drops.Count==0,
            "Vanilla helve hits finish the real ingot and give it exclusively to the rake");
        var exit=p.NorthCopy(2);
        blocks[exit]=new Block { CollisionBoxes=[new Cuboidf(0,0,0,1,1,1)] };
        RunTicks(20);
        check(tower.Load(tower.Pack(),world) && tower.Cargo?.Item==iron && drops.Count==0,
            "A blocked outlet retains the finished ingot across a reload");
        blocks.Remove(exit);
        RunTicks(100);
        check(drops.Count==1 && drops[0].Itemstack.Item==iron && drops[0].Pos.Z==exit.Z+.5 &&
            tower.State==Phase.Idle && tower.Ore==1 && tower.Charcoal==4 && tower.Cargo==null,
            "The rake drops one iron ingot beyond the anvil and leaves the next incomplete batch idle");
    }
}
