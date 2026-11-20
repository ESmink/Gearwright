using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Gearwright.Cartography;

/// <summary>Reuses the native skinned mesh; only the joint/ancestor chain is evaluated while moving.</summary>
internal sealed class CartographyTableRig
{
    private sealed class Node
    {
        internal required ShapeElement Element;
        internal Node? Parent;
        internal int PoseIndex, JointId;
        internal float[]? Inverse;
        internal readonly float[] Local = Mat4f.Create(), World = Mat4f.Create(), Skin = Mat4f.Create();
        internal readonly ElementPose Pose = new();
    }

    private readonly Node[] nodes;
    private readonly double[] cam;
    private readonly CartographyJointPose[] before = new CartographyJointPose[CartographyTablePlan.Names.Length];
    private readonly CartographyJointPose[] after = new CartographyJointPose[CartographyTablePlan.Names.Length];
    private CartographyTablePlan plan = new(.5, .5);
    private double previousFrame = double.NaN;

    internal static double[] PrepareShape(Shape shape)
    {
        double[] profile = CartographyTablePlan.CamProfile(shape);
        // Preserve the support samples separately. Native playback is frozen at
        // rest, so compiling full frame trees for every sample would waste memory.
        foreach (var animation in shape.Animations)
        { animation.KeyFrames = new[] { animation.KeyFrames[0] }; animation.QuantityFrames = 2; }
        return profile;
    }

    internal CartographyTableRig(Shape shape, double[]? profile = null)
    {
        cam = profile ?? CartographyTablePlan.CamProfile(shape);
        // The approved helical cam has a linear .6-unit working stroke.
        if (cam.Length != 73 || cam.Any(value => !double.IsFinite(value) || value < -.025 || value > .60001))
            throw new InvalidOperationException("Invalid cartography cam profile.");
        var joints = shape.JointsById.Values.ToDictionary(joint => joint.Element);
        var required = new HashSet<ShapeElement>(joints.Keys);
        foreach (var element in joints.Keys)
            foreach (var parent in element.GetParentPath()) required.Add(parent);
        var list = new List<Node>();
        void Visit(ShapeElement[] elements, Node? parent)
        {
            foreach (var element in elements)
            {
                if (!required.Contains(element)) continue;
                joints.TryGetValue(element, out var joint);
                var node = new Node { Element = element, Parent = parent,
                    PoseIndex = Array.IndexOf(CartographyTablePlan.Names, element.Name), JointId = joint?.JointId ?? 0,
                    Inverse = joint?.ApplyInverseTransform(Mat4f.Create()) };
                list.Add(node); Visit(element.Children ?? Array.Empty<ShapeElement>(), node);
            }
        }
        Visit(shape.Elements, null); nodes = list.ToArray();
        if (nodes.Count(node => node.PoseIndex >= 0) != CartographyTablePlan.Names.Length)
            throw new InvalidOperationException("Cartography rig joints are incomplete.");
    }

    internal bool Apply(double frame, double u, double v, float[] matrices, float[] defaults)
    {
        if (plan.U != u || plan.V != v) { plan = new(u, v); previousFrame = double.NaN; }
        if (frame == previousFrame) return false;
        previousFrame = frame;
        int first = (int)Math.Floor(frame); double fraction = frame - first;
        plan.Pose(first, cam, before); plan.Pose(first + 1, cam, after);
        foreach (var node in nodes)
        {
            var pose = node.Pose;
            if (node.PoseIndex >= 0)
            {
                var a = before[node.PoseIndex]; var b = after[node.PoseIndex];
                pose.degZ = (float)(a.Angle + (b.Angle - a.Angle) * fraction);
                pose.translateX = (float)((a.X + (b.X - a.X) * fraction) / 16);
                pose.translateY = (float)((a.Y + (b.Y - a.Y) * fraction) / 16);
                pose.translateZ = (float)((a.Z + (b.Z - a.Z) * fraction) / 16);
            }
            Mat4f.Identity(node.Local);
            node.Element.GetLocalTransformMatrix(1, node.Local, pose);
            if (node.Parent == null) Array.Copy(node.Local, node.World, 16);
            else Mat4f.Mul(node.World, node.Parent.World, node.Local);
            if (node.Inverse == null) continue;
            Mat4f.Mul(node.Skin, node.World, node.Inverse);
            Array.Copy(node.Skin, 0, matrices, node.JointId * 16, 16);
            Array.Copy(node.Skin, 0, defaults, node.JointId * 16, 16);
        }
        return true;
    }

    // Diagnostics use exactly the same sampled poses as the live joint writer.
    internal static Dictionary<string, ElementPose> Sample(Shape shape, double frame, double u, double v)
    {
        var path = new CartographyTablePlan(u, v); var profile = CartographyTablePlan.CamProfile(shape);
        var a = new CartographyJointPose[CartographyTablePlan.Names.Length]; var b = new CartographyJointPose[a.Length];
        int first = (int)Math.Floor(frame); double t = frame - first;
        path.Pose(first, profile, a); path.Pose(first + 1, profile, b);
        return CartographyTablePlan.Names.Select((name, i) => (name, pose: new ElementPose {
            degZ = (float)(a[i].Angle + (b[i].Angle - a[i].Angle) * t),
            translateX = (float)((a[i].X + (b[i].X - a[i].X) * t) / 16),
            translateY = (float)((a[i].Y + (b[i].Y - a[i].Y) * t) / 16),
            translateZ = (float)((a[i].Z + (b[i].Z - a[i].Z) * t) / 16),
        })).ToDictionary(value => value.name, value => value.pose);
    }
}
