using Gearwright.Storage;
using Gearwright.Steam;
using Gearwright.Cartography;
using Gearwright.Hydraulics;
using Gearwright.Mechanics;
using Gearwright.Pneumatics;
using System;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace Gearwright;

/// <summary>Registers Gearwright and owns its stable world data and status command.</summary>
public sealed class GearwrightModSystem : ModSystem
{
    public const string ModId = "gearwright";
    public const string ModVersion = "0.2.1";
    public const string WorldStateStorageKey = "gearwright:world-state";

    private ICoreServerAPI? serverApi;
    private GearwrightWorldState? worldState;

    public override void Start(ICoreAPI api)
    {
        api.RegisterBlockClass("GearwrightSteamMachine", typeof(BlockSteamMachine));
        api.RegisterBlockClass("GearwrightBoilerFirebox", typeof(BlockBoilerFirebox));
        api.RegisterBlockClass("GearwrightLiquidFuelBurner", typeof(BlockLiquidFuelBurner));
        api.RegisterBlockEntityClass("GearwrightLiquidFuelBurner", typeof(LiquidFuelBurner));
        api.RegisterBlockClass("GearwrightSteamEngine", typeof(BlockSteamEngine));
        api.RegisterBlockClass("GearwrightCylinderFitting", typeof(BlockCylinderFitting));
        api.RegisterBlockEntityClass("GearwrightSteamCylinder", typeof(SteamCylinder));
        api.RegisterBlockEntityClass("GearwrightSteamReceiver", typeof(SteamReceiver));
        api.RegisterBlockBehaviorClass("GearwrightSteamEngineFootprint", typeof(SteamEngineFootprint));
        api.RegisterBlockEntityClass("GearwrightSteamMachine", typeof(SteamMachine));
        api.RegisterBlockEntityClass("GearwrightSteamCooker", typeof(SteamCooker));
        api.RegisterBlockEntityBehaviorClass("GearwrightSteamEngineDrive", typeof(SteamEngineDrive));
        api.RegisterBlockClass("GearwrightPneumaticTransport", typeof(BlockPneumaticTransport));
        api.RegisterBlockEntityClass("GearwrightPneumaticTransport", typeof(BlockEntityPneumaticTransport));
        api.RegisterBlockEntityClass("GearwrightPneumaticAirIntake", typeof(BlockEntityPneumaticAirIntake));
        api.RegisterBlockEntityBehaviorClass("GearwrightPneumaticChest", typeof(BEBehaviorPneumaticChest));
        api.RegisterBlockClass("GearwrightAutomaticBellow", typeof(BlockAutomaticBellow));
        api.RegisterBlockEntityBehaviorClass("GearwrightLargeBellows", typeof(BEBehaviorLargeBellows));
        api.RegisterBlockClass(HydraulicCodes.PipeClass, typeof(BlockFluidPipe));
        api.RegisterBlockEntityClass(HydraulicCodes.PipeEntityClass, typeof(BlockEntityFluidPipe));
        api.RegisterBlockClass(HydraulicCodes.IrrigatorPipeClass, typeof(BlockIrrigatorPipe));
        api.RegisterBlockEntityClass(HydraulicCodes.IrrigatorPipeEntityClass, typeof(BlockEntityIrrigatorPipe));
        api.RegisterBlockClass(HydraulicCodes.CreativePumpClass, typeof(BlockCreativeFluidPump));
        api.RegisterBlockEntityClass(HydraulicCodes.CreativePumpEntityClass, typeof(BlockEntityCreativeFluidPump));
        api.RegisterBlockClass(HydraulicCodes.PassivePumpClass, typeof(BlockPassiveFluidPump));
        api.RegisterBlockEntityClass(HydraulicCodes.PassivePumpEntityClass, typeof(BlockEntityPassiveFluidPump));
        api.RegisterBlockClass(HydraulicCodes.ReciprocatingPumpClass, typeof(BlockReciprocatingPump));
        api.RegisterBlockEntityClass(
            HydraulicCodes.ReciprocatingPumpEntityClass,
            typeof(BlockEntityReciprocatingPump));
        api.RegisterCropBehavior(HydraulicCodes.CropBehaviorClass, typeof(CropBehaviorFluidExposure));
        api.RegisterBlockClass(MechanicalCodes.FlywheelBlockClass, typeof(BlockSmallFlywheel));
        api.RegisterBlockClass("GearwrightLargeFlywheel", typeof(BlockLargeFlywheel));
        api.RegisterBlockEntityBehaviorClass("GearwrightMPLargeFlywheel", typeof(BEBehaviorMPLargeFlywheel));
        api.RegisterBlockClass("GearwrightTimberDrive", typeof(BlockTimberDrive));
        api.RegisterBlockEntityBehaviorClass("GearwrightTimberDrive", typeof(TimberDrive));
        api.RegisterBlockEntityBehaviorClass(
            MechanicalCodes.FlywheelBehaviorClass,
            typeof(BEBehaviorMPSmallFlywheel));
        api.RegisterBlockClass(MechanicalCodes.LateralCrankBlockClass, typeof(BlockLateralCrank));
        api.RegisterBlockEntityBehaviorClass(
            MechanicalCodes.LateralCrankBehaviorClass,
            typeof(BEBehaviorMPLateralCrank));
        api.RegisterBlockClass(
            MechanicalCodes.ControlledTransmissionBlockClass,
            typeof(BlockControlledTransmission));
        api.RegisterBlockEntityBehaviorClass(
            MechanicalCodes.ControlledTransmissionBehaviorClass,
            typeof(BEBehaviorMPControlledTransmission));
        api.RegisterBlockClass(
            MechanicalCodes.ControlledClutchBlockClass,
            typeof(BlockControlledClutch));
        api.RegisterBlockEntityClass(
            MechanicalCodes.ControlledClutchEntityClass,
            typeof(BEControlledClutch));
        api.RegisterBlockClass(
            MechanicalCodes.OverrunningTransmissionBlockClass,
            typeof(BlockOverrunningTransmission));
        api.RegisterBlockEntityBehaviorClass(
            MechanicalCodes.OverrunningTransmissionBehaviorClass,
            typeof(BEBehaviorMPOverrunningTransmission));
    }

