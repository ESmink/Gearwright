using System;
using System.Collections.Generic;
using System.Linq;
using Gearwright.Audio;
using Gearwright.Cartography;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using static Gearwright.Contracts.PumpRuntimeFixture;

namespace Gearwright.Contracts;

internal static class CartographyAudioFixture
{
    internal static void Run(Action<bool, string> check)
    {
        foreach (var point in new[] { (.5, .5), (0d, 0d), (0d, 1d), (1d, 0d), (1d, 1d) })
        {
            var plan = new CartographyTablePlan(point.Item1, point.Item2);
            var forward = new List<CartographyTableSoundController.Cues>();
            var reverse = new List<CartographyTableSoundController.Cues>();
            for (double frame = .25; frame <= plan.Frames; frame += .25)
            {
                forward.Add(CartographyTableSoundController.Describe(plan, frame - .25, frame));
                reverse.Add(CartographyTableSoundController.Describe(plan, frame, frame - .25));
            }
            int stamp = plan.Segments.Take(6).Sum(value => value.Frames);
            check(forward.Count(value => value.Contact == "cartography-stamp") == 1 &&
                CartographyTableSoundController.Describe(plan, stamp - .25, stamp).Contact == "cartography-stamp",
                "Table stamp sound occurs once, exactly when its five-frame descent reaches the paper");
            check(reverse.All(value => value.Contact != "cartography-stamp") &&
                reverse.Any(value => value.Movement == "cartography-arm") && reverse.Any(value => value.Movement == "cartography-cam"),
                "Reverse withdrawal follows live arm/cam contacts without replaying the paper strike");
            check(forward.Count(value => value.Movement == "cartography-arm") > 3 &&
                forward.Count(value => value.Movement == "cartography-cam") >= 4 &&
                forward.Any(value => value.Contact == "cartography-clutch"),
                "Direct temporal drives retain separate arm, helical cam and clutch material contacts");
            check(CartographyTableSoundController.Describe(plan, 0, plan.Frames) == default &&
                CartographyTableSoundController.Describe(plan, stamp, stamp) == default,
                "Skipped or stalled authoritative motion does not produce a burst of old contacts");
        }
        Playback(check);
    }

    private static void Playback(Action<bool, string> check)
    {
        var requests = new List<SoundParams>();
        var played = new List<string>();
        var gains = new List<float>();
        int disposals = 0, live = 0, maximumLive = 0, errors = 0;
        var random = new Random(728);
        var logger = Stub.Create<ILogger>((method, _) => { if (method.Name == "Error") errors++; return null; });
        var world = Stub.Create<IClientWorldAccessor>((method, args) => {
            if (method.Name == "get_Rand") return random;
            if (method.Name != "LoadSound") return null;
            var request = (SoundParams)args![0]!; requests.Add(request);
            bool active = false;
            return Stub.Create<ILoadedSound>((soundMethod, soundArgs) => {
                switch (soundMethod.Name)
                {
                    case "Start":
                        if (!active) { live++; active = true; }
                        maximumLive = Math.Max(maximumLive, live); played.Add(request.Location.Path); break;
                    case "Stop": if (active) { live--; active = false; } break;
                    case "Dispose": disposals++; if (active) { live--; active = false; } break;
                    case "SetVolume": gains.Add((float)soundArgs![0]!); break;
                }
                return null;
            });
        });
        var api = Stub.Create<ICoreClientAPI>((method, _) => method.Name switch {
            "get_World" => world, "get_Logger" => logger, _ => null,
        });
        var motion = new CartographyTableMotion();
        var work = new CartographyTableWork { Session = Guid.NewGuid().ToString("N"), Sequence = 1,
            Operation = 1, RigVersion = 1, U = .5, V = .5, Scale = 64 };
        var plan = new CartographyTablePlan(work.U, work.V);
        var position = new BlockPos(10, 20, 30);
        using var sound = new CartographyTableSoundController(api, position, 1);
        motion.Receive(work, 1000); sound.UpdateAtDistance(motion, 1);
        check(requests.Count == 0, "Receiving table work establishes its current sound baseline without an invented start click");
        for (int tick = 1; tick < plan.DurationMs; tick += 16)
        { motion.Advance(1000 + tick); sound.UpdateAtDistance(motion, 1); }
        check(played.Count(value => value.Contains("cartography-stamp")) == 1 && maximumLive <= 2 && maximumLive > 0,
            "A live table cycle plays one paper strike with at most two simultaneous finite voices");
        check(requests.All(value => value.Range == 5 && value.ReferenceDistance == MachineSoundPolicy.InformationalReferenceDistance &&
            !value.ShouldLoop && !value.DisposeOnFinish && value.Position.X == 10.5f && value.Position.Y == 21 && value.Position.Z == 31) &&
            gains.All(value => value > 0 && value <= MachineSoundPolicy.InformationalVolume),
            "Quiet table sounds share one five-block fade and the facing-transformed mechanism centre at desk height");
        int before = played.Count;
        sound.UpdateAtDistance(motion, 1);
        check(live == 0 && disposals == requests.Count && played.Count == before,
            "A stalled table releases voices and cannot continue its mechanism sound ahead of motion");

        work.Sequence++; work.Retracting = true; work.ReverseFromFrame = plan.Segments.Take(7).Sum(value => value.Frames);
        motion.Receive(work, 3000); sound.UpdateAtDistance(motion, 1);
        int reverseStart = played.Count;
        for (int tick = 16; tick < work.DurationMs; tick += 16)
        { motion.Advance(3000 + tick); sound.UpdateAtDistance(motion, 1); }
        check(played.Count > reverseStart && played.Skip(reverseStart).All(value => !value.Contains("cartography-stamp")),
            "Replacing forward work with authoritative reverse playback immediately switches to withdrawal contacts");
        motion.Advance(3000 + work.DurationMs); sound.UpdateAtDistance(motion, 1);
        check(live == 0 && disposals == requests.Count, "Parking after withdrawal releases every decoded table sound");

        work.Sequence++; work.Retracting = false; work.ReverseFromFrame = 0; work.AgeMs = plan.DurationMs / 2;
        motion.Receive(work, 5000); before = played.Count; sound.UpdateAtDistance(motion, 1);
        check(played.Count == before, "A late table work packet never replays an earlier complete mechanism cycle");
        sound.UpdateAtDistance(motion, 5);
        for (int tick = 16; tick <= 96; tick += 16)
        { motion.Advance(5000 + tick); sound.UpdateAtDistance(motion, 5); }
        sound.UpdateAtDistance(motion, 1);
        check(played.Count == before && live == 0, "Returning into range at a held frame cannot replay distant table contacts");
        motion.Advance(5200); sound.UpdateAtDistance(motion, 1);
        check(played.Count == before, "A render jump longer than three model frames suppresses missed contact catch-up");
        sound.Reset();
        check(disposals == requests.Count && errors == 0, "Session reset releases table audio cleanly without errors");

        // Dense rooms are bounded across tables as well as within one table.
        var group = Enumerable.Range(0, 9).Select(_ => new CartographyTableSoundController(api, position)).ToArray();
        work.Sequence++; work.AgeMs = 0; motion.Receive(work, 6000);
        foreach (var value in group) value.UpdateAtDistance(motion, 1);
        before = played.Count; motion.Advance(6040);
        foreach (var value in group) value.UpdateAtDistance(motion, 1);
        check(played.Count - before == 8, "Nine nearby tables reserve at most eight sound banks instead of unbounded voices");
        foreach (var value in group) value.Dispose();
        check(live == 0 && disposals == requests.Count, "Unload/dispose releases the complete table sound budget");
    }
}
