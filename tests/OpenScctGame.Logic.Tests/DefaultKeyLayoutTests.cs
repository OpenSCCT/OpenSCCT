using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using OpenScctGame.Controls;
using Xunit;

namespace OpenScctGame.Logic.Tests;

public sealed class DefaultKeyLayoutTests
{
    [Fact]
    public void NoInstallFallbackIncludesInterfaceAndSecondaryGameplayControls()
    {
        KeyLayout layout = DefaultKeyLayout.Create();
        foreach ((string key, string action) in new[]
        {
            ("T", "PerformCoopMvt"), ("H", "bSpecialsChat"), ("L", "SwitchLaser"), ("V", "PrevStickyCam"),
            ("PageUp", "ZoomIn"), ("PageDown", "ZoomOut"), ("5", "BT_PrevItem"), ("6", "BT_NextItem"),
            ("F3", "DisplayDefaultControls"), ("F4", "DisplayHud"), ("F5", "Talk"), ("F6", "TeamTalk"),
            ("F7", "DisplayStrategicMap"), ("F8", "DisplaySessionStatus"), ("F9", "SwitchEnhancedReality"),
            ("F10", "ShowConnectedPlayers"), ("F11", "Quit"), ("Escape", "ShowMenu"),
        })
            Assert.Contains(layout.Resolve(key), part => part.Name == action);

        Assert.Equal(1, Assert.Single(layout.Resolve("F1")).Arg);
        Assert.Equal(2, Assert.Single(layout.Resolve("F2")).Arg);
        Assert.Equal(3, Assert.Single(layout.Resolve("Tab")).Arg);
    }

