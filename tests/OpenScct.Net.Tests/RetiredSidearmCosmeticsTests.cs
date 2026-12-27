using System.Linq;
using OpenScct.Core.Engine;
using OpenScct.Net.Cosmetics;
using Xunit;

namespace OpenScct.Net.Tests;

/// <summary>The finishes and achievements of the pistols of releases up to 0.8.172 stay valid, and are not offered.</summary>
public sealed class RetiredSidearmCosmeticsTests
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

    // The numbers of 0.8.172. Accounts, looks and replays hold them.
    [Theory]
    [InlineData("merc.suppressed.night_ops", CosmeticSlot.Suppressed, 6, 194)]
    [InlineData("merc.desert_eagle.golden", CosmeticSlot.DesertEagle, 9, 225)]
    [InlineData("merc.unsuppressed.night_ops", CosmeticSlot.Unsuppressed, 10, 226)]
    [InlineData("merc.unsuppressed.cryo", CosmeticSlot.Unsuppressed, 10, 227)]
    public void SlotsAndItemBitsStayReserved(string id, CosmeticSlot slot, int number, int bit)
    {
        CosmeticItem item = CosmeticCatalog.Find(id)!;
        Assert.Equal((slot, number, bit), (item.Slot, (int)item.Slot, item.Bit));
        Assert.True(CosmeticCatalog.IsRetired(item.Slot));
    }

    [Fact]
    public void NothingOffersThePistolsAndTheShockerStays()
    {
        Assert.Contains(CosmeticSlot.Pistol, CosmeticCatalog.ShownSlotsOf(CosmeticSide.Spy));
        Assert.Equal(CosmeticCatalog.SlotsOf(CosmeticSide.Spy), CosmeticCatalog.ShownSlotsOf(CosmeticSide.Spy));
        Assert.Equal(5, CosmeticCatalog.SlotsOf(CosmeticSide.Merc).Except(CosmeticCatalog.ShownSlotsOf(CosmeticSide.Merc)).Count());
        Assert.Equal(1, CosmeticCatalog.ShownCount(["merc.magnum44.golden", "spy.pistol.woodland", "nothing"]));

        Assert.Equal(30, Achievements.All.Count(a => a.Retired));
        Assert.Equal(Achievements.All.Where(a => !a.Id.StartsWith("sidearm_", System.StringComparison.Ordinal)), Achievements.Shown);
        // Nothing that can still be earned pays a finish for a gun that is gone, or needs a pistol achievement.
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
        Assert.Equal(12, WeaponCareerCounters.IndexOf("Svm.CompactSMG"));
    }
}
