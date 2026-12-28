using System;
using System.Linq;
using System.Threading.Tasks;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.Server.Online;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

/// <summary>A connection that breaks in a round: the visit gets back to its place, or says why it ended.</summary>
public sealed class ReconnectTests
{
    /// <summary>A transport whose line can be cut: nothing passes either way, and nobody is told.</summary>
    private sealed class Cable(ITransport inner) : ITransport
    {
        public bool Cut { get; set; }

        public int MaxDatagramSize => inner.MaxDatagramSize;

        public EndpointId Connect(string address) => inner.Connect(address);

        public bool Send(EndpointId to, ReadOnlySpan<byte> datagram) => Cut || inner.Send(to, datagram);

        public bool TryReceive(Span<byte> buffer, out EndpointId from, out int length)
        {
            while (inner.TryReceive(buffer, out from, out length))
            {
                if (!Cut)
                {
                    return true;
                }
            }

            return false;
        }

        public void Disconnect(EndpointId endpoint)
        {
            if (!Cut)
            {
                inner.Disconnect(endpoint);
            }
        }

        public void Dispose() => inner.Dispose();
    }

    private sealed class Round : IDisposable
    {
        private readonly SimLinkNetwork _network;
        private int _sockets;

        public Round(Func<OnlineClientSettings, OnlineClientSettings> edit, Func<OnlineServerSettings, OnlineServerSettings>? server = null)
        {
            Assert.SkipWhen(WalkerRig.Maps.FindFolder(MapCatalog.TestBox) is null, "The TestBox fixture is not in this checkout.");
            OnlineServerSettings settings = OnlineRig.Settings(MapCatalog.TestBox) with { AutoLaunch = false, EndScreenSeconds = 30f };
            settings = settings with { Setup = settings.Setup with { SpyLives = 5, MercLives = 5, RespawnSeconds = 5 } };
            var clock = new VirtualClock();
            _network = new SimLinkNetwork(clock, 77, SimLinkProfile.B);
            Rig = new OnlineRig(new OnlineServer(_network.Bind("server"), server?.Invoke(settings) ?? settings, clock.NowMicroseconds), clock);
            Player = Rig.Add(new OnlineClient(Target("Player"), edit(OnlineRig.ClientSettings("Player", 0)), Rig.Now));
            // An empty side ends the round, so the player who drops out has a teammate.
            Rig.Add(new OnlineClient(Target("Spy"), OnlineRig.ClientSettings("Spy", 0), Rig.Now));
            Rig.Add(new OnlineClient(Target("Merc"), OnlineRig.ClientSettings("Merc", 1), Rig.Now));
            Assert.True(Rig.RunUntil(() => Rig.Clients.All(c => c.State == OnlineClientState.Lobby && c.Lobby.Players.Count == 3), 10));
            foreach (OnlineClient c in Rig.Clients)
            {
                c.SetReady(true);
            }

            Assert.True(Rig.RunUntil(() => Player.Lobby.Players.All(p => p.Ready), 10));
            Player.Launch();
            Assert.True(Rig.RunUntil(() => Rig.Clients.All(c => c.State == OnlineClientState.Match && c.Session?.LocalPlayer?.Pawn is not null), 20));
            Rig.RunUntil(() => false, 1);
        }

        public OnlineRig Rig { get; }

        public OnlineClient Player { get; }

        public Cable Line { get; private set; } = null!;

        /// <summary>New lines are dead too (the player's network is down).</summary>
        public bool Down { get; set; }

        public JoinTarget Target(string name) => JoinTarget.Custom("Test server", () =>
        {
            var line = new Cable(_network.Bind(name + ++_sockets)) { Cut = Down };
            if (name == "Player")
            {
                Line = line;
            }

            return line;
        }, "server");

        public PlayerReplicationInfo Pri => Rig.Server.Host.Players.Single(p => p.Name == "Player").Controller!.PlayerReplicationInfo!;

