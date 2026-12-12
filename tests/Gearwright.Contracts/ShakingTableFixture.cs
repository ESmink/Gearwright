using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Gearwright.Hydraulics;
using Gearwright.OreWashing;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;
using static Gearwright.Contracts.PumpRuntimeFixture;

namespace Gearwright.Contracts;

internal static class ShakingTableFixture
{
    private sealed class ShaftEntity : BlockEntity { }

    public static void Run(Action<bool,string> check)
    {
        var blocks = new Dictionary<BlockPos, Block>();
        var entities = new Dictionary<BlockPos, BlockEntity>();
        var air = new Block { Code = new("game:air") };
        var chunk = Stub.Create<IWorldChunk>((_, _) => null);
        var access = Stub.Create<IBlockAccessor>((m,a) => m.Name switch {
            "GetChunkAtBlockPos" => chunk, "GetBlock" => blocks.GetValueOrDefault((BlockPos)a![0]!, air),
            "GetBlockEntity" => entities.GetValueOrDefault((BlockPos)a![0]!), _ => null });
        var feed = new Item { ItemId=1, Code=new("gearwright:crushed-nativecopper"), MaxStackSize=64 };
        var nugget = new Item { ItemId=2, Code=new("game:nugget-nativecopper"), MaxStackSize=128 };
        var slate = new Item { ItemId=3, Code=new("game:stone-slate"), MaxStackSize=64 };
        var raw = new Item { ItemId=4, Code=new("game:ore-poor-nativecopper-granite"), Attributes=JsonObject.FromJson("{\"metalUnits\":15}") };
        raw.Variant = new(new Dictionary<string,string> { ["ore"]="nativecopper", ["grade"]="poor" });
        var powder = new CrushingProperties { HardnessTier=3 };
        var hematite = new Item { ItemId=5, Code=new("game:ore-rich-hematite-granite"), CrushingProps=powder,
            Attributes=JsonObject.FromJson("{\"metalUnits\":30}") };
        hematite.Variant = new(new Dictionary<string,string> { ["ore"]="hematite", ["grade"]="rich" });
        var legacyFeed = new ItemWashFeed { ItemId=6, Code=new("gearwright:washfeed-nativecopper"), MaxStackSize=128 };
        legacyFeed.Variant = new(new Dictionary<string,string> { ["ore"]="nativecopper" });
        var ironFeed = new Item { ItemId=7, Code=new("game:crushed-iron") };
        var ironNugget = new Item { ItemId=8, Code=new("game:nugget-hematite"), MaxStackSize=128 };
        var items = new List<Item> { feed, nugget, slate, raw, hematite, legacyFeed, ironFeed, ironNugget };
        var logger = Stub.Create<ILogger>((_,_) => null);
        var drops = new List<EntityItem>();
        var random = new Random(8);
        long now = 0;
        EntityItem Spawn(ItemStack stack, Vec3d where)
        {
            var drop = new EntityItem { Itemstack = stack };
            drop.Pos.SetPos(where);
            drops.Add(drop);
            return drop;
        }
        var world = Stub.Create<IWorldAccessor>((m,a) => m.Name switch {
            "get_BlockAccessor"=>access, "get_Logger"=>logger, "get_Side"=>EnumAppSide.Server, "get_Items"=>items,
            "GetItem" => items.Find(i => a![0] is int id ? i.ItemId == id : i.Code.Equals(a[0])),
            "get_Rand" => random, "get_ElapsedMilliseconds" => now,
            "SpawnItemEntity" => Spawn((ItemStack)a![0]!, (Vec3d)a[1]!),
            "GetNearestEntity" => drops.Find(d => ((ActionConsumable<Entity>)a![3]!)(d)),
            _=>null });
        var survival = new SurvivalCoreSystem();
        Set(survival, "metalsByCode", new Dictionary<string,MetalPropertyVariant>());
        var loader = Stub.Create<IModLoader>((m,_) => m.Name=="GetModSystem" ? survival : null);
        var api = Stub.Create<ICoreAPI>((m,_) => m.Name switch {
            "get_World"=>world, "get_Side"=>EnumAppSide.Server, "get_ModLoader"=>loader, _=>null });
        foreach (var item in items) Set(item, "api", api);
        new OreWashingSystem().AssetsFinalize(api);
        check(raw.CrushingProps?.CrushedStack.ResolvedItemstack?.Collectible == feed && raw.CrushingProps.Quantity.avg == 4 &&
            hematite.CrushingProps?.CrushedStack.ResolvedItemstack?.Collectible == ironFeed &&
            hematite.CrushingProps.HardnessTier == 3 && hematite.CrushingProps.Quantity.avg == 8 && nugget.CrushingProps == null,
            "The vanilla crusher takes graded chunks directly and retains the native iron powder and cap tier");

        var table = new ShakingTable { Api=api, Pos=new BlockPos(8,8,8) };
        var block = new BlockShakingTable { Code=new("gearwright:shaking-table-north") };
        block.Variant = new(new Dictionary<string,string> { ["facing"]="north" });
        Set(table,"Block",block); blocks[table.Pos]=block; entities[table.Pos]=table;
        blocks[table.Tail]=new BlockMultiblock { OffsetInv=new Vec3i(-1,0,0) };
        var pipe = new BlockEntityFluidPipe { Api=api, Pos=table.Tail.SouthCopy() };
        entities[pipe.Pos]=pipe;
        Set(pipe,"ports", Enumerable.Repeat(true,6).ToArray());
        pipe.CommitPumpTransfer(new(HydraulicCodes.FreshWater), 5, 20, 0, BlockFacing.NORTH);
        var shaft = new ShaftEntity { Api=api, Pos=table.Pos.SouthCopy() };
        var axle = new BlockAxle { Code=new("game:woodenaxle-ns") };
        Set(shaft,"Block",axle); entities[shaft.Pos]=shaft; blocks[shaft.Pos]=axle;
        var drive = new BEBehaviorMPAxle(shaft);
        var net = new MechanicalNetwork { Valid=true, fullyLoaded=true, Speed=6 };
        Set(drive,"network",net); Set(drive,"gearedRatio",1f);
        shaft.Behaviors.Add(drive); net.Join(drive);
        var slots=table.Inventory;
        slots.Api=api;
        var input = new DummySlot(new ItemStack(feed,64));
        check(slots.GetAutoPushIntoSlot(BlockFacing.UP,input)==slots[0] &&
            slots.GetAutoPushIntoSlot(BlockFacing.EAST,input)==null && slots.GetAutoPushIntoSlot(BlockFacing.UP,new DummySlot(new ItemStack(nugget)))==null &&
            slots.GetAutoPullFromSlot(BlockFacing.DOWN)==slots[1], "Only fresh feed enters from above and the lower chute receives concentrate");

        var crusher = new BEPulverizer { Api=api, Pos=table.Pos.WestCopy().Up() };
        Set(crusher,"Facing",BlockFacing.NORTH);
        blocks[crusher.Pos] = new Block { Code=new("game:pulverizerframe-north") };
        Set(crusher,"mat",new Matrixf().RotateYDeg(90));
        var crush = typeof(BEPulverizer).GetMethod("Crush", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        for (int i=0; i<2; i++)
        {
            if (i == 1) entities[table.Pos.UpCopy()] = new BlockEntityItemFlow { PushFaces = [BlockFacing.DOWN] };
            crusher.Inventory[i].Itemstack = new(raw,1);
            crush.Invoke(crusher, [i, 1, i==0 ? -.25 : .25]);
            now += 1000;
            table.Tick(.5f);
        }
        var connections = new TreeAttribute(); table.ToTreeAttributes(connections);
        check(connections.GetInt("washFitting")==3 && drops.Count==2 && drops.All(d=>!d.Alive) && slots[0].StackSize==6 &&
            slots.Count==2 && slots[1].StackSize==2 && pipe.ContentAmountLitres==4.875,
            "Both native pounders feed through the shared chute inlet, processing one portion per step with one output");
        blocks.Remove(crusher.Pos);
        for (int i=0; i<6; i++) table.Tick(.125f);
        check(slots[0].Empty && slots[1].StackSize==8, "Two actual poor copper chunks return eight nuggets after both powder stacks are washed");
        slots[0].Itemstack=new(feed,1); slots[1].Itemstack=new(nugget,128);
        double before = pipe.ContentAmountLitres;
        table.Tick(.125f);
        check(slots[0].StackSize==1 && slots[1].StackSize==128 && pipe.ContentAmountLitres==before,
            "A full drawer consumes neither powder nor water");
        slots[1].Itemstack=null;
        slots[0].Itemstack=new(ironFeed,1); table.Tick(.125f);
        check(slots[1].Itemstack?.Collectible==ironNugget && slots[1].StackSize==1, "Ordinary vanilla crushed iron yields one hematite nugget");
        slots[1].Itemstack=null;
        pipe.CommitPumpTransfer(new(HydraulicCodes.FreshWater), 4, 20, 0, BlockFacing.NORTH);
        slots[0].Itemstack=input.Itemstack!.Clone();
        net.Speed=0; table.Tick(.5f);
        check(slots[0].StackSize==64 && slots[1].Empty && pipe.ContentAmountLitres==4,"A stationary axle cannot wash a portion");
        net.Speed=-6;
        for (int i=0; i<64; i++) table.Tick(.125f);
        check(slots[0].Empty && slots[1].StackSize==64 && pipe.ContentAmountLitres==0,
            "A reversing axle washes a full powder stack into 64 native nuggets with four litres of water");
        slots[0].Itemstack=new(feed,4); table.Tick(.5f);
        check(slots[0].StackSize==4 && slots[1].StackSize==64,"Running dry leaves the next portion untouched");

        var oldShaft = shaft.Pos;
        blocks.Remove(oldShaft); entities.Remove(oldShaft); net.nodes.Remove(oldShaft);
        shaft.Pos=table.Pos.NorthCopy(); blocks[shaft.Pos]=axle; entities[shaft.Pos]=shaft; net.Join(drive);
        pipe.CommitPumpTransfer(new(HydraulicCodes.FreshWater), 1, 20, 0, BlockFacing.NORTH);
        table.Tick(.125f);
        check(table.Mirrored && pipe.ContentAmountLitres==1 && !pipe.IsConnected(BlockFacing.NORTH) && slots[0].StackSize==4,
            "Moving the axle mirrors an installed table and disconnects the pipe on the old side");
        entities.Remove(pipe.Pos); pipe.Pos=table.Tail.NorthCopy(); entities[pipe.Pos]=pipe;
        check(pipe.IsConnected(BlockFacing.SOUTH), "The mirrored pipe renders a connection into the drawer block");
        blocks[oldShaft]=axle;
        table.Tick(.125f);
        check(table.Mirrored && slots[0].StackSize==3 && slots[1].StackSize==65 && pipe.ContentAmountLitres==.9375,
            "The mirrored same-side line washes ore and retains its connected side when a second axle is placed");
        blocks.Remove(shaft.Pos); blocks.Remove(oldShaft);
        table.Tick(.125f);
        check(table.Mirrored && slots[0].StackSize==3 && !net.nodes.ContainsKey(table.Pos), "Removing both axles holds the layout and releases the load");

        var saved=new TreeAttribute(); table.ToTreeAttributes(saved);
        var json=JsonObject.FromJson(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"fixtures","shaking-table-schema1.json")));
        var document=new TreeAttribute(); saved[WashState.Key]=document;
        document.SetInt("schemaVersion", json["schemaVersion"].AsInt());
        document.SetDouble("work",json["work"].AsDouble()); document.SetString("foreign",json["foreign"].AsString());
        var inventory=saved.GetTreeAttribute("inventory"); inventory.SetString("extension","retain");
        var legacy=json["inventory"];
        inventory.SetInt("qslots",legacy["qslots"].AsInt());
        var oldSlots=inventory.GetTreeAttribute("slots");
        oldSlots.SetItemstack("0",new(legacyFeed,legacy["feed"].AsInt())); oldSlots.SetItemstack("1",new(nugget,legacy["nuggets"].AsInt()));
        oldSlots.SetItemstack("2",new(slate,legacy["tailings"].AsInt()));
        oldSlots.SetString("annotation","retain too");
        table.FromTreeAttributes(saved,world);
        var again=new TreeAttribute(); table.ToTreeAttributes(again); table.FromTreeAttributes(again,world);
        check(table.Writable && !table.Mirrored && again.GetTreeAttribute(WashState.Key).GetInt("schemaVersion")==2 &&
            again.GetTreeAttribute(WashState.Key).GetDouble("work")==1.5 && again.GetTreeAttribute(WashState.Key).GetString("foreign")=="keep" &&
            slots.Count==2 && slots[0].StackSize==9 && slots[1].StackSize==17 && again.GetTreeAttribute("inventory").GetInt("qslots")==2 &&
            again.GetTreeAttribute("inventory").GetTreeAttribute("slots").GetItemstack("2")?.StackSize==128 &&
            again.GetTreeAttribute("inventory").GetString("extension")=="retain" &&
            again.GetTreeAttribute("inventory").GetTreeAttribute("slots").GetString("annotation")=="retain too",
            "Schema one migrates and reloads with its turns, feed, nuggets, retired slot record and extension fields");
        var current = JsonObject.FromJson(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"fixtures","shaking-table-schema2.json")));
        document = (TreeAttribute)again.GetTreeAttribute(WashState.Key);
        document.SetDouble("work", current["work"].AsDouble()); document.SetBool("mirrored", current["mirrored"].AsBool());
        var recovery=document.GetTreeAttribute("recovery");
        foreach (var mineral in new[]{"hematite","nativecopper"}) recovery.SetInt(mineral,current["recovery"][mineral].AsInt());
        table.FromTreeAttributes(again,world);
        var restored=new TreeAttribute(); table.ToTreeAttributes(restored); table.FromTreeAttributes(restored,world);
        blocks[shaft.Pos]=axle; table.Tick(.125f);
        check(table.Mirrored && slots[0].StackSize==8 && slots[1].StackSize==19,
            "The saved supply face and mineral-specific bonus survive reload and finish the next single portion");
        foreach (Action<ITreeAttribute> invalidate in new Action<ITreeAttribute>[] {
            t=>t.GetTreeAttribute(WashState.Key).SetInt("schemaVersion",3),
            t=>t.GetTreeAttribute(WashState.Key).GetTreeAttribute("recovery").SetInt("nativecopper",4),
            t=>t.GetTreeAttribute(WashState.Key).SetInt("mirrored",1),
            t=>t.GetTreeAttribute(WashState.Key).SetDouble("work",double.NaN),
            t=>t.GetTreeAttribute("inventory").GetTreeAttribute("slots").SetString("1","damaged"),
            t=>t.SetString("inventory","damaged") })
        {
            var bad=again.Clone(); invalidate(bad); table.FromTreeAttributes(bad,world);
            table.Tick(.5f);
            var preserved=new TreeAttribute(); table.ToTreeAttributes(preserved);
            check(!table.Writable && Bytes(preserved).SequenceEqual(Bytes(bad)), "Damaged or newer table data remains byte-for-byte intact");
        }
        foreach (var aisle in BlockFacing.HORIZONTALS)
        {
            var empty = new ShakingTable { Api=api, Pos=new BlockPos(20+aisle.Index*5,8,8) };
            var facingBlock = new BlockShakingTable { Code=new("gearwright","shaking-table-"+aisle.Code),
                Variant=new(new Dictionary<string,string> { ["facing"]=aisle.Code }) };
            Set(empty,"Block",facingBlock); blocks[empty.Pos]=facingBlock; entities[empty.Pos]=empty;
            var offset=facingBlock.Tail.Opposite.Normali;
            blocks[empty.Tail]=new BlockMultiblock { OffsetInv=new Vec3i(offset.X,0,offset.Z) };
            var near=empty.Pos.AddCopy(aisle);
            string parallel=aisle.Axis == EnumAxis.X ? "we" : "ns";
            string cross=parallel == "we" ? "ns" : "we";
            blocks[near]=new BlockAxle { Code=new("game","woodenaxle-"+cross) };
            empty.Tick(.125f);
            check(!empty.Mirrored,"A crosswise axle cannot flip the "+aisle.Code+" layout");
            blocks[near]=new BlockAxle { Code=new("game","woodenaxle-"+parallel) };
            empty.Tick(.125f);
            pipe.Pos=empty.Tail.AddCopy(aisle);
            check(empty.Mirrored && pipe.IsConnected(aisle.Opposite),"The "+aisle.Code+" inlet follows its aligned axle even before feed is loaded");
            blocks.Remove(near); blocks[empty.Pos.AddCopy(aisle.Opposite)]=new BlockAxle { Code=new("game","woodenaxle-"+parallel) };
            empty.Tick(.125f);
            check(!empty.Mirrored && !pipe.IsConnected(aisle.Opposite),"Moving the axle back restores the original "+aisle.Code+" layout");
        }
        TestRetiredItem(check);
        TestOreCatalog(check);
    }

    private static JObject ReadAsset(string file) =>
        JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "wash-assets", file)));

    private static void TestOreCatalog(Action<bool,string> check)
    {
        var catalog = new Dictionary<AssetLocation, Item>();
        void Register(Item item) { item.ItemId = catalog.Count + 1; catalog.Add(item.Code, item); }
        foreach (var entry in ReadAsset("ore-nugget.json")["variants"]!)
            Register(new ItemNugget { Code = new("game", "nugget-" + entry["Code"]!.Value<string>()) });
        foreach (var (file, domain) in new[] { ("crushed.json", "game"), ("added-powders.json", "gearwright") })
        {
            foreach (string? material in ReadAsset(file)["variantgroups"]![0]!["states"]!.Values<string>())
                Register(new Item { Code = new(domain, "crushed-" + material) });
        }

        var chunks = new List<(ItemOre Chunk, ItemNugget Nugget)>();
        foreach (string file in new[] { "ore-graded.json", "crystalizedore-graded.json" })
        {
            var definition = ReadAsset(file);
            var yields = (JObject)definition["attributes"]!["metalUnitsByType"]!;
            foreach (string code in definition["allowedVariants"]!.Values<string>().OfType<string>())
            {
                var parts = code.Split('-');
                string mineral = parts[2].Split('_')[^1];
                if (catalog.GetValueOrDefault(new("game", "nugget-" + mineral)) is not ItemNugget nugget) continue;
                var chunk = new ItemOre { Code = new("game", code),
                    Variant = new(new Dictionary<string,string> { ["grade"] = parts[1], ["ore"] = parts[2] }) };
                int units = (int)yields.Properties().First(p => chunk.WildCardMatch(new AssetLocation("game", p.Name))).Value;
                chunk.Attributes = JsonObject.FromJson($"{{metalUnits:{units}}}");
                Register(chunk);
                chunks.Add((chunk, nugget));
            }
        }
        var world = Stub.Create<IWorldAccessor>((m, a) => m.Name switch {
            "get_Items" => catalog.Values.ToList(), "GetItem" => catalog.GetValueOrDefault((AssetLocation)a![0]!), _ => null
        });
        var api = Stub.Create<ICoreAPI>((m, _) => m.Name == "get_World" ? world : null);
        foreach (var item in catalog.Values) Set(item, "api", api);
        new OreWashingSystem().AssetsFinalize(api);
        var covered = new HashSet<string>();
        var hammerRecipe = new GridRecipe { Ingredients = new() {
            ["H"] = new() { IsTool = true }, ["S"] = new() { Type = EnumItemClass.Item }
        } };
        foreach (var (chunk, nugget) in chunks)
        {
            var hammerOutput = new DummySlot(new ItemStack(nugget));
            nugget.OnCreatedByCrafting([new DummySlot(new ItemStack(chunk))], hammerOutput, hammerRecipe);
            int hammer = hammerOutput.StackSize;
            var recipe = chunk.CrushingProps;
            var powder = recipe?.CrushedStack.ResolvedItemstack?.Collectible;
            int washed = (int)(recipe?.Quantity.avg ?? 0);
            string mineral = nugget.Code.Path["nugget-".Length..];
            string recovered = mineral is "limonite" or "magnetite" ? "hematite" : mineral;
            if (OreWashingSystem.NuggetMineral(powder) != recovered || recipe?.Quantity.var != 0 ||
                washed != (int)Math.Ceiling(1.25 * hammer) || 4 * washed < 5 * hammer || washed > 2 * hammer)
                throw new InvalidDataException($"Unexpected recovery for {chunk.Code}: hammer {hammer}, pulverizer {washed} {powder?.Code}");
            covered.Add(mineral);
        }
        var chunkMinerals = catalog.Values.OfType<ItemNugget>().Select(item => item.Code.Path["nugget-".Length..]).ToHashSet();
        // The game registers a wolframite nugget but supplies no graded wolframite chunks.
        chunkMinerals.Remove("wolframite");
        check(covered.SetEquals(chunkMinerals) && chunks.Count > 500, $"All {chunks.Count} ordinary and crystallized chunk variants meet the hammer comparison across {covered.Count} minerals");
        check(OreWashingSystem.NuggetMineral(catalog[new("gearwright:crushed-wolframite")]) == "wolframite",
            "The additional wolframite powder resolves to the registered vanilla nugget");
        check(OreWashingSystem.NuggetMineral(catalog[new("game:crushed-quartz")]) == null &&
            OreWashingSystem.NuggetMineral(catalog[new("game:nugget-nativecopper")]) == null,
            "Quartz powder and loose nuggets cannot enter the table");

        var rules = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "wash-remaps.json")));
        var charges = new HashSet<string>();
        foreach (var rule in rules["gearwright:retire-wash-charges"]!)
        {
            var words = rule.ToString().Split(' ');
            var target = new AssetLocation(words[2]);
            var source = new AssetLocation(words[3]);
            var original = source.Path.Split('-');
            if (words.Length != 5 || words[0] != "/iir" || words[1] != "remapq" || words[4] != "force" ||
                source.Domain != "gearwright" || original[0] != "washcharge" || catalog.GetValueOrDefault(target) is not ItemOre chunk ||
                chunk.Variant["grade"] != original[1] || chunk.Variant["ore"] != original[2] || !charges.Add(source.Path))
                throw new InvalidDataException($"Invalid saved-charge remap: {rule}");
        }
        check(charges.Count == 32, "All retired charges restore registered chunks with the same mineral and grade");
    }

    private static void TestRetiredItem(Action<bool,string> check)
    {
        var rules=Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"wash-remaps.json")));
        var command=rules["gearwright:retire-washed-tailings"]!.Single().ToString().Split(' ');
        var codes=new Dictionary<int,AssetLocation> { [11]=new("gearwright:wash-tailings"), [12]=new("gearwright:washfeed-nativecopper"),
            [13]=new("game:nugget-nativecopper") };
        var type=Type.GetType("Vintagestory.Server.ServerSystemItemIdRemapper, VintagestoryLib",true)!;
        var method=type.GetMethod("AutoRemap",System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!;
        var remapper=System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
        check(command[0]=="/iir" && command[1]=="remapq" && (bool)method.Invoke(remapper,[command[3],command[2],codes])! &&
            codes[11].ToString()=="game:stone-slate" && codes[12].ToString()=="gearwright:washfeed-nativecopper" &&
            codes[13].ToString()=="game:nugget-nativecopper", "The native save remapper retires only the old tailings item ID");
    }

    private static byte[] Bytes(IAttribute attribute)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        attribute.ToBytes(writer);
        return stream.ToArray();
    }
}
