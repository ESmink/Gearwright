using System;
using ProtoBuf;
using Vintagestory.API.MathTools;

namespace Gearwright.Cartography;

// The prototype surface and viewport are session-only; shared markers use a separate versioned world library.
[ProtoContract]
public sealed class MapPrototypeSnapshot
{
    [ProtoMember(1)] public int Protocol = 1;
    [ProtoMember(2)] public string Session = "";
    [ProtoMember(3)] public bool Active;
    [ProtoMember(4)] public long Revision;
    [ProtoMember(5)] public int X;
    [ProtoMember(6)] public int Y;
    [ProtoMember(7)] public int Z;
    [ProtoMember(8)] public int Facing;
    [ProtoMember(9)] public double CenterX;
    [ProtoMember(10)] public double CenterZ;
    [ProtoMember(11)] public double Scale = 64;
    [ProtoMember(12)] public long Ack;
    [ProtoMember(13)] public string Status = "";
    [ProtoMember(14)] public string SourceUid = "";
    [ProtoMember(15)] public string SourceName = "";
    [ProtoMember(16)] public long SourceGeneration;
    [ProtoMember(17)] public bool Awake;
    // Additive: zero retains the session-only prototype geometry; one is the placed drafting table.
    [ProtoMember(18)] public int Geometry;

    internal bool Valid => Protocol == 1 && Guid.TryParseExact(Session, "N", out _) && Revision >= 0 &&
        Facing >= 0 && Facing < 4 && Geometry >= 0 && Geometry <= 1 && Y >= 0 && Math.Abs((long)X) <= 64000000 && Math.Abs((long)Z) <= 64000000 &&
        double.IsFinite(CenterX) && double.IsFinite(CenterZ) && CenterX >= 0 && CenterZ >= 0 &&
        CenterX <= 64000000 && CenterZ <= 64000000 && double.IsFinite(Scale) && Scale >= MapPrototypeView.MinScale && Scale <= MapPrototypeView.MaxScale &&
        SourceUid != null && SourceUid.Length <= 256 && SourceName != null && SourceName.Length <= 128 && SourceGeneration >= 0;

    internal MapPrototypeSnapshot Copy() => (MapPrototypeSnapshot)MemberwiseClone();
}

[ProtoContract]
public sealed class MapPrototypeRequest
{
    [ProtoMember(1)] public int Protocol = 1;
    [ProtoMember(2)] public string Session = "";
    [ProtoMember(3)] public long Revision;
    [ProtoMember(4)] public long Serial;
    // 0 = snapshot request, 1 = relative pan, 2 = zoom, 3 = touch/select the terrain source.
    [ProtoMember(5)] public int Operation;
    [ProtoMember(6)] public double DeltaX;
    [ProtoMember(7)] public double DeltaY;
    [ProtoMember(8)] public double U = .5;
    [ProtoMember(9)] public double V = .5;

    internal bool Valid => Protocol == 1 && Session != null && Session.Length <= 32 && Serial >= 0 &&
        Operation >= 0 && Operation <= 3 && double.IsFinite(DeltaX) && double.IsFinite(DeltaY) &&
        double.IsFinite(U) && double.IsFinite(V) && U >= 0 && U <= 1 && V >= 0 && V <= 1;
}

internal static class MapPrototypeView
{
    internal const double MinScale = 8, MaxScale = 8192;
    internal static string Apply(MapPrototypeSnapshot current, MapPrototypeRequest input, int sizeX, int sizeZ,
        out MapPrototypeSnapshot next)
    {
        next = current.Copy();
        if (!current.Active) return "inactive";
        if (!input.Valid || input.Operation == 0 || sizeX <= 0 || sizeZ <= 0) return "invalid";
        if (input.Session != current.Session || input.Revision != current.Revision) return "stale";
        if (current.Revision == long.MaxValue) return "revision-limit";
        if (input.Operation == 1)
        {
            if (Math.Abs(input.DeltaX) > .5 || Math.Abs(input.DeltaY) > .5) return "invalid";
            next.CenterX += input.DeltaX * 2 * current.Scale;
            next.CenterZ += input.DeltaY * current.Scale;
        }
        else if (input.Operation == 2)
        {
            if (Math.Abs(input.DeltaX) > 2) return "invalid";
            next.Scale = Math.Clamp(current.Scale * Math.Pow(2, -input.DeltaX / 2), MinScale, MaxScale);
            next.CenterX += (input.U - .5) * 2 * (current.Scale - next.Scale);
            next.CenterZ += (.5 - input.V) * (current.Scale - next.Scale);
        }
        next.CenterX = Math.Clamp(next.CenterX, 0, sizeX - 1);
        next.CenterZ = Math.Clamp(next.CenterZ, 0, sizeZ - 1);
        if (next.CenterX == current.CenterX && next.CenterZ == current.CenterZ && next.Scale == current.Scale) return "unchanged";
        next.Revision++;
        return "applied";
    }

