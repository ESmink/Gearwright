using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;

namespace Gearwright.Cartography;

internal readonly record struct CartographyJointPose(double Angle = 0, double X = 0, double Y = 0, double Z = 0);

/// <summary>Approved D: direct temporal drives, unchanged arm path and a five-frame stamp.</summary>
internal sealed class CartographyTablePlan
{
    internal const int Fps = 30;
    internal readonly record struct Segment(int Frames, int Drives = 0, double Delta = 0);
    internal readonly Segment[] Segments;
    private readonly Segment[] original;
    internal readonly double U, V;
    internal int Frames { get; }
    internal int DurationMs => (int)Math.Ceiling(Frames * 1000d / Fps);
    internal static readonly string[] Names = BuildNames();

    internal CartographyTablePlan(double u, double v)
    {
        if (!double.IsFinite(u) || !double.IsFinite(v) || u < 0 || u > 1 || v < 0 || v > 1)
            throw new ArgumentOutOfRangeException(nameof(u));
        U = u; V = v;
        var (a, b) = Angles(u, v);
        double unfold = b - (a + 180);
        Segment Rotate(int drive, double delta) => new(Math.Max(1, (int)Math.Round(Math.Abs(delta) / 90 * Fps)), drive, delta);
        original = new[] {
            new Segment(8, 3), Rotate(3, a), new Segment(8, 2), Rotate(2, unfold),
            new Segment(12, 4), new Segment(72, 4, 90), new Segment(46), new Segment(8, 4),
            new Segment(72, 4, -90), new Segment(8, 2), Rotate(2, -unfold), new Segment(8, 3),
            Rotate(3, -a), new Segment(12),
        };
        Segments = original.Select((segment, index) => segment with {
            Frames = segment.Delta != 0 ? segment.Drives == 4 ? 5 : (int)Math.Ceiling(segment.Frames / 4d) : index == 6 ? 2 : 1
        }).ToArray();
        Frames = Segments.Sum(segment => segment.Frames);
    }

    internal static (double A, double B) Angles(double u, double v)
    {
        double x = 11.9 - 23.8 * u, y = 1 + 11.9 * v - 14.1;
        double c = (x * x + y * y - 10.5 * 10.5 - 9.5 * 9.5) / (2 * 10.5 * 9.5);
        double elbow = Math.Acos(Math.Clamp(c, -1, 1)) * (x >= 0 ? 1 : -1);
        double a = (Math.Atan2(y, x) - Math.Atan2(9.5 * Math.Sin(elbow), 10.5 + 9.5 * Math.Cos(elbow))) * 180 / Math.PI;
        double relative = (elbow * 180 / Math.PI + 360) % 360;
        return (a, a + relative);
    }

    private static string[] BuildNames()
    {
        var names = new List<string> { "lift-platform", "arm-a", "arm-b-input", "forearm-relative", "forearm-drive-belt-seam" };
        foreach (string axis in new[] { "a", "b", "z" })
            names.AddRange(new[] { $"{axis}-fixed-output", $"{axis}-clutch-collar", $"{axis}-selector-fork", $"{axis}-brake-shoe",
                $"m-{axis}-output", $"{axis}-input-pulley", $"{axis}-power-belt-seam" });
        return names.ToArray();
    }

