using System.Linq;
using OpenScct.Net.Cosmetics;
using Xunit;

namespace OpenScct.Net.Tests;

public sealed class WhiteLightTests
{
    [Fact]
    public void WhiteTakesALookCodeOlderGamesReadAsRetail()
    {
        CosmeticItem white = CosmeticCatalog.Find("spy.light.white")!;
        Assert.Equal(CosmeticCatalog.All.Count(i => !i.Own) - 1, white.Bit);
        CosmeticLook look = CosmeticLook.Default.With(CosmeticSlot.Light, white);
        Assert.Equal(0xFFL << 8, look.Packed);
        Assert.Same(white, CosmeticLook.ParseHex(look.ToHex())[CosmeticSlot.Light]);

        // 0.8.172 numbers a light by its bit + 1. None of its lights has this code.
        Assert.NotEqual(CosmeticSlot.Light, CosmeticCatalog.ByBit(254)!.Slot);
        Assert.All(CosmeticCatalog.All.Where(i => i.Slot <= CosmeticSlot.Unsuppressed && i != white && !i.Own), i =>
            Assert.Equal(i.Bit + 1, (int)(byte)(((int)i.Slot < 8 ? CosmeticLook.Default.With(i.Slot, i).Packed
                : CosmeticLook.Default.With(i.Slot, i).Extra) >> (8 * ((int)i.Slot % 8)))));
        Assert.True(look.Validate(CosmeticSide.Spy, CosmeticUnlocks.None).IsDefault);
        Assert.Equal(look, look.Validate(CosmeticSide.Spy, CosmeticUnlocks.All));
    }

    [Fact]
    public void PacifistGivesItAndGildedGhostStillNeedsTheSame()
    {
        Assert.Equal("spy_pacifist", Assert.Single(Achievements.All, a => a.Rewards.Contains("spy.light.white")).Id);
        Assert.Equal(13, Achievements.All.Single(a => a.Id == "spy_gilded").Goal(new AccountProgress()).Target);
    }
}
