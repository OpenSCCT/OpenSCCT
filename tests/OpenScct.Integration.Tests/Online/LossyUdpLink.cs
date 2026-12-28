using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace OpenScct.Integration.Tests.Online;

/// <summary>
/// A poor line in front of a real UDP server on localhost: it forwards both ways with a delay, jitter (which also
/// reorders) and loss. Every client gets a socket of its own towards the server, all on one address, as behind one router.
/// </summary>
internal sealed class LossyUdpLink : IDisposable
{
    private readonly UdpClient _front = Open();
    private readonly IPEndPoint _server;
    private readonly int _delayMs;
    private readonly int _jitterMs;
    private readonly double _loss;
    private readonly Random _random;
    private readonly object _gate = new();
    private readonly PriorityQueue<(UdpClient By, IPEndPoint To, byte[] Data), long> _queue = new();
    private readonly ConcurrentDictionary<IPEndPoint, UdpClient> _clients = new();
    private readonly List<Thread> _threads = new();
    private volatile bool _stop;

    public LossyUdpLink(int serverPort, int roundTripMs, int jitterMs, double loss, int seed)
    {
        _server = new IPEndPoint(IPAddress.Loopback, serverPort);
        _delayMs = roundTripMs / 2;
        _jitterMs = jitterMs;
        _loss = loss;
        _random = new Random(seed);
        Start(FromClients);
        Start(Deliver);
    }

    public string Address => "127.0.0.1:" + OnlineRig.Port(((IPEndPoint)_front.Client.LocalEndPoint!).Port);

    private static UdpClient Open()
    {
        var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        socket.Client.ReceiveBufferSize = 1 << 20;

        // Windows reports a closed port at the other end as an error of this socket (SIO_UDP_CONNRESET).
        if (OperatingSystem.IsWindows())
        {
            socket.Client.IOControl(unchecked((int)0x9800000C), [0], null);
        }

        return socket;
    }

    private void Start(Action run)
    {
        var thread = new Thread(() =>
        {
            try
            {
                run();
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException && _stop)
            {
                // The link was closed.
            }
        }) { IsBackground = true };
        lock (_threads)
        {
            _threads.Add(thread);
        }

        thread.Start();
    }

    private void FromClients()
    {
        while (!_stop)
        {
            IPEndPoint from = new(IPAddress.Any, 0);
            byte[] data = _front.Receive(ref from!);
            if (!_clients.TryGetValue(from, out UdpClient? own))
            {
                own = _clients[from] = Open();
                UdpClient socket = own;
                Start(() =>
                {
                    while (!_stop)
                    {
                        IPEndPoint server = new(IPAddress.Any, 0);
                        Post(_front, from, socket.Receive(ref server!));
                    }
                });
            }

            Post(own, _server, data);
        }
    }

    private void Post(UdpClient by, IPEndPoint to, byte[] data)
    {
        lock (_gate)
        {
            if (_random.NextDouble() < _loss)
            {
                return;
            }

            int delay = _delayMs + (_jitterMs > 0 ? _random.Next(-_jitterMs, _jitterMs + 1) : 0);
            _queue.Enqueue((by, to, data), Environment.TickCount64 + Math.Max(0, delay));
        }
    }

    private void Deliver()
    {
        while (!_stop)
        {
            bool sent = false;
            lock (_gate)
            {
                while (_queue.TryPeek(out var item, out long due) && due <= Environment.TickCount64)
                {
                    _queue.Dequeue();
                    item.By.Send(item.Data, item.Data.Length, item.To);
                    sent = true;
                }
            }

            if (!sent)
            {
                Thread.Sleep(1);
            }
        }
    }

    public void Dispose()
    {
        _stop = true;
        _front.Dispose();
        foreach (UdpClient c in _clients.Values)
        {
            c.Dispose();
        }
    }
}
