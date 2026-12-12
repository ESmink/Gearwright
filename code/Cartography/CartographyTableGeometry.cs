using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Gearwright.Cartography;

/// <summary>One orientation definition for the occupied cells, physical bounds and paper surface.</summary>
internal static class CartographyTableGeometry
{
    internal const double Width = 23.8 / 16, Height = 11.9 / 16;
    private const double Tilt = 55 * Math.PI / 180;
    private static readonly Cuboidf[] Bounds = BuildBounds();

    internal static int Facing(Block block) => block.Variant?["facing"] switch { "east" => 1, "south" => 2, "west" => 3, _ => 0 };

    internal static Vec3i[] Cells(int facing)
    {
        var result = new Vec3i[4];
        for (int y = 0; y < 2; y++)
        for (int wide = 0; wide < 2; wide++)
        {
            result[y * 2 + wide] = (facing & 3) switch {
                0 => new Vec3i(wide, y, 0), 1 => new Vec3i(0, y, wide),
                2 => new Vec3i(-wide, y, 0), _ => new Vec3i(0, y, -wide),
            };
        }
        return result;
    }

    internal static Vec3d Transform(int facing, Vec3d point)
    {
        var rotated = Direction(facing, new Vec3d(point.X - .5, point.Y, point.Z - .5));
        return rotated.Add(.5, 0, .5);
    }

    internal static Vec3d Direction(int facing, Vec3d vector) => (facing & 3) switch {
        0 => vector.Clone(), 1 => new Vec3d(-vector.Z, vector.Y, vector.X),
        2 => new Vec3d(-vector.X, vector.Y, -vector.Z), _ => new Vec3d(vector.Z, vector.Y, -vector.X),
    };

    internal static (Vec3d Origin, Vec3d U, Vec3d V, Vec3d Normal) Plane(BlockPos position, int facing)
    {
        // The approved folding arm retains the original live-map plane exactly.
        var origin = Transform(facing, Desk(11.9, 1, -.235)).Add(position.X, position.Y, position.Z);
        return (origin, Direction(facing, new Vec3d(-1, 0, 0)),
            Direction(facing, new Vec3d(0, Math.Cos(Tilt), Math.Sin(Tilt))),
            Direction(facing, new Vec3d(0, Math.Sin(Tilt), -Math.Cos(Tilt))));
    }

    internal static Cuboidf[] ForPart(int facing, Vec3i controllerOffset) =>
        ForPart(facing, controllerOffset, Bounds);

    internal static Cuboidf[] ForPart(int facing, Vec3i controllerOffset, Cuboidf[] bounds)
    {
        var result = new List<Cuboidf>();
        foreach (var source in bounds)
        {
            var a = Transform(facing, new Vec3d(source.X1, source.Y1, source.Z1));
            var b = Transform(facing, new Vec3d(source.X2, source.Y2, source.Z2));
            float x1 = (float)Math.Max(0, Math.Min(a.X, b.X) + controllerOffset.X);
            float y1 = (float)Math.Max(0, Math.Min(a.Y, b.Y) + controllerOffset.Y);
            float z1 = (float)Math.Max(0, Math.Min(a.Z, b.Z) + controllerOffset.Z);
            float x2 = (float)Math.Min(1, Math.Max(a.X, b.X) + controllerOffset.X);
            float y2 = (float)Math.Min(1, Math.Max(a.Y, b.Y) + controllerOffset.Y);
            float z2 = (float)Math.Min(1, Math.Max(a.Z, b.Z) + controllerOffset.Z);
            if (x2 > x1 && y2 > y1 && z2 > z1) result.Add(new Cuboidf(x1, y1, z1, x2, y2, z2));
        }
        return result.ToArray();
    }

    private static Vec3d Desk(double x, double y, double z) => new((16 + x) / 16,
        (16.4 + y * Math.Cos(Tilt) - z * Math.Sin(Tilt)) / 16,
        (1.5 + y * Math.Sin(Tilt) + z * Math.Cos(Tilt)) / 16);

    private static Cuboidf[] BuildBounds()
    {
        var result = new List<Cuboidf>();
        void Box(double x1, double y1, double z1, double x2, double y2, double z2) =>
            result.Add(new Cuboidf((float)(x1 / 16), (float)(y1 / 16), (float)(z1 / 16),
                (float)(x2 / 16), (float)(y2 / 16), (float)(z2 / 16)));
        foreach (double x in new[] { 1d, 28.6 })
        {
            Box(x - .4, 0, .8, x + 2.8, 1.1, 15.2);
            Box(x, 1.1, 1.4, x + 2.4, 15.3, 3.4);
            Box(x, 1.1, 12.6, x + 2.4, 22, 14.6);
            Box(x, 4, 3.4, x + 2.4, 5.2, 12.6);
        }
        Box(3.4, 2, 3.4, 28.6, 3, 12.6);
        Box(3.4, 2, 1.4, 28.6, 3.2, 3.4);
        Box(3.4, 2, 12.6, 28.6, 3.2, 14.6);
        Box(3.4, 14.6, 1.4, 28.6, 15.3, 3.4);
        Box(3.4, 20.6, 12.6, 14, 22, 14.6);
        Box(18, 20.6, 12.6, 28.6, 22, 14.6);
        Box(21, 3, 6, 27.3, 11.8, 12);
        Box(7.8, 3, 9, 8.4, 10.9, 10);
        Box(20.65, 3, 9, 20.95, 10.9, 10);
        // Conservative envelope for the three exposed gear/output cartridges.
        Box(7.5, 5, 4, 21.5, 17, 15.83);
        // Small stepped sections follow the inclined board without filling its open legroom.
        for (int band = 0; band < 17; band++)
        {
            double low = -.55 + band, high = Math.Min(15.6, low + 1);
            // The folded arm and retained cam carrier occupy the rear parking bay.
            double front = low > 11 ? -5.5 : -.4;
            var a = Desk(-15.95, low, front); var b = Desk(15.4, high, 1.8);
            var c = Desk(-15.95, low, 1.8); var d = Desk(15.4, high, front);
            result.Add(new Cuboidf((float)a.X, (float)Math.Min(a.Y, c.Y), (float)Math.Max(0, Math.Min(a.Z, c.Z)),
                (float)b.X, (float)Math.Max(b.Y, d.Y), (float)Math.Min(1, Math.Max(b.Z, d.Z))));
        }
        return result.ToArray();
    }
}
