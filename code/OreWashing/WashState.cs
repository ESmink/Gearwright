using System;
using Vintagestory.API.Datastructures;

namespace Gearwright.OreWashing;

internal sealed class WashState
{
    public const string Key = "gearwrightShakingTable";
    internal const double TurnsPerPortion = .5, WaterPerPortion = .0625;
    // Schema one could already have banked two turns for its four-portion batch.
    internal const double MaxSavedTurns = 2;
    private IAttribute? original;
    private ITreeAttribute recovery = new TreeAttribute();
    public int SourceVersion { get; private set; } = 2;
    public bool Writable { get; private set; } = true;
    public double Work { get; set; }
    public bool Mirrored { get; set; }

    public int NuggetYield(string mineral) => recovery.GetInt(mineral) == 3 ? 2 : 1;
    public void RecordPortion(string mineral)
    {
        int next = recovery.GetInt(mineral) + 1;
        if (next == 4) recovery.RemoveAttribute(mineral);
        else recovery.SetInt(mineral, next);
    }

    public static WashState Read(IAttribute? source)
    {
        var state = new WashState { original = source?.Clone() };
        if (source == null) return state;
        state.Writable = false;
        if (source is not ITreeAttribute tree || tree["schemaVersion"] is not IntAttribute { value: 1 or 2 } version ||
            tree["work"] != null && (tree["work"] is not DoubleAttribute work || !double.IsFinite(work.value) ||
                                     work.value < 0 || work.value > MaxSavedTurns)) return state;
        state.SourceVersion = version.value;
        state.Work = tree.GetDouble("work");
        // Schema 1 starts with the original inlet and an empty recovery count.
        if (version.value == 2)
        {
            if (tree["mirrored"] is not BoolAttribute || tree["recovery"] is not ITreeAttribute counts) return state;
            foreach (var pair in counts)
                if (pair.Value is not IntAttribute { value: >= 0 and <= 3 }) return state;
            state.recovery = counts.Clone();
            state.Mirrored = tree.GetBool("mirrored");
        }
        state.Writable = true;
        return state;
    }

    public IAttribute Write()
    {
        if (!Writable) return original!.Clone();
        var doc = original is ITreeAttribute tree ? tree.Clone() : new TreeAttribute();
        doc.SetInt("schemaVersion", 2);
        doc.SetDouble("work", Work);
        doc.SetBool("mirrored", Mirrored);
        doc["recovery"] = recovery.Clone();
        return doc;
    }
}
