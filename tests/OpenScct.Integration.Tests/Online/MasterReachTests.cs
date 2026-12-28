using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using OpenScct.Master;
using OpenScct.Net;
using OpenScct.Net.Discovery;
using OpenScct.Server.Online;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

/// <summary>How the master keeps hosts reachable: registrations, probes, punches and the shares of the relay.</summary>
public sealed class MasterReachTests
{
    private sealed class Clock : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public void Advance(double seconds) => _ticks += (long)(seconds * TimeSpan.TicksPerSecond);
    }

    private static readonly IPAddress Host = IPAddress.Parse("198.51.100.7");

    private static ServerRecord Register(ServerRegistry registry, int maxPlayers = 8, IPAddress? from = null, int port = 28888) =>
        registry.Heartbeat(new HeartbeatRequest { Name = "Host", GamePort = port, MaxPlayers = maxPlayers }, from ?? Host, out _, out _)!;

    private static IPAddress Player(int n) => new([203, 0, (byte)(n >> 8), (byte)n]);

    [Fact]
    public void OneAddressCannotTakeTheWholeRelay()
    {
        var registry = new ServerRegistry(new MasterOptions { MaxRelaySessions = 60, MaxRelaySessionsPerAddress = 10 }, new Clock());
        ServerRecord server = Register(registry, maxPlayers: 100);
        var held = new List<RelaySession>();
        for (int i = 0; i < 10; i++)
        {
            RelaySession s = registry.OpenRelay(server.Id, Player(1))!;
            s.Client = new IPEndPoint(Player(1), 5000 + i);
            held.Add(s);
        }

        Assert.Null(registry.OpenRelay(server.Id, Player(1)));
        Assert.NotNull(registry.OpenRelay(server.Id, Player(2)));
        Assert.All(held, s => Assert.Same(s, registry.RelayByToken(s.ClientToken)));
    }

    [Fact]
    public void AskingAgainAndAgainDropsTheAskersOwnUnusedSessionsNotAnothers()
    {
        var registry = new ServerRegistry(new MasterOptions(), new Clock());
        ServerRecord server = Register(registry, maxPlayers: 4);
        RelaySession waiting = registry.OpenRelay(server.Id, Player(2))!;
        for (int i = 0; i < 50; i++)
        {
            Assert.NotNull(registry.OpenRelay(server.Id, Player(1)));
        }

        Assert.Same(waiting, registry.RelayByToken(waiting.ClientToken));
    }

    [Fact]
    public void TokensAskedForFromManyAddressesCannotAllBeUsedFromOne()
    {
        var registry = new ServerRegistry(new MasterOptions { MaxRelaySessionsPerAddress = 3 }, new Clock());
        ServerRecord server = Register(registry, maxPlayers: 100);
        int used = 0;
        for (int i = 0; i < 10; i++)
        {
            RelaySession s = registry.OpenRelay(server.Id, Player(100 + i))!;
            if (registry.MayUseRelay(s, Player(1)))
            {
                s.Client = new IPEndPoint(Player(1), 5000 + i);
                used++;
            }
        }

        Assert.Equal(3, used);
    }

    [Fact]
    public void ARelaySessionNobodyUsesEndsSoonAndOneInUseStays()
    {
        var clock = new Clock();
        var registry = new ServerRegistry(new MasterOptions { ExpirySeconds = 1000 }, clock);
        ServerRecord server = Register(registry);
        RelaySession unused = registry.OpenRelay(server.Id, Player(1))!;
        RelaySession used = registry.OpenRelay(server.Id, Player(1))!;
        used.Client = new IPEndPoint(Player(1), 5000);
        clock.Advance(50);
        registry.Sweep();
        Assert.Null(registry.RelayByToken(unused.ClientToken));
        Assert.NotNull(registry.RelayByToken(used.ClientToken));
    }

    [Fact]
    public void APunchTokenServesEveryRepeatUntilItExpires()
    {
        var clock = new Clock();
        var registry = new ServerRegistry(new MasterOptions(), clock);
        ulong token = registry.IssuePunch(Register(registry).Id);
        Assert.NotNull(registry.UsePunch(token));
        clock.Advance(1);
        Assert.NotNull(registry.UsePunch(token));
        clock.Advance(60);
        Assert.Null(registry.UsePunch(token));
    }

    [Fact]
    public void AForwardingThatComesUpAfterTheFirstProbeIsFoundSoonAndItsAddressIsHandedOut()
    {
        var clock = new Clock();
        var options = new MasterOptions { ExpirySeconds = 1000 };
        var registry = new ServerRegistry(options, clock);
        using var prober = new Prober(registry, NullLogger<Prober>.Instance);
        prober.Start("127.0.0.1", 0);
        using LiteNetLibTransport udp = LiteNetLibTransport.Listen(0, 4, loopbackOnly: true);
        ServerRecord record = Register(registry, from: IPAddress.Loopback, port: 9);

        // Closed at first: nothing answers on the port.
        prober.MaybeProbe(record);
        clock.Advance(options.ProbeTimeoutSeconds + 1);
        prober.Sweep();
        Assert.False(record.ProbeOk);
        long sent = prober.ProbesSent;
        clock.Advance(options.HeartbeatSeconds);
        prober.MaybeProbe(record);
        Assert.True(prober.ProbesSent > sent, "a failed probe was not repeated at the next heartbeat");
        clock.Advance(options.ProbeTimeoutSeconds + 1);
        prober.Sweep();

        // Then the introducer sees the socket on another outside port: probed at once, whatever the clock says.
        udp.Unconnected = (from, data, _) =>
        {
            var reply = new byte[DiscoveryPackets.HeaderBytes];
            udp.SendUnconnected(from, reply.AsSpan(0, DiscoveryPackets.WriteHeader(reply, DiscoveryPackets.ProbeReply, DiscoveryPackets.NonceOf(data))));
        };
        record.NatExternal = new IPEndPoint(IPAddress.Loopback, udp.LocalPort);
        prober.MaybeProbe(record);
        for (int i = 0; i < 200 && !record.ProbeOk; i++)
        {
            udp.Poll();
            Thread.Sleep(10);
        }

        Assert.True(record.ProbeOk);
        Assert.Equal(Reachability.Direct, registry.Classify(record));
        Assert.Equal(udp.LocalPort, record.DirectEndpoint.Port);

        // The next probe does not take the direct address away while it is under way.
        clock.Advance(options.ReprobeSeconds + 1);
        prober.MaybeProbe(record);
        Assert.Equal(Reachability.Direct, registry.Classify(record));
    }

    private static MasterLink Link(MasterHost master, LiteNetLibTransport udp) =>
        new(new MasterLinkSettings { Url = master.HttpAddress, InviteKey = "key", NatPunch = false, Relay = true }, udp);

    private static async Task<bool> Until(MasterLink link, LiteNetLibTransport udp, Func<bool> done)
    {
        var info = new ServerInfo { Name = "Relay host", Map = "TestBox", GamePort = udp.LocalPort, MaxPlayers = 4 };
        for (int step = 0; step < 200; step++)
        {
            udp.Poll();
            link.Tick(step * 1_000_000L, () => info);
            if (done())
            {
                return true;
            }

            await Task.Delay(30, TestContext.Current.CancellationToken);
        }

        return done();
    }

    [Fact]
    public async Task AHostTheMasterForgotRegistersWithTheRelayUnderItsNewToken()
    {
        MasterOptions options = MasterTests.LocalOptions("key");
        options.Probe = false;
        await using MasterHost master = await MasterHost.StartAsync(options, cancellationToken: TestContext.Current.CancellationToken);
        using LiteNetLibTransport udp = LiteNetLibTransport.Listen(0, 4, loopbackOnly: true);
        using MasterLink link = Link(master, udp);
        Assert.True(await Until(link, udp, () => udp.RelayAcknowledged), link.LastError);

        ServerRecord first = Assert.Single(master.Registry.Snapshot());
        Assert.True(master.Registry.Remove(first.Id, first.HostToken));
        Assert.True(await Until(link, udp, () => master.Registry.Snapshot() is [{ RelayEndpoint: not null } again] && again.Id != first.Id),
            "the new registration never reached the relay");
        Assert.True(link.WasServerId(first.Id));
    }

    [Fact]
    public async Task TheRelayRegistrationOutlivesAMapLoad()
    {
        MasterOptions options = MasterTests.LocalOptions("key");
        options.Probe = false;
        await using MasterHost master = await MasterHost.StartAsync(options, cancellationToken: TestContext.Current.CancellationToken);
        using LiteNetLibTransport udp = LiteNetLibTransport.Listen(0, 4, loopbackOnly: true);
        using MasterLink link = Link(master, udp);
        Assert.True(await Until(link, udp, () => udp.RelayAcknowledged), link.LastError);

        // The load: neither the link nor the socket is ticked.
        double before = master.Registry.Now;
        await Task.Delay(11_000, TestContext.Current.CancellationToken);
        ServerRecord record = Assert.Single(master.Registry.Snapshot());
        Assert.True(record.RelaySeen > before + 4, $"last hello {master.Registry.Now - record.RelaySeen:0.0} s ago");
    }
}
