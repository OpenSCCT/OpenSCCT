using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenScct.Core.Engine;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.Server.Online;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

/// <summary>
/// The limits on connecting must not be felt by honest players: a full lobby from one address, on poor lines, over
/// real sockets and the real login.
/// </summary>
public sealed class HonestPlayersTests(ITestOutputHelper output)
{
    private const int Players = LobbySetup.MaxMaxPlayers;

    private static (OnlineRig Rig, LiteNetLibTransport Udp, LossyUdpLink Link) Open(int roundTripMs, int jitterMs, double loss)
    {
        Assert.SkipWhen(WalkerRig.Maps.FindFolder(MapCatalog.TestBox) is null, "The TestBox fixture is not in this checkout.");
        var clock = new WallClock();

        // The slots and the loopback rule of a hosted game (ListenHost), except that this PC counts as an address too.
        LiteNetLibTransport udp = LiteNetLibTransport.Listen(0, LobbySetup.MaxMaxPlayers + 6, loopbackOnly: true);
        udp.LimitLoopback = true;
        OnlineServerSettings settings = OnlineRig.Settings(MapCatalog.TestBox) with { AutoLaunch = false, MaxPlayers = Players };
        settings = settings with { Setup = settings.Setup with { MaxPlayers = Players } };
        var rig = new OnlineRig(new OnlineServer(udp, settings, clock.NowMicroseconds, udp), clock);

        // The first login of a test run compiles and loads for seconds, which is not what is measured here.
        using (var first = new OnlineClient(JoinTarget.FromAddress("127.0.0.1:" + OnlineRig.Port(udp.LocalPort)),
            OnlineRig.ClientSettings("First", 0) with { Key = PlayerKey.Create(), ConnectTimeoutSeconds = Patience }, rig.Now))
        {
            Assert.True(rig.RunUntil(() =>
            {
                first.Tick(rig.Now);
                return first.State == OnlineClientState.Lobby;
            }, Patience), first.Error);
            first.Leave();
        }

        Assert.True(rig.RunUntil(() => rig.Server.Players.Count == 0, Patience));
        return (rig, udp, new LossyUdpLink(udp.LocalPort, roundTripMs, jitterMs, loss, 11));
    }

    private static OnlineClient Join(OnlineRig rig, LossyUdpLink link, int n) => rig.Add(new OnlineClient(JoinTarget.FromAddress(link.Address),
        Settings(n, PlayerKey.Create()), rig.Now));

    /// <summary>
    /// The whole lobby runs on one test thread, which a busy build machine can slow to a crawl. So the clients' own patience
    /// is long here, and the times that matter are written to the output.
    /// </summary>
    private static OnlineClientSettings Settings(int n, PlayerKey key) =>
        OnlineRig.ClientSettings("P" + n, n % 2) with { Key = key, ConnectTimeoutSeconds = Patience };

    private const int Patience = 120;

    private static void NothingWasRefused(OnlineRig rig, LiteNetLibTransport udp)
    {
        foreach (NetGuard guard in Enum.GetValues<NetGuard>().Where(g => g is not (NetGuard.Count or NetGuard.CookieAsked)))
        {
            Assert.Equal(0, udp.Guards[guard]);
            Assert.Equal(0, rig.Server.Guards[guard]);
        }
    }

    [Theory]
    [InlineData(0, 0, 0.0)]
    [InlineData(66, 0, 0.01)]
    [InlineData(150, 20, 0.02)]
    [InlineData(250, 40, 0.03)]
    public void AFullLobbyBehindOneAddressGetsInAtOnce(int roundTripMs, int jitterMs, double loss)
    {
        (OnlineRig rig, LiteNetLibTransport udp, LossyUdpLink link) = Open(roundTripMs, jitterMs, loss);
        using (link)
        using (rig)
        {
            long start = rig.Now;
            for (int i = 0; i < Players; i++)
            {
                Join(rig, link, i);
            }

            var joined = new Dictionary<OnlineClient, double>();
            bool all = rig.RunUntil(() =>
            {
                foreach (OnlineClient c in rig.Clients)
                {
                    if (c.State == OnlineClientState.Lobby)
                    {
                        joined.TryAdd(c, (rig.Now - start) / 1e6);
                    }
                }

                return joined.Count == Players;
            }, Patience);
            output.WriteLine($"{roundTripMs} ms, {loss:P0}: {joined.Count} in, last after {joined.Values.DefaultIfEmpty().Max():F2} s, " +
                $"cookies {udp.Guards[NetGuard.CookieAsked] - 1}");
            Assert.True(all, string.Join("; ", rig.Clients.Where(c => c.State != OnlineClientState.Lobby).Select(c => c.State + " " + c.Error)));
            Assert.All(rig.Clients, c => Assert.DoesNotContain(c.ConnectLog, l => l.StartsWith("  ", StringComparison.Ordinal) && l != "  connected"));
            NothingWasRefused(rig, udp);

            // The keys all counted, over an address (the line's) the server does not know as its own.
            Assert.Equal(Players, rig.Server.Players.Count(p => p.PublicKey is { Length: > 0 }));
        }
    }

