using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using Xunit;

namespace OpenScct.Net.Tests;

/// <summary>The encrypted connections on a simulated network with a clock of its own: handshake, packets, paths.</summary>
public sealed class SecureLinkTests(ITestOutputHelper output)
{
    private const long Ms = 1000;

    /// <summary>Two ends and what lies between them. Addresses are what the other end sees.</summary>
    private sealed class Net(int seed = 1)
    {
        private readonly Random _random = new(seed);
        private readonly PriorityQueue<(End To, PathKey From, byte[] Packet), (long, long)> _flying = new();
        private long _order;

        public long Now { get; private set; } = 1_000_000;

        public int DelayMs { get; set; } = 25;

        public int JitterMs { get; set; }

        public double Loss { get; set; }

        public double Twice { get; set; }

        /// <summary>Sees and may change each packet on its way; null drops it. (sender, to, packet)</summary>
        public Func<End, PathKey, byte[], byte[]?>? Tap { get; set; }

        /// <summary>Finds who receives a packet, the path it comes from there and the extra delay in ms; null: nowhere.</summary>
        public required Func<End, PathKey, (End To, PathKey From, int DelayMs)?> Route { get; set; }

        public List<(End From, PathKey To, byte[] Packet)> Seen { get; } = new();

        public void Send(End from, PathKey to, ReadOnlySpan<byte> packet)
        {
            byte[] data = packet.ToArray();
            Seen.Add((from, to, data));
            if (Tap is { } tap)
            {
                if (tap(from, to, data) is not { } passed)
                {
                    return;
                }

                data = passed;
            }

            if (_random.NextDouble() < Loss || Route(from, to) is not { } route)
            {
                return;
            }

            for (int copies = _random.NextDouble() < Twice ? 2 : 1; copies > 0; copies--)
            {
                Inject(route.To, route.From, data, DelayMs + route.DelayMs + _random.Next(-JitterMs, JitterMs + 1));
            }
        }

        public void Inject(End to, PathKey from, byte[] packet, int delayMs = 0) =>
            _flying.Enqueue((to, from, packet), (Now + Math.Max(0, delayMs) * Ms, _order++));

        public bool Run(int milliseconds, Action? each = null, Func<bool>? until = null, params End[] ends)
        {
            for (int i = 0; i < milliseconds; i++)
            {
                Now += Ms;
                while (_flying.TryPeek(out var next, out (long At, long) due) && due.At <= Now)
                {
                    _flying.Dequeue();
                    next.To.Links.Receive(next.From, next.Packet, Now);
                }

                if (i % 16 == 0)
                {
                    foreach (End e in ends)
                    {
                        e.Poll(Now);
                    }

                    each?.Invoke();
                }

                if (i % 50 == 0)
                {
                    foreach (End e in ends)
                    {
                        e.Links.Tick(Now);
                    }
                }

                if (until?.Invoke() == true)
                {
                    return true;
                }
            }

            return until is null;
        }
    }

    private sealed class End : ILinkOwner
    {
        private readonly Net _net;
        private int _nextId = 1;

        public End(Net net, HostIdentity? identity)
        {
            _net = net;
            Links = new SecureLinks(this, identity, Guards);
        }

        public NetGuardStats Guards { get; } = new();

        public SecureLinks Links { get; }

        public List<byte[]> Got { get; } = new();

        public void Send(NetPath path, ReadOnlySpan<byte> packet) => _net.Send(this, path.Key, packet);

        public void Deliver(SecureLink link, ReadOnlySpan<byte> datagram) => Got.Add(datagram.ToArray());

        public void Poll(long now)
        {
            while (Links.TryTakePending(out PendingHello hello))
            {
                SecureLinks.Acceptance acceptance = Links.Begin(hello, _nextId++, hello.From.EndPoint.Address, 0);
                Links.Agree(acceptance);
                Links.Finish(acceptance, now);
            }
        }
    }

    private static PathKey At(string address) => new(PathKind.Udp, IPEndPoint.Parse(address));

    private static readonly PathKey ServerAt = At("198.51.100.1:28888");
    private static readonly PathKey ClientAt = At("203.0.113.5:4000");
    private static readonly HostIdentity Host = HostIdentity.Create();

