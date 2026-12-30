using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using OpenScct.Core;
using OpenScct.Game.SBase;
using OpenScct.Master;
using OpenScct.Net;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScct.Server.Online;
using OpenScct.Server;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

public sealed class LiveAppearanceResetTests
{
    [Fact]
    public void ConnectedPlayerReceivesResetWithoutRejoiningAndStaleSnapshotsCannotRestoreIt()
    {
        using var store = AccountStore.Open(":memory:");
        long id = store.GetOrCreate("live-reset").Id;
        store.SetRank(id, 1, 55);
        Assert.True(store.UpdateAppearance(id, new AppearanceUpdateRequest
        {
            ExpectedRevision = store.Appearance(id).Revision, Title = "prestige_1", Merc = ["merc.unsuppressed.cryo"],
        }).Success);
        var original = store.LiveAppearance(id);
        // The balaclava is free and no part of the account, so nothing the account does takes it off.
        CosmeticLook balaclava = CosmeticLook.Default.With(CosmeticSlot.Headwear, CosmeticCatalog.Balaclavas[0]);
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 7, SimLinkProfile.A);
        var settings = OnlineRig.Settings(MapCatalog.TestBox) with
        {
            Dedicated = false, HostKey = "host-key", AutoLaunch = false, MinPlayersToLaunch = 1,
            HostAccount = new HostAccount(id, "LiveReset"),
        };
        using var server = new OnlineServer(network.Bind("server"), settings, clock.NowMicroseconds);
        using var rig = new OnlineRig(server, clock);
        var target = JoinTarget.Custom("Test", () => network.Bind("client"), "server");
        var client = rig.Add(new OnlineClient(target, OnlineRig.ClientSettings("LiveReset", 1) with { HostKey = "host-key", MercLook = balaclava.ToHex() }, rig.Now));
        Assert.True(rig.RunUntil(() => client.State == OnlineClientState.Lobby, 10));
        var player = Assert.Single(server.Players);
        Assert.Equal(id, player.AccountId);
        void Apply(LiveAccountAppearance snapshot) => typeof(OnlineServer).GetMethod("ApplyAccountAppearances", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(server, [new Dictionary<long, LiveAccountAppearance> { [id] = snapshot }]);
        Apply(original);
        Assert.Equal((CosmeticCatalog.Balaclavas[0], "merc.unsuppressed.cryo"), (player.MercLook[CosmeticSlot.Headwear], player.MercLook[CosmeticSlot.Unsuppressed]?.Id));
        Assert.True(rig.RunUntil(() => client.Lobby.Local?.Map == MapState.Ok, 10));
        client.Launch();
        Assert.True(rig.RunUntil(() => client.State == OnlineClientState.Match && player.Slot?.Controller?.PlayerReplicationInfo is not null && client.Session?.LocalPlayer?.PlayerReplicationInfo is not null, 20));
        // Apply the same snapshot once the live pawn exists as the join path would.
        var pri = player.Slot!.Controller!.PlayerReplicationInfo!;
        Assert.NotNull(pri);
        Assert.NotEqual(0, pri.SvmLook | pri.SvmLookExtra);
        store.SetRank(id, 1, 1);
        var reset = store.LiveAppearance(id);
        Apply(reset);
        Assert.True(rig.RunUntil(() => client.Session?.LocalPlayer?.PlayerReplicationInfo?.SvmRank == reset.Rank, 5));
        Assert.Equal(balaclava.Packed, pri.SvmLook);
        Assert.Equal(0, pri.SvmLookExtra);
        Assert.Equal(balaclava.Packed, client.Session!.LocalPlayer!.PlayerReplicationInfo!.SvmLook);
        Assert.Equal(0, client.Session.LocalPlayer.PlayerReplicationInfo.SvmLookExtra);
        Assert.Equal(original.Appearance.Revision + 1, reset.Appearance.Revision);
        Assert.Equal(balaclava, player.MercLook);
        Assert.Equal(reset.Rank, player.Rank);
        Assert.Equal(1, OpenScct.Net.Cosmetics.PlayerRank.Unpack(player.Rank).Level);
        Assert.Equal(-1, OpenScct.Net.Cosmetics.PlayerRank.Unpack(player.Rank).TitleBit);
        Apply(original);
        Assert.Equal(balaclava, player.MercLook);
        Assert.Equal(reset.Rank, player.Rank);
        Assert.Same(player, Assert.Single(server.Players));
        Assert.Equal(OnlineClientState.Match, client.State);
    }
}
