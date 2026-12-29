using System;
using System.Globalization;
using System.Linq;
using OpenScct.Core;
using OpenScctGame.Audio;
using OpenScctGame.Chat;
using OpenScctGame.Controls;
using OpenScctGame.Options;
using OpenScctGame.UI;
using Xunit;

namespace OpenScctGame.Logic.Tests;

public sealed class AccessibilityTests
{
    [Fact]
    public void DefaultsChangeNothing()
    {
        var s = new GameSettings();
        s.Clamp();
        AccessibilitySettings a = s.Accessibility;
        Assert.Equal(AccessibilitySettings.Original, a.TeamColours);
        Assert.Equal(AccessibilitySettings.FlashWhite, a.ShownFlash);
        Assert.Equal(AccessibilitySettings.CaptionsOff, a.Captions);
        Assert.Equal(100, a.TextSize);
        Assert.False(a.HighContrastHud || a.ReduceFlashing || a.ReduceMotion || a.MonoAudio || a.SpeakChat);
        Assert.Empty(a.Toggles);
    }

    [Fact]
    public void BadValuesAreRepaired()
    {
        var a = new AccessibilitySettings
        {
            TeamColours = "??", FlashbangColour = "black", Captions = null!, SpyColour = "#12ab9f", MercColour = "red", TextSize = 900,
            SpeakChatSpeed = 0, Toggles = ["use", "nonsense", "use", "fire"],
        };
        a.Clamp();
        Assert.Equal(AccessibilitySettings.Original, a.TeamColours);
        Assert.Equal(AccessibilitySettings.FlashBlack, a.FlashbangColour);
        Assert.Equal(AccessibilitySettings.CaptionsOff, a.Captions);
        Assert.Equal("12AB9F", a.SpyColour);
        Assert.Equal("FFA032", a.MercColour);
        Assert.Equal(150, a.TextSize);
        a.TextSize = 1;
        a.Clamp();
        Assert.Equal(50, a.TextSize);
        Assert.Equal(50, a.SpeakChatSpeed);
        Assert.Equal(["use", "fire"], a.Toggles);
        a.Toggles = null!;
        a.Clamp();
        Assert.Empty(a.Toggles);
    }

    [Fact]
    public void TheOldColourBlindPresetKeepsItsColours()
    {
        var a = new AccessibilitySettings { TeamColours = "BlueOrange" };
        a.Clamp();
        Assert.Equal(AccessibilitySettings.Deuteranopia, a.TeamColours);
        Assert.Equal(new TeamPalette("6EBEFF", "FFA032", "3C96FF"), a.Palette);
    }

    [Fact]
    public void OnlyTheOriginalLookHasNoPalette()
    {
        foreach (string mode in AccessibilitySettings.TeamColourModes)
            Assert.Equal(mode == AccessibilitySettings.Original, new AccessibilitySettings { TeamColours = mode }.Palette is null);
        var own = new AccessibilitySettings { TeamColours = AccessibilitySettings.Custom, SpyColour = "010203", MercColour = "040506", TeammateColour = "070809" };
        Assert.Equal(new TeamPalette("010203", "040506", "070809"), own.Palette);
    }

    // The matrices of Machado, Oliveira and Fernandes (2009) for a complete deficiency, on linear RGB.
    [Theory]
    [InlineData(AccessibilitySettings.Deuteranopia, new[] { .367322, .860646, -.227968, .280085, .672501, .047413, -.011820, .042940, .968881 })]
    [InlineData(AccessibilitySettings.Protanopia, new[] { .152286, 1.052583, -.204868, .114503, .786281, .099216, -.003882, -.048116, 1.051998 })]
    [InlineData(AccessibilitySettings.Tritanopia, new[] { 1.255528, -.076749, -.178779, -.078411, .930809, .147602, .004733, .691367, .303900 })]
    public void EachProfileKeepsTheSidesApartForItsDeficiency(string profile, double[] seen)
    {
        TeamPalette p = new AccessibilitySettings { TeamColours = profile }.Palette!.Value;
        double original = Distance("C8F7B8", "FFB644", seen);
        Assert.True(Distance(p.Spy, p.Merc, seen) > Math.Max(100, original * 2), $"{profile}: spies and mercenaries look alike");
        Assert.True(Distance(p.Teammate, p.Merc, seen) > 100, $"{profile}: teammates and mercenaries look alike");
    }

