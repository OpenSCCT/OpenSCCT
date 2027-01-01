using System;
using OpenScctGame.Hud;
using Xunit;

namespace OpenScctGame.Logic.Tests;

/// <summary>The overall HUD colour (docs/HUD.md "HUD colour"): what moves, what stays and that the default changes nothing.</summary>
public sealed class HudPaletteTests
{
    private static (float R, float G, float B) Byte(int r, int g, int b) => (r / 255f, g / 255f, b / 255f);

    private static (float R, float G, float B) Map(string colour, (float R, float G, float B) c) => HudPalette.Map(colour, c.R, c.G, c.B);

    [Theory]
    [InlineData(HudPalette.ChaosTheory)]
    [InlineData("anything else")]
    public void TheNormalColourChangesNothing(string colour)
    {
        Assert.True(HudPalette.IsOriginal(colour));
        for (int r = 0; r <= 255; r += 17)
            for (int g = 0; g <= 255; g += 17)
                for (int b = 0; b <= 255; b += 17)
                    Assert.Equal(Byte(r, g, b), Map(colour, Byte(r, g, b)));
    }

    [Theory]
    [InlineData(HudPalette.PandoraTomorrow)]
    [InlineData(HudPalette.MercOrange)]
    [InlineData(HudPalette.DoubleAgent)]
    public void BothSidesTakeTheChosenColourAndKeepTheirBrightness(string colour)
    {
        (float R, float G, float B) spy = Map(colour, Byte(200, 247, 184)), merc = Map(colour, Byte(255, 182, 68));
        Assert.Equal(247f / 255f, Math.Max(spy.R, Math.Max(spy.G, spy.B)), 4);
        Assert.Equal(1f, Math.Max(merc.R, Math.Max(merc.G, merc.B)), 4);
        // The same hue and strength on both sides.
        Assert.Equal(merc.R, spy.R * 255f / 247f, 2);
        Assert.Equal(merc.G, spy.G * 255f / 247f, 2);
        Assert.Equal(merc.B, spy.B * 255f / 247f, 2);
        // A dimmed item stays as dim.
        (float R, float G, float B) dim = Map(colour, Byte(150, 185, 138));
        Assert.Equal(185f / 255f, Math.Max(dim.R, Math.Max(dim.G, dim.B)), 4);
    }

    [Fact]
    public void MercenaryOrangeLeavesTheMercHudAlone() =>
        Assert.Equal(Byte(255, 187, 69), Map(HudPalette.MercOrange, Byte(255, 187, 69)));

    [Theory]
    [InlineData(255, 255, 255)]
    [InlineData(200, 200, 200)]
    [InlineData(0, 0, 0)]
    [InlineData(255, 0, 0)]      // alarms, a hit
    [InlineData(192, 192, 0)]    // a locked objective
    [InlineData(200, 176, 49)]   // the low energy gauge
    [InlineData(207, 54, 10)]
    [InlineData(45, 149, 210)]
    public void ColoursThatAreNotTheHudsOwnStay(int r, int g, int b)
    {
        foreach (string colour in HudPalette.All) Assert.Equal(Byte(r, g, b), Map(colour, Byte(r, g, b)));
    }

    [Fact]
    public void ItemsWithAMeaningAreNamed()
    {
        foreach (string path in new[] { "Radar/IconEnemy1", "Radar/IconTeammate1", "Radar/Heart1", "ER/Computer/Desk", "GPO/0", "AlertMessage/Element1/fond",
            "Activity/3/victim", "TeammateNames/0", "ShockImmunity/fill", "Extras/Crosshair/2", "Console/0", "Fps", "Flash/white" })
            Assert.True(HudPalette.HasMeaning(path), path);
        foreach (string path in new[] { "Radar/cadre", "Energie/Energie", "Chrono/Chrono", "Extras/FireMode", "Reticule/inner", "Vision/Name", "Location" })
            Assert.False(HudPalette.HasMeaning(path), path);
    }
}