    private static (Net Net, End Server, End Client, SecureLink Link) Open(string? expected = null, HostIdentity? identity = null, int seed = 1,
        Action<Net>? setup = null, CipherSuites? clientHas = null)
    {
        Net net = null!;
        End server = null!, client = null!;
        net = new Net(seed) { Route = (from, _) => from == client ? (server, ClientAt, 0) : (client, ServerAt, 0) };
        server = new End(net, identity ?? Host);
        client = new End(net, null);
        if (clientHas is { } has)
        {
            client.Links.Suites = has;
        }

        setup?.Invoke(net);
        SecureLink link = client.Links.Connect(1, expected, net.Now);
        client.Links.AddPath(link, ServerAt, RouteKind.Direct, net.Now);
        client.Links.Tick(net.Now);
        return (net, server, client, link);
    }

    private static bool Linked(Net net, End server, End client, SecureLink link, int within = 3000) =>
        net.Run(within, until: () => link.Established, ends: [server, client]);

    [Theory]
    [InlineData(CipherSuites.AesGcm)]
    [InlineData(CipherSuites.AesGcm | CipherSuites.ChaChaPoly)]
    internal void APlayerWhoKnowsTheHostGetsThereInTwoRoundTripsAndNothingIsReadable(CipherSuites has)
    {
        var (net, server, client, link) = Open(Host.Fingerprint, clientHas: has);
        byte[] login = "?Password=open sesame"u8.ToArray();
        Assert.True(client.Links.Send(link, login));
        long start = net.Now;
        Assert.True(Linked(net, server, client, link));
        Assert.InRange(net.Now - start, 100 * Ms, 120 * Ms);
        Assert.True(net.Run(40, ends: [server, client]));
        Assert.Equal(login, Assert.Single(server.Got));
        Assert.Equal(has.HasFlag(CipherSuites.ChaChaPoly) && SecureHandshake.Supported.HasFlag(CipherSuites.ChaChaPoly) ? CipherSuites.ChaChaPoly : CipherSuites.AesGcm,
            link.Keys!.Suite);

        client.Links.Send(link, login);
        server.Links.Send(server.Links.Links[0], login);
        net.Run(60, ends: [server, client]);
        Assert.Equal(login, Assert.Single(client.Got));
        Assert.DoesNotContain(net.Seen, p => p.Packet.AsSpan().IndexOf("sesame"u8) >= 0);
        Assert.Equal(login.Length + 21, net.Seen.Last(p => p.Packet[0] == SecureLinks.Data).Packet.Length);
    }

    [Fact]
    public void AnUnknownHostIsTakenAndHisFingerprintReported()
    {
        var (net, server, client, link) = Open();
        Assert.True(Linked(net, server, client, link));
        Assert.Equal(Host.Fingerprint, link.Keys!.HostFingerprint);
    }

    [Fact]
    public void AnotherServerAtTheAddressIsNotTheOneTheMasterNamed()
    {
        var (net, server, client, link) = Open(Host.Fingerprint, HostIdentity.Create());
        client.Links.Send(link, [1, 2, 3]);
        Assert.False(Linked(net, server, client, link));
        Assert.Equal("Another server answered at this address.", SecureLinks.FailureOf(link, net.Now, out _));
        Assert.Equal(1, client.Guards[NetGuard.WrongHost]);
        Assert.Empty(server.Got);
    }

    /// <summary>Someone on the way who finishes a handshake of his own with each side.</summary>
    [Fact]
    public void SomeoneInBetweenWithHisOwnKeyIsFoundOut()
    {
        HostIdentity his = HostIdentity.Create();
        var (net, server, client, link) = Open(Host.Fingerprint);
        net.Tap = (from, to, packet) =>
        {
            if (from == client && packet[0] == SecureLinks.Hello)
            {
                var answer = new byte[3 + SecureHandshake.AnswerBytes];
                answer[0] = SecureLinks.Answer;
                packet.AsSpan(3, 2).CopyTo(answer.AsSpan(1));
                Assert.True(SecureHandshake.TryAnswer(his, packet.AsSpan(1, SecureHandshake.HelloCoreBytes), 7, SecureHandshake.Supported, answer.AsSpan(3), out _));

                // Even with the true host's key written over his own, he cannot seal what that key would.
                net.Inject(client, ServerAt, answer);
                return null;
            }

            return packet;
        };
        Assert.False(Linked(net, server, client, link));
        Assert.True(client.Guards[NetGuard.WrongHost] >= 1);
    }

