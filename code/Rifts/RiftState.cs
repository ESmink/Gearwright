using System;
using Vintagestory.API.Datastructures;

namespace Gearwright.Rifts;

internal sealed class RiftState
{
    internal const string Key = "gearwrightRift";
    internal const double OpeningTurns = 24, GraceSeconds = 30, ClosingSeconds = 12;
    internal const int Required = 4, MinimumRpm = 6, BreachRpm = 120;
    private ITreeAttribute original = new TreeAttribute();
    internal double Turns { get; private set; }
    internal double Shortage { get; private set; }
    internal bool Broken { get; private set; }
    internal bool Open => Turns >= OpeningTurns;
    internal double Fraction => Turns / OpeningTurns;

    // Only a transition to a wreck may issue the native rift burst.
    internal bool BreakOpen()
    {
        if (Broken || Turns <= 0) return false;
        Broken = true;
        Turns = Shortage = 0;
        return true;
    }

    internal bool Advance(double rpm, int stabilizers, double seconds)
    {
        if (Broken || !double.IsFinite(rpm) || !double.IsFinite(seconds) || seconds <= 0) return false;
        seconds = Math.Min(seconds, .25);
        rpm = Math.Abs(rpm);
        if (rpm < MinimumRpm)
        {
            Turns = Math.Max(0, Turns - seconds * OpeningTurns / ClosingSeconds);
            if (Turns == 0) Shortage = 0;
            return false;
        }
        double forming = (OpeningTurns - Turns) * 60 / rpm;
        Turns = forming <= seconds + 1e-9 ? OpeningTurns : Turns + rpm / 60 * seconds;
        if (rpm >= BreachRpm) return BreakOpen();
        if (stabilizers >= Required) Shortage = 0;
        else if (Open) Shortage += Math.Max(0, seconds - forming);
        return Shortage >= GraceSeconds && BreakOpen();
    }

    internal ITreeAttribute Write()
    {
        var doc = original.Clone();
        doc.SetInt("schemaVersion", 1);
        doc.SetDouble("turns", Turns);
        doc.SetDouble("shortage", Shortage);
        doc.SetBool("broken", Broken);
        return doc;
    }

    internal static RiftState? Read(IAttribute? source)
    {
        if (source == null) return new();
        if (source is not ITreeAttribute doc || doc["schemaVersion"] is not IntAttribute { value: 1 } ||
            doc["turns"] is not DoubleAttribute turns || !double.IsFinite(turns.value) || turns.value < 0 || turns.value > OpeningTurns ||
            doc["shortage"] is not DoubleAttribute shortage || !double.IsFinite(shortage.value) || shortage.value < 0 ||
            shortage.value >= GraceSeconds || doc["broken"] is not BoolAttribute broken ||
            (broken.value && turns.value != 0) || (turns.value == 0 && shortage.value != 0)) return null;
        return new() { original = doc.Clone(), Turns = turns.value, Shortage = shortage.value, Broken = broken.value };
    }
}
