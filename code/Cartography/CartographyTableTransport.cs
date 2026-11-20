using System;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Server;

namespace Gearwright.Cartography;

/// <summary>Addresses every packet to one loaded controller without changing prototype wire contracts.</summary>
[ProtoContract]
public sealed class CartographyTablePacket
{
    [ProtoMember(1)] public int X;
    [ProtoMember(2)] public int Y;
    [ProtoMember(3)] public int Z;
    [ProtoMember(4)] public MapPrototypeRequest? Request;
    [ProtoMember(5)] public MapPrototypeSnapshot? Snapshot;
    [ProtoMember(6)] public MapPrototypePixels? Pixels;
    [ProtoMember(7)] public MapMarkerRequest? MarkerRequest;
    [ProtoMember(8)] public MapMarkerSnapshot? Markers;
    [ProtoMember(9)] public CartographyTableWork? Work;

    internal bool Valid => Math.Abs((long)X) <= 64000000 && Y >= 0 && Y <= 65535 &&
        Math.Abs((long)Z) <= 64000000 &&
        (Request != null ? 1 : 0) + (Snapshot != null ? 1 : 0) + (Pixels != null ? 1 : 0) +
        (MarkerRequest != null ? 1 : 0) + (Markers != null ? 1 : 0) + (Work != null ? 1 : 0) == 1;

    internal static CartographyTablePacket Wrap<T>(int x, int y, int z, T message)
    {
        var packet = new CartographyTablePacket { X = x, Y = y, Z = z };
        switch (message)
        {
            case MapPrototypeRequest value: packet.Request = value; break;
            case MapPrototypeSnapshot value: packet.Snapshot = value; break;
            case MapPrototypePixels value: packet.Pixels = value; break;
            case MapMarkerRequest value: packet.MarkerRequest = value; break;
            case MapMarkerSnapshot value: packet.Markers = value; break;
            case CartographyTableWork value: packet.Work = value; break;
            default: throw new NotSupportedException("Unsupported cartography table packet.");
        }
        return packet;
    }
}

[ProtoContract]
public sealed class CartographyTableWork
{
    internal const int LegacyDurationMs = 4000;
    [ProtoMember(1)] public string Session = "";
    [ProtoMember(2)] public long Sequence;
    // 1 = register, 2 = copy, 3 = release. These are visual events after committed operations.
    [ProtoMember(3)] public int Operation;
    [ProtoMember(4)] public int AgeMs;
    [ProtoMember(5)] public int RigVersion;
    [ProtoMember(6)] public double U;
    [ProtoMember(7)] public double V;
    [ProtoMember(8)] public long ViewRevision;
    [ProtoMember(9)] public double CenterX;
    [ProtoMember(10)] public double CenterZ;
    [ProtoMember(11)] public double Scale;
    [ProtoMember(12)] public bool Retracting;
    [ProtoMember(13)] public double ReverseFromFrame;
    [ProtoMember(14)] public string MarkerId = "";
    internal int DurationMs => RigVersion == 0 ? LegacyDurationMs : Retracting ?
        (int)Math.Ceiling(ReverseFromFrame * 1000 / CartographyTablePlan.Fps) : new CartographyTablePlan(U, V).DurationMs;
    internal bool Valid => Guid.TryParseExact(Session, "N", out _) && Sequence > 0 &&
        Operation >= 1 && Operation <= 3 && AgeMs >= 0 && (RigVersion == 0 ? AgeMs <= LegacyDurationMs :
        RigVersion == 1 && double.IsFinite(U) && double.IsFinite(V) && U >= 0 && U <= 1 && V >= 0 && V <= 1 &&
        double.IsFinite(CenterX) && double.IsFinite(CenterZ) && double.IsFinite(Scale) && Scale > 0 &&
        ViewRevision >= 0 && double.IsFinite(ReverseFromFrame) && ReverseFromFrame >= 0 &&
        ReverseFromFrame <= new CartographyTablePlan(U, V).Frames && MarkerId != null && MarkerId.Length <= 128 && AgeMs <= DurationMs);
    internal CartographyTableWork Copy() => (CartographyTableWork)MemberwiseClone();
}

internal sealed class CartographyTableServerTransport : IServerNetworkChannel
{
    private readonly IServerNetworkChannel channel;
    private readonly int x, y, z;
    internal CartographyTableServerTransport(IServerNetworkChannel channel, int x, int y, int z)
    { this.channel = channel; this.x = x; this.y = y; this.z = z; }
    public string ChannelName => channel.ChannelName;
    public void SendPacket<T>(T message, params IServerPlayer[] players) =>
        channel.SendPacket(CartographyTablePacket.Wrap(x, y, z, message), players);
    public void BroadcastPacket<T>(T message, params IServerPlayer[] exceptPlayers) =>
        channel.BroadcastPacket(CartographyTablePacket.Wrap(x, y, z, message), exceptPlayers);
    public void SendPacket<T>(T message, byte[] data, params IServerPlayer[] players) =>
        throw new NotSupportedException("Table packets must be serialized with their controller address.");
    public IServerNetworkChannel RegisterMessageType(Type type) => throw new NotSupportedException();
    public IServerNetworkChannel RegisterMessageType<T>() => throw new NotSupportedException();
    public IServerNetworkChannel SetMessageHandler<T>(NetworkClientMessageHandler<T> handler) => throw new NotSupportedException();
    INetworkChannel INetworkChannel.RegisterMessageType(Type type) => RegisterMessageType(type);
    INetworkChannel INetworkChannel.RegisterMessageType<T>() => RegisterMessageType<T>();
}

internal sealed class CartographyTableClientTransport : IClientNetworkChannel
{
    private readonly IClientNetworkChannel channel;
    private readonly int x, y, z;
    internal CartographyTableClientTransport(IClientNetworkChannel channel, int x, int y, int z)
    { this.channel = channel; this.x = x; this.y = y; this.z = z; }
    public string ChannelName => channel.ChannelName;
    public bool Connected => channel.Connected;
    public void SendPacket<T>(T message) => channel.SendPacket(CartographyTablePacket.Wrap(x, y, z, message));
    public IClientNetworkChannel RegisterMessageType(Type type) => throw new NotSupportedException();
    public IClientNetworkChannel RegisterMessageType<T>() => throw new NotSupportedException();
    public IClientNetworkChannel SetMessageHandler<T>(NetworkServerMessageHandler<T> handler) => throw new NotSupportedException();
    INetworkChannel INetworkChannel.RegisterMessageType(Type type) => RegisterMessageType(type);
    INetworkChannel INetworkChannel.RegisterMessageType<T>() => RegisterMessageType<T>();
}
