using System;
using System.Linq;
using OpenScct.Net.Cosmetics;
using Xunit;

namespace OpenScct.Net.Tests;

public sealed class LaserCosmeticsTests
{
    private static CosmeticItem[] Lasers => CosmeticCatalog.For(CosmeticSide.Spy, CosmeticSlot.Laser).ToArray();

    // The retail beam's core, its faint edge, and the retail dot's rim and hot core.
    [Theory]
    [InlineData(173, 0, 0, LaserColour.DisplayPower)]
    [InlineData(24, 0, 0, LaserColour.DisplayPower)]
    [InlineData(222, 4, 0, LaserColour.DecodedPower)]
    [InlineData(255, 190, 90, LaserColour.DecodedPower)]
    public void EveryColourLooksAsBrightAsTheRetailRedAndNeverAddsLessLight(int r, int g, int b, float power)
    {
        float wanted = LaserColour.Brightness(r / 255f, g / 255f, b / 255f, power);
        CosmeticItem[] own = [.. new uint[] { 0, 0x0000FF, 0x000101, 0x7F0000, 0x20FF00, 0x8060FF, 0xFFFF00 }.Select(rgb => OwnColour.In(CosmeticCatalog.Find("spy.laser.own")!, rgb))];
        foreach (CosmeticItem item in Lasers.Concat(own))
        {
            (float nr, float ng, float nb) = LaserColour.Recolour(r / 255f, g / 255f, b / 255f, item.Rgb, power);
            Assert.InRange(LaserColour.Brightness(nr, ng, nb, power) - wanted, -0.1f, item.Own ? 25f : 20f); // A pure blue needs the most to give as much light.
            Assert.True(LaserColour.Luminance(nr, ng, nb, power) >= LaserColour.Luminance(r / 255f, g / 255f, b / 255f, power), item.Id);
            Assert.All(new[] { nr, ng, nb }, v => Assert.InRange(v, 0, 1));

            // What the texel adds to a picture that is already lit, in the picture's own display values.
            float shown = power / LaserColour.DisplayPower;
            Assert.True(LaserColour.Luminance(nr, ng, nb, shown) >= LaserColour.Luminance(r / 255f, g / 255f, b / 255f, shown) , item.Id);
        }
    }

    [Fact]
    public void BlackTexelsStayBlack() =>
        Assert.Equal((0f, 0f, 0f), LaserColour.Recolour(0, 0, 0, 0xFFFFFF, LaserColour.DisplayPower));

    [Fact]
    public void EachColourComesFromOneSpyAchievementAndTakesANewBit()
    {
        Assert.Equal(7, Lasers.Length);
        foreach (CosmeticItem item in Lasers)
        {
            Achievement from = Assert.Single(Achievements.All, a => a.Rewards.Contains(item.Id));
            Assert.StartsWith("spy_", from.Id, StringComparison.Ordinal);
        }

        // Bits of 0.8.172 end below the lasers: they are stored in accounts and tickets.
        Assert.Equal(CosmeticCatalog.All.Count(i => !i.Own) - Lasers.Length - 1, Lasers.Min(i => i.Bit));
        Assert.Equal("merc.famas.golden", CosmeticCatalog.ByBit(Lasers.Min(i => i.Bit) - 1)!.Id);
        Assert.InRange(Lasers.Max(i => i.Bit), 0, CosmeticCatalog.MaxBit);
    }

    [Fact]
    public void TheLaserLivesInTheLooksFreeByteAndLeavesTheRestAlone()
    {
        CosmeticLook old = CosmeticLook.FromIds(CosmeticSide.Spy, ["spy.body.woodland", "spy.light.blue", "spy.pistol.golden"]);
        CosmeticLook look = old.With(CosmeticSlot.Laser, CosmeticCatalog.Find("spy.laser.green"));
        Assert.Equal(old.Packed, look.Packed);
        Assert.Equal(0L, look.Extra & 0x00FFFFFFFFFFFFFF); // The bytes 0.8.172 knows.
        Assert.Equal(look, CosmeticLook.ParseHex(look.ToHex()));
        Assert.Equal(old, CosmeticLook.ParseHex(old.ToHex()));
        Assert.Equal(look, look.Validate(CosmeticSide.Spy, CosmeticUnlocks.All));

        // Not unlocked, or sent for the merc: only the laser goes.
        Assert.Equal(old, look.Validate(CosmeticSide.Spy, CosmeticUnlocks.Of(["spy.body.woodland", "spy.light.blue", "spy.pistol.golden"])));
        Assert.True(look.Validate(CosmeticSide.Merc, CosmeticUnlocks.All).IsDefault);
    }

    [Fact]
    public void AnItemFromANewerGameIsIgnored()
    {
        var newer = new CosmeticLook(0, 0xFFL << 56);
        Assert.Null(newer[CosmeticSlot.Laser]);
        Assert.True(newer.Validate(CosmeticSide.Spy, CosmeticUnlocks.All).IsDefault);
        Assert.Equal("spy.laser.blue", CosmeticLook.FromIds(CosmeticSide.Spy, ["spy.laser.plaid", "spy.laser.blue"])[CosmeticSlot.Laser]!.Id);
    }
}
