using System;
using Gearwright.Cartography;
using Gearwright.Foundry;
using Gearwright.Hydraulics;
using Gearwright.Jonas;
using Gearwright.Mechanics;
using Gearwright.OreWashing;
using Gearwright.Pneumatics;
using Gearwright.Rifts;
using Gearwright.Steam;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;

namespace Gearwright.Audio;

// The client loads this through musicconfig.json. The normal music engine
// owns playback, fades, volume, playlist selection and repeat cooldowns.
public sealed class WorkshopMusicTrack : SurfaceMusicTrack
{
    private const int Radius = 8;
    private const int RequiredMachines = 3;
    private long nextCheck;
    private IMusicTrack? lastSelection;

    // Surface tracks usually choose a short window around a time of day.
    // The workshop can be occupied at any hour.
    protected override void selectMinMaxHour()
    {
        nowMinHour = MinHour;
        nowMaxHour = MaxHour;
    }

    public override bool ShouldPlay(TrackedPlayerProperties player, ClimateCondition climate, BlockPos pos)
    {
        if (musicEngine.CurrentTrack != null || pos.dimension != 0 || !base.ShouldPlay(player, climate, pos))
            return false;

        // A new gap in the game's playlist gets its own chance, even if the
        // previous piece was short. Never run a separate playback timer.
        if (!ReferenceEquals(lastSelection, musicEngine.LastPlayedTrack))
        {
            lastSelection = musicEngine.LastPlayedTrack;
            nextCheck = 0;
        }
        return TryWorkshop(capi.World.BlockAccessor, pos, capi.World.ElapsedMilliseconds, Random.Shared);
    }

    internal bool TryWorkshop(IBlockAccessor blocks, BlockPos pos, long now, Random random)
    {
        if (now < nextCheck) return false;
        nextCheck = now + 15_000;
        int machines = 0;
        // SearchBlocks skips unloaded chunks and stops on false. Only count
        // the machine itself, never a multiblock filler or a run of pipe.
        blocks.SearchBlocks(pos.AddCopy(-Radius), pos.AddCopy(Radius), (block, at) =>
        {
            if (!IsMachine(block) || at.dimension != pos.dimension || pos.DistanceTo(at) > Radius) return true;
            return ++machines < RequiredMachines;
        }, null);
        if (machines < RequiredMachines) return false;

        // The engine polls every second, even when no other song fits.
        // A missed roll must leave room for quiet or a different track.
        nextCheck = now + 300_000;
        return random.Next(10) == 0;
    }

    private static bool IsMachine(Block block) => block is
        BlockAutomaticBellow or BlockSmallFlywheel or BlockLargeFlywheel or BlockTimberDrive or
        BlockLateralCrank or BlockOverrunningTransmission or BlockControlledTransmission or BlockControlledClutch or
        BlockReciprocatingPump or BlockHydraulicPump or BlockSteamEngine or BlockProcessVat or
        BlockShakingTable or BlockOpeningBloomery or BlockCrucibleFurnace or BlockJonasComparator or
        BlockRiftMachine or BlockCartographyTable or BlockGroundSurveyor or
        BlockPneumaticTransport { IsEndpoint: true } or BlockPneumaticTransport { Code.Path: "pneumatic-router" }
        || IsVanillaMachine(block.Code);

    private static bool IsVanillaMachine(AssetLocation? code)
    {
        if (code?.Domain != "game") return false;
        // Check the base code without allocating a string for every nearby block.
        var path = code.Path.AsSpan();
        int variant = path.IndexOf('-');
        if (variant >= 0) path = path[..variant];
        return path is "angledgears" or "spurgear" or "largegear3" or "transmission" or
            "clutch" or "brake" or "woodentoggle" or "windmillrotor" or "waterwheel" or
            "helvehammerbase" or "pulverizerframe" or "quern" or "grindingwheel" or "creativerotor";
    }
}
