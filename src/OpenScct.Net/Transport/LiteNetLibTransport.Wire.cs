using System;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using LiteNetLib;
using LiteNetLib.Layers;

namespace OpenScct.Net;

/// <summary>A simulated network under a transport's socket (tests: routers of every kind on one PC).</summary>
internal interface ITestWire
{
    void Send(IPEndPoint to, ReadOnlySpan<byte> packet);

    /// <summary>Turns what the socket received into the packet and its sender; false drops it.</summary>
    bool Receive(ref IPEndPoint from, ref byte[] data, ref int length);
}

/// <summary>Our packets on LiteNetLib's socket: they are read before the library looks at them and sent past it.</summary>
public sealed partial class LiteNetLibTransport
{
    /// <summary>First byte of LiteNetLib's unconnected messages, which relay frames travel in.</summary>
    private const byte UnconnectedMessage = 9;

    private readonly ITestWire? _wire;

    // The library sends to an IPEndPoint only, which makes garbage for every packet.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_udpSocketv4")]
    private static extern ref Socket? SocketV4(LiteNetManager manager);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_udpSocketv6")]
    private static extern ref Socket? SocketV6(LiteNetManager manager);

    private sealed class SocketLayer(LiteNetLibTransport owner) : PacketLayerBase(0)
    {
        public override void ProcessInboundPacket(ref IPEndPoint endPoint, ref byte[] data, ref int length)
        {
            if (owner._wire is { } wire && !wire.Receive(ref endPoint, ref data, ref length))
            {
                Take(data, ref length);
                return;
            }

            if (length > 0 && owner.Arrived(endPoint, data.AsSpan(0, length)))
            {
                Take(data, ref length);
            }
        }

        /// <summary>Leaves an empty unconnected message: the library recycles that one, and would leak a packet of length 0.</summary>
        private static void Take(byte[] data, ref int length)
        {
            data[0] = UnconnectedMessage;
            length = 1;
        }

        public override void ProcessOutBoundPacket(ref IPEndPoint endPoint, ref byte[] data, ref int offset, ref int length)
        {
            if (owner._wire is { } wire && length > 0)
            {
                wire.Send(endPoint, data.AsSpan(offset, length));
                length = 0;
            }
        }
    }

    /// <summary>A packet from the socket's thread; true when it was ours.</summary>
    private bool Arrived(IPEndPoint from, ReadOnlySpan<byte> packet)
    {
        bool relayed = packet[0] == UnconnectedMessage && packet.Length > 2 && RelayFrames.IsRelayFrame(packet[1..]);
        if (!relayed && !SecureLinks.IsOurs(packet[0]))
        {
            return false;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return true;
            }

            if (relayed)
            {
                ReceivedRelayFrame(from, packet[1..]);
            }
            else
            {
                _links.Receive(new PathKey(PathKind.Udp, from), packet, NowMicros);
            }
        }

