using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using OpenScct.Net;

namespace OpenScct.Integration.Tests.Online;

/// <summary>What a router does with the UDP port of a socket behind it.</summary>
public enum NatKind
{
    /// <summary>No router in the way: a public address or a forwarded port.</summary>
    None,

    /// <summary>One outside port, open to everyone (a full cone).</summary>
    Open,

    /// <summary>One outside port, open to the addresses and ports the socket sent to: most home routers.</summary>
    Restricted,

    /// <summary>A new outside port for every destination, open to that one only: mobile and carrier-grade NAT.</summary>
    Symmetric,
}

/// <summary>
/// A router in front of one transport, on localhost: each outside port is a real socket on 127.0.0.1, so the master and
/// everyone else see the router's ports, and what does not come through the router never reaches the transport.
/// </summary>
internal sealed class NatBox : ITestWire, IDisposable
{
    private readonly NatKind _kind;
    private readonly int _delayMs;
    private readonly double _loss;
    private readonly Random _random;
    private readonly object _gate = new();
    private readonly UdpClient _inside = Open();
    private readonly Dictionary<IPEndPoint, Mapping> _mappings = new();
    private readonly PriorityQueue<(UdpClient By, IPEndPoint To, byte[] Data), (long, long)> _queue = new();
    private readonly Thread _deliver;
    private static readonly IPEndPoint s_any = new(IPAddress.Any, 1);
    private long _order;
    private volatile bool _stop;

    private sealed record Mapping(UdpClient Socket, HashSet<IPEndPoint> Allowed);

    public NatBox(NatKind kind, int delayMs, double loss = 0, int seed = 1)
    {
        _kind = kind;
        _delayMs = delayMs;
        _loss = loss;
        _random = new Random(seed);
        _deliver = new Thread(Deliver) { IsBackground = true };
        _deliver.Start();
    }

    /// <summary>The port of the transport behind the router.</summary>
    public int InsidePort { get; set; }

    /// <summary>The line is down: nothing gets in or out.</summary>
    public bool Cut { get; set; }

    /// <summary>The router forgets its ports and gives new ones, as after a restart or a change of network.</summary>
    public void Rebind()
    {
        lock (_gate)
        {
            foreach (Mapping m in _mappings.Values)
            {
                m.Socket.Dispose();
            }

            _mappings.Clear();
        }
    }

    private static UdpClient Open()
    {
        var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        socket.Client.ReceiveBufferSize = 1 << 20;
        if (OperatingSystem.IsWindows())
        {
            socket.Client.IOControl(unchecked((int)0x9800000C), [0], null);
        }

        return socket;
    }

    void ITestWire.Send(IPEndPoint to, ReadOnlySpan<byte> packet)
    {
        if (!IPAddress.IsLoopback(to.Address) || to.AddressFamily != AddressFamily.InterNetwork)
        {
            return;
        }

        var target = new IPEndPoint(to.Address, to.Port);
        lock (_gate)
        {
            if (_stop)
            {
                return;
            }

            IPEndPoint key = _kind == NatKind.Symmetric ? target : s_any;
            if (!_mappings.TryGetValue(key, out Mapping? mapping))
            {
                mapping = _mappings[key] = new Mapping(Open(), []);
                Mapping made = mapping;
                new Thread(() => FromOutside(made)) { IsBackground = true }.Start();
            }

            mapping.Allowed.Add(target);
            Post(mapping.Socket, target, packet.ToArray());
        }
    }

    private void FromOutside(Mapping mapping)
    {
        try
        {
            while (!_stop)
            {
                IPEndPoint from = new(IPAddress.Any, 0);
                byte[] data = mapping.Socket.Receive(ref from!);
                lock (_gate)
                {
                    if (_kind != NatKind.Open && !mapping.Allowed.Contains(from))
                    {
                        continue;
                    }

                    var wrapped = new byte[2 + data.Length];
                    BitConverter.TryWriteBytes(wrapped, (ushort)from.Port);
                    data.CopyTo(wrapped, 2);
                    Post(_inside, new IPEndPoint(IPAddress.Loopback, InsidePort), wrapped);
                }
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            // The router forgot this port.
        }
    }

    bool ITestWire.Receive(ref IPEndPoint from, ref byte[] data, ref int length)
    {
        if (from.Port != ((IPEndPoint)_inside.Client.LocalEndPoint!).Port || length < 3)
        {
            return false;
        }

        from = new IPEndPoint(IPAddress.Loopback, BitConverter.ToUInt16(data));
        length -= 2;
        Array.Copy(data, 2, data, 0, length);
        return true;
    }

    private void Post(UdpClient by, IPEndPoint to, byte[] data)
    {
        if (!Cut && _random.NextDouble() >= _loss)
        {
            _queue.Enqueue((by, to, data), (Environment.TickCount64 + _delayMs, _order++));
        }
    }

    private void Deliver()
    {
        while (!_stop)
        {
            lock (_gate)
            {
                while (_queue.TryPeek(out var item, out (long At, long) due) && due.At <= Environment.TickCount64)
                {
                    _queue.Dequeue();
                    try
                    {
                        item.By.Send(item.Data, item.Data.Length, item.To);
                    }
                    catch (Exception e) when (e is SocketException or ObjectDisposedException)
                    {
                        // Sent through a port the router forgot.
                    }
                }
            }

            Thread.Sleep(1);
        }
    }

    public void Dispose()
    {
        _stop = true;
        Rebind();
        _inside.Dispose();
    }
}
