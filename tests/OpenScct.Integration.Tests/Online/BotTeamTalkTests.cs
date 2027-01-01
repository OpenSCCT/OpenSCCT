using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Bots;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Net.Discovery;
using OpenScct.Server;
using OpenScct.Server.Online;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

/// <summary>What the bots write in the team chat: it reaches the people of their side, the enemies who have tapped the writer and nobody else.</summary>
public sealed class BotTeamTalkTests(ITestOutputHelper output)
{
    [Fact]
    public void BotsWriteOnlyToThePeopleOfTheirOwnSide()
    {
        using OnlineRig rig = Match(1, out OnlineClient spy, out OnlineClient merc, out List<SessionMessage> toSpy, out List<SessionMessage> toMerc);
        float from = rig.Server.Host.World.TimeSeconds;
        bool both = rig.RunUntil(() => { Untap(rig); return toSpy.Count > 0 && toMerc.Count > 0; }, 120);
        rig.RunUntil(() => { Untap(rig); return false; }, 20);
        float seconds = rig.Server.Host.World.TimeSeconds - from;
        foreach (SessionMessage m in toSpy.Concat(toMerc)) output.WriteLine($"{m.Team} {m.Sender}: {m.Text}");
        Assert.True(both, $"{toSpy.Count} and {toMerc.Count} lines in {seconds} s");
        Assert.All(toSpy, m => Assert.True(m is { TeamOnly: true, Team: 0, Hacked: false }));
        Assert.All(toMerc, m => Assert.True(m is { TeamOnly: true, Team: 1 }));
        // No chatter: one line in six seconds at most, for the whole side.
        Assert.InRange(toSpy.Count, 1, 1 + (int)(seconds / AiK.TalkTeamSeconds));
        Assert.InRange(toMerc.Count, 1, 1 + (int)(seconds / AiK.TalkTeamSeconds));
    }

    /// <summary>Two people play the spies against merc bots alone.</summary>
    [Fact]
    public void OnlyWhoTappedAnEnemyBotReadsItOverTheNetwork()
    {
        using OnlineRig rig = Match(0, out _, out OnlineClient guest, out List<SessionMessage> toHost, out List<SessionMessage> toGuest);
        ServerHost host = rig.Server.Host;
        // A hurt merc calls for backup. Nobody has tapped him.
        rig.RunUntil(() => host.World.Level.Info.Game is SGameInfo { GameReplicationInfo.bMatchHasBegun: true }, 20);
        rig.RunUntil(() => false, 3);
        List<SPlayerController> mercs = Bots(rig);
        Assert.Equal(2, mercs.Count);
        mercs[0].SBPawn!.Health = 30;
        rig.RunUntil(() => { Untap(rig); return false; }, 15);
        Assert.Empty(toHost);
        Assert.Empty(toGuest);

        // The guest lies on the ground and hears nothing, in whatever body he has by then: the mercs hunt him. The host listens.
        var down = host.Players.Single(p => p.PlayerId == guest.Session!.PlayerId).Controller!;
        // A mate or a station heals him sooner or later, and a call just made is not made again: he is hurt until he calls.
        bool heard = rig.RunUntil(() =>
        {
            foreach (SPlayerController bot in mercs)
            {
                if (bot.SBPawn is not { Health: > 0 } pawn) continue;
                pawn.Health = Math.Min(pawn.Health, 30);
                pawn.HitBySpyBullet(0);
            }

            if (down.Pawn is SBasePawn body) body.bLyingOnGround = true;
            return toHost.Count > 0;
        }, 90);
        foreach (SessionMessage m in toHost) output.WriteLine($"{m.Team} {m.Sender}: {m.Text}");
        Assert.True(heard);
        Assert.All(toHost, m => Assert.True(m is { TeamOnly: true, Team: 1, Hacked: true }));
        Assert.Empty(toGuest);
    }

    private static List<SPlayerController> Bots(OnlineRig rig)
    {
        var bots = new List<SPlayerController>();
        foreach (SPlayerController pc in rig.Server.Host.World.Level.DynamicActors<SPlayerController>())
            if (pc.Player is AiViewport) bots.Add(pc);
        return bots;
    }

    private static void Untap(OnlineRig rig)
    {
        foreach (SPlayerController bot in Bots(rig))
            if (bot.SBPawn is { } pawn) pawn.bSpyBulletOn = false;
    }

    /// <summary>A match on the test map with the host as a spy, the guest on <paramref name="guestTeam"/> and bots in the other seats.</summary>
    private static OnlineRig Match(int guestTeam, out OnlineClient host, out OnlineClient guest, out List<SessionMessage> toHost, out List<SessionMessage> toGuest)
    {
        Assert.SkipWhen(WalkerRig.Maps.FindFolder(MapCatalog.TestBox) is null, "TestBox content required.");
        int seats = guestTeam == 1 ? 6 : 4;
        var settings = OnlineRig.Settings(MapCatalog.TestBox) with
        {
            Dedicated = false, HostKey = "k", AutoLaunch = false, MaxPlayers = seats, Bots = OnlineServerBots.Factory(new AiNavCache(string.Empty)),
        };
        settings = settings with { Setup = settings.Setup with { MaxPlayers = seats, Bots = BotFill.Fill, BotSkill = AiSkill.Hard } };
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 77, SimLinkProfile.A);
        var rig = new OnlineRig(new OnlineServer(network.Bind("server"), settings, 0), clock);
        OnlineClient Join(string name, int team, string? key) => rig.Add(new OnlineClient(
            JoinTarget.Custom("Talk", () => network.Bind(name), "server"), OnlineRig.ClientSettings(name, team) with { HostKey = key }, rig.Now));
        OnlineClient spy = host = Join("Host", 0, "k"), other = guest = Join("Guest", guestTeam, null);
        Assert.True(rig.RunUntil(() => rig.Clients.All(c => c.State == OnlineClientState.Lobby && c.Lobby.Players.Count == seats), 10));
        toHost = Listen(spy);
        toGuest = Listen(other);
        other.SetReady(true);
        Assert.True(rig.RunUntil(() => spy.Lobby.Players.Any(p => p.Name == "Guest" && p.Ready), 5));
        spy.Launch();
        Assert.True(rig.RunUntil(() => rig.Clients.All(c => c.State == OnlineClientState.Match && c.Session?.LocalPlayer?.Pawn is not null), 20));
        return rig;

        List<SessionMessage> Listen(OnlineClient client)
        {
            var lines = new List<SessionMessage>();
            client.MessageReceived += m =>
            {
                if (!m.IsSystem && client.Lobby.Players.Any(p => p.IsBot && p.Name == m.Sender)) lines.Add(m);
            };
            return lines;
        }
    }
}