    // Prediction is visual only. The ordinary request path still validates and commits on the server.
    internal static MapPrototypeSnapshot Preview(MapPrototypeSnapshot current, MapPrototypeRequest? pending,
        double panX, double panZ, double zoom, double u, double v)
    {
        var next = current.Copy();
        if (pending != null && pending.Session == current.Session && pending.Revision == current.Revision)
            Apply(next, pending, 64000001, 64000001, out next);
        if (zoom != 0)
        {
            double oldScale = next.Scale;
            next.Scale = Math.Clamp(next.Scale * Math.Pow(2, -zoom / 2), MinScale, MaxScale);
            next.CenterX += (u - .5) * 2 * (oldScale - next.Scale);
            next.CenterZ += (.5 - v) * (oldScale - next.Scale);
        }
        next.CenterX = Math.Clamp(next.CenterX + panX * 2 * next.Scale, 0, 64000000);
        next.CenterZ = Math.Clamp(next.CenterZ + panZ * next.Scale, 0, 64000000);
        return next;
    }

    internal static string ApplyFromOperator(MapPrototypeSnapshot current, MapPrototypeRequest input,
        string uid, string name, int sizeX, int sizeZ, out MapPrototypeSnapshot next)
    {
        string result = Apply(current, input, sizeX, sizeZ, out next);
        if (result != "applied" && result != "unchanged") return result;
        if (uid.Length == 0 || uid.Length > 256 || name.Length > 128) { next = current.Copy(); return "invalid"; }
        if (current.SourceUid == uid && current.Awake) return result;
        if (current.SourceUid != uid)
        {
            if (current.SourceGeneration == long.MaxValue) { next = current.Copy(); return "revision-limit"; }
            next.SourceUid = uid; next.SourceName = name; next.SourceGeneration = current.SourceGeneration + 1;
        }
        next.Awake = true;
        next.Revision = current.Revision + 1;
        return "applied";
    }

    // U points right, V uphill; the normal faces upward and toward the viewer.
    internal static (Vec3d Origin, Vec3d U, Vec3d V, Vec3d Normal) Plane(MapPrototypeSnapshot s)
    {
        if (s.Geometry == 1) return CartographyTableGeometry.Plane(new BlockPos(s.X, s.Y, s.Z), s.Facing);
        var forward = s.Facing switch { 0 => new Vec3d(0, 0, -1), 1 => new Vec3d(1, 0, 0),
            2 => new Vec3d(0, 0, 1), _ => new Vec3d(-1, 0, 0) };
        var u = new Vec3d(forward.Z, 0, -forward.X);
        var v = new Vec3d(-forward.X * .8, .6, -forward.Z * .8);
        var normal = new Vec3d(forward.X * .6, .8, forward.Z * .6);
        var origin = new Vec3d(s.X + .5 - u.X - v.X / 2, s.Y + 1.03, s.Z + .5 - u.Z - v.Z / 2);
        return (origin, u, v, normal);
    }
    internal static double Width(MapPrototypeSnapshot s) => s.Geometry == 1 ? CartographyTableGeometry.Width : 2;
    internal static double Height(MapPrototypeSnapshot s) => s.Geometry == 1 ? CartographyTableGeometry.Height : 1;

    internal static bool Hit(MapPrototypeSnapshot s, Vec3d eye, Vec3d direction, out double u, out double v, out Vec3d hit)
    {
        u = v = 0; hit = new Vec3d();
        var plane = Plane(s);
        double length = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y + direction.Z * direction.Z);
        if (!double.IsFinite(length) || length < 1e-9) return false;
        double dx = direction.X / length, dy = direction.Y / length, dz = direction.Z / length;
        double dot = dx * plane.Normal.X + dy * plane.Normal.Y + dz * plane.Normal.Z;
        if (dot >= -1e-6) return false;
        double distance = ((plane.Origin.X - eye.X) * plane.Normal.X + (plane.Origin.Y - eye.Y) * plane.Normal.Y +
            (plane.Origin.Z - eye.Z) * plane.Normal.Z) / dot;
        if (!double.IsFinite(distance) || distance < 0 || distance > 6) return false;
        hit.Set(eye.X + dx * distance, eye.Y + dy * distance, eye.Z + dz * distance);
        double x = hit.X - plane.Origin.X, y = hit.Y - plane.Origin.Y, z = hit.Z - plane.Origin.Z;
        u = (x * plane.U.X + y * plane.U.Y + z * plane.U.Z) / Width(s);
        v = (x * plane.V.X + y * plane.V.Y + z * plane.V.Z) / Height(s);
        return u >= 0 && u <= 1 && v >= 0 && v <= 1;
    }
}