    internal void Pose(int frame, double[] cam, CartographyJointPose[] result)
    {
        double old = 0, z = 0;
        int elapsed = 0;
        for (int index = 0; index < Segments.Length; index++)
        {
            var segment = Segments[index];
            double fraction = Math.Clamp((frame - elapsed) / (double)segment.Frames, 0, 1);
            if (frame <= elapsed + segment.Frames)
            {
                old += original[index].Frames * fraction;
                z = ReadOriginal(old).Z;
                if (segment.Drives == 4 && segment.Delta != 0)
                    z = 90 * Ease(segment.Delta > 0 ? fraction : 1 - fraction);
                break;
            }
            old += original[index].Frames; elapsed += segment.Frames;
        }
        int first = (int)Math.Floor(old); double t = old - first;
        var before = ReadOriginal(first); var after = ReadOriginal(first + 1);
        double Mix(double a, double b) => a + (b - a) * t;
        double a = Mix(before.A, after.A), b = Mix(before.B, after.B);
        double lift = cam[0] + (cam[72] - cam[0]) * z / 90;
        result[0] = new(Z: lift); result[1] = new(a); result[2] = new(b); result[3] = new(b - a);
        var beltA = Belt(10.5, .55, before.B - before.A); var beltB = Belt(10.5, .55, after.B - after.A);
        result[4] = new(Mix(beltA.Angle, beltB.Angle), Mix(beltA.X, beltB.X), Mix(beltA.Y, beltB.Y));
        for (int axis = 0; axis < 3; axis++)
        {
            double clutch = Mix(Clutch(before, axis, false), Clutch(after, axis, false));
            double brake = Mix(Clutch(before, axis, true), Clutch(after, axis, true));
            int i = 5 + axis * 7;
            double angle = axis == 0 ? a : axis == 1 ? b : z;
            double output = angle - (axis == 1 ? 180 : 0);
            result[i] = new(angle); result[i + 1] = result[i + 2] = new(Z: .1 * clutch);
            result[i + 3] = new(Z: -.06 * (1 - brake));
            result[i + 4] = result[i + 5] = new(output);
            double x = axis == 0 ? -7 : axis == 1 ? -2.3 : 2.4;
            result[i + 6] = Belt(Math.Sqrt(x * x + 12.1 * 12.1), .744, output * .704 / .744);
        }
    }

    private readonly record struct OriginalPose(double A, double B, double Z, int Previous = 0, int Drives = 0,
        double Fraction = 0, bool Moving = false, bool Parked = false);

    private static double Ease(double t) => t * t * t * (10 + t * (-15 + 6 * t));

    private OriginalPose ReadOriginal(double frame)
    {
        double a = 0, b = 180, z = 0; int elapsed = 0, previous = 0;
        foreach (var segment in original)
        {
            double fraction = Math.Clamp((frame - elapsed) / segment.Frames, 0, 1);
            double change = segment.Delta * Ease(fraction);
            if ((segment.Drives & 1) != 0) a += change;
            if ((segment.Drives & 2) != 0) b += change;
            if ((segment.Drives & 4) != 0) z += change;
            if (frame < elapsed + segment.Frames)
                return new(a, b, z, previous, segment.Drives, fraction, segment.Delta != 0);
            elapsed += segment.Frames; previous = segment.Drives;
        }
        return new(a, b, z, Parked: true);
    }

    private static double Clutch(OriginalPose pose, int axis, bool brake)
    {
        if (pose.Parked) return brake ? 1 : 0;
        bool before = (pose.Previous & (1 << axis)) != 0, after = (pose.Drives & (1 << axis)) != 0;
        if (before == after || pose.Moving) return brake == after ? 0 : 1;
        return Math.Min(1, 2 * ((brake == after) ? 1 - pose.Fraction : pose.Fraction));
    }

    private static CartographyJointPose Belt(double length, double radius, double angle)
    {
        double perimeter = 2 * length + 2 * Math.PI * radius;
        double travel = (-angle * Math.PI / 180 * radius % perimeter + perimeter) % perimeter;
        if (travel <= length) return new(0, travel, radius);
        if (travel <= length + Math.PI * radius)
        {
            double theta = Math.PI / 2 - (travel - length) / radius;
            return new(theta * 180 / Math.PI - 90, length + radius * Math.Cos(theta), radius * Math.Sin(theta));
        }
        if (travel <= 2 * length + Math.PI * radius) return new(180, 2 * length + Math.PI * radius - travel, -radius);
        double turn = -Math.PI / 2 - (travel - 2 * length - Math.PI * radius) / radius;
        return new(turn * 180 / Math.PI - 90, radius * Math.Cos(turn), radius * Math.Sin(turn));
    }

    internal static double[] CamProfile(Shape shape)
    {
        var animation = shape.Animations.First(value => value.Code == "register");
        return animation.KeyFrames.OrderBy(value => value.Frame).Select(value =>
            value.Elements["lift-platform"].OffsetZ ?? 0).ToArray();
    }
}