        public void Dispose() => Rig.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALostConnectionInARoundComesBackToItsPlaceAndPaysTheLife(bool serverNoticedFirst)
    {
        using var round = new Round(s => s with { ReconnectSeconds = 60 });
        round.Pri.Score = 40;
        round.Pri.Kills = 2;
        int lives = round.Pri.NumLives;
        PlayerReplicationInfo before = round.Pri;
        OnlineClient player = round.Player;
        if (serverNoticedFirst)
        {
            // The player's PC keeps no other line for a while: the server gives his old connection up first.
            round.Down = true;
        }

        round.Line.Cut = true;
        Assert.True(round.Rig.RunUntil(() => player.Reconnecting, 60), "the visit ended instead: " + player.Error);
        Assert.Equal(OnlineClientState.Connecting, player.State);
        Assert.True(player.ReconnectSecondsLeft > 50);
        if (serverNoticedFirst)
        {
            Assert.True(round.Rig.RunUntil(() => round.Rig.Server.Players.All(p => p.Name != "Player"), 60));
            round.Down = false;
        }

        Assert.True(round.Rig.RunUntil(() => player.State == OnlineClientState.Match && !ReferenceEquals(round.Rig.Server.Players.FirstOrDefault(p => p.Name == "Player")?.Slot?.Controller?.PlayerReplicationInfo ?? before, before), 60), $"{player.State} {player.Error} reconnecting {player.Reconnecting}, client {player.Session?.State}, server {round.Rig.Server.Phase} " + string.Join(", ", round.Rig.Server.Players.Select(p => $"{p.Name}:{p.Slot is not null}:{p.InstallId}")) + " log " + string.Join(" | ", player.ConnectLog));
        Assert.False(player.Reconnecting);
        if (!serverNoticedFirst)
        {
            // The first try gets in: the server lets the old connection go for it.
            Assert.Equal(["The connection to the server was lost. Reconnecting...", "Trying server...", "  connected"], player.ConnectLog);
        }

        Assert.Equal(0, round.Pri.Team!.TeamIndex);
        Assert.Equal(40, round.Pri.Score);
        Assert.Equal(2, round.Pri.Kills);
        Assert.Equal(lives - 1, round.Pri.NumLives);
        Assert.Equal(3, round.Rig.Server.Players.Count(p => !p.IsBot));
    }

    [Fact]
    public void AnUnreachableServerIsGivenUpAfterTheTimeWithAReason()
    {
        int asked = 0;
        using var round = new Round(s => s with
        {
            ReconnectSeconds = 20,
            RefreshTarget = () =>
            {
                asked++;
                return Task.FromException<JoinTarget>(new InvalidOperationException("the master is away"));
            },
        });
        round.Down = true;
        round.Line.Cut = true;
        Assert.True(round.Rig.RunUntil(() => round.Player.Reconnecting, 60));
        long start = round.Rig.Now;
        Assert.True(round.Rig.RunUntil(() => round.Player.State == OnlineClientState.Failed, 40));
        Assert.InRange(round.Rig.Now - start, 19_000_000, 22_000_000);
        Assert.StartsWith("The connection to the server was lost (no answer). Reconnecting did not work", round.Player.Error, StringComparison.Ordinal);
        Assert.True(asked >= 1);
    }

    [Fact]
    public void AReasonTheServerGivesIsShownAndNotReconnected()
    {
        using var round = new Round(s => s with { ReconnectSeconds = 60 });
        round.Rig.Server.Host.Players.Single(p => p.Name == "Player").Connection.Close("The test wants you gone");
        Assert.True(round.Rig.RunUntil(() => round.Player.State == OnlineClientState.Failed, 5));
        Assert.Equal("The server closed the connection: The test wants you gone.", round.Player.Error);
    }

    [Fact]
    public void AVisitWithoutReconnectingEndsAsBefore()
    {
        using var round = new Round(s => s);
        round.Line.Cut = true;
        Assert.True(round.Rig.RunUntil(() => round.Player.State == OnlineClientState.Failed, 60));
        Assert.Equal("The connection to the server was lost (no answer).", round.Player.Error);
    }
}
