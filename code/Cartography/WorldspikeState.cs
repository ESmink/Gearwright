using System;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace Gearwright.Cartography;

internal sealed class WorldspikeState
{
    internal const string Key = "gearwright:worldspike";
    internal const double WindSeconds = 3600;
    internal const float WindingResistance = .24f;
    // A default creative motor settles near 0.14 on a single loaded wooden axle.
    private const float MinimumWindingSpeed = .1f;
    internal const float ReferenceSpeed = 1f;
    private readonly IAttribute? original;
    private readonly ITreeAttribute? fields;
    internal bool Writable { get; }
    internal bool Fitted { get; set; }
    internal double Work { get; set; }
    internal string Selection { get; set; } = "";
    internal WorldspikeReport? Report { get; set; }

    internal WorldspikeState(IAttribute? stored = null)
    {
        original = stored?.Clone();
        fields = original as ITreeAttribute;
        if (original == null)
        {
            Writable = true;
            return;
        }
        if (fields == null || fields.TryGetInt("schemaVersion") != 1 ||
            fields["fitted"] is not BoolAttribute || fields["work"] is not DoubleAttribute ||
            fields["selection"] is not StringAttribute) return;
        double work = fields.GetDouble("work");
        bool fitted = fields.GetBool("fitted");
        string selection = fields.GetString("selection", "");
        if (!double.IsFinite(work) || work < 0 || work > WindSeconds || (!fitted && work != 0) ||
            selection.Length > 100) return;
        if (fields["report"] is { } storedReport)
        {
            Report = WorldspikeReport.Load(storedReport);
            if (Report == null || fitted) return;
        }
        Fitted = fitted;
        Work = work;
        Selection = selection;
        Writable = true;
    }

    internal void Write(ITreeAttribute tree)
    {
        if (!Writable)
        {
            if (original != null) tree[Key] = original.Clone();
            return;
        }
        var data = fields == null ? new TreeAttribute() : (ITreeAttribute)fields.Clone();
        data.SetInt("schemaVersion", 1);
        data.SetBool("fitted", Fitted);
        data.SetDouble("work", Work);
        data.SetString("selection", Selection);
        if (Report == null) data.RemoveAttribute("report");
        else data["report"] = Report.Write();
        tree[Key] = data;
    }

    internal static double AddWork(double work, double seconds, float shaftSpeed, float sourceTorque)
    {
        if (!double.IsFinite(seconds) || seconds <= 0 || !float.IsFinite(shaftSpeed) ||
            !float.IsFinite(sourceTorque) || shaftSpeed < MinimumWindingSpeed || sourceTorque < WindingResistance) return work;
        return Math.Min(WindSeconds, work + Math.Min(seconds, 1) * Math.Min(shaftSpeed / ReferenceSpeed, 1));
    }
}

internal sealed record WorldspikeReport(BlockPos Table, WorldspikeTarget Target, string Id, ITreeAttribute? Original = null)
{
    internal static WorldspikeReport? Load(IAttribute stored)
    {
        if (stored is not ITreeAttribute report || report.TryGetInt("schemaVersion") != 1 ||
            report.TryGetInt("tableX") is not int tableX || report.TryGetInt("tableY") is not int tableY ||
            report.TryGetInt("tableZ") is not int tableZ || report.TryGetInt("x") is not int x ||
            report.TryGetInt("y") is not int y || report.TryGetInt("z") is not int z) return null;
        string code = report.GetString("code", ""), group = report.GetString("group", "");
        string name = report.GetString("name", ""), id = report.GetString("id", "");
        if (tableX < 0 || tableY < 0 || tableZ < 0 || x < 0 || y < 0 || z < 0 ||
            code.Length is < 1 or > 100 || name.Length is < 1 or > 120 ||
            group is not ("stone" or "merchants" or "ruins" or "clay") || !Guid.TryParseExact(id, "N", out _)) return null;
        return new(new BlockPos(tableX, tableY, tableZ, 0), new(code, group, name, x, y, z), id, report);
    }

    internal ITreeAttribute Write()
    {
        var report = Original == null ? new TreeAttribute() : (ITreeAttribute)Original.Clone();
        report.SetInt("schemaVersion", 1);
        report.SetInt("tableX", Table.X);
        report.SetInt("tableY", Table.Y);
        report.SetInt("tableZ", Table.Z);
        report.SetInt("x", Target.X);
        report.SetInt("y", Target.Y);
        report.SetInt("z", Target.Z);
        report.SetString("code", Target.Code);
        report.SetString("group", Target.Group);
        report.SetString("name", Target.NameKey);
        report.SetString("id", Id);
        return report;
    }
}
