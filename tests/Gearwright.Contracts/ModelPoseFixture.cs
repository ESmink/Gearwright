using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gearwright.Cartography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Gearwright.Contracts;

/// <summary>Independent SDK transform comparison for review-only CPU pose evidence.</summary>
internal static class ModelPoseFixture
{
    private const double Tolerance = .00001; // blocks; SDK matrices use single precision

    internal static int VerifyFile(string path, bool runtimeRig = false)
    {
        var probe = JObject.Parse(File.ReadAllText(path));
        if (probe.Value<int>("schemaVersion") != 1) throw new InvalidDataException("Unsupported pose probe schema.");
        if (probe["samples"] is not JArray { Count: > 0 } samples) throw new InvalidDataException("No model poses to compare.");
        var shape = JsonConvert.DeserializeObject<Shape>(probe["shape"]!.ToString())!;
        int version = probe.Value<int>("animationVersion");
        int failures = 0, count = 0, contactChecks = 0; double maximum = 0;
        var contact = probe["contact"] as JObject;
        Shape? rigShape = runtimeRig ? JsonConvert.DeserializeObject<Shape>(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "runtime-shapes", "cartography-table-mechanism.json"))) : null;
        if (runtimeRig && contact == null) throw new InvalidDataException("Runtime rig comparison requires target coordinates.");
        foreach (var sample in samples)
        {
            var runtimePose = rigShape == null ? null : CartographyTableRig.Sample(rigShape,
                sample["frame"]!.Value<double>(), contact!.Value<double>("u"), contact.Value<double>("v"));
            var native = NativeCorners(shape, (JObject)sample["pose"]!, version, runtimePose);
            foreach (var part in ((JObject)sample["corners"]!).Properties())
            {
                count++;
                if (!native.TryGetValue(part.Name, out var points))
                { if (++failures <= 12) Console.WriteLine($"[FAIL] Missing native cuboid {part.Name}"); continue; }
                double error = 0;
                for (int corner = 0; corner < 8; corner++)
                for (int axis = 0; axis < 3; axis++)
                    error = Math.Max(error, Math.Abs(points[corner][axis] - part.Value[corner]![axis]!.Value<double>()));
                maximum = Math.Max(maximum, error);
                if (error > Tolerance)
                {
                    failures++;
                    if (failures <= 12) Console.WriteLine($"[FAIL] frame {sample["frame"]}: {part.Name}, corner error {error * 16:0.######} model units");
                }
            }
            if (contact != null && sample["frame"]!.Value<double>() == contact.Value<double>("frame"))
            {
                contactChecks++;
                string name = contact.Value<string>("element") ?? "";
                if (!native.TryGetValue(name, out var sole))
                { failures++; Console.WriteLine($"[FAIL] Missing native stamp sole: {name}"); }
                else
                {
                    bool matched = ContactMatches(sole, contact.Value<double>("u"), contact.Value<double>("v"), out string detail);
                    if (!matched) failures++;
                    Console.WriteLine($"[{(matched ? "PASS" : "FAIL")}] Native stamp contact: {detail}; target u={contact["u"]}, v={contact["v"]}");
                }
            }
        }
        if (contact != null && contactChecks != 1) throw new InvalidDataException("Stamp contact requires exactly one sampled contact frame.");
        if (count == 0) throw new InvalidDataException("The probe contains no rendered cuboid corners.");
        Console.WriteLine($"SDK pose comparison: {count} cuboid poses, {failures} mismatches, maximum error {maximum * 16:0.######} model units.");
        return failures == 0 ? 0 : 1;
    }

    private static bool ContactMatches(float[][] points, double u, double v, out string detail)
    {
        var paper = CartographyTableGeometry.Plane(new BlockPos(0, 0, 0), 0);
        var center = new Vec3d(points.Average(point => (double)point[0]),
            points.Average(point => (double)point[1]), points.Average(point => (double)point[2]));
        Vec3d delta = center.SubCopy(paper.Origin);
        double actualU = delta.Dot(paper.U) / CartographyTableGeometry.Width;
        double actualV = delta.Dot(paper.V) / CartographyTableGeometry.Height;
        double[] normalDistances = points.Select(point => new Vec3d(point[0], point[1], point[2])
            .SubCopy(paper.Origin).Dot(paper.Normal)).ToArray();
        double minimumNormal = normalDistances.Min();
        int seatedCorners = normalDistances.Count(distance => Math.Abs(distance) <= .01 / 16);
        detail = $"u={actualU:0.######}, v={actualV:0.######}, sole distance={minimumNormal * 16:0.######} model units, seated corners={seatedCorners}";
        // The runtime image is 0.005 model units above the physical paper face.
        // Allow that separation, while retaining the strict corner-parity tolerance above.
        return double.IsFinite(u) && double.IsFinite(v) && u >= 0 && u <= 1 && v >= 0 && v <= 1 &&
            Math.Abs(actualU - u) <= Tolerance && Math.Abs(actualV - v) <= Tolerance &&
            Math.Abs(minimumNormal) <= .01 / 16 && seatedCorners >= 4;
    }

    internal static Dictionary<string, float[][]> NativeCorners(Shape shape, JObject values, int version,
        Dictionary<string, ElementPose>? runtimePose = null)
    {
        var result = new Dictionary<string, float[][]>(StringComparer.Ordinal);
        void Visit(ShapeElement[] elements, float[] parent)
        {
            foreach (var element in elements)
            {
                string name = element.Name ?? throw new InvalidDataException("Unnamed shape element.");
                double[] start = element.From ?? throw new InvalidDataException("Missing element origin.");
                double[] end = element.To ?? throw new InvalidDataException("Missing element extent.");
                var entry = values[name] as JObject;
                float Value(string key, float fallback = 0) => entry?.Value<float?>(key) ?? fallback;
                var pose = runtimePose != null ? runtimePose.GetValueOrDefault(name) ?? new ElementPose {
                    scaleX = 1, scaleY = 1, scaleZ = 1,
                } : new ElementPose {
                    degX = Value("rotationX"), degY = Value("rotationY"), degZ = Value("rotationZ"),
                    translateX = Value("offsetX") / 16, translateY = Value("offsetY") / 16, translateZ = Value("offsetZ") / 16,
                    scaleX = Value("scaleX", 1), scaleY = Value("scaleY", 1), scaleZ = Value("scaleZ", 1),
                };
                float[] world = Mat4f.Mul(new float[16], parent, element.GetLocalTransformMatrix(version, null!, pose));
                if (Enumerable.Range(0, 3).All(axis => end[axis] > start[axis]))
                {
                    var corners = new List<float[]>();
                    for (int x = 0; x < 2; x++)
                    for (int y = 0; y < 2; y++)
                    for (int z = 0; z < 2; z++)
                        corners.Add(Mat4f.MulWithVec4(world, new[] {
                            (float)(x * (end[0] - start[0]) / 16),
                            (float)(y * (end[1] - start[1]) / 16),
                            (float)(z * (end[2] - start[2]) / 16), 1f }));
                    result.Add(name, corners.ToArray());
                }
                Visit(element.Children ?? Array.Empty<ShapeElement>(), world);
            }
        }
        Visit(shape.Elements, Mat4f.Create());
        return result;
    }

    internal static void Run(Action<bool, string> check)
    {
        var child = new ShapeElement { Name = "probe", From = new[] { 2d, 0, 0 }, To = new[] { 3d, 1, 1 } };
        var parent = new ShapeElement { Name = "pivot", From = new[] { 8d, 8, 8 }, To = new[] { 8d, 8, 8 },
            RotationOrigin = new[] { 8d, 8, 8 }, RotationZ = 90, Children = new[] { child } };
        var shape = new Shape { Elements = new[] { parent } };
        var point = NativeCorners(shape, JObject.Parse("{\"probe\":{\"offsetX\":4}}"), 1)["probe"][0];
        check(Math.Abs(point[0] - .5) < Tolerance && Math.Abs(point[1] - .875) < Tolerance && Math.Abs(point[2] - .5) < Tolerance,
            "The native pose diagnostic resolves nested pivot, static rotation and animated model-unit translation");
        var paper = CartographyTableGeometry.Plane(new BlockPos(0, 0, 0), 0);
        var sole = new List<float[]>();
        foreach (int x in new[] { -1, 1 })
        foreach (int y in new[] { -1, 1 })
        foreach (int z in new[] { 0, 1 })
        {
            double u = .2 + x * .001, v = .8 + y * .001;
            sole.Add(new[] {
                (float)(paper.Origin.X + paper.U.X * CartographyTableGeometry.Width * u + paper.V.X * CartographyTableGeometry.Height * v + paper.Normal.X * z * .01),
                (float)(paper.Origin.Y + paper.U.Y * CartographyTableGeometry.Width * u + paper.V.Y * CartographyTableGeometry.Height * v + paper.Normal.Y * z * .01),
                (float)(paper.Origin.Z + paper.U.Z * CartographyTableGeometry.Width * u + paper.V.Z * CartographyTableGeometry.Height * v + paper.Normal.Z * z * .01), 1f });
        }
        check(ContactMatches(sole.ToArray(), .2, .8, out _) && !ContactMatches(sole.ToArray(), .8, .8, out _),
            "The native stamp diagnostic accepts the true map target and rejects a horizontally mirrored landing");
        var tilted = sole.Select((point, index) => new[] {
            point[0] + (float)(paper.Normal.X * (index < 4 ? 0 : .02)),
            point[1] + (float)(paper.Normal.Y * (index < 4 ? 0 : .02)),
            point[2] + (float)(paper.Normal.Z * (index < 4 ? 0 : .02)), 1f }).ToArray();
        check(!ContactMatches(tilted, .2, .8, out _),
            "The native stamp diagnostic rejects edge-only contact instead of a seated stamp face");
    }
}
