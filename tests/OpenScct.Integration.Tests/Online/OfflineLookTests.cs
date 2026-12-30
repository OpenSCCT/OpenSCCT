using System.Linq;
using OpenScct.Net;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScct.Server;
using OpenScct.Server.Online;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

/// <summary>Cosmetics unlocked on the player's own PC are worn where no master is involved, and nowhere else.</summary>
public sealed class OfflineLookTests
{
    private static readonly CosmeticItem[] Suits = CosmeticCatalog.For(CosmeticSide.Spy, CosmeticSlot.Body).Take(2).ToArray();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Only_a_server_without_a_master_takes_offline_cosmetics(bool linked)
    {
        CosmeticLook first = CosmeticLook.Default.With(CosmeticSlot.Body, Suits[0]).With(CosmeticSlot.Laser, CosmeticCatalog.Find("spy.laser.green")), second = CosmeticLook.Default.With(CosmeticSlot.Body, Suits[1]).With(CosmeticSlot.Light, CosmeticCatalog.Find("spy.light.own#FF80C0"));
        CosmeticLook gun = CosmeticLook.Default.With(CosmeticSlot.GunAr, CosmeticCatalog.For(CosmeticSide.Merc, CosmeticSlot.GunAr).First());
        CosmeticLook free = CosmeticLook.Default.With(CosmeticSlot.Headwear, CosmeticCatalog.Balaclavas[1]);
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 7, SimLinkProfile.A);
        OnlineServerSettings settings = OnlineRig.Settings(MapCatalog.TestBox) with
        {
            AutoLaunch = false,
            // Nothing answers there: the link alone makes the server trust tickets only.
            Master = linked ? new MasterLinkSettings { Url = "http://127.0.0.1:9", Listed = false } : null,
        };
        using var server = new OnlineServer(network.Bind("server"), settings, clock.NowMicroseconds);
        using var rig = new OnlineRig(server, clock);
        OnlineClient client = rig.Add(new OnlineClient(JoinTarget.Custom("Test", () => network.Bind("client"), "server"),
            OnlineRig.ClientSettings("Player", 1) with
            {
                SpyLook = second.ToHex(), MercLook = free.With(CosmeticSlot.GunAr, gun[CosmeticSlot.GunAr]).ToHex(), OfflineSpyLook = first.ToHex(), OfflineMercLook = gun.ToHex(),
            }, rig.Now));
        Assert.True(rig.RunUntil(() => client.State == OnlineClientState.Lobby, 10));
        SessionPlayer player = Assert.Single(server.Players);
        Assert.Equal(!linked, client.Lobby.SidearmsUnrestricted);
        Assert.Equal(linked ? CosmeticLook.Default : first, player.SpyLook);
        Assert.Equal(linked ? free : gun, player.MercLook); // No ticket, so nothing but what is free.

        // Changed in the Armoury over the lobby. A spy item sent for the merc side is not worn on it.
        client.SetLook(first.ToHex(), "0", second.ToHex(), second.ToHex());
        rig.RunUntil(() => player.SpyLook == second, 2);
        Assert.Equal(linked ? CosmeticLook.Default : second, player.SpyLook);
        Assert.True(player.MercLook.IsDefault);
    }
}