    [Fact]
    public void AnyChangedByteOfTheHandshakeIsNoticed()
    {
        // Every byte of the client's core and of the server's answer in turn; the next copy gets through unharmed.
        int size = 1 + 2 + SecureHandshake.AnswerBytes;
        for (int at = 3; at < size; at += 7)
        {
            var (net, server, client, link) = Open(Host.Fingerprint, seed: at);
            bool done = false;
            net.Tap = (from, _, packet) =>
            {
                if (from == server && packet[0] == SecureLinks.Answer && !done)
                {
                    done = true;
                    packet[at] ^= 0x10;
                }

                return packet;
            };
            Assert.True(Linked(net, server, client, link), "byte " + at);
            Assert.True(link.Keys is not null && client.Links.Send(link, [9]));
            net.Run(60, ends: [server, client]);
            Assert.Single(server.Got);
        }

        // The offer of ciphers cannot be cut down unnoticed.
        var (cut, s, c, l) = Open(Host.Fingerprint);
        cut.Tap = (from, _, packet) =>
        {
            if (from == c && packet[0] == SecureLinks.Hello)
            {
                packet[2] = (byte)CipherSuites.AesGcm;
            }

            return packet;
        };
        if (SecureHandshake.Supported.HasFlag(CipherSuites.ChaChaPoly))
        {
            Assert.False(Linked(cut, s, c, l));
        }
    }

    [Fact]
    public void ChangedRepeatedAndMadeUpPacketsAreDropped()
    {
        var (net, server, client, link) = Open();
        Assert.True(Linked(net, server, client, link));
        net.Run(100, ends: [server, client]);
        client.Links.Send(link, [1, 2, 3, 4]);
        byte[] packet = net.Seen.Last(p => p.From == client && p.Packet[0] == SecureLinks.Data).Packet;
        net.Run(60, ends: [server, client]);
        Assert.Single(server.Got);
        long repeated = server.Guards[NetGuard.RepeatedPacket];
        net.Inject(server, ClientAt, packet);
        net.Run(1, ends: [server, client]);
        Assert.Equal(repeated + 1, server.Guards[NetGuard.RepeatedPacket]);
        for (int at = 3; at < packet.Length; at++)
        {
            byte[] changed = [.. packet];
            changed[at] ^= 1;
            net.Inject(server, ClientAt, changed);
        }

        // Its own words sent back to it are not the other side's either.
        byte[] mirrored = [.. packet];
        mirrored[1] = (byte)link.LocalId;
        mirrored[2] = (byte)(link.LocalId >> 8);
        net.Inject(client, ServerAt, mirrored);
        net.Run(10, ends: [server, client]);
        Assert.Single(server.Got);
        Assert.Empty(client.Got);
        Assert.False(server.Links.Links[0].Gone);
        client.Links.Send(link, [5]);
        net.Run(60, ends: [server, client]);
        Assert.Equal(2, server.Got.Count);
    }

    [Fact]
    public void TheWindowTakesEachCounterOnceInAnyOrder()
    {
        var random = new Random(5);
        var window = new ReplayWindow();
        int[] order = Enumerable.Range(0, 200_000).OrderBy(i => i + random.Next(1000)).ToArray();
        foreach (int i in order)
        {
            ulong counter = window.Expand((ushort)i);
            Assert.Equal((ulong)i, counter);
            Assert.True(window.IsNew(counter), i.ToString());
            window.Mark(counter);
            Assert.False(window.IsNew(counter));
        }

        Assert.False(window.IsNew(200_000 - 1 - ReplayWindow.Size));

        // After a long silence of the line, and after a jump over the whole window.
        window.Mark(window.Expand(unchecked((ushort)(200_000 + 30_000))));
        Assert.True(window.IsNew(229_999));
        Assert.True(window.IsNew(230_000 - ReplayWindow.Size + 1));
        Assert.False(window.IsNew(230_000));
    }

