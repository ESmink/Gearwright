using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gearwright.Hydraulics;
using Gearwright.Steam;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using static Gearwright.Contracts.PumpRuntimeFixture;

namespace Gearwright.Contracts;

internal static class LiquidFuelBurnerFixture
{
    internal static void Run(Action<bool,string> check)
    {
        var entities = new Dictionary<BlockPos,BlockEntity>();
        var chunk = Stub.Create<IWorldChunk>((_,_) => null);
        bool loaded = true;
        var access = Stub.Create<IBlockAccessor>((m,a) => m.Name switch {
            "GetBlockEntity" => entities.GetValueOrDefault((BlockPos)a![0]!),
            "GetChunkAtBlockPos" => loaded ? chunk : null, _ => null });
        var fuel = new Item { Code=new(LiquidFuelBurner.Biofuel), ItemId=1, MaxStackSize=5000,
            Attributes=JsonObject.FromJson("{waterTightContainerProps:{containable:true,itemsPerLitre:100}}") };
        var water = new Item { Code=new("game:waterportion"), ItemId=2, MaxStackSize=5000, Attributes=fuel.Attributes };
        var log = Stub.Create<ILogger>((_,_) => null);
        Action<float>? workshopTick = null;
        var events = Stub.Create<IEventAPI>((method,args) => {
            if (method.Name != "RegisterGameTickListener") return null;
            workshopTick = (Action<float>)args![0]!;
            return 1L;
        });
        var calendar = Stub.Create<IGameCalendar>((method,_) => method.Name switch {
            "get_TotalHours"=>1d, "get_HoursPerDay"=>24f, _=>null });
        var world = Stub.Create<IWorldAccessor>((m,a) => m.Name switch {
            "get_BlockAccessor" => access, "get_Side" => EnumAppSide.Server, "get_Logger" => log, "get_Calendar" => calendar,
            "GetItem" => a![0] is int id ? (id == 1 ? fuel : water) : a[0]!.ToString() == LiquidFuelBurner.Biofuel ? fuel : water, _ => null });
        var api = Stub.Create<ICoreAPI>((m,_) => m.Name switch { "get_World"=>world,"get_Side"=>EnumAppSide.Server, "get_Event"=>events, _=>null });
        Set(fuel,"api",api); Set(water,"api",api);
        var block = new BlockLiquidFuelBurner { Code=new("gearwright:liquid-fuel-burner") };
        block.Drops = [new BlockDropItemStack { ResolvedItemstack=new ItemStack(block), Quantity=NatFloat.createUniform(1,0) }];
        var kettleBlock = new Block { Code=new("gearwright:steamkettle-copper"), Variant=new(new Dictionary<string,string>{{"finish","copper"}}) };
        var rectangle = new BoilerRectangle(12,14,3,2);
        var map = new Dictionary<(int,int),SteamMachine>();
        var kettles = new List<SteamMachine>();
        foreach (var cell in rectangle.Cells())
        {
            var fire = new LiquidFuelBurner { Api=api, Pos=new BlockPos(cell.X,10,cell.Z) };
            Set(fire,"Block",block); fire.State.ConfigureFirebox();
            map[cell]=fire; entities[fire.Pos]=fire;
            var kettle=new SteamMachine { Api=api, Pos=fire.Pos.UpCopy() };
            Set(kettle,"Block",kettleBlock); entities[kettle.Pos]=kettle; kettles.Add(kettle);
            kettle.State.Water=1; kettle.State.Temperature=100;
        }
        var inlet=(LiquidFuelBurner)map[(12,14)];
        inlet.State.HatchOwner=true;
        foreach (var face in BlockFacing.HORIZONTALS)
        {
            inlet.State.HatchFace=face;
            _=new BoilerBank(rectangle,map,0);
            check(map.Values.All(f=>f.ServiceFace==face) && map.Values.Count(f=>f.CanConnect(face))==1 &&
                map.Values.All(f=>BlockFacing.ALLFACES.Count(f.CanConnect)<=1), "The whole rectangle aligns both rails to one "+face.Code+" inlet");
        }
        inlet.State.HatchFace=BlockFacing.NORTH;
        var bank=new BoilerBank(rectangle,map,0);
        var pipe=new BlockEntityFluidPipe { Api=api, Pos=inlet.Pos.NorthCopy() };
        Set(pipe,"ports",Enumerable.Repeat(true,6).ToArray()); entities[pipe.Pos]=pipe;
        var bucket=new BlockBucket { Code=new("game:woodbucket"), BlockId=2 };
        Set(bucket,"api",api); Set(bucket,"Props",new LiquidTopOpenContainerProps { CapacityLitres=10 });
        var held=new ItemStack(bucket);
        bucket.SetContent(held,new ItemStack(water,100));
        pipe.CommitPumpTransfer(new(HydraulicCodes.FreshWater),2,20,0,BlockFacing.SOUTH);
        check(pipe.IsConnected(BlockFacing.SOUTH) && !bank.CanLight && bank.TransferFuel(inlet,bucket,held,false)==0 &&
            !bank.Light(inlet) && pipe.ContentAmountLitres==2,"A connected water pipe and water bucket cannot fuel the burner");
        var coal=new DummySlot(new ItemStack(new Item { Code=new("game:charcoal") }));
        check(inlet.Inventory.GetAutoPushIntoSlot(BlockFacing.UP,coal)==null && !inlet.Inventory[0].CanTakeFrom(coal),
            "Hoppers and direct inventory transfers cannot put coal into a liquid burner");
        bucket.SetContent(held,new ItemStack(fuel,1000));
        check(bank.TransferFuel(inlet,bucket,held,false)==1000 && map.Values.Cast<LiquidFuelBurner>().Sum(b=>b.Portions)==1000 &&
            inlet.Portions==800,"A ten-litre pour fills the local eight-litre reservoir and continues into the next tile");
        check(bank.TransferFuel(inlet,bucket,held,true)==1000 && bucket.GetContent(held)?.StackSize==1000,
            "The same inlet can draw back fuel across tile boundaries");
        pipe.CommitPumpTransfer(new(LiquidFuelBurner.Biofuel),2,20,0,BlockFacing.SOUTH);
        bank.Tick(.05,24);
        check(pipe.ContentAmountLitres==2 && kettles.All(k=>k.State.Steam==0),"Cold rails wait for deliberate ignition");
        check(bank.Light(inlet) && pipe.ContentAmountLitres==1.75 && inlet.State.Fuel==.125,"The first metered quarter litre buys one eighth of a coal charge");
        loaded=false;
        bank.Tick(.1,24);
        check(inlet.State.Fuel==.125 && pipe.ContentAmountLitres==1.75,"Unloaded banks retain both pipe fuel and active charge");
        loaded=true; bank.Tick(.2,24);
        check(kettles.All(k=>k.State.Steam>0) && map.Values.All(f=>f.State.Lit) && Math.Abs(pipe.ContentAmountLitres-.5)<1e-8,
            "One fuel line fires all six grates and produces steam in every kettle");
        foreach (var kettle in kettles) entities.Remove(kettle.Pos);
        foreach (var fire in map.Values) { fire.State.Lit=false; fire.State.Fuel=0; }
        bank=new BoilerBank(rectangle,map,.2);
        pipe.CommitPumpTransfer(new(LiquidFuelBurner.Biofuel),1.5,20,0,BlockFacing.SOUTH);
        check(bank.Light(inlet),"An uncovered rail bank can be lit deliberately");
        bank.Tick(.3,24);
        check(map.Values.All(f=>f.State.Lit) && !pipe.HasContent,"An uncovered bank lights its full length and charges every tile exactly once");
        foreach (var fire in map.Values) fire.State.Fuel=.00001;
        bank.Tick(.4,24);
        check(!map.Values.Any(f=>f.State.Lit) && !bank.CanLight,"The visible jets go out when the last metered fuel runs out");
        inlet.State.Fuel=.07; inlet.State.Lit=true;
        var fixture = JsonObject.FromJson(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"fixtures","liquid-burner-schema1.json")));
        var doc = new TreeAttribute();
        foreach (var key in new[]{"schemaVersion","portions","bankPortions"}) doc.SetInt(key,fixture[key].AsInt());
        doc.SetString("extension",fixture["extension"].AsString());
        var saved=new TreeAttribute(); inlet.ToTreeAttributes(saved); saved[LiquidFuelBurner.Key]=doc;
        inlet.FromTreeAttributes(saved,world);
        var drops=block.GetDrops(world,inlet.Pos,null!,2);
        check(inlet.Operational && inlet.Portions==173,"The schema-one reserve and active steam charge load together");
        var packed=drops.Single(s=>s.Attributes.HasAttribute(LiquidFuelBurner.Key));
        double charge=inlet.State.Fuel;
        inlet.OnBlockPlaced(packed);
        var restored=new TreeAttribute(); inlet.ToTreeAttributes(restored); inlet.FromTreeAttributes(restored,world);
        check(inlet.Portions==173 && inlet.State.Fuel==charge && !inlet.State.Lit && packed.StackSize==1 &&
            drops.Sum(s=>s.StackSize)==2 && inlet.ReserveDocument().GetString("extension")=="retain",
            "Moving a burner preserves exactly one reserve and paid charge, including schema-one extension fields");
        foreach (var (key,value) in new[]{("schemaVersion",2),("portions",-1),("portions",801)})
        {
            var broken=(TreeAttribute)saved.Clone(); broken.GetTreeAttribute(LiquidFuelBurner.Key).SetInt(key,value);
            inlet.FromTreeAttributes(broken,world); bank.Tick(.4,24);
            var written=new TreeAttribute(); inlet.ToTreeAttributes(written);
            check(!inlet.Operational && !inlet.CanConnect(BlockFacing.NORTH) && written.ToBytes().SequenceEqual(broken.ToBytes()),
                "Unknown or malformed burner reserves remain byte-preserved and inactive");
        }
        inlet.FromTreeAttributes(saved,world);
        var workshop=new SteamWorkshopSystem();
        workshop.Start(api);
        var coalFire=new SteamMachine { Api=api, Pos=inlet.Pos.WestCopy() };
        Set(coalFire,"Block",new BlockBoilerFirebox { Code=new("gearwright:steamfirebox") });
        entities[coalFire.Pos]=coalFire; workshop.Add(coalFire); workshop.Add(inlet);
        workshopTick!(1);
        check(inlet.Walls==15 && inlet.Bank!=coalFire.Bank, "A liquid burner beside a coal firebox keeps its own walls and inlet");
        foreach (var tile in map.Values.Where(tile=>tile!=inlet)) workshop.Add(tile);
        workshopTick(1);
        check(map.Values.All(tile=>tile.Bank==inlet.Bank) && inlet.Walls==9 && map[(14,15)].Walls==6 &&
            inlet.AtHatch(BlockFacing.NORTH) && inlet.Portions==173, "Adding width and depth opens the internal walls and retains the original fuel inlet");
        foreach (var cell in rectangle.Cells().Where(c=>c.Z==15)) workshop.Remove(map[cell]);
        workshopTick(1);
        check(inlet.Walls==13 && map[(13,14)].Walls==5 && map[(14,14)].Walls==7 && inlet.Portions==173,
            "Removing the rear row restores the rail ends while keeping the three pairs across");
    }
}
