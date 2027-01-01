using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Gearwright.Steam;

internal sealed class SteamCrankPose
{
    private sealed class Node
    {
        internal required ShapeElement Element;
        internal Node? Parent;
        internal int Joint;
        internal float[]? Inverse;
        internal readonly float[] Local = Mat4f.Create(), World = Mat4f.Create(), Skin = Mat4f.Create();
        internal readonly ElementPose Pose = new();
    }
    private readonly AnimationKeyFrame[] frames;
    private readonly List<Node> nodes = new();
    private readonly string? independentZJoint;
    private double previous = double.NaN;
    private float previousZ;

    internal static AnimationKeyFrame[] Prepare(Shape shape, string code = "run")
    {
        var motion = shape.Animations.Single(a => a.Code == code);
        var samples = motion.KeyFrames;
        // Native skinning needs the joints in the first pose. The mechanical network supplies the clock.
        motion.KeyFrames = [samples[0]];
        motion.QuantityFrames = 2;
        return samples;
    }
    internal SteamCrankPose(Shape shape, AnimationKeyFrame[] frames, string? independentZJoint = null)
    {
        this.frames = frames;
        this.independentZJoint = independentZJoint;
        var joints = shape.JointsById.Values.ToDictionary(j => j.Element);
        var required = joints.Keys.ToHashSet();
        foreach (var e in joints.Keys)
            foreach (var parent in e.GetParentPath()) required.Add(parent);
        void Visit(ShapeElement[] elements, Node? parent)
        {
            foreach (var e in elements)
            {
                if (!required.Contains(e)) continue;
                joints.TryGetValue(e,out var joint);
                var node = new Node { Element=e, Parent=parent, Joint=joint?.JointId ?? 0,
                    Inverse=joint?.ApplyInverseTransform(Mat4f.Create()) };
                nodes.Add(node);
                Visit(e.Children ?? [],node);
            }
        }
        Visit(shape.Elements,null);
    }
    internal void Apply(double turns, float[] matrices, float[] defaults, float independentZDegrees = 0,
        Action<string,ElementPose>? adjust = null)
    {
        double frame = (turns-Math.Floor(turns))*(frames.Length-1);
        if (adjust == null && frame == previous && independentZDegrees == previousZ) return;
        if (double.IsNaN(previous))
        {
            Array.Copy(Mat4f.Create(),matrices,16);
            Array.Copy(matrices,defaults,16);
        }
        previous = frame;
        previousZ = independentZDegrees;
        int first = (int)frame;
        var a = frames[first].Elements;
        var b = frames[Math.Min(first+1,frames.Length-1)].Elements;
        float Mix(double? lo,double? hi) => (float)((lo ?? 0)+((hi ?? 0)-(lo ?? 0))*(frame-first));
        foreach (var n in nodes)
        {
            if (n.Element.Name is { } name && a.TryGetValue(name,out var start) && b.TryGetValue(name,out var end))
            {
                n.Pose.degX = Mix(start.RotationX,end.RotationX);
                n.Pose.degY = Mix(start.RotationY,end.RotationY);
                n.Pose.degZ = name == independentZJoint ? independentZDegrees : Mix(start.RotationZ,end.RotationZ);
                n.Pose.translateX = Mix(start.OffsetX,end.OffsetX)/16;
                n.Pose.translateY = Mix(start.OffsetY,end.OffsetY)/16;
                n.Pose.translateZ = Mix(start.OffsetZ,end.OffsetZ)/16;
                adjust?.Invoke(name,n.Pose);
            }
            Mat4f.Identity(n.Local);
            n.Element.GetLocalTransformMatrix(1,n.Local,n.Pose);
            if (n.Parent == null) Array.Copy(n.Local,n.World,16);
            else Mat4f.Mul(n.World,n.Parent.World,n.Local);
            if (n.Inverse == null) continue;
            Mat4f.Mul(n.Skin,n.World,n.Inverse);
            Array.Copy(n.Skin,0,matrices,16*n.Joint,16);
            Array.Copy(n.Skin,0,defaults,16*n.Joint,16);
        }
    }
}
