using System;
using System.Collections.Generic;
using System.Linq;
using Gearwright.Cartography;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace Gearwright.Contracts;

/// <summary>Checks the actual native vertex/joint stream against the approved posed cuboids.</summary>
internal static class CartographyMeshFixture
{
    internal static MeshData Tesselate(TesselationMetaData metadata, Shape shape)
    {
        var native = new ShapeTesselator(null!, new(), new(), new());
        native.TesselateShape(metadata, shape, out var mesh);
        return mesh;
    }

    internal static double Error(Shape shape, MeshData mesh, Vec3f bakedRotation,
        Vec3f renderRotation, float[] matrices, double frame, double u, double v, int facing)
    {
        var poses = CartographyTableRig.Sample(shape, frame, u, v);
        var expected = ModelPoseFixture.NativeCorners(shape, new JObject(), 1, poses);
        return ErrorForCorners(shape, mesh, bakedRotation, renderRotation, matrices, expected, facing);
    }

    internal static double ErrorForCorners(Shape shape, MeshData mesh, Vec3f bakedRotation, Vec3f renderRotation,
        float[] matrices, Dictionary<string, float[][]> expected, int facing)
    {
        var bind = ModelPoseFixture.NativeCorners(shape, new JObject(), 0);
        var bindRotation = Mat4f.Create();
        Mat4f.Translate(bindRotation, bindRotation, .5f, .5f, .5f);
        Mat4f.RotateY(bindRotation, bindRotation, bakedRotation.Y * GameMath.DEG2RAD);
        Mat4f.Translate(bindRotation, bindRotation, -.5f, -.5f, -.5f);
        var worldRotation = Mat4f.Create();
        Mat4f.Translate(worldRotation, worldRotation, .5f, 0, .5f);
        Mat4f.RotateY(worldRotation, worldRotation, renderRotation.Y * GameMath.DEG2RAD);
        Mat4f.Translate(worldRotation, worldRotation, -.5f, 0, -.5f);
        int vertex = 0; double maximum = 0;
        void Visit(ShapeElement[] elements)
        {
            foreach (var element in elements)
            {
                if (element.Name is { } name && bind.TryGetValue(name, out var corners))
                {
                    var rotated = corners.Select(corner => Mat4f.MulWithVec4(bindRotation, corner)).ToArray();
                    int count = 4 * (element.FacesResolved?.Count(face => face?.Enabled == true) ?? 0);
                    for (int i = 0; i < count; i++, vertex++)
                    {
                        var point = new[] { mesh.xyz[vertex * 3], mesh.xyz[vertex * 3 + 1], mesh.xyz[vertex * 3 + 2], 1f };
                        int corner = Enumerable.Range(0, 8).MinBy(index => Enumerable.Range(0, 3)
                            .Sum(axis => Math.Pow(point[axis] - rotated[index][axis], 2)));
                        for (int axis = 0; axis < 3; axis++)
                            if (Math.Abs(point[axis] - rotated[corner][axis]) > .00001)
                                throw new InvalidOperationException("Native vertex order/bind corner mismatch for " + name);
                        int joint = mesh.CustomInts.Values[vertex];
                        var skin = new float[16]; Array.Copy(matrices, joint * 16, skin, 0, 16);
                        var actual = Mat4f.MulWithVec4(worldRotation, Mat4f.MulWithVec4(skin, point));
                        var target = expected[name][corner];
                        var placed = CartographyTableGeometry.Transform(facing, new Vec3d(target[0], target[1], target[2]));
                        maximum = Math.Max(maximum, Math.Abs(actual[0] - placed.X));
                        maximum = Math.Max(maximum, Math.Abs(actual[1] - placed.Y));
                        maximum = Math.Max(maximum, Math.Abs(actual[2] - placed.Z));
                    }
                }
                Visit(element.Children ?? Array.Empty<ShapeElement>());
            }
        }
        Visit(shape.Elements);
        if (vertex != mesh.VerticesCount || vertex == 0 || mesh.CustomInts.Count != vertex)
            throw new InvalidOperationException("Native vertex/joint stream was not fully checked.");
        return maximum * 16;
    }
}
