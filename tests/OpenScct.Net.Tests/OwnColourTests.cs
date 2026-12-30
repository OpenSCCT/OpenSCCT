using System;
using System.Linq;
using OpenScct.Net.Cosmetics;
using Xunit;

namespace OpenScct.Net.Tests;

public sealed class OwnColourTests
{
    private static readonly CosmeticItem[] Own = [.. CosmeticCatalog.All.Where(i => i.Own)];

    [Fact]
    public void ALookCarriesThreeColoursInTheRetiredGunsBytes()
    {
        CosmeticLook look = CosmeticLook.FromIds(CosmeticSide.Spy, ["spy.body.own#33FF20", "spy.light.own#80FF00", "spy.laser.own#FF00C8", "spy.pistol.golden"]);
        Assert.Equal(["spy.body.own#33FF20", "spy.light.own#80FF00", "spy.pistol.golden", "spy.laser.own#FF00C8"],
            CosmeticCatalog.SlotsOf(CosmeticSide.Spy).Select(s => look[s]!.Id));
        Assert.Equal(look, CosmeticLook.ParseHex(look.ToHex()));
        Assert.Equal(look, look.Validate(CosmeticSide.Spy, CosmeticUnlocks.All));
        Assert.Same(look[CosmeticSlot.Body], look[CosmeticSlot.Body]); // Views redress a model when the item is another one.

        // Taking the colours off leaves nothing behind.
        CosmeticLook plain = look.With(CosmeticSlot.Body, null).With(CosmeticSlot.Light, CosmeticCatalog.Find("spy.light.blue")).With(CosmeticSlot.Laser, null);
        Assert.Equal(CosmeticLook.FromIds(CosmeticSide.Spy, ["spy.light.blue", "spy.pistol.golden"]), plain);
    }

    [Fact]
    public void ColoursAndRetiredFinishesNeverReadEachOther()
    {
        CosmeticSlot[] retired = [.. Enum.GetValues<CosmeticSlot>().Where(CosmeticCatalog.IsRetired)];
        CosmeticLook look = CosmeticLook.FromIds(CosmeticSide.Merc, ["merc.ak47.golden", "merc.ar.golden", "merc.head.full"]);
        CosmeticLook own = look.With(CosmeticSlot.Body, CosmeticCatalog.Find("merc.body.own#5B5B5B")).With(CosmeticSlot.AK47, CosmeticCatalog.Find("merc.ak47.golden"));
        Assert.All(retired, slot => Assert.Null(own[slot]));
        Assert.Equal("merc.body.own#5B5B5B", own[CosmeticSlot.Body]!.Id);
        Assert.Equal(look[CosmeticSlot.GunAr], own[CosmeticSlot.GunAr]);
        Assert.Equal(look[CosmeticSlot.Headwear], own[CosmeticSlot.Headwear]);
        Assert.Equal(own, own.Validate(CosmeticSide.Merc, CosmeticUnlocks.All));
        Assert.Equal(look, look.Validate(CosmeticSide.Merc, CosmeticUnlocks.All));
    }

    [Fact]
    public void NoColourIsTooDarkWhoeverSendsIt()
    {
        foreach (CosmeticItem item in Own)
        {
            CosmeticItem black = CosmeticCatalog.Find(item.Id + "#000000")!;
            float least = item.Slot == CosmeticSlot.Body ? OwnColour.DarkestSuit / 255f : 1f;
            Assert.Equal(least, OwnColour.Hsv(black.Rgb).Value, 3);
            Assert.Equal(least, OwnColour.Hsv(OwnColour.In(item, 0x000012).Rgb).Value, 3);
            Assert.Equal(240f, OwnColour.In(item, 0x000012).Hue, 1); // Brighter, and still blue.
        }

        // A changed client can put any bytes into its look.
        var raw = new CosmeticLook(CosmeticLook.Default.With(CosmeticSlot.Light, CosmeticCatalog.Find("spy.light.own")).Packed);
        Assert.Equal(0xFFFFFFu, raw[CosmeticSlot.Light]!.Rgb);
        Assert.Equal("spy.light.own#FFFFFF", raw.Validate(CosmeticSide.Spy, CosmeticUnlocks.All)[CosmeticSlot.Light]!.Id);
    }

    [Theory]
    [InlineData("spy.body.own#33FF2")]
    [InlineData("spy.body.own#33FF2G")]
    [InlineData("spy.body.own#+3FF20")]
    [InlineData("spy.body.urban#33FF20")]
    [InlineData("#33FF20")]
    public void OtherWordsAreNoItem(string id) => Assert.Null(CosmeticCatalog.Find(id));

    [Fact]
    public void OnlyTheLastRankUnlocksThem()
    {
        Assert.Equal(5, Own.Length);
        Assert.All(Own, i => Assert.InRange(i.Bit, 0, CosmeticCatalog.MaxBit));
        Assert.DoesNotContain(Achievements.All, a => a.Rewards.Any(r => CosmeticCatalog.Find(r)!.Own));
        Assert.Empty(Progression.RankRewards(PlayerRank.FromXp(ProgressionK.MaxPrestige, PlayerRank.CapXp - 1)));
        Assert.Empty(Progression.RankRewards(PlayerRank.FromXp(ProgressionK.MaxPrestige - 1, PlayerRank.CapXp)));
        Assert.Equal(Own.Select(i => i.Id), Progression.RankRewards(PlayerRank.FromXp(ProgressionK.MaxPrestige, PlayerRank.CapXp)));

        var offline = new OfflineProgress { Prestige = ProgressionK.MaxPrestige, Xp = PlayerRank.CapXp };
        offline.Wear(CosmeticSide.Merc, CosmeticLook.FromIds(CosmeticSide.Merc, ["merc.light.own#00FFAA"]));
        Assert.Equal(["merc.light.own#00FFAA"], offline.Merc);
        Assert.Equal(0x00FFAAu, offline.Look(CosmeticSide.Merc)[CosmeticSlot.Light]!.Rgb);
        var fresh = new OfflineProgress();
        fresh.Wear(CosmeticSide.Merc, CosmeticLook.FromIds(CosmeticSide.Merc, ["merc.light.own#00FFAA"]));
        Assert.Empty(fresh.Merc);
        Assert.True(fresh.Unlock("merc.light.own#00FFAA")); // For free, on this PC only.
        Assert.Equal(["merc.light.own"], fresh.FreeUnlocks);
    }

    [Fact]
    public void TheyAreNotAmongTheReadyMadeFinishes()
    {
        foreach (CosmeticItem item in Own)
        {
            Assert.DoesNotContain(CosmeticCatalog.For(item.Side, item.Slot), i => i.Own);
            Assert.Same(item, OwnColour.ItemOf(item.Side, item.Slot));
        }

        Assert.Null(OwnColour.ItemOf(CosmeticSide.Spy, CosmeticSlot.Pistol));
    }
}
