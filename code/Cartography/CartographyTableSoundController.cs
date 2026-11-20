using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Gearwright.Audio;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Gearwright.Cartography;

/// <summary>Finite material contacts follow the visible rig in either direction; there is no idle loop.</summary>
internal sealed class CartographyTableSoundController : IDisposable
{
    private static readonly ConditionalWeakTable<ICoreClientAPI, HashSet<CartographyTableSoundController>> budgets = new();
    private readonly ICoreClientAPI api;
    private readonly BlockPos position;
    private readonly Vec3d source;
    private readonly HashSet<CartographyTableSoundController> budget;
    private readonly Dictionary<string, ILoadedSound> sounds = new();
    private readonly Dictionary<string, int> variations = new();
    private readonly HashSet<string> missing = new();
    private ILoadedSound? movement, contact;
    private CartographyTablePlan? plan;
    private string session = "";
    private long sequence;
    private double previous;
    private double stampTailFrames;
    private bool initialized, disposed;

    internal CartographyTableSoundController(ICoreClientAPI api, BlockPos position, int facing = 0)
    {
        this.api = api; this.position = position.Copy(); budget = budgets.GetValue(api, _ => new());
        source = CartographyTableGeometry.Transform(facing, new Vec3d(1, 1, .5)).Add(position.X, position.Y, position.Z);
    }

    internal void Update(CartographyTableMotion motion)
    {
        var player = api.World.Player?.Entity;
        double distance = player != null && player.Pos.Dimension == position.dimension
            ? Math.Sqrt(player.CameraPos.SquareDistanceTo(source)) : double.PositiveInfinity;
        UpdateAtDistance(motion, distance);
    }

    internal void UpdateAtDistance(CartographyTableMotion motion, double distance)
    {
        if (disposed) return;
        if (motion.Operation == 0) { Reset(); return; }
        double frame = motion.Frame;
        bool changed = !initialized || sequence != motion.Sequence || session != motion.Session;
        if (changed)
        {
            Release(); initialized = true; sequence = motion.Sequence; session = motion.Session;
            plan = new(motion.U, motion.V); previous = frame;
        }
        double from = previous; previous = frame;
        float gain = MachineSoundPolicy.DistanceGain(distance, MachineSoundKind.Informational);
        if (gain <= 0) { Release(); return; }
        // New/late packets and slow frames establish a baseline. Never catch up
        // skipped teeth, clutch changes or a stamp that already reached paper.
        if (changed || Math.Abs(frame - from) > 3) { StopVoices(); return; }
        if (Math.Abs(frame - from) < 1e-7) { Release(); return; }
        var cues = Describe(plan!, from, frame);
        stampTailFrames = Math.Max(0, stampTailFrames - Math.Abs(frame - from));
        if (!cues.Moving) { movement?.Stop(); movement = null; }
        if (cues.Movement is { } moving) Trigger(moving, false, gain);
        // Let paper/wood settle across the next very small clutch handoff.
        // Cam/arm movement has its own voice and remains fully responsive.
        if (cues.Contact is { } impact && (impact == "cartography-stamp" || stampTailFrames <= 0))
        {
            Trigger(impact, true, gain);
            if (impact == "cartography-stamp") stampTailFrames = .2 * CartographyTablePlan.Fps;
        }
        movement?.SetVolume(MachineSoundPolicy.InformationalVolume * gain);
        contact?.SetVolume(MachineSoundPolicy.InformationalVolume * gain);
    }

    internal readonly record struct Cues(string? Movement, string? Contact, bool Moving);

    internal static Cues Describe(CartographyTablePlan plan, double from, double to)
    {
        if (!double.IsFinite(from) || !double.IsFinite(to) || from < 0 || to < 0 ||
            from > plan.Frames || to > plan.Frames || Math.Abs(to - from) > 3 || from == to)
            return default;
        string? movement = null, contact = null;
        bool moving = false, forward = to > from;
        int start = 0;
        for (int i = 0; i < plan.Segments.Length; i++)
        {
            var segment = plan.Segments[i]; int end = start + segment.Frames;
            double a = Math.Clamp((from - start) / segment.Frames, 0, 1);
            double b = Math.Clamp((to - start) / segment.Frames, 0, 1);
            bool current = to >= start && to < end;
            if (segment.Delta != 0)
            {
                if (current) moving = true;
                double angle = Math.Abs(segment.Delta), pitch = segment.Drives == 4 ? 30 : 24;
                double Ease(double t) => t * t * t * (10 + t * (-15 + 6 * t));
                // Contact spacing is angular, so the audible teeth accelerate
                // and settle with the same quintic motion as the arm and cam.
                if (Math.Floor(angle * Ease(a) / pitch) != Math.Floor(angle * Ease(b) / pitch))
                    movement = segment.Drives == 4 ? "cartography-cam" : "cartography-arm";
                if (i == 5 && forward && from < end && to >= end) contact = "cartography-stamp";
            }
            else if (i != 6 && ((forward && from < end && to >= end) ||
                (!forward && from > start && to <= start)))
                contact ??= "cartography-clutch";
            start = end;
        }
        return new(movement, contact, moving);
    }

    private void Trigger(string cue, bool impact, float gain)
    {
        if (missing.Contains(cue) || !budget.Contains(this) && budget.Count >= 8) return;
        int last = variations.TryGetValue(cue, out int value) ? value : -1;
        int variant = api.World.Rand.Next(MachineSoundPolicy.WorkVariations - (last < 0 ? 0 : 1));
        if (last >= 0 && variant >= last) variant++;
        variations[cue] = variant;
        string name = cue + (variant == 0 ? "" : "-" + (variant + 1));
        if (!sounds.TryGetValue(name, out var sound))
        {
            sound = api.World.LoadSound(new SoundParams {
                Location = new("gearwright:sounds/machines/" + name + ".ogg"),
                Position = new Vec3f((float)source.X, (float)source.Y, (float)source.Z), RelativePosition = false,
                ShouldLoop = false, DisposeOnFinish = false, Volume = 0,
                Range = MachineSoundPolicy.InformationalRange,
                ReferenceDistance = MachineSoundPolicy.InformationalReferenceDistance,
                SoundType = EnumSoundType.Sound,
            });
            if (sound == null)
            {
                missing.Add(cue);
                api.Logger.Error("[Gearwright] Cartography Table sound {0} is missing; this cue is disabled.", cue);
                return;
            }
            sounds[name] = sound;
        }
        if (impact) { contact?.Stop(); contact = sound; }
        else { movement?.Stop(); movement = sound; }
        sound.SetPitch(1); sound.SetVolume(MachineSoundPolicy.InformationalVolume * gain);
        sound.Start(); sound.PlaybackPosition = 0; budget.Add(this);
    }

    private void StopVoices()
    { movement?.Stop(); contact?.Stop(); movement = contact = null; stampTailFrames = 0; }

    private void Release()
    {
        StopVoices();
        foreach (var sound in sounds.Values) sound.Dispose();
        sounds.Clear(); budget.Remove(this);
    }

    internal void Reset()
    { Release(); initialized = false; plan = null; }

    public void Dispose()
    { if (disposed) return; disposed = true; Reset(); }
}
