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
    public void Knock_out_time_grabs_and_the_Shocker_travel_in_the_setup_line_and_reach_the_match()
    {
        AlternateRules rules = (AlternateRules.Default with { On = true, ExtraHackSeconds = 30 }).WithKnockoutSeconds(12)
            .With(AlternateAbility.SpyNonLethalGrab, true).With(AlternateAbility.SpyShockerDisabled, true);
        string line = new LobbySetup { Alternate = rules }.ToOptions();
        Assert.True(Encoding.UTF8.GetByteCount(line) < 512);
        AlternateRules read = LobbySetup.FromOptions(line).Alternate;
        Assert.Equal(rules, read);

        var pd = USPersistentData.CreateInitialized();
        read.ApplyTo(pd, EGameMode.GM_Multi);
        Assert.Equal((12, true, true), ((int)pd.KnockoutSeconds, pd.NonLethalGrabs, pd.ShockerDisabled));
        (read with { On = false }).ApplyTo(pd, EGameMode.GM_Multi);
        Assert.Equal((7, false, false), ((int)pd.KnockoutSeconds, pd.NonLethalGrabs, pd.ShockerDisabled));
    }

    [Fact]
    public void The_cloak_switch_travels_is_saved_and_counts_only_in_alternate_mode()
    {
        AlternateRules off = (AlternateRules.Default with { On = true, CloakDisabled = true, ExtraHackSeconds = 30 }).WithKnockoutSeconds(12);
        string line = new LobbySetup { Alternate = off }.ToOptions();
        Assert.True(Encoding.UTF8.GetByteCount(line) < 512);
        Assert.Equal(off, LobbySetup.FromOptions(line).Alternate);
        Assert.Equal(off, JsonSerializer.Deserialize<AlternateRules>(JsonSerializer.Serialize(off)));
        Assert.Contains("no spy cloak", off.Describe());

        // On is the default, writes nothing and wins over an older setup.
        string on = new LobbySetup().ToOptions();
        Assert.DoesNotContain("SvmCloak", on);
        Assert.False(LobbySetup.FromOptions(on, new LobbySetup { Alternate = off }).Alternate.CloakDisabled);

        var pd = USPersistentData.CreateInitialized();
        off.ApplyTo(pd, EGameMode.GM_Multi);
        Assert.True(pd.CloakDisabled);
        (off with { On = false }).ApplyTo(pd, EGameMode.GM_Multi);
        Assert.False(pd.CloakDisabled);
    }

    [Fact]
    public void Remote_hacking_travels_is_saved_and_counts_only_in_alternate_mode()
    {
        // With every other added rule set, for the longest line.
        AlternateRules on = (AlternateRules.Default with { On = true, CloakDisabled = true, ExtraHackSeconds = 30, RemoteHacking = true })
            .WithKnockoutSeconds(12).WithMercWeapon(0, false).WithMercWeapon(2, false);
        string line = new LobbySetup { Alternate = on }.ToOptions();
        Assert.True(Encoding.UTF8.GetByteCount(line) < 512, $"{line.Length}: {line}");
        Assert.Equal(on, LobbySetup.FromOptions(line).Alternate);
        Assert.Equal(on, JsonSerializer.Deserialize<AlternateRules>(JsonSerializer.Serialize(on)));
        Assert.Contains("remote hacking", on.Describe());

        // Off is the default and writes nothing. A line or a file from before the rule reads as off.
        string old = new LobbySetup { Alternate = on with { RemoteHacking = false } }.ToOptions();
        Assert.EndsWith("?SvmCloak=0?SvmGunsOff=5", old);
        string only = (AlternateRules.Default with { On = true, RemoteHacking = true }).ToOptions();
        Assert.EndsWith("?SvmCloak=3", only);
        Assert.Equal((false, true), (AlternateRules.FromOptions(only, default).CloakDisabled, AlternateRules.FromOptions(only, default).RemoteHacking));
        Assert.False(LobbySetup.FromOptions(old, new LobbySetup { Alternate = on }).Alternate.RemoteHacking);
        Assert.False(JsonSerializer.Deserialize<AlternateRules>("{\"On\":true}").RemoteHacking);

        var pd = USPersistentData.CreateInitialized();
        on.ApplyTo(pd, EGameMode.GM_Multi);
        Assert.True(pd.RemoteHacking);
        (on with { On = false }).ApplyTo(pd, EGameMode.GM_Multi);
        Assert.False(pd.RemoteHacking);
    }

    [Fact]
    public void The_merc_gun_switches_travel_are_saved_and_count_only_in_alternate_mode()
    {
        // With every other added rule set, for the longest line.
        AlternateRules off = (AlternateRules.Default with { On = true, CloakDisabled = true, ExtraHackSeconds = 30 })
            .WithKnockoutSeconds(12).WithMercWeapon(0, false).WithMercWeapon(2, false);
        Assert.Equal((false, true, false), (off.MercWeaponAllowed(0), off.MercWeaponAllowed(1), off.MercWeaponAllowed(2)));
        string line = new LobbySetup { Alternate = off }.ToOptions();
        Assert.True(Encoding.UTF8.GetByteCount(line) < 512);
        Assert.Equal(off, LobbySetup.FromOptions(line).Alternate);
        Assert.Equal(off, JsonSerializer.Deserialize<AlternateRules>(JsonSerializer.Serialize(off)));
        Assert.Contains("no merc rifle, no merc shotgun", off.Describe());

        // All on is the default, writes nothing and wins over an older setup.
        string on = new LobbySetup().ToOptions();
        Assert.DoesNotContain("SvmGunsOff", on);
        Assert.Equal(0, LobbySetup.FromOptions(on, new LobbySetup { Alternate = off }).Alternate.MercWeaponsOff);

        var pd = USPersistentData.CreateInitialized();
        off.ApplyTo(pd, EGameMode.GM_Multi);
        Assert.Equal(0b101, pd.MercWeaponsOff);
        (off with { On = false }).ApplyTo(pd, EGameMode.GM_Multi);
        Assert.Equal(0, pd.MercWeaponsOff);
    }

    [Fact]
    public void One_merc_gun_always_stays_on()
    {
        AlternateRules last = AlternateRules.Default.WithMercWeapon(0, false).WithMercWeapon(1, false);
        Assert.True(last.IsLastMercWeapon(2));
        Assert.Equal(last, last.WithMercWeapon(2, false));
        // A changed file or setup line with all of them off, or with bits no gun has: the rifle stays.
        Assert.Equal(0b110, (AlternateRules.Default with { MercWeaponsOff = 0xFF }).MercWeaponsOff);
        string line = new LobbySetup { Alternate = last }.ToOptions().Replace("SvmGunsOff=3", "SvmGunsOff=7");
        Assert.Equal(0b110, LobbySetup.FromOptions(line).Alternate.MercWeaponsOff);
        Assert.Equal(0b110, JsonSerializer.Deserialize<AlternateRules>("""{"MercWeaponsOff":7}""").MercWeaponsOff);
    }

    [Fact]
    public void Older_rules_keep_the_stock_knock_out_grab_and_Shocker()
    {
        AlternateRules old = AlternateRules.FromOptions("?SvmAlt=11EEFFF4FF4", AlternateRules.Default);
        Assert.Equal(7, old.KnockoutSeconds);
        Assert.False(old.Has(AlternateAbility.SpyNonLethalGrab) || old.Has(AlternateAbility.SpyShockerDisabled));
        Assert.DoesNotContain("SvmKo", new LobbySetup().ToOptions());
        Assert.Equal((1, 30), (AlternateRules.Default.WithKnockoutSeconds(-5).KnockoutSeconds, AlternateRules.Default.WithKnockoutSeconds(99).KnockoutSeconds));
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
