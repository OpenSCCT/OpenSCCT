using System.Text;
using System.Text.Json;
using OpenScct.Core;
using OpenScct.Game.SBase;
using OpenScct.Server.Online;
using Xunit;

namespace OpenScct.Integration.Tests;

public sealed class HackTimeSessionOptionTests
{
    /// <summary>Clone and Mine Hack are allowed like the other gadgets: by default, in rules older than them and once asked for.</summary>
    [Fact]
    public void TheAddedGadgetsAreAllowedUnlessTheHostTurnsThemOff()
    {
        AlternateRules rules = AlternateRules.Default with { On = true };
        Assert.True(rules.GadgetAllowed(0, 8) && rules.GadgetAllowed(0, 9));
        AlternateRules old = AlternateRules.FromOptions("?SvmAlt=11EEFFF4FF4", AlternateRules.Default);
        Assert.True(old.On && old.GadgetAllowed(0, 8) && old.GadgetAllowed(0, 9));
        AlternateRules off = AlternateRules.FromOptions("?SvmAlt=11EEFFF4FF40", AlternateRules.Default);
        Assert.False(off.GadgetAllowed(0, 8) || off.GadgetAllowed(0, 9));
        Assert.Equal(old, off.WithAdditionalGadgets());
    }

    private static LobbySetup With(byte seconds, bool on = true) =>
        new() { Alternate = AlternateRules.Default with { On = on, ExtraHackSeconds = seconds } };

    [Fact]
    public void The_default_adds_nothing_and_writes_nothing()
    {
        Assert.Equal(0, AlternateRules.Default.ExtraHackSeconds);
        Assert.DoesNotContain("SvmHack", new LobbySetup().ToOptions());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(30)]
    public void The_setup_line_carries_it(byte seconds)
    {
        string line = With(seconds).ToOptions();
        Assert.Equal(seconds, LobbySetup.FromOptions(line).Alternate.ExtraHackSeconds);
        Assert.True(Encoding.UTF8.GetByteCount(line) < 512);
    }

    [Fact]
    public void A_line_without_it_turns_it_off_even_over_an_older_setup() =>
        Assert.Equal(0, LobbySetup.FromOptions(With(0).ToOptions(), With(20)).Alternate.ExtraHackSeconds);

    [Fact]
    public void Values_stay_in_range()
    {
        Assert.Equal(30, With(200).Alternate.Clamped().ExtraHackSeconds);
        Assert.Equal(30, LobbySetup.FromOptions(With(1).ToOptions().Replace("SvmHack=1", "SvmHack=900")).Alternate.ExtraHackSeconds);
        Assert.Equal(0, LobbySetup.FromOptions(With(1).ToOptions().Replace("SvmHack=1", "SvmHack=-4")).Alternate.ExtraHackSeconds);
    }

    [Fact]
    public void Saved_rules_keep_it_and_older_saves_read_as_none()
    {
        AlternateRules rules = With(12).Alternate;
        string json = JsonSerializer.Serialize(rules);
        Assert.Equal(12, JsonSerializer.Deserialize<AlternateRules>(json).ExtraHackSeconds);
        Assert.Equal(0, JsonSerializer.Deserialize<AlternateRules>(json.Replace("\"ExtraHackSeconds\":12", "\"Old\":12")).ExtraHackSeconds);
    }

    [Fact]
    public void Only_alternate_mode_hands_it_to_the_match()
    {
        var pd = USPersistentData.CreateInitialized();
        With(7).Alternate.ApplyTo(pd, EGameMode.GM_Multi);
        Assert.Equal(7, pd.ExtraHackSeconds);
        With(7, on: false).Alternate.ApplyTo(pd, EGameMode.GM_Multi);
        Assert.Equal(0, pd.ExtraHackSeconds);
    }
}
