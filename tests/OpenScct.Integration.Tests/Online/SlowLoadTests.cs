using System;
using System.Linq;
using System.Threading;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Net;
using OpenScct.Net.Discovery;
using OpenScct.Server;
using OpenScct.Server.Online;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

/// <summary>A player whose first map load takes longer than the load timeout, and what his game says meanwhile.</summary>
public sealed class SlowLoadTests
{
    /// <summary>Passes everything on, and stands in for the loading beats the UDP transport counts and sends.</summary>
    private sealed class Beating(ITransport inner) : ITransport
    {
        private int _sent;

        public int Heard { get; set; }

        public int Sent => Volatile.Read(ref _sent);

        public int MaxDatagramSize => inner.MaxDatagramSize;

        public EndpointId Connect(string address) => inner.Connect(address);

        public bool Send(EndpointId to, ReadOnlySpan<byte> datagram) => inner.Send(to, datagram);

        public bool TryReceive(Span<byte> buffer, out EndpointId from, out int length) => inner.TryReceive(buffer, out from, out length);

        public void Disconnect(EndpointId endpoint) => inner.Disconnect(endpoint);

        public int LoadingBeats(EndpointId endpoint) => Heard;

        public Action LoadingBeatSender(EndpointId endpoint) => () => Interlocked.Increment(ref _sent);

        public void Dispose() => inner.Dispose();
    }

    /// <summary>Two players launch; one's game then stands still in its map load.</summary>
    private static (OnlineRig Rig, Beating Server, Beating Slow, OnlineClient SlowClient) Launch()
    {
        Assert.SkipWhen(WalkerRig.Maps.FindFolder(MapCatalog.TestBox) is null, "The TestBox fixture is not in this checkout.");
        OnlineServerSettings settings = OnlineRig.Settings(MapCatalog.TestBox) with { AutoLaunch = false, LoadTimeoutSeconds = 20f };
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 5, SimLinkProfile.A);
        var server = new Beating(network.Bind("server"));
        var slow = new Beating(network.Bind("slow"));
        var rig = new OnlineRig(new OnlineServer(server, settings, clock.NowMicroseconds), clock);
        OnlineClient fast = rig.Add(new OnlineClient(JoinTarget.Custom("Test server", () => network.Bind("fast"), "server"), OnlineRig.ClientSettings("Fast", 0), rig.Now));
        OnlineClient slowClient = rig.Add(new OnlineClient(JoinTarget.Custom("Test server", () => slow, "server"),
            OnlineRig.ClientSettings("Slow", 1) with { AutoReportReady = false }, rig.Now));
        Assert.True(rig.RunUntil(() => rig.Clients.All(c => c.State == OnlineClientState.Lobby && c.Lobby.Players.Count == 2), 10));
        fast.SetReady(true);
        slowClient.SetReady(true);
        Assert.True(rig.RunUntil(() => fast.Lobby.Players.All(p => p.Ready), 10));
        fast.Launch();
        Assert.True(rig.RunUntil(() => slowClient.State == OnlineClientState.Loading, 20));
        return (rig, server, slow, slowClient);
    }

    [Fact]
    public void AGameThatReportsItsLoadIsWaitedForPastTheTimeout()
    {
        (OnlineRig rig, Beating server, _, OnlineClient slow) = Launch();
        using (rig)
        {
            // Four times the timeout with no packet of the connection, one beat a second.
            long next = rig.Now;
            rig.ShouldTickClient = c => c != slow;
            rig.AfterServerTick = now =>
            {
                if (now >= next)
                {
                    next = now + 1_000_000;
                    server.Heard++;
                }
            };
            rig.RunUntil(() => false, 80);
            Assert.Equal(SessionPhase.Loading, rig.Server.Phase);
            Assert.Contains(rig.Server.Players, p => p.Name == "Slow" && p.Slot is not null);

            rig.ShouldTickClient = null;
            slow.Session!.MarkReadyToPlay();
            Assert.True(rig.RunUntil(() => rig.Clients.All(c => c.State == OnlineClientState.Match), 20), slow.Error);
        }
    }

    [Fact]
    public void AReportedLoadStillEndsAtTheHardLimit()
    {
        (OnlineRig rig, Beating server, _, OnlineClient slow) = Launch();
        using (rig)
        {
            long start = rig.Now;
            rig.ShouldTickClient = c => c != slow;
            rig.AfterServerTick = _ => server.Heard++;
            Assert.True(rig.RunUntil(() => rig.Server.Players.All(p => p.Name != "Slow"), ServerHost.MaxLoadSeconds + 30));
            Assert.Equal(1, rig.Server.Guards[NetGuard.LoadLimit]);
            Assert.InRange((rig.Now - start) / 1_000_000, ServerHost.MaxLoadSeconds - 15, ServerHost.MaxLoadSeconds + 5);
        }
    }

    [Fact]
    public void ASilentGameIsStillDroppedAtTheTimeout()
    {
        (OnlineRig rig, _, _, OnlineClient slow) = Launch();
        using (rig)
        {
            rig.ShouldTickClient = c => c != slow;
            Assert.True(rig.RunUntil(() => rig.Server.Players.All(p => p.Name != "Slow"), 25));
        }
    }

    [Fact]
    public void TheGameBeatsFromTheWelcomeUntilItHasLoaded()
    {
        (OnlineRig rig, _, Beating slow, OnlineClient client) = Launch();
        using (rig)
        {
            int before = slow.Sent;
            Assert.True(before > 0);
            Assert.True(SpinWait.SpinUntil(() => slow.Sent > before, 5000), "the beats ended before the load did");
            client.Session!.MarkReadyToPlay();
            Assert.True(rig.RunUntil(() => client.Session!.ReportedWaiting, 5));
            Thread.Sleep(50);
            int last = slow.Sent;
            Thread.Sleep(1500);
            Assert.Equal(last, slow.Sent);
        }
    }
}
