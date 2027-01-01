using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Gearwright.Audio;

// One-off events come from committed server actions. Keep the variation and
// debounce local to the emitter, independent of simulation RNG and saved state.
internal struct WorkshopCue
{
    private long next;
    private int previous;

    internal void Play(IWorldAccessor world, BlockPos position, string name, int cooldownMs = 180)
    {
        if (world.Side != EnumAppSide.Server) return;
        bool breach = name == "rift-breach";
        long now = world.ElapsedMilliseconds;
        if (!breach && now < next) return;
        next = now + cooldownMs;
        int variant = Random.Shared.Next(1, MachineSoundPolicy.WorkVariations + (previous == 0 ? 1 : 0));
        if (previous != 0 && variant >= previous) variant++;
        previous = variant;
        string suffix = variant == 1 ? "" : "-" + variant;
        world.PlaySoundAt(new AssetLocation("gearwright:sounds/machines/" + name + suffix + ".ogg"),
            position, 0, null, randomizePitch: false,
            range: breach ? MachineSoundPolicy.WarningRange : MachineSoundPolicy.InformationalRange,
            volume: breach ? MachineSoundPolicy.WarningVolume : MachineSoundPolicy.InformationalVolume);
    }
}

// Use the same signed shaft angle as the renderer. The wash deck reverses
// at a quarter and three quarters of a turn. Paddle pairs pass twice a turn.
internal struct StrokeCrossing
{
    private double previous;
    private bool tracking;
    private float cooldown;

    internal bool Advance(float dt, bool active, double turns, double offset)
    {
        bool valid = active && double.IsFinite(turns) && dt is > 0 and <= .25f;
        double phase = turns - offset;
        double travel = Math.IEEERemainder(phase - previous, 1);
        bool crossed = tracking && valid && Math.Abs(travel) < .5 &&
            Math.Floor(previous * 2) != Math.Floor((previous + travel) * 2);
        previous = phase;
        tracking = valid;
        cooldown = valid ? Math.Max(0, cooldown - dt) : 0;
        if (!crossed || cooldown > 0) return false;
        cooldown = .24f;
        return true;
    }
}

internal static class ComparatorAudio
{
    // KNOWN FLAW (0.2.0): this still uses the old ramped 3-turn curve. The
    // B-drive model in jonas_manufacture.py now uses a linear,
    // pattern-dependent curve (gearbox 3.47 / oscillator 2.31 turns at
    // frame 86), so gear and seat cues may land early or late. See the
    // "Known flaws" section of CHANGELOG.md.
    internal static double SpindleTurns(double frame)
    {
        double up = Math.Clamp(frame - 12, 0, 12);
        double steady = Math.Clamp(frame - 24, 0, 50);
        double down = Math.Clamp(frame - 74, 0, 12);
        return 3 * (up * up / 24 + steady + down - down * down / 24) / 62;
    }

    internal static (bool Seat, bool Gear) Crossings(double from, double to, float dt)
    {
        if (!(dt is > 0 and <= .25f && to > from && to - from <= .1)) return default;
        double a = from * 96, b = to * 96;
        bool seat = a < 12 && b >= 12 || a < 86 && b >= 86;
        bool gear = Math.Floor(SpindleTurns(a) * 6) < Math.Floor(SpindleTurns(b) * 6);
        return (seat, gear && !seat);
    }
}