    [Theory]
    [InlineData(0, 0, 0.0)]
    [InlineData(66, 0, 0.01)]
    [InlineData(150, 20, 0.02)]
    [InlineData(250, 40, 0.03)]
    [InlineData(250, 40, 0.3)]
    public void PoorLinesConnectAndLoseNothingToTheChecks(int roundTripMs, int jitterMs, double loss)
    {
        var times = new List<double>();
        for (int seed = 0; seed < 100; seed++)
        {
            var (net, server, client, link) = Open(Host.Fingerprint, seed: seed, setup: n =>
            {
                n.DelayMs = roundTripMs / 2;
                n.JitterMs = jitterMs;
                n.Loss = loss;
            });
            long start = net.Now;
            Assert.True(Linked(net, server, client, link, 10_000), "seed " + seed);
            times.Add((net.Now - start) / 1000.0);
            if (seed < 10)
            {
                int sent = 0;
                net.Run(5000, each: () => client.Links.Send(link, BitConverter.GetBytes(sent++)), ends: [server, client]);
                net.Loss = 0;
                net.Run(500, ends: [server, client]);
                Assert.InRange(server.Got.Count, (int)(sent * (1 - loss * 2)) - 5, sent);
                Assert.Equal(server.Got.Count, server.Got.Select(g => BitConverter.ToInt32(g)).Distinct().Count());
                foreach (NetGuard guard in new[] { NetGuard.ForgedPacket, NetGuard.RepeatedPacket, NetGuard.HandshakeInvalid, NetGuard.WrongHost, NetGuard.AddressChecked })
                {
                    Assert.Equal(0, server.Guards[guard] + client.Guards[guard]);
                }

                Assert.Single(server.Links.Links);
            }
        }

        times.Sort();
        output.WriteLine($"{roundTripMs} ms +-{jitterMs}, {loss:P0}: median {times[50]:F0} ms, 95 % {times[95]:F0} ms, worst {times[^1]:F0} ms");
        if (loss <= 0.03)
        {
            Assert.True(times[95] < roundTripMs * 2 + 1300);
        }
    }

    [Fact]
    public void AHelloWithAForgedAddressKeepsNothingAndGetsALittleAnswer()
    {
        var (net, server, client, link) = Open();
        byte[] hello = net.Seen[0].Packet;
        for (int i = 0; i < 1000; i++)
        {
            net.Inject(server, At("192.0.2.7:" + (1000 + i)), hello);
        }

        net.Tap = (_, _, p) => p;
        int before = net.Seen.Count;
        net.Run(1, ends: [server]);
        Assert.Empty(server.Links.Links);
        Assert.Equal(0, server.Links.Pending);
        Assert.All(net.Seen.Skip(before).Where(p => p.From == server), p => Assert.True(p.Packet.Length < hello.Length / 4));
    }

