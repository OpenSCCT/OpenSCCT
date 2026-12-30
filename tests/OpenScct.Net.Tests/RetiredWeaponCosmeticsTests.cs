using System.Linq;
using OpenScct.Core.Engine;
using OpenScct.Net.Cosmetics;
using Xunit;

namespace OpenScct.Net.Tests;

/// <summary>The finishes and achievements of the added guns and pistols of releases up to 0.8.172 stay valid, and are not offered.</summary>
public sealed class RetiredWeaponCosmeticsTests
{
    [Fact]
    public void ASavedLookKeepsItsPistolFinishes()
    {
        var ids = new[] { "merc.ar.golden", "merc.suppressed.cryo", "merc.automatic.woodland", "merc.magnum44.golden", "merc.desert_eagle.blue_tiger", "merc.unsuppressed.cryo" };
        var look = CosmeticLook.FromIds(CosmeticSide.Merc, ids);
        Assert.NotEqual(0, look.Extra);
        Assert.Equal(look, CosmeticLook.ParseHex(look.ToHex()));
        Assert.Equal(look, look.Validate(CosmeticSide.Merc, CosmeticUnlocks.Of(ids)));
        Assert.Equal("merc.ar.golden", look[CosmeticSlot.GunAr]!.Id);
        Assert.Equal("merc.magnum44.golden", look[CosmeticSlot.Magnum44]!.Id);
        Assert.Equal("merc.unsuppressed.cryo", look[CosmeticSlot.Unsuppressed]!.Id);
    }

    [Fact]
    public void SavedBytesOfTheAddedGunsKeepTheirItemsAndRightsAndDressNoGun()
    {
        // A saved look with the golden rifle and a golden pistol, from before each added gun had its own finishes.
        var saved = CosmeticLook.ParseHex("ea0000000000003c000000");
        Assert.Equal("merc.ar.golden", saved[CosmeticSlot.GunAr]?.Id);
        Assert.Equal("merc.unsuppressed.golden", saved[CosmeticSlot.Unsuppressed]?.Id);
        var oldTicketBits = new byte[30];
        oldTicketBits[7] = 8; // bit 59
        oldTicketBits[29] = 2; // bit 233
        Assert.Equal(saved, saved.Validate(CosmeticSide.Merc, new CosmeticUnlocks(oldTicketBits)));

        string[] equipped = ["merc.ar.pyre", "merc.m4a1s.woodland", "merc.ak47.blue_tiger", "merc.galil.desert", "merc.famas.golden"];
        var look = CosmeticLook.FromIds(CosmeticSide.Merc, equipped);
        var ticket = new CosmeticUnlocks(CosmeticUnlocks.Of(equipped).ToBytes());
        Assert.Equal(look, CosmeticLook.ParseHex(look.ToHex()).Validate(CosmeticSide.Merc, ticket));
        Assert.Equal(equipped[4], look[CosmeticSlot.Famas]?.Id);
        Assert.Equal(equipped[0], look.WeaponItem("SBase.SWeaponDefense")?.Id);
        Assert.All(RetiredGuns.All, gun => Assert.Null(look.WeaponItem(gun.ClassPath)));
    }

    // The numbers of 0.8.172. Accounts, looks and replays hold them.
    [Theory]
    [InlineData("merc.suppressed.night_ops", CosmeticSlot.Suppressed, 6, 194)]
    [InlineData("merc.desert_eagle.golden", CosmeticSlot.DesertEagle, 9, 225)]
    [InlineData("merc.unsuppressed.night_ops", CosmeticSlot.Unsuppressed, 10, 226)]
    [InlineData("merc.unsuppressed.cryo", CosmeticSlot.Unsuppressed, 10, 227)]
    [InlineData("merc.m4a1s.woodland", CosmeticSlot.M4A1S, 11, 234)]
    [InlineData("merc.famas.golden", CosmeticSlot.Famas, 14, 257)]
    public void SlotsAndItemBitsStayReserved(string id, CosmeticSlot slot, int number, int bit)
    {
        CosmeticItem item = CosmeticCatalog.Find(id)!;
        Assert.Equal((slot, number, bit), (item.Slot, (int)item.Slot, item.Bit));
        Assert.True(CosmeticCatalog.IsRetired(item.Slot));
    }

    [Fact]
    public void NothingOffersTheRetiredWeaponsAndTheShockerStays()
    {
        Assert.Contains(CosmeticSlot.Pistol, CosmeticCatalog.ShownSlotsOf(CosmeticSide.Spy));
        Assert.Equal(CosmeticCatalog.SlotsOf(CosmeticSide.Spy), CosmeticCatalog.ShownSlotsOf(CosmeticSide.Spy));
        Assert.Equal([CosmeticSlot.Body, CosmeticSlot.Headwear, CosmeticSlot.Light, CosmeticSlot.GunAr, CosmeticSlot.GunSmg, CosmeticSlot.GunShotgun],
            CosmeticCatalog.ShownSlotsOf(CosmeticSide.Merc));
        Assert.Equal(15, CosmeticCatalog.SlotsOf(CosmeticSide.Merc).Count);
        Assert.Equal(1, CosmeticCatalog.ShownCount(["merc.magnum44.golden", "merc.ak47.golden", "spy.pistol.woodland", "nothing"]));

        Assert.Equal(30 + (6 * RetiredGuns.All.Count()), Achievements.All.Count(a => a.Retired));
        Assert.Equal(Achievements.All.Where(a => !a.Id.StartsWith("sidearm_", System.StringComparison.Ordinal) && !a.Id.StartsWith("primary_", System.StringComparison.Ordinal)), Achievements.Shown);
        // Nothing that can still be earned pays a finish for a gun that is gone, or needs a retired achievement.
        Assert.All(Achievements.Shown.SelectMany(a => a.Rewards), r => Assert.False(CosmeticCatalog.IsRetired(CosmeticCatalog.Find(r)!.Slot)));
        foreach (var pistol in RetiredSidearms.All)
        {
            Assert.Equal(8, CosmeticCatalog.For(CosmeticSide.Merc, (CosmeticSlot)(6 + (int)pistol.Kind)).Count());
            Assert.Equal(6, Achievements.All.Count(a => a.Id.StartsWith("sidearm_" + pistol.Id + "_", System.StringComparison.Ordinal)));
        }
    }

    [Fact]
    public void KillCountersKeepTheirPlacesInTheJoinTicket()
    {
        Assert.Equal(Enumerable.Range(7, 5), RetiredSidearms.All.Select(p => WeaponCareerCounters.IndexOf(p.CarryId)));
        string[] guns = ["Svm.M4A1S", "Svm.AK47", "Svm.Galil", "Svm.Famas"], later = ["Svm.CompactSMG", "Svm.PumpShotgun", "Svm.BoltRifle", "Svm.DesignatedMarksman"];
        Assert.Equal(Enumerable.Range(3, 4), guns.Select(WeaponCareerCounters.IndexOf));
        Assert.Equal(Enumerable.Range(12, 4), later.Select(WeaponCareerCounters.IndexOf));
    }
}
