using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent.Mechanics;

namespace Gearwright.Mechanics;

/// <summary>A load or drive endpoint attached to one live shaft network.</summary>
internal sealed class MechanicalLoadTerminal : IMechanicalPowerNode
{
    private readonly BlockEntity owner;
    private readonly float shaftResistance;

    public MechanicalLoadTerminal(BlockEntity owner, float shaftResistance = 0)
    {
        this.owner = owner;
        this.shaftResistance = shaftResistance;
    }

    public MechanicalNetwork? Network { get; private set; }
    public float WorkResistance { get; set; }
    private float driveTorque, braking;
    internal float SampledTorque { get; private set; }
    internal float SampledBrake { get; private set; }
    public float GearedRatio { get; set; } = 1;
    public float OverheatValue { get; set; }

    public BlockPos GetPosition() => owner.Pos;

    public float GetTorque(long tick, float speed, out float resistance)
    {
        // ServerTick may run between two clutch ticks. Keep the contribution
        // actually included in the network totals, not the next pending one.
        SampledTorque = driveTorque;
        SampledBrake = braking;
        resistance = shaftResistance + WorkResistance + braking;
        return driveTorque;
    }

    // Vanilla treats torque opposed to the current rotation as a direction
    // change, not as braking. Reflect that part as resistance on the donor.
    internal void SetTransfer(float torque)
    {
        driveTorque = braking = 0;
        if (Network is not { Valid:true } net || !float.IsFinite(torque) || torque==0) return;
        if (torque*net.Speed < 0 && Math.Abs(net.Speed)>1e-6f)
            braking = Math.Abs(torque);
        else
        {
            // Vanilla floors a stopped shaft at +/- 1e-6. Clear that residual
            // sign or a restart in the other direction can never take hold.
            if (torque*net.Speed<0) net.Speed = 0;
            driveTorque = torque;
        }
    }

    public bool Attach(MechanicalNetwork desired)
    {
        if (ReferenceEquals(Network, desired) && desired.Valid &&
            desired.nodes.TryGetValue(GetPosition(), out var attached) && ReferenceEquals(attached, this)) return true;
        LeaveNetwork();
        if (!desired.Valid) return false;

        BlockPos position = GetPosition();
        if (desired.nodes.TryGetValue(position, out IMechanicalPowerNode? occupant) &&
            !ReferenceEquals(occupant, this))
        {
            return false;
        }

        Network = desired;
        desired.Join(this);
        return desired.nodes.TryGetValue(position, out occupant) && ReferenceEquals(occupant, this);
    }

    public void LeaveNetwork()
    {
        driveTorque = braking = 0;
        SampledTorque = SampledBrake = 0;
        MechanicalNetwork? previous = Network;
        Network = null;
        BlockPos? position = owner.Pos;
        if (previous != null &&
            position != null &&
            previous.nodes.TryGetValue(position, out IMechanicalPowerNode? occupant) &&
            ReferenceEquals(occupant, this))
        {
            previous.Leave(this);
        }
    }
}
