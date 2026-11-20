using System;

namespace Gearwright.Cartography;

/// <summary>Render only work already accepted by the server, between two short progress updates.</summary>
internal sealed class WorldspikeWindingPose
{
    internal const int IntervalMs = 500;
    private double from, to;
    private long received, duration;
    private bool initialized;

    internal double At(double savedWork, long now)
    {
        if (!initialized) return savedWork;
        double fraction = Math.Clamp((now - received) / (double)duration, 0, 1);
        return from + (to - from) * fraction;
    }

    internal void Receive(double work, bool moving, double savedWork, long now)
    {
        if (!double.IsFinite(work) || work < 0 || work > WorldspikeState.WindSeconds ||
            (initialized && work < to)) return;
        // Joining late or returning to a loaded chunk must not replay missed turns.
        from = Math.Clamp(At(savedWork, now), Math.Max(0, work - .65), work);
        duration = moving ? (initialized ? Math.Clamp(now - received, 100, 650) : IntervalMs) : 100;
        to = work;
        received = now;
        initialized = true;
    }

    internal void Reset() => initialized = false;
}