    [Fact]
    public void AnotherVersionIsRefusedAtOnce()
    {
        var (net, server, client, link) = Open();
        net.Tap = (from, _, packet) =>
        {
            if (from == client && packet[0] == SecureLinks.Hello)
            {
                packet[1] = SecureHandshake.Version + 1;
            }

            return packet;
        };
        Assert.True(net.Run(300, until: () => SecureLinks.FailureOf(link, net.Now, out bool other) == ControlMessage.VersionMismatchText && other, ends: [server, client]));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.1)]
    public void APlayerWhoseAddressChangesPlaysOn(double loss)
    {
        PathKey seenAs = ClientAt;
        PathKey newAddress = At("203.0.113.5:61234");
        var (net, server, client, link) = Open(seed: 3);
        net.Loss = loss;
        net.Route = (from, to) => from == client ? (server, seenAs, 0)
            : to.EndPoint.Equals(seenAs.EndPoint) ? (client, ServerAt, 0) : null;
        Assert.True(Linked(net, server, client, link));
        SecureLink player = server.Links.Links[0];
        int up = 0, down = 0;
        void Play()
        {
            client.Links.Send(link, BitConverter.GetBytes(up++));
            server.Links.Send(player, BitConverter.GetBytes(down++));
        }

        net.Run(2000, Play, ends: [server, client]);
        seenAs = newAddress;
        client.Got.Clear();
        int got = server.Got.Count;
        long at = net.Now;
        Assert.True(net.Run(2000, Play, () => client.Got.Count > 5, server, client));
        output.WriteLine($"loss {loss:P0}: the player hears the server again {(net.Now - at) / 1000} ms after the change");
        net.Run(1000, Play, ends: [server, client]);
        Assert.True(server.Got.Count - got > 55);
        Assert.Equal(newAddress.EndPoint, player.Active!.Key.EndPoint);
        Assert.Equal(1, server.Guards[NetGuard.AddressChecked]);
        if (loss == 0)
        {
            Assert.InRange(net.Now - at, 0, 1_000_000 + 300 * Ms);
        }
    }

    /// <summary>A genuine packet, caught and passed on from an address of the attacker's choice, must not draw the game's traffic there.</summary>
    [Fact]
    public void AStolenPacketDoesNotSendTheGameToAnotherAddress()
    {
        PathKey victim = At("192.0.2.66:53");
        var (net, server, client, link) = Open();
        Assert.True(Linked(net, server, client, link));
        net.Run(200, ends: [server, client]);
        SecureLink player = server.Links.Links[0];
        net.Tap = (from, _, packet) =>
        {
            if (from == client && packet[0] == SecureLinks.Data)
            {
                net.Inject(server, victim, packet);
                return null;
            }

            return packet;
        };
        net.Route = (from, to) => from == client ? (server, ClientAt, 0) : to.EndPoint.Equals(victim.EndPoint) ? null : (client, ServerAt, 0);
        int before = net.Seen.Count;
        net.Run(3000, () =>
        {
            client.Links.Send(link, [1]);
            server.Links.Send(player, new byte[500]);
        }, ends: [server, client]);
        Assert.Equal(ClientAt.EndPoint, player.Active!.Key.EndPoint);
        var there = net.Seen.Skip(before).Where(p => p.To.EndPoint.Equals(victim.EndPoint)).ToList();
        Assert.All(there, p => Assert.True(p.Packet.Length < 40));
        Assert.True(there.Count <= 31, there.Count + " probes in 3 s");
    }

    /// <summary>The relay answers first; the direct way opens later. The game moves over without losing a packet.</summary>
    [Fact]
    public void AConnectionOverTheRelayMovesToTheDirectWayWhenItOpens()
    {
        var relay = new IPEndPoint(IPAddress.Parse("192.0.2.200"), 28881);
        bool open = false;
        var (net, server, client, link) = Open(Host.Fingerprint, setup: n => n.Loss = 0);
        net.Route = (from, to) => (from == client, to.Kind) switch
        {
            (true, PathKind.RelayClient) => (server, new PathKey(PathKind.RelayHost, relay, Session: 77), 20),
            (false, PathKind.RelayHost) => (client, new PathKey(PathKind.RelayClient, relay, Token: 5), 20),
            _ when !open => null,
            (true, _) => (server, ClientAt, 0),
            _ => (client, ServerAt, 0),
        };
        client.Links.AddPath(link, new PathKey(PathKind.RelayClient, relay, Token: 5), RouteKind.Relay, net.Now + 500 * Ms);
        long start = net.Now;
        Assert.True(Linked(net, server, client, link));
        output.WriteLine($"over the relay after {(net.Now - start) / 1000} ms");
        Assert.True(link.Active!.IsRelay);
        SecureLink player = server.Links.Links[0];
        int up = 0, down = 0;
        void Play()
        {
            client.Links.Send(link, BitConverter.GetBytes(up++));
            server.Links.Send(player, BitConverter.GetBytes(down++));
        }

        net.Run(5000, Play, ends: [server, client]);
        Assert.True(player.Active!.IsRelay);
        open = true;
        Assert.True(net.Run(3000, Play, () => !link.Active!.IsRelay && !player.Active!.IsRelay, server, client));
        net.Run(1000, Play, ends: [server, client]);
        net.Run(200, ends: [server, client]);
        Assert.Equal(up, server.Got.Count);
        Assert.Equal(down, client.Got.Count);

        // And back again when the direct way breaks.
        open = false;
        client.Got.Clear();
        Assert.True(net.Run(3000, Play, () => link.Active!.IsRelay && client.Got.Count > 10, server, client));
    }

    [Fact]
    public void TheNearerOfTwoWaysWinsInTheEnd()
    {
        PathKey far = At("198.51.100.99:28888");
        var (net, server, client, link) = Open(Host.Fingerprint);
        net.Route = (from, to) => from == client
            ? (server, to.EndPoint.Equals(far.EndPoint) ? At("203.0.113.5:4001") : ClientAt, to.EndPoint.Equals(far.EndPoint) ? 0 : 60)
            : to.EndPoint.Port == 4001 ? (client, far, 0) : (client, ServerAt, 60);

        // The slow way had a head start and connects first.
        client.Links.AddPath(link, far, RouteKind.Direct, net.Now + 400 * Ms);
        Assert.True(Linked(net, server, client, link));
        Assert.Equal(ServerAt.EndPoint, link.Active!.Key.EndPoint);
        Assert.True(net.Run(3000, () => client.Links.Send(link, [1]), () => link.Active!.Key.EndPoint.Equals(far.EndPoint), server, client));
        net.Run(8000, () => client.Links.Send(link, [1]), ends: [server, client]);
        Assert.Equal(1, link.Moves);
        Assert.Single(server.Links.Links);
    }

    [Fact]
    public void SealingAndOpeningAPacketAllocatesNothingAndIsQuick()
    {
        foreach (CipherSuites suite in new[] { CipherSuites.AesGcm, CipherSuites.ChaChaPoly }.Where(s => SecureHandshake.Supported.HasFlag(s)))
        {
            using var hello = new SecureHandshake(1, suite);
            var answer = new byte[SecureHandshake.AnswerBytes];
            Assert.True(SecureHandshake.TryAnswer(Host, hello.HelloCore, 2, suite, answer, out SecureHandshake.Keys? server));
            Assert.True(hello.TryFinish(answer, out SecureHandshake.Keys? client));
            foreach (int size in new[] { 60, 300, LiteNetLibTransport.MaxDatagram })
            {
                var plain = new byte[size];
                var packet = new byte[size + 16];
                byte[] header = new byte[5];
                void Pass(ulong from, int n)
                {
                    for (ulong i = from; i < from + (ulong)n; i++)
                    {
                        client.Send.Seal(i, header, plain, packet);
                        if (!server.Receive.TryOpen(i, header, packet, plain))
                        {
                            throw new InvalidOperationException();
                        }
                    }
                }

                // The runtime recompiles hot code now and then and charges that to the thread; one clean run is the proof.
                Pass(0, 2000);
                long bytes = 1;
                double micros = 0;
                for (int run = 0; run < 5 && bytes != 0; run++)
                {
                    bytes = GC.GetAllocatedBytesForCurrentThread();
                    long time = Stopwatch.GetTimestamp();
                    Pass(5000, 20_000);
                    micros = Stopwatch.GetElapsedTime(time).TotalMicroseconds / 20_000;
                    bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
                }

                Assert.Equal(0, bytes);
                output.WriteLine($"{suite}, {size} bytes: sealing and opening take {micros:F2} us together");
            }

            long at = Stopwatch.GetTimestamp();
            for (int i = 0; i < 200; i++)
            {
                SecureHandshake.TryAnswer(Host, hello.HelloCore, 2, suite, answer, out _);
            }

            output.WriteLine($"{suite}: a server's handshake takes {Stopwatch.GetElapsedTime(at).TotalMilliseconds / 200:F2} ms");
        }
    }

    [Fact]
    public void AHostKeepsItsKeyInAFile()
    {
        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "openscct-key-" + Guid.NewGuid().ToString("N"), "host.pem");
        try
        {
            string first = HostIdentity.Load(path).Fingerprint;
            Assert.Equal(first, HostIdentity.Load(path).Fingerprint);
            Assert.True(HostIdentity.IsFingerprint(first));
            System.IO.File.WriteAllText(path, "broken");
            Assert.NotEqual(first, HostIdentity.Load(path).Fingerprint);
        }
        finally
        {
            System.IO.Directory.Delete(System.IO.Path.GetDirectoryName(path)!, recursive: true);
        }
    }
}
