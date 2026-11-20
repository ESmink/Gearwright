using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gearwright.Cartography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using static Gearwright.Contracts.PumpRuntimeFixture;

namespace Gearwright.Contracts;

internal static class CartographyRigFixture
{
    internal static void Run(Action<bool, string> check)
    {
        var shape = JsonConvert.DeserializeObject<Shape>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
            "runtime-shapes", "cartography-table-mechanism.json")))!;
        var profileShape = shape.Clone();
        double[] profile = CartographyTableRig.PrepareShape(shape);
        check(profile.Length == 73 && shape.Animations.All(animation => animation.KeyFrames.Length == 1 && animation.QuantityFrames == 2),
            "Native playback retains only parked frames while the small cam support table stays available");
        shape.InitForAnimations(Stub.Create<ILogger>((_, _) => null), "cartography-rig-contract");
        var rig = new CartographyTableRig(shape, profile);
        int length = (shape.JointsById.Keys.Max() + 1) * 16;
        var matrices = new float[length]; var defaults = new float[length];
        for (int index = 0; index < length; index += 16)
            Array.Copy(Mat4f.Create(), 0, matrices, index, 16);
        Array.Copy(matrices, defaults, length);
        var bind = ModelPoseFixture.NativeCorners(shape, new JObject(), 0);
        var joints = new Dictionary<string, int>();
        void Visit(ShapeElement[] elements)
        {
            foreach (var element in elements)
            {
                if (element.Name != null && element.FacesResolved?.Any(face => face?.Enabled == true) == true)
                    joints[element.Name] = element.JointId;
                Visit(element.Children ?? Array.Empty<ShapeElement>());
            }
        }
        Visit(shape.Elements);
        double maximum = 0;
        foreach (var target in new[] { (.5, .5), (0d, 1d), (1d, 0d), (.13, .87) })
        {
            var plan = new CartographyTablePlan(target.Item1, target.Item2);
            foreach (double frame in new[] { 0, 35.5, plan.Frames * .4, plan.Frames * .63, plan.Frames - 17.5, plan.Frames })
            {
                rig.Apply(frame, plan.U, plan.V, matrices, defaults);
                var expected = ModelPoseFixture.NativeCorners(shape, new JObject(), 1,
                    CartographyTableRig.Sample(profileShape, frame, plan.U, plan.V));
                foreach (var pair in bind)
                {
                    if (!joints.TryGetValue(pair.Key, out int joint)) continue;
                    var skin = new float[16]; Array.Copy(matrices, joint * 16, skin, 0, 16);
                    for (int corner = 0; corner < 8; corner++)
                    {
                        var actual = Mat4f.MulWithVec4(skin, pair.Value[corner]);
                        for (int axis = 0; axis < 3; axis++) maximum = Math.Max(maximum, Math.Abs(actual[axis] - expected[pair.Key][corner][axis]));
                    }
                }
                check(matrices.SequenceEqual(defaults), "Active and default shader matrices share the same cartography pose");
            }
        }
        check(maximum < .00001, $"Uploaded cartography joint matrices reproduce native cuboid transforms (maximum {maximum * 16:0.######} model units)");
        check(!rig.Apply(new CartographyTablePlan(.13, .87).Frames, .13, .87, matrices, defaults),
            "An unchanged parked rig skips transform evaluation");
        for (int x = 0; x <= 10; x++)
        for (int y = 0; y <= 10; y++)
        {
            double u = x / 10d, v = y / 10d;
            var (a, b) = CartographyTablePlan.Angles(u, v);
            double endX = 10.5 * Math.Cos(a * Math.PI / 180) + 9.5 * Math.Cos(b * Math.PI / 180);
            double endY = 14.1 + 10.5 * Math.Sin(a * Math.PI / 180) + 9.5 * Math.Sin(b * Math.PI / 180);
            check(Math.Abs(endX - (11.9 - 23.8 * u)) < 1e-8 && Math.Abs(endY - (1 + 11.9 * v)) < 1e-8,
                "Variable waypoint coordinates reach their actual unmirrored map position");
        }
    }
}
