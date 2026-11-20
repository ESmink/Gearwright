using System;
using System.Linq;
using ProtoBuf;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Gearwright.Cartography;

[ProtoContract]
public sealed class MapMarkerInfo
{
    [ProtoMember(1)] public string Id = "";
    [ProtoMember(2)] public string Title = "";
    [ProtoMember(3)] public string Text = "";
    [ProtoMember(4)] public double X;
    [ProtoMember(5)] public double Y;
    [ProtoMember(6)] public double Z;
    [ProtoMember(7)] public int Color;
    [ProtoMember(8)] public string Icon = "circle";
    [ProtoMember(9)] public bool Pinned;
    [ProtoMember(10)] public bool ShowInWorld;
    [ProtoMember(11)] public string TableId = "";
    [ProtoMember(12)] public bool OnPersonalMap;
    internal bool FromWorldspike;

    internal bool Valid => Guid.TryParse(Id, out _) && Title != null && Title.Length > 0 && Title.Length <= 128 &&
        Text != null && Text.Length <= 2048 && Icon != null && Icon.Length > 0 && Icon.Length <= 64 &&
        Icon.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_') &&
        double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z) &&
        X >= 0 && X <= 64000000 && Y >= 0 && Y <= 65535 && Z >= 0 && Z <= 64000000 &&
        TableId != null && (TableId == "" || Guid.TryParse(TableId, out _));
    internal MapMarkerInfo Copy() => (MapMarkerInfo)MemberwiseClone();
    internal static MapMarkerInfo From(Waypoint waypoint) => new() {
        Id = waypoint.Guid ?? "", Title = waypoint.Title ?? "", Text = waypoint.Text ?? "",
        X = waypoint.Position?.X ?? double.NaN, Y = waypoint.Position?.Y ?? double.NaN, Z = waypoint.Position?.Z ?? double.NaN,
        Color = waypoint.Color, Icon = waypoint.Icon ?? "circle", Pinned = waypoint.Pinned, ShowInWorld = waypoint.ShowInWorld,
    };
    internal Waypoint PersonalCopy(string owner, string guid) => new() {
        Guid = guid, Position = new Vec3d(X, Y, Z), Title = Title, Text = Text, Color = Color,
        Icon = Icon, Pinned = Pinned, ShowInWorld = ShowInWorld, OwningPlayerUid = owner, OwningPlayerGroupId = -1,
    };
}

[ProtoContract]
public sealed class MapMarkerRequest
{
    [ProtoMember(1)] public int Protocol = 1;
    [ProtoMember(2)] public string Session = "";
    [ProtoMember(3)] public long Revision;
    [ProtoMember(4)] public long Serial;
    // 0 = refresh, 1 = share an owned native waypoint, 2 = remove from table, 3 = copy to personal map.
    [ProtoMember(5)] public int Operation;
    [ProtoMember(6)] public string Id = "";
    [ProtoMember(7)] public bool Personal;
    internal bool Valid => Protocol == 1 && Guid.TryParseExact(Session, "N", out _) && Revision >= 0 && Serial > 0 &&
        Operation >= 0 && Operation <= 3 && Id != null && Id.Length <= 128 && (Operation == 0 || Guid.TryParse(Id, out _));
}

[ProtoContract]
public sealed class MapMarkerSnapshot
{
    [ProtoMember(1)] public int Protocol = 1;
    [ProtoMember(2)] public string Session = "";
    [ProtoMember(3)] public long Revision;
    [ProtoMember(4)] public long Ack;
    [ProtoMember(5)] public string Status = "";
    [ProtoMember(6)] public bool Personal;
    [ProtoMember(7)] public bool CanWrite;
    [ProtoMember(8)] public MapMarkerInfo[] Table = Array.Empty<MapMarkerInfo>();
    [ProtoMember(9)] public MapMarkerInfo[] Own = Array.Empty<MapMarkerInfo>();
    internal bool Valid => Protocol == 1 && Guid.TryParseExact(Session, "N", out _) && Revision >= 0 &&
        Status != null && Status.Length <= 64 && Table != null && Table.Length <= MapMarkerStore.Capacity &&
        Own != null && Own.Length <= 2048 && Table.All(m => m != null && m.Valid) && Own.All(m => m != null && m.Valid);
}