    /// <summary>How far apart two colours look (CIE76) to somebody with the deficiency.</summary>
    private static double Distance(string a, string b, double[] seen) =>
        Math.Sqrt(Lab(a, seen).Zip(Lab(b, seen), (x, y) => (x - y) * (x - y)).Sum());

    private static double[] Lab(string hex, double[] seen)
    {
        double[] rgb = [.. Enumerable.Range(0, 3).Select(i => int.Parse(hex.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0)
            .Select(c => c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4))];
        double[] s = [.. Enumerable.Range(0, 3).Select(r => Math.Clamp(seen[r * 3] * rgb[0] + seen[r * 3 + 1] * rgb[1] + seen[r * 3 + 2] * rgb[2], 0, 1))];
        static double F(double t) => t > .008856 ? Math.Cbrt(t) : 7.787 * t + 16.0 / 116;
        double x = F((.4124 * s[0] + .3576 * s[1] + .1805 * s[2]) / .9505), y = F(.2126 * s[0] + .7152 * s[1] + .0722 * s[2]),
            z = F((.0193 * s[0] + .1192 * s[1] + .9505 * s[2]) / 1.089);
        return [116 * y - 16, 500 * (x - y), 200 * (y - z)];
    }

    [Theory]
    [InlineData(AccessibilitySettings.FlashWhite, false, AccessibilitySettings.FlashWhite)]
    [InlineData(AccessibilitySettings.FlashWhite, true, AccessibilitySettings.FlashGrey)]
    [InlineData(AccessibilitySettings.FlashBlack, false, AccessibilitySettings.FlashBlack)]
    [InlineData(AccessibilitySettings.FlashBlack, true, AccessibilitySettings.FlashBlack)]
    public void ReducedFlashingOnlyReplacesWhite(string chosen, bool reduce, string shown) =>
        Assert.Equal(shown, new AccessibilitySettings { FlashbangColour = chosen, ReduceFlashing = reduce }.ShownFlash);

    [Fact]
    public void TogglesSwitchOnEachPress()
    {
        var latch = new ToggleLatch();
        Assert.True(latch.Press("bUsing"));
        Assert.True(latch.IsOn("BUSING"));
        Assert.False(latch.Press("bUsing"));
        Assert.False(latch.Any);

        var key = new ToggledKey();
        Assert.True(key.Update(true, true));
        Assert.True(key.Update(false, true));
        Assert.False(key.Update(true, true));
        Assert.False(key.Update(false, true));
        Assert.True(key.Update(true, false));
        Assert.False(key.Update(false, false));
    }

    [Fact]
    public void TogglesNameButtonsThatTheGameReads()
    {
        foreach (ToggleAction action in ToggleActions.All.Where(a => a.Input is not ("PushToTalk" or "TeamPushToTalk" or "Clutch")))
            Assert.Contains(ControlActions.All, a => a.Command.Split(' ', '|').Contains(action.Input));
    }

