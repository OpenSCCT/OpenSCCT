using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server.Online;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

/// <summary>A launched online match on a real map: what the host set up reaches the server's actors and the client's.</summary>
public sealed class ModeSettingsNetworkTests
{
    private static List<T> All<T>(World world)
        where T : Actor
    {
        var list = new List<T>();
        foreach (T actor in world.Level.AllActors<T>()) list.Add(actor);
        return list;
    }

    private static (OnlineRig Rig, OnlineClient Spy) Launch(string map, LobbySetup setup)
    {
        Assert.SkipWhen(WalkerRig.Maps.FindFolder(map) is null, map + " is not in the content this checkout reads.");
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 11, SimLinkProfile.B);
        var server = new OnlineServer(network.Bind("server"),
            OnlineRig.Settings(map) with { Setup = setup, MinPlayersToLaunch = 1, AutoLaunch = false, LoadTimeoutSeconds = 60 }, clock.NowMicroseconds);
        var rig = new OnlineRig(server, clock);
        int n = 0;
        var target = JoinTarget.Custom("Test server", () => network.Bind("Spy-" + (n++).ToString(CultureInfo.InvariantCulture)), "server");
        OnlineClient spy = rig.Add(new OnlineClient(target, OnlineRig.ClientSettings("Spy", 0), rig.Now));
        Assert.True(rig.RunUntil(() => spy.Lobby.Local is { Map: MapState.Ok }, 15), server.Status());
        spy.SetReady(true);
        Assert.True(rig.RunUntil(() => spy.Lobby.CanStart, 5), server.Status());
        spy.Launch();
        Assert.True(rig.RunUntil(() => spy.State == OnlineClientState.Match, 60), server.Status());
        rig.RunUntil(() => false, 8);
        return (rig, spy);
    }

    [Theory]
    [InlineData(true, 5, 5)]
    [InlineData(true, 0, 0)]
    [InlineData(false, 5, 0)]
    public void Extra_hack_time_reaches_the_terminals_on_both_machines(bool alternate, byte extra, int added)
    {
        LobbySetup setup = OnlineRig.Settings("SteeE").Setup with
        {
            Alternate = AlternateRules.Default with { On = alternate, ExtraHackSeconds = extra },
        };
        (OnlineRig rig, OnlineClient spy) = Launch("SteeE", setup);
        using (rig)
        {
            var server = All<SComputerObjectiveTrigger>(rig.Server.Host.World).Where(t => t.bActive).ToList();
            var client = All<SComputerObjectiveTrigger>(spy.Session!.World!).Where(t => t.bActive).ToList();
            Assert.NotEmpty(server);
            Assert.Equal(server.Count, client.Count);
            Assert.All(server.Concat(client), t => Assert.Equal(10 + added, t.DominationCaptureTime));
            Assert.All(server.Concat(client), t => Assert.Equal(10 + added, t.CaptureTime));
        }
    }

    [Fact]
    public void The_client_shows_the_disks_the_server_put_in_play()
    {
        LobbySetup setup = OnlineRig.Settings("AquaE").Setup with { Mode = EGameMode.GM_DiskHunt, Disks = 6, DisksToWin = 4, DisksMax = 30 };
        (OnlineRig rig, OnlineClient spy) = Launch("AquaE", setup);
        using (rig)
        {
            GameReplicationInfo gri = Assert.Single(All<GameReplicationInfo>(spy.Session!.World!));
            Assert.Equal(6, gri.NumDisks);
            Assert.Equal(4, gri.NumDisksToWin);
            Assert.Equal(6, All<SDisk>(rig.Server.Host.World).Count(d => d.bActive));
            Assert.Equal(6, All<SDisk>(spy.Session!.World!).Count(d => d.bActive));
            Assert.All(All<SDisk>(spy.Session!.World!).Where(d => d.bActive), d => Assert.False(d.bHidden));
        }
    }
}
