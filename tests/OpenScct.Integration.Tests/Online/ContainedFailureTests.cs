using System;
using System.Linq;
using System.Threading;
using OpenScct.Core.Engine;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.Server.Online;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

/// <summary>A bug in one session's code ends that session with a reason, not the program.</summary>
public sealed class ContainedFailureTests
{
    [Fact]
    public void AnErrorWhileTheGameHandlesAPacketEndsTheVisitWithAReason()
    {
        Assert.SkipWhen(WalkerRig.Maps.FindFolder(MapCatalog.TestBox) is null, "The TestBox fixture is not in this checkout.");
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 5, SimLinkProfile.A);
        using var rig = new OnlineRig(new OnlineServer(network.Bind("server"), OnlineRig.Settings(MapCatalog.TestBox) with { AutoLaunch = false }, clock.NowMicroseconds), clock);
        OnlineClient client = rig.Add(new OnlineClient(JoinTarget.Custom("Test server", () => network.Bind("player"), "server"),
            OnlineRig.ClientSettings("Player", 0), rig.Now));
        Assert.True(rig.RunUntil(() => client.State == OnlineClientState.Lobby && client.Lobby.Players.Count == 1, 10));
        client.Session!.SessionLineReceived += _ => throw new InvalidCastException("a bug in the game");
        rig.Server.Execute("say hello").ToList();
        Assert.True(rig.RunUntil(() => client.State == OnlineClientState.Failed, 5));
        Assert.Equal("The game could not read what the server sent, and closed the connection.", client.Error);
        Assert.True(rig.RunUntil(() => rig.Server.Players.Count == 0, 5));
    }

    [Fact]
    public void ARememberedRoundIsForgottenOnlyOnAnAnswer()
    {
        var retry = new RejoinRetry();
        int waited = 0;
        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(RejoinStep.AskAgain, retry.Decide(RejoinAnswer.NoAnswer));
            waited += retry.WaitSeconds;
        }

        Assert.InRange(waited, 60, 600);
        Assert.Equal(RejoinStep.AskAgain, retry.Decide(RejoinAnswer.NotListed));
        Assert.Equal(RejoinStep.Offer, retry.Decide(RejoinAnswer.Playing));
        Assert.Equal(RejoinStep.Forget, new RejoinRetry().Decide(RejoinAnswer.Over));

        var gone = new RejoinRetry();
        Assert.Equal(RejoinStep.AskAgain, gone.Decide(RejoinAnswer.NotListed));
        Assert.Equal(RejoinStep.AskAgain, gone.Decide(RejoinAnswer.NotListed));
        Assert.Equal(RejoinStep.Forget, gone.Decide(RejoinAnswer.NotListed));
    }
}
