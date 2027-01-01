using System;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;

namespace Gearwright.Audio;

// Keep the rolling layer under the two opposing contacts on a rotating shaft.
// Only movement observed on the same connected drive can produce a stroke.
internal sealed class ShaftMotionSound : IDisposable
{
    private readonly ICoreClientAPI api;
    private readonly BlockPos position;
    private readonly LocalMachineLoop bed;
    private readonly LocalMachineContacts contacts;
    private readonly double contactOffset;
    private object? source;
    private double previous = double.NaN;
    private StrokeCrossing stroke;

    internal ShaftMotionSound(ICoreClientAPI api, BlockPos position, string loop, string contact,
        double contactOffset = 0)
    {
        this.api = api;
        this.position = position.Copy();
        this.contactOffset = contactOffset;
        bed = new(api, position, loop);
        contacts = new(api, position, contact, maximumVolume: .32f);
    }

    internal void Update(float dt, object? drive, double angle, double load) =>
        UpdateAtDistance(dt, drive, angle, load, MachineMotionAudio.Distance(api, position));

    internal void UpdateAtDistance(float dt, object? drive, double angle, double load, double distance)
    {
        bool active = drive != null && double.IsFinite(angle) && distance < MachineSoundPolicy.ConstantRange;
        if (!ReferenceEquals(drive, source))
        {
            previous = double.NaN;
            stroke = default;
        }
        source = drive;
        double travel = MachineMotionAudio.Travel(previous, angle);
        double speed = MachineMotionAudio.Speed(travel, dt);
        double gain = active ? MachineMotionAudio.Gain(speed) : 0;
        previous = active ? angle : double.NaN;
        bed.UpdateAtDistance(dt, gain * load, 1, distance);
        contacts.UpdateAtDistance(dt, distance);
        if (stroke.Advance(dt, active, angle / Math.Tau, contactOffset) && gain > 0)
            contacts.Trigger(.55 + .45 * gain);
    }

    public void Dispose()
    {
        contacts.Dispose();
        bed.Dispose();
    }
}
