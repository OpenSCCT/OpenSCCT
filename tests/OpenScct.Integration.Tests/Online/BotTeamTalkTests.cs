using System.Collections.Generic;
using System.Linq;
using OpenScct.Bots;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Net;
using OpenScct.Net.Discovery;
using OpenScct.Server;
using OpenScct.Server.Online;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

/// <summary>What the bots write in the team chat: it reaches the people of their side and nobody else.</summary>
public sealed class BotTeamTalkTests(ITestOutputHelper output)
{
    [Fact]
    public void BotsWriteOnlyToThePeopleOfTheirOwnSide()
    {
        Assert.SkipWhen(WalkerRig.Maps.FindFolder(MapCatalog.TestBox) is null, "TestBox content required.");
        var settings = OnlineRig.Settings(MapCatalog.TestBox) with
        {
            Dedicated = false, HostKey = "k", AutoLaunch = false, MaxPlayers = 6, Bots = OnlineServerBots.Factory(new AiNavCache(string.Empty)),
        };
        settings = settings with { Setup = settings.Setup with { MaxPlayers = 6, Bots = BotFill.Fill, BotSkill = AiSkill.Hard } };
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 77, SimLinkProfile.A);
        using var rig = new OnlineRig(new OnlineServer(network.Bind("server"), settings, 0), clock);
        OnlineClient Join(string name, int team, string? key) => rig.Add(new OnlineClient(
            JoinTarget.Custom("Talk", () => network.Bind(name), "server"), OnlineRig.ClientSettings(name, team) with { HostKey = key }, rig.Now));
        OnlineClient spy = Join("Host", 0, "k"), merc = Join("Guest", 1, null);
        Assert.True(rig.RunUntil(() => rig.Clients.All(c => c.State == OnlineClientState.Lobby && c.Lobby.Players.Count == 6), 10));
        List<SessionMessage> toSpy = Listen(spy), toMerc = Listen(merc);
        merc.SetReady(true);
        Assert.True(rig.RunUntil(() => spy.Lobby.Players.Any(p => p.Name == "Guest" && p.Ready), 5));
        spy.Launch();
        Assert.True(rig.RunUntil(() => rig.Clients.All(c => c.State == OnlineClientState.Match && c.Session?.LocalPlayer?.Pawn is not null), 20));
        float from = rig.Server.Host.World.TimeSeconds;
        bool both = rig.RunUntil(() => toSpy.Count > 0 && toMerc.Count > 0, 120);
        rig.RunUntil(() => false, 20);
        float seconds = rig.Server.Host.World.TimeSeconds - from;
        foreach (SessionMessage m in toSpy.Concat(toMerc)) output.WriteLine($"{m.Team} {m.Sender}: {m.Text}");
        Assert.True(both, $"{toSpy.Count} and {toMerc.Count} lines in {seconds} s");
        Assert.All(toSpy, m => Assert.True(m is { TeamOnly: true, Team: 0 }));
        Assert.All(toMerc, m => Assert.True(m is { TeamOnly: true, Team: 1 }));
        // No chatter: one line in six seconds at most, for the whole side.
        Assert.InRange(toSpy.Count, 1, 1 + (int)(seconds / AiK.TalkTeamSeconds));
        Assert.InRange(toMerc.Count, 1, 1 + (int)(seconds / AiK.TalkTeamSeconds));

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