    [Theory]
    [InlineData("Interface.Objectifs.Alarme", "Alarm")]
    [InlineData("interface.objectifs.jingl_objectifTaken", "Objective taken")]
    [InlineData("Interface.Objectifs.Jingl_objectif", "Objective update")]
    [InlineData("Armes_impacts.Grenade.GR_FlashBang_explo", "Flashbang explodes")]
    [InlineData("Armes_impacts.Armes.LaserMine_BipExplo_Def", "Mine about to explode")]
    [InlineData("Armes_impacts.Armes.LaserMine_Explo", "Mine explodes")]
    [InlineData("Armes_impacts.Impacts.RA_impactShot_BreakG", "Glass breaks")]
    [InlineData("Armes_impacts.Gadgets.Cape_InOut", "Camo suit")]
    [InlineData("Armes_impacts.Gadgets.RA_Cape_damage", "Camo suit")]
    [InlineData("Sound_Persos.FootSteps.RA_FootDEFcharge_Water", "Heavy footsteps")]
    [InlineData("Sound_Persos.FootSteps.SW_FootRun", "Footsteps")]
    [InlineData("Sound_Persos.FootSteps.RA_FootLA_Generic", "Landing")]
    public void SoundsHaveWords(string path, string text) => Assert.Equal(text, SoundCaptions.Of(path)?.Text);

    [Fact]
    public void CaptionsLeaveOutOnesOwnMovementAndFollowTheLevel()
    {
        const string steps = "Sound_Persos.FootSteps.SW_FootRun", alarm = "Interface.Objectifs.Alarme";
        Assert.Null(CaptionFeed.For(steps, null, own: true, AccessibilitySettings.CaptionsAll));
        Assert.NotNull(CaptionFeed.For(steps, null, own: false, AccessibilitySettings.CaptionsAll));
        Assert.Null(CaptionFeed.For(steps, null, own: false, AccessibilitySettings.CaptionsImportant));
        Assert.NotNull(CaptionFeed.For(alarm, null, own: true, AccessibilitySettings.CaptionsImportant));
        Assert.Null(CaptionFeed.For(alarm, null, own: true, AccessibilitySettings.CaptionsOff));
        Assert.Null(CaptionFeed.For("Amb_Bank.wind", null, own: false, AccessibilitySettings.CaptionsAll));
    }

    [Fact]
    public void RepeatedCaptionsRefreshAndOldOnesGo()
    {
        var feed = new CaptionFeed();
        feed.Add(new SoundCaption("Alarm", true), 0);
        feed.Add(new SoundCaption("Alarm", true), 2);
        Assert.Equal(1, feed.Count);
        feed.Expire(4);
        Assert.Equal(1, feed.Count);
        for (int i = 0; i < 6; i++) feed.Add(new SoundCaption("Sound " + i, true), 4);
        Assert.Equal(CaptionFeed.Lines, feed.Count);
        Assert.Equal("Sound 5", feed[feed.Count - 1]);
        feed.Expire(4 + CaptionFeed.Seconds);
        Assert.Equal(0, feed.Count);
    }

    // The view looks along +Y, so +X is to the left.
    [Theory]
    [InlineData(0, 1000, 0, 0, 0)]
    [InlineData(-1000, 0, 0, 90, 0)]
    [InlineData(0, -1000, 0, 180, 0)]
    [InlineData(1000, 0, 0, -90, 0)]
    [InlineData(-1000, 1000, 0, 45, 0)]
    [InlineData(-1000, 0, 400, 90, 1)]
    [InlineData(1000, 0, -400, -90, -1)]
    [InlineData(0, 1000, 100, 0, 0)]
    [InlineData(0, 9000, 400, 0, 0)]
    public void ArrowsPointToTheSound(float x, float y, float z, float degrees, int level)
    {
        // A pitched view and whole turns change nothing.
        foreach (FRotator view in new[] { new FRotator(0, 16384, 0), new FRotator(-12000, 16384 - 65536, 0), new FRotator(9000, 16384 + 3 * 65536, 0) })
        {
            var listener = new Listener(new FVector(50, 60, 170), view, 70f);
            SoundDirection? direction = SoundDirection.Of(listener, new FVector(50 + x, 60 + y, 70 + z));
            Assert.Equal(level, direction?.Level);
            float turn = Assert.NotNull(direction?.Turn);
            Assert.True(Math.Abs(Math.IEEERemainder(turn * 180f / Math.PI - degrees, 360d)) < 0.1d, $"{turn}");
        }
    }