        return true;
    }

    private void ReceivedRelayFrame(IPEndPoint from, ReadOnlySpan<byte> frame)
    {
        RelayFramesReceived++;
        byte type = RelayFrames.TypeOf(frame);
        if (type == RelayFrames.ToClient)
        {
            ReadOnlySpan<byte> packet = frame[2..];
            if (packet.Length > 0 && SecureLinks.IsOurs(packet[0]) && _links.Named(packet) is { IsServer: false } link && RelayPathOf(link, from) is { } path)
            {
                _links.Receive(path.Key, packet, NowMicros);
            }

            return;
        }

        if (type == RelayFrames.Error)
        {
            if (RelayFrames.TryReadError(frame, out RelayFrames.ErrorCode code, out string text))
            {
                ReceivedRelayError(from, code, text);
            }

            return;
        }

        if (!_relays.ContainsKey(from))
        {
            return;
        }

        if (type == RelayFrames.HostHelloAck)
        {
            RelayAcknowledged = true;
            return;
        }

        if ((type != RelayFrames.HostData && type != RelayFrames.NewSession) || !RelayFrames.TryReadSession(frame, out uint session))
        {
            return;
        }

        ReadOnlySpan<byte> payload = frame[RelayFrames.HostHeaderBytes..];
        if (type == RelayFrames.NewSession)
        {
            if (_relayedFrom.Count >= MaxRelayNames)
            {
                _relayedFrom.Clear();
            }

            _relayedFrom[new SessionKey(new IPEndPoint(from.Address, from.Port), session)] = "relay " + System.Text.Encoding.UTF8.GetString(payload);
        }
        else if (payload.Length > 0 && SecureLinks.IsOurs(payload[0]))
        {
            _links.Receive(new PathKey(PathKind.RelayHost, from, Session: session), payload, NowMicros);
        }
        else
        {
            ReceivedLegacyRelayed(from, session, payload);
        }
    }

    /// <summary>Names of relay sessions kept (each lasts as long as its session; names only show in lists).</summary>
    private const int MaxRelayNames = 1024;

    private static NetPath? RelayPathOf(SecureLink link, IPEndPoint relay)
    {
        foreach (NetPath path in link.Paths)
        {
            if (path.Key.Kind == PathKind.RelayClient && path.Key.EndPoint.Equals(relay))
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>A relay refused a client's frame. It matters to a connection that is being made, or that runs over the relay.</summary>
    private void ReceivedRelayError(IPEndPoint relay, RelayFrames.ErrorCode code, string text)
    {
        foreach (SecureLink link in _links.Links)
        {
            if (link.IsServer || RelayPathOf(link, relay) is not { } path || (link.Established && link.Active != path))
            {
                continue;
            }

            LastRelayError = text;
            LastRelayErrorCode = code;

            // The host may be about to register again, and a rate lasts a second; the other errors last.
            if (!link.Established && code is not (RelayFrames.ErrorCode.HostNotRegistered or RelayFrames.ErrorCode.RateLimited))
            {
                path.Failure = text;
            }
        }
    }

    // ---- sending (under the lock) ---------------------------------------------------------------------------------

    void ILinkOwner.Send(NetPath path, ReadOnlySpan<byte> packet)
    {
        switch (path.Key.Kind)
        {
            case PathKind.Udp:
                SendRaw(path.Address, path.Key.EndPoint, packet);
                break;
            case PathKind.RelayClient:
                SendRelayFrame(RelayFrames.WriteTokenHeader(_frame.AsSpan(1), RelayFrames.ClientData, path.Key.Token), path.Address, packet);
                break;
            default:
                SendRelayFrame(RelayFrames.WriteSessionHeader(_frame.AsSpan(1), RelayFrames.HostData, path.Key.Session), path.Address, packet);
                break;
        }
    }

    void ILinkOwner.Deliver(SecureLink link, ReadOnlySpan<byte> datagram) => Enqueue(datagram, link.Id);

    /// <summary>Sends the relay frame whose header is in <see cref="_frame"/>.</summary>
    private void SendRelayFrame(int header, SocketAddress relay, ReadOnlySpan<byte> payload)
    {
        _frame[0] = UnconnectedMessage;
        payload.CopyTo(_frame.AsSpan(1 + header));
        RelayFramesSent++;
        SendRaw(relay, null, _frame.AsSpan(0, 1 + header + payload.Length));
    }

    private static readonly IPEndPoint s_anyV4 = new(IPAddress.Any, 0);
    private static readonly IPEndPoint s_anyV6 = new(IPAddress.IPv6Any, 0);

    private void SendRaw(SocketAddress to, IPEndPoint? endPoint, ReadOnlySpan<byte> packet)
    {
        if (_wire is { } wire)
        {
            wire.Send(endPoint ?? (IPEndPoint)(to.Family == AddressFamily.InterNetwork ? s_anyV4 : s_anyV6).Create(to), packet);
            return;
        }

        try
        {
            (to.Family == AddressFamily.InterNetwork ? SocketV4(_manager) : SocketV6(_manager))?.SendTo(packet, SocketFlags.None, to);
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            // No route to this address, a full buffer, or the socket is closing: the packet is lost, as packets may be.
        }
    }
}