    public override void AssetsFinalize(ICoreAPI api)
    {
        foreach (Block block in api.World.Blocks.Where(block => block?.CropProps != null))
        {
            if (block.CropProps.Behaviors?.Any(behavior => behavior is CropBehaviorFluidExposure) == true) continue;
            CropBehavior[] existing = block.CropProps.Behaviors ?? Array.Empty<CropBehavior>();
            block.CropProps.Behaviors = existing.Append(new CropBehaviorFluidExposure(block)).ToArray();
        }
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        serverApi = api;
        api.Event.SaveGameCreated += LoadWorldState;
        api.Event.SaveGameLoaded += LoadWorldState;
        api.Event.GameWorldSave += SaveWorldState;

        api.ChatCommands.Create("gearwright")
            .WithDescription("Show the Gearwright version and save status")
            .RequiresPrivilege(Privilege.chat)
            .HandleWith(ShowStatus)
            .BeginSubCommand("debug").RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("worldspike").RequiresPrivilege(Privilege.controlserver).RequiresPlayer()
                    .WithDescription("Set the nearest loaded Worldspike to 99.5% charge")
                    .HandleWith(args => WorldspikeRegistration.DebugCharge(api, args))
                .EndSubCommand()
            .EndSubCommand();
    }

    public override void Dispose()
    {
        if (serverApi == null) return;
        serverApi.Event.SaveGameCreated -= LoadWorldState;
        serverApi.Event.SaveGameLoaded -= LoadWorldState;
        serverApi.Event.GameWorldSave -= SaveWorldState;
        serverApi = null;
        worldState = null;
    }

    private void LoadWorldState()
    {
        if (serverApi == null || worldState != null) return;
        byte[]? stored = serverApi.WorldManager.SaveGame.GetData(WorldStateStorageKey);
        worldState = GearwrightWorldState.Load(stored, ModVersion);

        if (worldState.CanWrite)
        {
            serverApi.Logger.Notification("[Gearwright] {0}", worldState.Notice);
        }
        else
        {
            serverApi.Logger.Error("[Gearwright] {0}", worldState.Notice);
        }
    }

    private void SaveWorldState()
    {
        if (serverApi == null || worldState?.CanWrite != true) return;
        serverApi.WorldManager.SaveGame.StoreData(WorldStateStorageKey, worldState.Serialize(ModVersion));
    }

    private TextCommandResult ShowStatus(TextCommandCallingArgs _)
    {
        if (worldState == null)
        {
            return TextCommandResult.Success(
                $"Gearwright {ModVersion} is installed. World data is still loading.");
        }

        string writeStatus = worldState.CanWrite ? "Save writes are enabled." : "Save writes are disabled.";
        return TextCommandResult.Success(
            $"Gearwright {ModVersion} is installed. World schema: {worldState.SchemaVersion}. {writeStatus} {worldState.Notice}");
    }
}
