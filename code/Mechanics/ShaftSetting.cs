using Vintagestory.API.Datastructures;

namespace Gearwright.Mechanics;

internal abstract class ShaftSetting(string key, string field, int step, int count, int initial)
{
    private IAttribute? preserved;
    private readonly int defaultValue = initial;
    internal bool Present => preserved!=null;
    protected int Value { get; private set; } = initial;
    internal bool Writable { get; private set; } = true;
    protected virtual void Reset() { }

    internal void Read(ITreeAttribute tree)
    {
        preserved = tree[key]?.Clone();
        int previous = Value;
        Value = defaultValue;
        Writable = preserved == null;
        if (preserved is ITreeAttribute saved && saved.TryGetInt("schemaVersion")==1 &&
            saved.TryGetInt(field) is int value && value>=0 && value<step*count && value%step==0)
        {
            Value = value;
            Writable = true;
        }
        if (previous != Value || !Writable) Reset();
    }

    internal void Write(ITreeAttribute tree)
    {
        if (!Writable) { tree[key] = preserved!.Clone(); return; }
        var state = preserved as ITreeAttribute ?? new TreeAttribute();
        var copy = state.Clone();
        copy.SetInt("schemaVersion",1);
        copy.SetInt(field,Value);
        tree[key] = copy;
    }

    internal void Cycle(bool reverse)
    {
        if (!Writable) return;
        Value = (Value+step*(reverse ? count-1 : 1))%(count*step);
        Reset();
    }
}

internal class ShaftSpeedSetting(string key) : ShaftSetting(key,"thresholdRpm",6,5,0)
{
    internal int Threshold => Value;
}

// The old release setting and flywheel alarm used the same RPM scale.
// Only the roller migrates. Keep the original RPM and any extension data.
internal sealed class RollerGripSetting
{
    internal const int DefaultPercent = 80;
    internal const float FullTorque = .25f;
    private const int Step = 20;
    private const string Key = TimberDrive.SettingKey;
    private IAttribute? preserved;
    internal bool Present => preserved!=null;
    internal bool Writable { get; private set; } = true;
    internal int Percent { get; private set; } = DefaultPercent;
    internal float Limit => FullTorque*Percent/100;

    internal void Read(ITreeAttribute tree)
    {
        preserved = tree[Key]?.Clone();
        Percent = DefaultPercent;
        Writable = preserved==null;
        if (preserved is not ITreeAttribute state) return;
        if (state.TryGetInt("schemaVersion")==1)
        {
            // Preserve branch priority, from stall-only (strongest) to
            // the earliest cutout (weakest). Never overwrite an extension.
            if (state.HasAttribute("gripPercent") || state.TryGetInt("thresholdRpm") is not int rpm ||
                rpm is <0 or >24 || rpm%6!=0) return;
            state.SetInt("gripPercent",100-Step*(rpm/6));
            state.SetInt("schemaVersion",2);
        }
        if (state.TryGetInt("schemaVersion")!=2 || state.TryGetInt("gripPercent") is not int grip ||
            grip is <Step or >100 || grip%Step!=0) return;
        Percent = grip;
        Writable = true;
    }

    internal void Cycle(bool reverse)
    {
        if (!Writable) return;
        Percent += reverse ? -Step : Step;
        if (Percent>100) Percent = Step;
        if (Percent<Step) Percent = 100;
    }

    internal void Write(ITreeAttribute tree)
    {
        if (!Writable) { tree[Key] = preserved!.Clone(); return; }
        var copy = (preserved as ITreeAttribute)?.Clone() ?? new TreeAttribute();
        copy.SetInt("schemaVersion",2);
        copy.SetInt("gripPercent",Percent);
        tree[Key] = copy;
    }
}

internal enum BeltFriction { Light = 0, Normal = 1, Firm = 2 }

internal sealed class BeltSetting() : ShaftSetting(BeltSetting.Key,"friction",1,3,(int)BeltFriction.Normal)
{
    internal const string Key = "gearwrightBeltFriction";
    internal BeltFriction Level => (BeltFriction)Value;
}
