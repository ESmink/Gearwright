using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gearwright.Hydraulics;
using Gearwright.Steam;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;
using static Gearwright.Contracts.PumpRuntimeFixture;

namespace Gearwright.Contracts;

internal static class ProcessVatFixture
{
    private sealed class ShaftHost : BlockEntity { }
    internal static void Run(Action<bool,string> check)
    {
        var items = new Dictionary<string,Item>();
        foreach (var code in new[] { "game:rot", "game:pressedmash-apple", "game:flaxfibers", "game:pulp-linen",
            "game:grain-spelt", "game:ciderportion-spelt", "game:fruit-redapple", "game:ciderportion-apple",
            "game:waterportion", "gearwright:fertilizer-mash", "game:grain-sunflower", "game:grain-flax", "game:vegetable-parsnip", "gearwright:biofuelportion" })
            items.Add(code, new Item { Code=new(code), ItemId=items.Count+1, MaxStackSize=code.Contains("portion") ? 5000 : 64,
                Attributes=JsonObject.FromJson(code.Contains("portion") ? "{waterTightContainerProps:{containable:true,itemsPerLitre:100}}" : "{}") });
        var blocks = new Dictionary<BlockPos,Block>();
        var entities = new Dictionary<BlockPos,BlockEntity>();
        var chunk = Stub.Create<IWorldChunk>((_,_)=>null);
        var air = new Block { Code=new("game:air") };
        var access = Stub.Create<IBlockAccessor>((m,a) => m.Name switch {
            "GetBlock" => blocks.GetValueOrDefault((BlockPos)a![0]!,air), "GetBlockEntity" => entities.GetValueOrDefault((BlockPos)a![0]!),
            "GetChunkAtBlockPos" => chunk, _=>null });
        double now=100;
        var calendar=Stub.Create<IGameCalendar>((m,_)=>m.Name=="get_TotalHours"?now:null);
        var logger=Stub.Create<ILogger>((_,_)=>null);
        var world=Stub.Create<IWorldAccessor>((m,a)=>m.Name switch {
            "get_BlockAccessor"=>access,"get_Calendar"=>calendar,"get_Side"=>EnumAppSide.Server,"get_Logger"=>logger,
            "GetItem"=>a![0] is int id ? items.Values.FirstOrDefault(i=>i.ItemId==id) : items.GetValueOrDefault(a[0]!.ToString()!), _=>null });
        var api=Stub.Create<ICoreAPI>((m,_)=>m.Name switch { "get_World"=>world,"get_Side"=>EnumAppSide.Server,_=>null });
        foreach (var item in items.Values) Set(item,"api",api);
        var vat=new ProcessVat { Api=api, Pos=new BlockPos(10,8,10) };
        var block=new BlockProcessVat { Code=new("gearwright:process-vat-north"), Variant=new(new Dictionary<string,string>{{"facing","north"}}) };
        block.Drops=[new BlockDropItemStack { ResolvedItemstack=new ItemStack(block), Quantity=NatFloat.createUniform(1,0) }];
        Set(vat,"Block",block); blocks[vat.Pos]=block; entities[vat.Pos]=vat;
        blocks[vat.Pos.UpCopy()]=new BlockMultiblock { OffsetInv=new Vec3i(0,-1,0) };
        var pipe=new BlockEntityFluidPipe { Api=api, Pos=vat.Pos.WestCopy() };
        Set(pipe,"ports",Enumerable.Repeat(true,6).ToArray()); entities[pipe.Pos]=pipe;
        var axle=new BlockAxle { Code=new("game:woodenaxle-ns") };
        var host=new ShaftHost { Api=api,Pos=vat.Pos.UpCopy().SouthCopy() }; Set(host,"Block",axle);
        blocks[host.Pos]=axle; entities[host.Pos]=host;
        var drive=new BEBehaviorMPAxle(host);
        var net=new MechanicalNetwork { Valid=true,fullyLoaded=true,Speed=-6 };
        Set(drive,"network",net); Set(drive,"gearedRatio",1f); host.Behaviors.Add(drive); net.Join(drive);
        var hand=new DummySlot();
        var manager=Stub.Create<IPlayerInventoryManager>((m,_)=>m.Name=="get_ActiveHotbarSlot"?hand:null);
        var player=Stub.Create<IPlayer>((m,_)=>m.Name=="get_InventoryManager"?manager:null);
        check(pipe.IsConnected(BlockFacing.EAST) && vat.DrivePos.Equals(host.Pos),"The rear upper axle and lower jacket meet the approved sockets");

        var flask=new BlockBucket { Code=new("game:woodbucket"), BlockId=2 };
        Set(flask,"api",api); Set(flask,"Props",new LiquidTopOpenContainerProps { CapacityLitres=1 });
        var held=new ItemStack(flask);
        var fuelCrops = new Dictionary<string,int> { ["game:grain-sunflower"]=12, ["game:grain-flax"]=8, ["game:vegetable-parsnip"]=12 };
        foreach (var (crop, amount) in fuelCrops)
            check(VatRecipe.For(crop) is { Water: 400, Turns: 16, Heated: true, RestHours: 0,
                Product: "gearwright:biofuelportion", Yield: 200, Liquid: true } recipe && recipe.Ingredients == amount,
                "The two-litre biofuel recipe uses the listed crop quantity for "+crop);
        foreach (string code in new[] {"game:rot","game:pressedmash-apple","game:flaxfibers","game:grain-spelt","game:fruit-redapple"}.Concat(fuelCrops.Keys))
        {
            var recipe=VatRecipe.For(code)!;
            hand.Itemstack=new ItemStack(items[code],recipe.Ingredients+1);
            check(vat.Interact(player) && vat.Batch.Count==recipe.Ingredients && hand.StackSize==1, "Loading takes exactly one batch of "+code);
            for (int i=0; i<recipe.Water/100; i++)
            {
                flask.SetContent(held,new ItemStack(items[HydraulicCodes.FreshWater],100));
                if (vat.TransferLiquid(flask,held)!=100) throw new Exception("Water transfer failed for "+code);
            }
            pipe.CommitPumpTransfer(new(HydraulicCodes.FreshWater),4,20,0,BlockFacing.EAST);
            if (recipe.Heated) { vat.Tick(.25f); check(vat.Batch.Turns==0,"Cold pipe contents cannot warm "+code); }
            pipe.CommitPumpTransfer(new(HydraulicCodes.Steam),30,100,0,BlockFacing.EAST);
            net.Speed=0; vat.Tick(.25f);
            check(pipe.ContentAmountLitres==30 && vat.Batch.Turns==0,"A stalled paddle consumes no steam");
            net.Speed=-6;
            for (int i=0; i<80 && !vat.Batch.Locked; i++) vat.Tick(.25f);
            check(Math.Abs(pipe.ContentAmountLitres-(recipe.Heated?30-recipe.Turns:30))<1e-8, "The jacket meters actual work for "+code);
            if (recipe.RestHours>0)
            {
                check(vat.Batch.Remaining==0 && vat.Batch.RestUntil==now+recipe.RestHours, "Only the completed mixing stage starts the calendar rest");
                var saved=new TreeAttribute(); vat.ToTreeAttributes(saved); vat.FromTreeAttributes(saved,world);
                now+=recipe.RestHours; net.Speed=0; vat.Tick(.25f);
            }
            check(vat.Batch.Remaining==recipe.Yield,"Finished yield for "+code);
            if (recipe.Liquid)
            {
                flask.SetContent(held,new ItemStack(items[HydraulicCodes.FreshWater],20));
                check(vat.TransferLiquid(flask,held)==0 && vat.Batch.Remaining==200,"A container holding a different liquid leaves the batch intact");
                flask.SetContent(held,null!);
                check(vat.TransferLiquid(flask,held)==100 && vat.Batch.Remaining==100 && vat.TransferLiquid(flask,held)==0,
                    "A full one-litre container leaves the second litre in the vat");
                var drops=block.GetDrops(world,vat.Pos,null!,2);
                var portable=drops.Single(stack=>stack.Attributes.HasAttribute(VatBatch.Key));
                check(portable.StackSize==1 && drops.Sum(stack=>stack.StackSize)==2,"Only one survival drop carries the batch under a multiplied drop rate");
                vat.OnBlockPlaced(portable);
                check(vat.Batch.Remaining==100, "Moving the vat preserves the undrawn litre of "+recipe.Product);
                if (fuelCrops.ContainsKey(code))
                {
                    flask.SetContent(held,new ItemStack(items[LiquidFuelBurner.Biofuel],60));
                    check(vat.TransferLiquid(flask,held)==40 && flask.GetContent(held)?.StackSize==100 && vat.Batch.Remaining==60,
                        "A partly filled burner-fuel bucket accepts the product from "+code);
                }
                flask.SetContent(held,null!);
                int expectedPour=fuelCrops.ContainsKey(code) ? 60 : 100;
                check(vat.TransferLiquid(flask,held)==expectedPour && flask.GetContent(held)?.Collectible.Code.ToString()==recipe.Product,
                    "The matching liquid survives moving a partly drained vat");
                flask.SetContent(held,null!);
            }
            else
            {
                hand.Itemstack=null;
                check(vat.Interact(player) && hand.StackSize==recipe.Yield && hand.Itemstack!.Collectible.Code.ToString()==recipe.Product,
                    "The empty hand collects the full solid batch");
            }
            check(vat.Batch.Empty && vat.Batch.Recipe==null,"Collection clears the completed batch once");
        }
        var fixture=JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"fixtures","process-vat-schema1.json")));
        var doc=new TreeAttribute();
        foreach (var field in fixture.Properties())
        {
            if (field.Value.Type == JTokenType.Float) doc.SetDouble(field.Name,(double)field.Value);
            if (field.Value.Type == JTokenType.Integer) doc.SetInt(field.Name,(int)field.Value);
            if (field.Value.Type == JTokenType.String) doc.SetString(field.Name,(string)field.Value!);
        }
        var attr=new TreeAttribute(); attr.SetString("lot",(string)fixture["ingredientAttributes"]!["lot"]!); doc["ingredientAttributes"]=attr;
        var roundTrip=VatBatch.Read(doc,world)!.Write();
        check(roundTrip.GetString("extension")=="retain" && VatBatch.Read(roundTrip,world)!.RestUntil==268 &&
            roundTrip.GetTreeAttribute("ingredientAttributes").GetString("lot")=="north-field","The schema-one fixture preserves its timing, ingredient data and extension");
        foreach (Action<ITreeAttribute> damage in new Action<ITreeAttribute>[] { d=>d.SetInt("schemaVersion",2),
            d=>d.SetInt("remaining",1),d=>d.SetDouble("turns",double.NaN),d=>d.SetString("ingredient","game:missing"),
            d=>d.SetInt("water",-5) })
        {
            var snapshot=new TreeAttribute(); var bad=doc.Clone(); damage(bad); snapshot[VatBatch.Key]=bad;
            vat.FromTreeAttributes(snapshot,world); vat.Tick(.25f);
            var written=new TreeAttribute(); vat.ToTreeAttributes(written);
            check(!vat.Writable && !vat.Interact(player) && snapshot.ToBytes().SequenceEqual(written.ToBytes()),
                "Unknown or damaged batches preserve the entire document without writing");
        }
    }
}
