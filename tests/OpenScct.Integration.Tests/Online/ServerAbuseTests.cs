using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.Server.Online;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

/// <summary>Players who guess, flood or pass on what is not theirs.</summary>
public sealed class ServerAbuseTests
{
    private static OnlineRig Lobby(out OnlineClient client, Func<OnlineServerSettings, OnlineServerSettings>? edit = null)
    {
        Assert.SkipWhen(WalkerRig.Maps.FindFolder(MapCatalog.TestBox) is null, "The TestBox fixture is not in this checkout.");
        OnlineServerSettings settings = OnlineRig.Settings(MapCatalog.TestBox) with { AutoLaunch = false };
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 5, SimLinkProfile.A);
        var rig = new OnlineRig(new OnlineServer(network.Bind("server"), edit?.Invoke(settings) ?? settings, clock.NowMicroseconds), clock);
        OnlineClient c = client = rig.Add(new OnlineClient(JoinTarget.Custom("Test server", () => network.Bind("player"), "server"),
            OnlineRig.ClientSettings("Player", 0), rig.Now));
        Assert.True(rig.RunUntil(() => c.State == OnlineClientState.Lobby && c.Lobby.Players.Count == 1, 10));
        return rig;
    }

    [Fact]
    public void GuessingTheAdminPasswordHasToWaitEvenWithTheRightOneInTheEnd()
    {
        using OnlineRig rig = Lobby(out OnlineClient client, s => s with { AdminPassword = "sesame" });
        SessionPlayer player = rig.Server.Players.Single();
        for (int i = 0; i < 5; i++)
        {
            client.Admin("guess" + i);
        }

        client.Admin("sesame");
        rig.RunUntil(() => false, 1);
        Assert.False(player.IsAdmin);

        // An honest admin who mistyped waits a minute.
        rig.RunUntil(() => false, 61);
        client.Admin("sesame");
        Assert.True(rig.RunUntil(() => player.IsAdmin, 2));
    }

    [Fact]
    public void AFewMistypedAdminPasswordsCostNothing()
    {
        using OnlineRig rig = Lobby(out OnlineClient client, s => s with { AdminPassword = "sesame" });
        for (int i = 0; i < 4; i++)
        {
            client.Admin("seasme");
        }

        client.Admin("sesame");
        Assert.True(rig.RunUntil(() => rig.Server.Players.Single().IsAdmin, 2));
    }

    [Fact]
    public void TextLinesDoNotPileUpOnTheServer()
    {
        using OnlineRig rig = Lobby(out OnlineClient client);
        int sent = 0;
        rig.AfterServerTick = _ =>
        {
            if (sent < ServerHost.MaxReceivedTexts + 50)
            {
                client.Session!.Connection!.ControlChannel!.Send(ControlMessage.TextLine("line " + sent++));
            }
        };
        string last = "line " + (ServerHost.MaxReceivedTexts + 49);
        Assert.True(rig.RunUntil(() => rig.Server.Host.ReceivedTexts.Contains(last), 20));
        Assert.Equal(ServerHost.MaxReceivedTexts, rig.Server.Host.ReceivedTexts.Count);
    }

    private static readonly IReadOnlyCollection<IPAddress> s_own = [IPAddress.Parse("192.168.1.20")];

    /// <summary>What a player signs for the server he dialled, and whether the server at 203.0.113.5 ("us") takes it.</summary>
    [Theory]
    [InlineData("us", "203.0.113.5:7777", "198.51.100.9:5000", true)]
    [InlineData("us", null, "198.51.100.9:5000", true)] // through the relay
    [InlineData(null, "203.0.113.5:7777", "198.51.100.9:5000", true)] // typed address
    [InlineData(null, "192.168.1.20:7777", "192.168.1.30:5000", true)] // the LAN
    [InlineData(null, "127.0.0.1:7777", "127.0.0.1:5000", true)]
    [InlineData("other", "198.51.100.66:7777", "198.51.100.66:5000", false)] // passed on by another listed server
    [InlineData("other", null, "198.51.100.66:5000", false)]
    [InlineData(null, "198.51.100.66:7777", "198.51.100.66:5000", false)]
    [InlineData(null, "192.168.1.20:7777", "198.51.100.66:5000", false)] // the same private address in another home
    [InlineData(null, "127.0.0.1:7777", "198.51.100.66:5000", false)]
    public void AKeyAnswerCountsOnlyOnTheServerThePlayerDialled(string? serverId, string? dialled, string remote, bool counts)
    {
        PlayerKey key = PlayerKey.Create();
        const string nonce = PlayerKey.BoundPrefix + "00112233";
        string answer = key.AnswerChallenge(nonce, 7, KeyAudience.Of(serverId, dialled));
        Assert.Equal(key.PublicKey, PlayerKey.CheckAnswer(answer, nonce, 7, out _, out KeyAudience? audience));
        Assert.Equal(counts, audience!.Value.Means(id => id == "us", "203.0.113.5", s_own, remote));
    }

    [Fact]
    public void TheNamedServerCannotBeRewrittenOrLeftOut()
    {
        PlayerKey key = PlayerKey.Create();
        const string nonce = PlayerKey.BoundPrefix + "00112233";
        string[] parts = key.AnswerChallenge(nonce, 7, KeyAudience.Of("other", "198.51.100.66:7777")).Split(' ');
        Assert.Null(PlayerKey.CheckAnswer($"{parts[0]} {parts[1]} us 203.0.113.5", nonce, 7, out _, out _));
        Assert.Null(PlayerKey.CheckAnswer($"{parts[0]} {parts[1]}", nonce, 7, out string problem, out _));
        Assert.NotEmpty(problem);
    }

    [Fact]
    public void AnOldGamesAnswerAndAnOldServersChallengeStillWork()
    {
        PlayerKey key = PlayerKey.Create();
        const string bound = PlayerKey.BoundPrefix + "00112233";
        string old = key.PublicKey + " " + key.Sign(PlayerKey.ChallengeText(bound, 7));
        Assert.Equal(key.PublicKey, PlayerKey.CheckAnswer(old, bound, 7, out _, out KeyAudience? audience));
        Assert.Null(audience);
        Assert.Equal(2, key.AnswerChallenge("00112233", 7, KeyAudience.Of("us", null)).Split(' ').Length);
    }
}
