using System.Linq;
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
        Assert.Equal(50, a.SpeakChatSpeed);
        Assert.Equal(["use", "fire"], a.Toggles);
        a.Toggles = null!;
        a.Clamp();
        Assert.Empty(a.Toggles);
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
        Assert.Contains(layout.Resolve("A"), a => a.Name == "HubSpy");
    }
}