    [Fact]
    public void SoundsOverheadHaveNoSideAndOnesAtThePlayerNoDirection()
    {
        var listener = new Listener(FVector.Zero, FRotator.Zero, 0f);
        Assert.Equal(new SoundDirection(null, 1), SoundDirection.Of(listener, new FVector(60, 0, 500)));
        Assert.Equal(new SoundDirection(null, -1), SoundDirection.Of(listener, new FVector(0, 0, -500)));
        Assert.Null(SoundDirection.Of(listener, new FVector(20, 20, 60)));
    }

    [Fact]
    public void ARepeatedCaptionPointsToItsNewestPlace()
    {
        var feed = new CaptionFeed();
        var shot = new SoundCaption("Gunfire", true);
        HeardPlace first = new(new FVector(1, 0, 0)), second = new(new FVector(2, 0, 0));
        feed.Add(shot, 0);
        Assert.Null(feed.Place(0, 0));
        feed.Add(shot, 0, first);
        feed.Add(shot, 1, second);
        Assert.Same(second, feed.Place(0, 1));

        // The player's own shots have no place. They leave the other one's its time and no more.
        feed.Add(shot, 3);
        Assert.Same(second, feed.Place(0, 3));
        Assert.Null(feed.Place(0, 1 + CaptionFeed.Seconds));
        Assert.Equal(1, feed.Count);
    }

    [Fact]
    public void ChatIsReadPlainly()
    {
        Assert.Equal("Raven says: two mercs left", ChatWords.Of("Raven", "two\nmercs  left", false));
        Assert.Equal("Raven to team: help", ChatWords.Of("Raven", "help", true));
        Assert.Equal("Raven says: aaa", ChatWords.Of("Raven", new string('a', 90), false));
        Assert.Equal("", ChatWords.Of("Raven", " \n ", false));
        Assert.True(ChatWords.Of("Raven", string.Concat(Enumerable.Repeat("ab", 400)), false).Length <= ChatWords.Longest + 12);
    }

    private static KeyLayout Standard() => DefaultKeyLayout.ApplyProfile(DefaultKeyLayout.Create(), null, "Gadget");

    [Theory]
    [InlineData(OneHandedLayouts.LeftKeys)]
    [InlineData(OneHandedLayouts.RightKeys)]
    [InlineData(OneHandedLayouts.MouseOnly)]
    public void OneHandedLayoutsKeepEveryAction(string preset)
    {
        KeyLayout standard = Standard(), layout = Standard();
        OneHandedLayouts.Apply(layout, preset);
        foreach (string action in standard.Bindings.Keys.SelectMany(standard.Resolve).Select(a => a.Name).Distinct())
            Assert.True(layout.Bindings.Keys.Any(k => layout.Resolve(k).Any(a => a.Name == action)), action + " lost by " + preset);
        foreach (string key in layout.Bindings.Keys) Assert.True(BindingKey.TryParse(key, out _), key);
        foreach (string id in OneHandedLayouts.Toggles(preset)) Assert.Contains(ToggleActions.All, a => a.Id == id);

        // A saved layout comes back the same.
        KeyLayout saved = DefaultKeyLayout.ApplyProfile(DefaultKeyLayout.Create(), layout.ToIni(), "Gadget");
        Assert.Equal(layout.ToIni(), saved.ToIni());
    }

    [Fact]
    public void RightHandKeysSitAroundIjkl()
    {
        KeyLayout layout = Standard();
        OneHandedLayouts.Apply(layout, OneHandedLayouts.RightKeys);
        foreach ((string key, string button) in new[] { ("I", "BT_Up"), ("J", "BT_Left"), ("K", "BT_Down"), ("L", "BT_Right"), ("P", "bUsing") })
        {
            KeyAction action = Assert.Single(layout.Resolve(key));
            Assert.Equal(button, action.Name);
        }
    }
}
