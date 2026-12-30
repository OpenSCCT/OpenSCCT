using System.Linq;
using OpenScct.Net.Cosmetics;
using Xunit;

namespace OpenScct.Net.Tests;

/// <summary>The balaclavas: free for everyone, and unseen by the versions before them (up to 0.8.185).</summary>
public sealed class BalaclavaTests
{
    // Saved looks, bots, demos and other players' games hold these numbers.
    [Theory]
    [InlineData("merc.head.full", "10000")]
    [InlineData("merc.head.closed", "20000")]
    public void EachKeepsItsPlaceInTheLook(string id, string hex)
    {
        CosmeticLook look = CosmeticLook.FromIds(CosmeticSide.Merc, [id]);
        Assert.Equal(hex, look.ToHex());
        Assert.Equal(id, CosmeticLook.ParseHex(hex)[CosmeticSlot.Headwear]?.Id);
        Assert.True(look.With(CosmeticSlot.Headwear, null).IsDefault);
    }

    [Fact]
    public void AnOlderVersionSeesTheRestOfTheLookAndNoBalaclava()
    {
        CosmeticLook rest = CosmeticLook.FromIds(CosmeticSide.Merc, ["merc.body.desert", "merc.light.blue", "merc.ar.golden", "merc.smg.golden", "merc.shotgun.golden", "merc.famas.golden", "merc.magnum44.golden"]);
        Assert.Equal(7, CosmeticCatalog.SlotsOf(CosmeticSide.Merc).Count(slot => rest[slot] is not null));
        // Up to 0.8.185 a slot was read from the byte of its own number, among the items of that slot. This is what they had.
        CosmeticSlot[] old = [.. CosmeticCatalog.SlotsOf(CosmeticSide.Merc).Where(slot => slot != CosmeticSlot.Headwear)];
        Assert.Equal([0, 1, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14], old.Select(slot => (int)slot).Order());
        foreach (CosmeticItem balaclava in CosmeticCatalog.Balaclavas)
        {
            CosmeticLook look = rest.With(CosmeticSlot.Headwear, balaclava);
            // Only the byte of slot 2 changes. An old server reads the slots above and clears the others.
            Assert.Equal((rest.Packed, rest.Extra), (look.Packed & ~0xFF0000L, look.Extra));
            Assert.All(old, slot => Assert.Same(rest[slot], look[slot]));
            // An old client that reads it all the same finds no pistol finish with that number.
            Assert.Null(look[CosmeticSlot.Pistol]);
            long code = look.Packed >> 16 & 0xFF;
            Assert.DoesNotContain(CosmeticCatalog.All.Where(i => i.Slot == CosmeticSlot.Pistol), i => CosmeticLook.Default.With(CosmeticSlot.Pistol, i).Packed >> 16 == code);
        }
    }

    [Fact]
    public void TheyAreFreeForMercsAndNobodyElse()
    {
        Assert.All(CosmeticCatalog.Balaclavas, item =>
        {
            CosmeticLook look = CosmeticLook.Default.With(CosmeticSlot.Headwear, item);
            Assert.True(item.Free);
            Assert.True(CosmeticUnlocks.None.Has(item) && new CosmeticUnlocks([]).Has(item));
            Assert.Equal(look, look.Validate(CosmeticSide.Merc, CosmeticUnlocks.None));
            Assert.True(look.Validate(CosmeticSide.Spy, CosmeticUnlocks.All).IsDefault);
            Assert.Empty(CosmeticUnlocks.Of([item.Id]).ToBytes());
            Assert.DoesNotContain(item, CosmeticCatalog.All);
            Assert.DoesNotContain(Achievements.All, a => a.Rewards.Contains(item.Id));
        });
        Assert.All(CosmeticCatalog.All, item => Assert.False(item.Free));
        Assert.DoesNotContain(CosmeticSlot.Headwear, CosmeticCatalog.AccountSlotsOf(CosmeticSide.Merc));
        Assert.Equal(2, CosmeticCatalog.For(CosmeticSide.Merc, CosmeticSlot.Headwear).Count());
        Assert.Empty(CosmeticCatalog.For(CosmeticSide.Spy, CosmeticSlot.Headwear));
    }

    [Fact]
    public void AnOfflineRecordWearsOneWithoutAnUnlock()
    {
        var progress = new OfflineProgress();
        CosmeticLook look = CosmeticLook.Default.With(CosmeticSlot.Headwear, CosmeticCatalog.Balaclavas[0]);
        progress.Wear(CosmeticSide.Merc, look);
        Assert.Equal(look, progress.Look(CosmeticSide.Merc));
        Assert.False(progress.Unlock("merc.head.full"));
        Assert.Empty(progress.FreeUnlocks);
    }
}
