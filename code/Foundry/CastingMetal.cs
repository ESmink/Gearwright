using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Gearwright.Foundry;

internal static class CastingMetal
{
    // Five units buy one remeltable nugget. Alloys only have metal bits.
    internal static Item? RefundItem(IWorldAccessor world, Item metal)
    {
        string type = metal.Code.Path["ingot-".Length..];
        string? ore = type switch {
            "copper" or "gold" or "silver" => "native"+type,
            "bismuth"=>"bismuthinite", "tin"=>"cassiterite", "lead"=>"galena", "nickel"=>"pentlandite",
            "zinc"=>"sphalerite", "chromium"=>"chromite", "titanium"=>"ilmenite", "platinum"=>"platinum", _=>null
        };
        bool SameValue(Item? item) => item?.CombustibleProps is { SmeltedRatio:20,SmeltedStack.StackSize:1 } props &&
            props.SmeltedStack.ResolvedItemstack?.Item?.Code.Equals(metal.Code)==true;
        if (ore!=null && world.GetItem(new AssetLocation("game","nugget-"+ore)) is { } nugget && SameValue(nugget))
            return nugget;
        var bit = world.GetItem(new AssetLocation(metal.Code.Domain,"metalbit-"+type));
        return SameValue(bit) ? bit : null;
    }

    internal static void Refund(IWorldAccessor world, BlockPos pos, ref Item? metal, ref int units)
    {
        if (world.Side!=EnumAppSide.Server || metal==null || units<=0) return;
        if (units>=5)
        {
            var item=RefundItem(world,metal);
            if (item==null) return;
            while (units>=5)
            {
                int count=Math.Min(units/5,Math.Max(1,item.MaxStackSize));
                if (world.SpawnItemEntity(new ItemStack(item,count),pos.ToVec3d().Add(.5,.75,.5))==null) return;
                units-=count*5;
            }
        }
        units=0;
        metal=null;
    }
}
