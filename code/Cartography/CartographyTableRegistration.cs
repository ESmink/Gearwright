using Vintagestory.API.Common;

namespace Gearwright.Cartography;

public sealed class CartographyTableRegistration : ModSystem
{
    public override void Start(ICoreAPI api)
    {
        api.RegisterBlockClass("GearwrightCartographyTable", typeof(BlockCartographyTable));
        api.RegisterBlockEntityClass("GearwrightCartographyTable", typeof(BlockEntityCartographyTable));
        api.RegisterBlockBehaviorClass("GearwrightCartographyMultiblock", typeof(BlockBehaviorCartographyMultiblock));
        api.RegisterBlockClass("GearwrightGroundSurveyor", typeof(BlockGroundSurveyor));
        api.RegisterBlockBehaviorClass("GearwrightGroundSurveyorMultiblock", typeof(BlockBehaviorGroundSurveyorMultiblock));
    }
}
