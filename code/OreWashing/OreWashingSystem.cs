using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Gearwright.OreWashing;

public sealed class ItemWashFeed : Item { }

public sealed class OreWashingSystem : ModSystem
{
    // The three iron ores share one powder in the base game.
    private static readonly Dictionary<AssetLocation, string> NuggetsByPowder = new()
    {
        [new("game:crushed-iron")] = "hematite",
        [new("game:crushed-cassiterite")] = "cassiterite",
        [new("game:crushed-galena")] = "galena",
        [new("game:crushed-sphalerite")] = "sphalerite",
        [new("game:crushed-chromite")] = "chromite",
        [new("game:crushed-ilmenite")] = "ilmenite",
        [new("gearwright:crushed-nativecopper")] = "nativecopper",
        [new("gearwright:crushed-malachite")] = "malachite",
        [new("gearwright:crushed-bismuthinite")] = "bismuthinite",
        [new("gearwright:crushed-nativegold")] = "nativegold",
        [new("gearwright:crushed-nativesilver")] = "nativesilver",
        [new("gearwright:crushed-pentlandite")] = "pentlandite",
        [new("gearwright:crushed-uranium")] = "uranium",
        [new("gearwright:crushed-wolframite")] = "wolframite",
        [new("gearwright:crushed-rhodochrosite")] = "rhodochrosite",
    };
    private static readonly Dictionary<string, AssetLocation> PowdersByMineral =
        NuggetsByPowder.ToDictionary(pair => pair.Value, pair => pair.Key);

    internal static string? NuggetMineral(CollectibleObject? input) => input switch
    {
        ItemWashFeed oldFeed => oldFeed.Variant["ore"],
        { Code: { } code } => NuggetsByPowder.GetValueOrDefault(code),
        _ => null
    };

    public override void Start(ICoreAPI api)
    {
        api.RegisterItemClass("GearwrightWashFeed", typeof(ItemWashFeed));
        api.RegisterBlockClass("GearwrightShakingTable", typeof(BlockShakingTable));
        api.RegisterBlockEntityClass("GearwrightShakingTable", typeof(ShakingTable));
        api.RegisterBlockBehaviorClass("GearwrightWashFootprint", typeof(ShakingTableFootprint));
    }

    public override void AssetsFinalize(ICoreAPI api)
    {
        foreach (var item in api.World.Items)
        {
            if (item?.Code?.Domain != "game" || item.Code.FirstCodePart() is not ("ore" or "crystalizedore") ||
                !item.Variant.ContainsKey("grade") ||
                !item.Variant.TryGetValue("ore", out string? raw)) continue;
            string mineral = raw[(raw.LastIndexOf('_') + 1)..];
            string recovered = mineral is "limonite" or "magnetite" ? "hematite" : mineral;
            if (!PowdersByMineral.TryGetValue(recovered, out var powderCode)) continue;
            var powder = api.World.GetItem(powderCode);
            var nugget = api.World.GetItem(new AssetLocation("game", "nugget-" + mineral));
            if (powder == null || nugget == null) continue;

            int hammerYield = Math.Max(1, (item.Attributes?["metalUnits"].AsInt(5) ?? 5) / 5);
            int portions = hammerYield + (hammerYield + 3) / 4;
            item.CrushingProps = new CrushingProperties {
                CrushedStack = new JsonItemStack { Type = EnumItemClass.Item, Code = powder.Code, ResolvedItemStack = new ItemStack(powder) },
                Quantity = NatFloat.createUniform(portions, 0),
                HardnessTier = item.CrushingProps?.HardnessTier ?? nugget.CrushingProps?.HardnessTier ?? 1
            };
        }
    }
}
