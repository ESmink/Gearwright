using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Gearwright.Cartography;

/// <summary>Native skinned block meshes with authoritative frame seeking.</summary>
internal sealed class WorldspikeRenderer : IRenderer
{
    private readonly Part drive;
    private readonly BlockEntityWorldspike owner;
    private readonly ICoreClientAPI api;
    private readonly WorldspikeDrivePose input = new();
    public double RenderOrder => .49;
    public int RenderRange => 64;

    internal WorldspikeRenderer(BlockEntityWorldspike owner, ICoreClientAPI api)
    {
        this.owner = owner;
        this.api = api;
        drive = new Part(owner, api);
        try
        {
            OnRenderFrame(0, EnumRenderStage.Opaque);
            api.Event.RegisterRenderer(this, EnumRenderStage.Opaque, "gearwright-worldspike-pose");
        }
        catch
        {
            drive.Dispose();
            throw;
        }
    }

    internal void Seek(double frame, double inputRadians)
    {
        drive.Seek(frame, inputRadians, owner.SelectorIndex, owner.ShowStrikeGear);
    }

    internal void SetVisible(bool visible)
    {
        drive.SetVisible(visible);
    }

    public void OnRenderFrame(float deltaTime, EnumRenderStage stage) =>
        Seek(owner.VisualFrame, input.Read(owner.ClientDrive, owner.DriveFace.Opposite));

    public void Dispose()
    {
        api.Event.UnregisterRenderer(this, EnumRenderStage.Opaque);
        drive.Dispose();
    }

    private sealed class Part : IDisposable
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

        private readonly AnimationUtil animation;
        private readonly Node[] nodes;
        private readonly AnimationKeyFrame[] frames;
        private double previous = -1;
        private double previousInput;
        private int previousStop = -1;
        private bool previousGear;

        internal Part(BlockEntityWorldspike owner, ICoreClientAPI api)
        {
            var shape = Shape.TryGet(api, "gearwright:shapes/block/worldspike-drive.json").Clone();
            frames = shape.Animations[0].KeyFrames;
            shape.Animations[0].KeyFrames = new[] { frames[0] };
            shape.Animations[0].QuantityFrames = 2;
            animation = new AnimationUtil(api, owner.Pos.ToVec3d());
            try
            {
                animation.InitializeShapeAndAnimator("gearwright-worldspike-" + Guid.NewGuid().ToString("N"),
                    shape, api.Tesselator.GetTextureSource(owner.Block), new Vec3f(), out _);
                animation.renderer.rotationDeg = new Vec3f(0, -owner.Facing * 90, 0);
                animation.animator.CalculateMatrices = false;
                var joints = shape.JointsById.Values.ToDictionary(joint => joint.Element);
                var required = new HashSet<ShapeElement>(joints.Keys);
                foreach (var joint in joints.Keys)
                foreach (var parent in joint.GetParentPath()) required.Add(parent);
                var selected = new List<Node>();
                void Visit(ShapeElement[] elements, Node? parent)
                {
                    foreach (var element in elements)
                    {
                        if (!required.Contains(element)) continue;
                        joints.TryGetValue(element, out var joint);
                        var node = new Node { Element = element, Parent = parent, Joint = joint?.JointId ?? 0,
                            Inverse = joint?.ApplyInverseTransform(Mat4f.Create()) };
                        selected.Add(node);
                        Visit(element.Children ?? Array.Empty<ShapeElement>(), node);
                    }
                }
                Visit(shape.Elements, null);
                nodes = selected.ToArray();
                animation.StartAnimation(new AnimationMetaData {
                    Animation = "wind-and-strike", Code = "wind-and-strike", AnimationSpeed = 0,
                    EaseInSpeed = 10000, EaseOutSpeed = 10000, BlendMode = EnumAnimationBlendMode.Average,
                }.Init());
                animation.OnRenderFrame(0, EnumRenderStage.Opaque);
                // The drive mesh also contains unskinned frame pieces on joint 0.
                var identity = Mat4f.Create();
                Array.Copy(identity, animation.animator.TransformationMatrices, 16);
                Array.Copy(identity, animation.animator.TransformationMatricesDefaultPose, 16);
                animation.renderer.ShouldRender = true;
            }
            catch
            {
                animation.Dispose();
                throw;
            }
        }

        internal void Seek(double frame, double inputRadians, int stop, bool showGear)
        {
            if (frame == previous && inputRadians == previousInput && stop == previousStop && showGear == previousGear) return;
            previous = frame;
            previousInput = inputRadians;
            previousStop = stop;
            previousGear = showGear;
            int first = Math.Clamp((int)frame, 0, frames.Length - 1);
            var a = frames[first].Elements;
            var b = frames[Math.Min(first + 1, frames.Length - 1)].Elements;
            double fraction = frame - first;
            double Mix(double? from, double? to) => (from ?? 0) + ((to ?? 0) - (from ?? 0)) * fraction;
            float Angle(double? from, double? to) => (float)Math.IEEERemainder(Mix(from, to), 360);
            float Shaft(double reduction) => (float)(Math.IEEERemainder(inputRadians / reduction, Math.Tau) * (180 / Math.PI));
            foreach (var node in nodes)
            {
                if (node.Element.Name is { } name && a.TryGetValue(name, out var from) && b.TryGetValue(name, out var to))
                {
                    node.Pose.degX = name switch {
                        "shaft-0" => Shaft(1), "shaft-1" => Shaft(-4), "shaft-2" => Shaft(16),
                        "shaft-3" => Shaft(-64), _ => Angle(from.RotationX, to.RotationX),
                    };
                    node.Pose.degY = name == "lifting-screw" ? Shaft(-1536) : Angle(from.RotationY, to.RotationY);
                    if (name == "selector-lever") node.Pose.degY += (2-stop)*180f/WorldspikeDial.Stops.Length;
                    node.Pose.degZ = Angle(from.RotationZ, to.RotationZ);
                    node.Pose.translateX = (float)(Mix(from.OffsetX, to.OffsetX) / 16);
                    node.Pose.translateY = (float)(Mix(from.OffsetY, to.OffsetY) / 16);
                    node.Pose.translateZ = (float)(Mix(from.OffsetZ, to.OffsetZ) / 16);
                }
                Mat4f.Identity(node.Local);
                node.Element.GetLocalTransformMatrix(1, node.Local, node.Pose);
                if (node.Element.Name == "strike-temporal-gear" && !showGear)
                {
                    // Collapse just the spent insert at its socket, keeping the carried clamp and ram intact.
                    Array.Clear(node.Local, 0, 12);
                }
                if (node.Parent == null) Array.Copy(node.Local, node.World, 16);
                else Mat4f.Mul(node.World, node.Parent.World, node.Local);
                if (node.Inverse == null) continue;
                Mat4f.Mul(node.Skin, node.World, node.Inverse);
                Array.Copy(node.Skin, 0, animation.animator.TransformationMatrices, node.Joint * 16, 16);
                Array.Copy(node.Skin, 0, animation.animator.TransformationMatricesDefaultPose, node.Joint * 16, 16);
            }
        }

        public void Dispose()
        {
            animation.renderer.ShouldRender = false;
            animation.Dispose();
        }

        internal void SetVisible(bool visible) => animation.renderer.ShouldRender = visible;
    }
}