    [Theory]
    [InlineData("Default_kbd_0.ini", @"Desktop\Enhanced SCCT Versus v4.0 Public Beta 3")]
    [InlineData("Default_kbd_1.ini", @"Desktop\Enhanced SCCT Versus v4.0 Public Beta 3")]
    [InlineData("Default_kbd_0.ini", @"Desktop\Enhanced SCCT Versus 4.0 Beta 5")]
    [InlineData("Default_kbd_1.ini", @"Desktop\Enhanced SCCT Versus 4.0 Beta 5")]
    public void FallbackResolvesExactlyLikeOriginalLayoutWhenInstalled(string file, string folder)
    {
        string root = Environment.GetEnvironmentVariable("SVM_GAME")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), folder);
        string original = Path.Combine(root, "System", file);
        Assert.SkipUnless(File.Exists(original), "The reference game's stock keyboard layout is not installed.");
        KeyLayout stock = KeyLayout.Load(original);
        KeyLayout fallback = DefaultKeyLayout.Create();
        Assert.Equal(stock.Bindings.Keys.Where(key => stock.Resolve(key).Count > 0), fallback.Bindings.Keys);
        foreach (string key in fallback.Bindings.Keys) Assert.Equal(stock.Resolve(key), fallback.Resolve(key));
    }

    [Theory]
    [InlineData("Gadget", "NextGadget", "PreviousGadget")]
    [InlineData("Speed", "Run", "Walk")]
    public void FirstLoadAndReloadUseIdenticalCompleteLayouts(string mode, string up, string down)
    {
        KeyLayout stock = DefaultKeyLayout.Create();
        KeyLayout first = DefaultKeyLayout.ApplyProfile(stock, saved: null, mode);
        string snapshot = first.ToIni();
        KeyLayout reloaded = DefaultKeyLayout.ApplyProfile(stock, snapshot, mode);

        Assert.Equal(snapshot, reloaded.ToIni());
        Assert.Equal("ChangeGear", Assert.Single(reloaded.Resolve("I")).Name);
        Assert.Equal("TeamPing", Assert.Single(reloaded.Resolve("G")).Name);
        Assert.Equal("PushToTalk", Assert.Single(reloaded.Resolve("CapsLock")).Name);
        Assert.Equal("TeamPushToTalk", Assert.Single(reloaded.Resolve("Y")).Name);
        Assert.Equal("DisplaySessionStatus", Assert.Single(reloaded.Resolve("F8")).Name);
        Assert.Equal("ToggleVoiceMute", Assert.Single(reloaded.Resolve("M")).Name);
        Assert.Equal("Walk", Assert.Single(reloaded.Resolve("MiddleMouse")).Name);
        Assert.Equal(up, Assert.Single(reloaded.Resolve("MouseWheelUp")).Name);
        Assert.Equal(down, Assert.Single(reloaded.Resolve("MouseWheelDown")).Name);
        Assert.False(stock.Bindings.ContainsKey("I"));
        Assert.Equal("ChangeSpeed", Assert.Single(stock.Resolve("MiddleMouse")).Name);
    }

    [Fact]
    public void CompletePlayerSnapshotKeepsUnboundActionsAndRebindings()
    {
        KeyLayout changed = DefaultKeyLayout.ApplyProfile(DefaultKeyLayout.Create(), null, "Gadget");
        foreach (string key in new[] { "I", "G", "CapsLock", "Y", "M", "F8", "T" }) changed.Bind(key, "");
        changed.Bind("X", "PerformCoopMvt | CustomCommand 17");
        string saved = changed.ToIni();

        KeyLayout loaded = DefaultKeyLayout.ApplyProfile(DefaultKeyLayout.Create(), saved, "Gadget");

        Assert.Equal(saved, loaded.ToIni());
        Assert.Equal(new[] { "PerformCoopMvt", "CustomCommand" }, loaded.Resolve("X").Select(a => a.Name));
        Assert.Equal(17, loaded.Resolve("X")[1].Arg);
    }

    [Fact]
    public void LegacyOverlayKeepsCustomAdditionsAndDoesNotOverwriteOccupiedKeys()
    {
        const string overlay = """
            [Engine.Input]
            Aliases[0]=(Command="ChangeGear",Alias="MyGear")
            IK_J=MyGear
            IK_G=CustomGadget 9
            IK_CapsLock=CustomVoiceAction
            IK_U=PushToTalk
            IK_F8=CustomStatus
            """;
        KeyLayout loaded = DefaultKeyLayout.ApplyProfile(DefaultKeyLayout.Create(), overlay, "Gadget");

        Assert.False(loaded.Bindings.ContainsKey("I"));
        Assert.Equal(new[] { "ChangeGear" }, loaded.Resolve("J").Select(a => a.Name));
        Assert.Equal(new[] { "CustomGadget" }, loaded.Resolve("G").Select(a => a.Name));
        Assert.Equal("CustomVoiceAction", Assert.Single(loaded.Resolve("CapsLock")).Name);
        Assert.Equal(new[] { "PushToTalk" }, loaded.Resolve("U").Select(a => a.Name));
        Assert.Equal("CustomStatus", Assert.Single(loaded.Resolve("F8")).Name);
        Assert.Equal("ToggleVoiceMute", Assert.Single(loaded.Resolve("M")).Name);
    }

    [Theory]
    [InlineData("", "", "TeamPing")]
    [InlineData("SwapWeapon", "", "TeamPing")]
    [InlineData("CustomAction", "", "CustomAction")]
    [InlineData("", "TeamPing", "")]
    public void ASavedLayoutGetsThePingKeyOnlyWhenItIsFreeAndThePingHasNone(string g, string p, string expectedG)
    {
        KeyLayout saved = DefaultKeyLayout.ApplyProfile(DefaultKeyLayout.Create(), null, "Gadget");
        saved.Bind("G", g);
        saved.Bind("P", p);
        string before = saved.ToIni().Replace(DefaultKeyLayout.PingBindingMarker + "\n", "", StringComparison.Ordinal);
        KeyLayout loaded = DefaultKeyLayout.ApplyProfile(DefaultKeyLayout.Create(), before, "Gadget");
        Assert.Equal(expectedG, string.Join(",", loaded.Resolve("G").Select(a => a.Name)));

        // A ping that the player cleared stays cleared.
        loaded.Bind("G", "");
        Assert.Empty(DefaultKeyLayout.ApplyProfile(DefaultKeyLayout.Create(), loaded.ToIni(), "Gadget").Resolve("G"));
    }

    [Theory]
    [InlineData("DisplaySessionStatus | ToggleVoiceMute", "", "DisplaySessionStatus", "ToggleVoiceMute")]
    [InlineData("DisplaySessionStatus | ToggleVoiceMute", "CustomAction", "DisplaySessionStatus,ToggleVoiceMute", "CustomAction")]
    [InlineData("CustomAction | ToggleVoiceMute", "", "CustomAction,ToggleVoiceMute", "")]
    [InlineData("DisplaySessionStatus", "", "DisplaySessionStatus", "")]
    public void OnlyTheUntouchedMutePairOfASavedLayoutIsSplit(string f8, string m, string expectedF8, string expectedM)
    {
        KeyLayout saved = DefaultKeyLayout.ApplyProfile(DefaultKeyLayout.Create(), null, "Gadget");
        saved.Bind("F8", f8);
        saved.Bind("M", m);
        string before = saved.ToIni().Replace(DefaultKeyLayout.MuteBindingMarker + "\n", "", StringComparison.Ordinal);

        KeyLayout loaded = DefaultKeyLayout.ApplyProfile(DefaultKeyLayout.Create(), before, "Gadget");

        Assert.Equal(expectedF8, string.Join(',', loaded.Resolve("F8").Select(a => a.Name)));
        Assert.Equal(expectedM, string.Join(',', loaded.Resolve("M").Select(a => a.Name)));
        // A player who puts both on F8 again keeps them there.
        loaded.Bind("F8", "DisplaySessionStatus | ToggleVoiceMute");
        Assert.Equal(2, DefaultKeyLayout.ApplyProfile(DefaultKeyLayout.Create(), loaded.ToIni(), "Gadget").Resolve("F8").Count);
    }

    [Theory]
    [InlineData("Gadget")]
    [InlineData("Speed")]
    public void UntouchedDownloadedMercDefaultsAreRecognizedForEnhancedUpgrade(string wheelMode)
    {
        KeyLayout legacy = LegacyMercLayout();
        Assert.Equal("BT_Up", Assert.Single(legacy.Resolve("Up")).Name);
        Assert.Empty(legacy.Resolve("W"));
        KeyLayout saved = DefaultKeyLayout.ApplyProfile(legacy, DefaultKeyLayout.HubBindingMarker, wheelMode);
        string old = BeforeEnhancedDefaults(saved);
        Assert.True(DefaultKeyLayout.IsLegacyMercDefault(old, wheelMode));
        Assert.False(DefaultKeyLayout.IsLegacyMercDefault(saved.ToIni(), wheelMode));
        Assert.False(DefaultKeyLayout.IsLegacyMercDefault(DefaultKeyLayout.ApplyProfile(DefaultKeyLayout.Create(), null, wheelMode).ToIni(), wheelMode));
    }

    [Theory]
    [InlineData("Up", "")]
    [InlineData("G", "CustomAction")]
    [InlineData("E", "GadTorcheSwitch")]
    [InlineData("MouseX", "Axis aMouseX Speed=3.00")]
    public void OnePersonalMercBindingPreventsAutomaticDefaultUpgrade(string key, string command)
    {
        KeyLayout legacy = DefaultKeyLayout.ApplyProfile(LegacyMercLayout(), DefaultKeyLayout.HubBindingMarker, "Gadget");
        legacy.Bind(key, command);
        Assert.False(DefaultKeyLayout.IsLegacyMercDefault(BeforeEnhancedDefaults(legacy), "Gadget"));
    }

    [Fact]
    public void ScreenshotKeyIsAddedOnceAndNeverTakesAUsedKey()
    {
        static string? KeyOf(KeyLayout l) => l.Bindings.Keys.SingleOrDefault(k => l.Resolve(k).Any(a => a.Name == DefaultKeyLayout.ScreenshotCommand));
        KeyLayout fresh = DefaultKeyLayout.ApplyProfile(DefaultKeyLayout.Create(), null, "Gadget");
        Assert.Equal(DefaultKeyLayout.ScreenshotKey, KeyOf(fresh));
        // A layout saved before the action existed gains it; one where the player cleared it stays cleared.
        string before = fresh.ToIni().Replace(DefaultKeyLayout.ScreenshotBindingMarker + "\n", "", StringComparison.Ordinal)
            .Replace("IK_PrintScrn=Screenshot\n", "", StringComparison.Ordinal);
        Assert.Equal(DefaultKeyLayout.ScreenshotKey, KeyOf(DefaultKeyLayout.ApplyProfile(DefaultKeyLayout.Create(), before, "Gadget")));
        fresh.Bind(DefaultKeyLayout.ScreenshotKey, "");
        Assert.Null(KeyOf(DefaultKeyLayout.ApplyProfile(DefaultKeyLayout.Create(), fresh.ToIni(), "Gadget")));
        KeyLayout used = DefaultKeyLayout.ApplyProfile(DefaultKeyLayout.Create(), before + "IK_PrintScrn=CustomAction\n", "Gadget");
        Assert.Equal("CustomAction", Assert.Single(used.Resolve(DefaultKeyLayout.ScreenshotKey)).Name);
    }

    // Released Merc defaults predate both the Enhanced migration and the hub actions of 2026.
    private static string BeforeEnhancedDefaults(KeyLayout layout) => layout.ToIni()
        .Replace(DefaultKeyLayout.EnhancedDefaultsMarker + "\n", "", StringComparison.Ordinal)
        .Replace(DefaultKeyLayout.HubBindingMarker + "\n", "", StringComparison.Ordinal);

    // Captured from the installed public shared pack, whose vanilla merc layout caused the report.
    private static KeyLayout LegacyMercLayout([CallerFilePath] string source = "") =>
        KeyLayout.Load(Path.Combine(Path.GetDirectoryName(source)!, "Fixtures", "legacy-merc-default.ini"));
}
