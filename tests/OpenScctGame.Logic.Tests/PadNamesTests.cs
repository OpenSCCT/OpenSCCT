using OpenScctGame.Controls;
using OpenScctGame.Options;
using Xunit;

namespace OpenScctGame.Logic.Tests;

public sealed class PadNamesTests
{
    [Theory]
    [InlineData("bUsing", false, "A")]
    [InlineData("AltFire", false, "LT")]
    [InlineData("AltFire", true, "LT")]
    [InlineData("bHoldBreath", true, "LT")]
    [InlineData("bSpecialsChat", false, "Back")]
    [InlineData("SwitchBinocularVision", false, "LB + D-pad Down")]
    [InlineData("SwitchBinocularVision", true, "RB")]
    [InlineData("bUseBackToWall", false, "D-pad Down")]
    [InlineData("WheelUp", false, "D-pad Up")]
    [InlineData("WheelDown", true, "D-pad Down")]
    [InlineData("TeamPing", false, "LB + D-pad Up")]
    [InlineData("QuickChat", false, null)]
    public void EachPromptNamesTheDefaultButton(string command, bool merc, string? name) =>
        Assert.Equal(name, PadNames.ForCommand(new GameSettings(), command, merc));

    [Fact]
    public void ARebindAndAnOlderSavedCommandAreFound()
    {
        var settings = new GameSettings();
        settings.Pad.SpyButtons["A"] = "";
        settings.Pad.SpyButtons["RS"] = "bUsing";
        Assert.Equal("RS", PadNames.ForCommand(settings, "bUsing", merc: false));
        settings.Pad.SpyButtons["P1"] = "Action:zoomin";
        Assert.Equal("P1", PadNames.ForCommand(settings, "WheelUp", merc: false));
        settings.Pad.SpyButtons["P1"] = "";
        settings.Pad.SpyButtons["DpadUp"] = "Action:ping";
        Assert.Null(PadNames.ForCommand(settings, "WheelUp", merc: false));
    }

    [Fact]
    public void AHintNamesTheButtonAndFallsBackToTheKey()
    {
        KeyLayout layout = DefaultKeyLayout.ApplyProfile(DefaultKeyLayout.Create(), null, "Gadget");
        string hint = KeyTokens.ExpandHint(@"\USE \VISION1 \MOVEF", layout, merc: false,
            buttonName: id => PadNames.ForAction(new GameSettings(), id, merc: false));
        Assert.Equal("A D-pad Left W", hint);
    }
}