    [Fact]
    public void PlayersWhoseGamesCrashedComeBackWhileTheirOldPlacesAreStillHeld()
    {
        (OnlineRig rig, LiteNetLibTransport udp, LossyUdpLink link) = Open(150, 20, 0.02);
        using (link)
        using (rig)
        {
            var keys = Enumerable.Range(0, Players).Select(_ => PlayerKey.Create()).ToArray();
            OnlineClient Enter(int n) => rig.Add(new OnlineClient(JoinTarget.FromAddress(link.Address),
                Settings(n, keys[n]), rig.Now));
            var first = Enumerable.Range(0, Players - 6).Select(Enter).ToList();
            Assert.True(rig.RunUntil(() => first.All(c => c.State == OnlineClientState.Lobby), Patience));

            // Six games stop dead, without a goodbye, and start again a second later.
            OnlineClient[] crashed = first.Take(6).ToArray();
            rig.ShouldTickClient = c => !crashed.Contains(c);
            rig.RunUntil(() => false, 1);
            OnlineClient[] back = Enumerable.Range(0, 6).Select(Enter).ToArray();
            Assert.True(rig.RunUntil(() => back.All(c => c.State == OnlineClientState.Lobby), Patience), string.Join("; ", back.Select(c => c.State + " " + c.Error)));
            NothingWasRefused(rig, udp);
        }
    }

    [Fact]
    public void ALongStallOfTheServerOrAGameCostsNobodyHisPlace()
    {
        (OnlineRig rig, LiteNetLibTransport udp, LossyUdpLink link) = Open(66, 0, 0.01);
        using (link)
        using (rig)
        {
            for (int i = 0; i < 8; i++)
            {
                Join(rig, link, i);
            }

            // Both stall in the middle of the logins, and again with everyone in.
            rig.RunUntil(() => false, 0.1);
            Thread.Sleep(1000);
            Assert.True(rig.RunUntil(() => rig.Clients.All(c => c.State == OnlineClientState.Lobby), Patience));
            long until = rig.Now + 500_000;
            rig.ShouldTickClient = c => c != rig.Clients[0] || rig.Now > until;
            rig.RunUntil(() => false, 1);
            Thread.Sleep(1000);
            rig.RunUntil(() => false, 2);
            Assert.All(rig.Clients, c => Assert.Equal(OnlineClientState.Lobby, c.State));
            Assert.Equal(8, rig.Server.Players.Count);
            NothingWasRefused(rig, udp);
        }
    }

    /// <summary>A round on both sides over an encrypted line, with a game that stalls for half a second and a server that stalls for one.</summary>
    [Theory]
    [InlineData(0, 0, 0.0)]
    [InlineData(66, 0, 0.01)]
    [InlineData(150, 20, 0.02)]
    [InlineData(250, 40, 0.03)]
    public void ARoundOnAPoorLineLosesNothingToTheChecks(int roundTripMs, int jitterMs, double loss)
    {
        (OnlineRig rig, LiteNetLibTransport udp, LossyUdpLink link) = Open(roundTripMs, jitterMs, loss);
        using (link)
        using (rig)
        {
            OnlineClient spy = Join(rig, link, 0), merc = Join(rig, link, 1);
            Assert.True(rig.RunUntil(() => rig.Clients.All(c => c.State == OnlineClientState.Lobby && c.Lobby.Players.Count == 2), 15));
            spy.SetReady(true);
            merc.SetReady(true);
            Assert.True(rig.RunUntil(() => spy.Lobby.Players.All(p => p.Ready), 10));
            spy.Launch();
            Assert.True(rig.RunUntil(() => rig.Clients.All(c => c.State == OnlineClientState.Match), 40), spy.Error ?? merc.Error);
            rig.RunUntil(() => false, 3);
            long until = rig.Now + 500_000;
            rig.ShouldTickClient = c => c != merc || rig.Now > until;
            rig.RunUntil(() => false, 2);
            Thread.Sleep(1000);
            rig.RunUntil(() => false, 3);
            Assert.All(rig.Clients, c => Assert.Equal(OnlineClientState.Match, c.State));
            NothingWasRefused(rig, udp);
            NetStats heard = spy.Session!.Connection!.Stats;
            output.WriteLine($"{roundTripMs} ms, {loss:P0}: {heard.InPackets} packets in, {heard.InBytes / Math.Max(1, heard.InPackets)} bytes each before encryption, " +
                $"{heard.OutPackets} out, {heard.OutBytes / Math.Max(1, heard.OutPackets)} bytes each");
        }
    }
}
