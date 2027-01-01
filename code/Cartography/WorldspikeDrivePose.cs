using System;
using Gearwright.Mechanics;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent.Mechanics;

namespace Gearwright.Cartography;

/// <summary>Keep whole turns for the reduction train while the input follows the neighboring mesh's phase.</summary>
internal sealed class WorldspikeDrivePose
{
    private BEBehaviorMPBase? previousDrive;
    private MechanicalNetwork? previousNetwork;
    private double angle, previousNetworkAngle, previousRatio;
    private bool sampled;
    internal bool PassedWormTooth { get; private set; }

    internal double Read(BEBehaviorMPBase? drive, BlockFacing localX, int networkSign = 0)
    {
        PassedWormTooth = false;
        if (drive?.AxisSign is not { Length: 3 } axis || networkSign != 0 && drive.Network?.Valid != true)
        {
            previousDrive = null;
            return angle;
        }
        int sign = axis[0] * localX.Normali.X + axis[2] * localX.Normali.Z;
        var network = drive.Network;
        double raw = network?.AngleRad ?? 0;
        double ratio = networkSign == 0 ? sign * drive.GearedRatio * (drive.IsRotationReversed() ? -1 : 1)
            : networkSign * Math.Abs(drive.GearedRatio);
        double offset = drive is BEBehaviorMPLateralCrank crank ? crank.PhaseOffsetRadians : 0;
        double phase = networkSign == 0 ? sign * (drive.AngleRad + offset) : raw * ratio + sign * offset;
        if (sign == 0 || !double.IsFinite(phase) || !double.IsFinite(raw) || !double.IsFinite(ratio)) return angle;

        // AngleRad is wrapped by the game. Network travel disambiguates even several
        // turns between frames. On reconnection, seat the input on the nearest turn.
        double oldAngle = angle;
        bool continuous = sampled && drive == previousDrive && network == previousNetwork && ratio == previousRatio;
        if (!sampled) angle = raw * ratio + sign * offset;
        else if (continuous)
            angle += (raw - previousNetworkAngle) * ratio;
        angle += Math.IEEERemainder(phase - angle, Math.Tau);
        const int turnsPerWormTurn = 64;
        PassedWormTooth = continuous && Math.Floor(oldAngle / (Math.Tau * turnsPerWormTurn)) !=
            Math.Floor(angle / (Math.Tau * turnsPerWormTurn));
        previousDrive = drive;
        previousNetwork = network;
        previousNetworkAngle = raw;
        previousRatio = ratio;
        sampled = true;
        return angle;
    }
}
