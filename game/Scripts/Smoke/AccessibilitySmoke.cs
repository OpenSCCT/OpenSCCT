using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScctGame.Audio;
using OpenScctGame.Controls;
using OpenScctGame.Hud;
using OpenScctGame.Hud.Magma;
using OpenScctGame.Options;
using OpenScctGame.Play.Session;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=accessibility</c>: the Accessibility page (names for a screen reader, team colours, one-handed keys),
/// the mono output, the flash fill, captions and the menus' size. With a window and <c>SVM_PLAY_SHOTS</c> it saves the page.
/// </summary>
public sealed class AccessibilitySmoke : SmokeTest
{
    public const string TestName = "accessibility";

    private readonly List<string> _failures = [];
    private OptionsMenu? _menu;
    private int _step, _frames;
    private bool _voice;

    public override string Name => TestName;

    public override SmokeResult Step(SmokeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Window root = context.Tree.Root;
        if (_menu is null)
        {
            _menu = (OptionsMenu)FrontEnd.ShowOptions(context.Tree);
            return SmokeResult.Running;
        }

        // Rebuilt pages and layout need a few frames to settle.
        if (++_frames % 6 != 0) return SmokeResult.Running;
        switch (_step++)
        {
            case 0:
                Open();
                CheckNames();
                CheckFlash();
                CheckCaptions();
                CheckMono();
                // Silent, and not a failure: a machine without voices has none.
                _voice = Chat.ChatSpeech.Test(new AccessibilitySettings { SpeakChatVolume = 0 });
                break;
            case 1:
                MenuPage.Shot(root, "accessibility-top");
                Choose("access.team_colours", Array.IndexOf(AccessibilitySettings.TeamColourModes, AccessibilitySettings.Custom));
                break;
            case 2:
                Open();
                Expect(Find("access.spy_colour") is not null, "own colours show their pickers");
                MenuPage.Shot(root, "accessibility-own-colours");
                Scroll(0.5f);
                break;
            case 3:
                MenuPage.Shot(root, "accessibility-middle");
                Scroll(1f);
                break;
            case 4:
                MenuPage.Shot(root, "accessibility-bottom");
                Button? right = _menu.FindChild("OneHanded_" + OneHandedLayouts.RightKeys, true, false) as Button;
                Expect(right is not null, "a button for each one-handed layout");
                right?.EmitSignal(BaseButton.SignalName.Pressed);
                break;
            case 5:
                Button? yes = root.FindChildren("*", nameof(Button), true, false).OfType<Button>()
                    .FirstOrDefault(b => b.Text == "Replace" && b.IsVisibleInTree());
                Expect(yes is not null, "a layout asks before it replaces the keys");
                yes?.EmitSignal(BaseButton.SignalName.Pressed);
                break;
            case 6:
                Open();
                Expect(Find("access.toggle_use") is BaseButton { ButtonPressed: true }, "the right hand layout turns the interact toggle on");
                Expect(!SettingsStore.Current.Accessibility.Toggled("use"), "nothing is saved before Apply");
                CheckTextSize(root);
                break;
            case 7:
                MenuPage.Shot(root, "accessibility-large-text");
                SettingsStore.Reset();
                return _failures.Count == 0
                    ? SmokeResult.Pass($"page, screen reader names, one-handed keys, flash, captions, mono and menu size; system voice: {_voice}")
                    : SmokeResult.Fail(string.Join("; ", _failures));
        }

        return SmokeResult.Running;
    }

    private void Open()
    {
        TabContainer tabs = _menu!.Tabs!;
        int page = Enumerable.Range(0, tabs.GetTabCount()).FirstOrDefault(i => tabs.GetTabTitle(i) == "Accessibility", -1);
        Expect(page >= 0, "an Accessibility tab");
        if (page >= 0) tabs.CurrentTab = page;
    }

    private Control? Find(string key) => _menu!.Controls.GetValueOrDefault(key);

    private void Choose(string key, int index)
    {
        if (Find(key) is not OptionButton choice) { Expect(false, key + " is a choice"); return; }
        choice.Select(index);
        choice.EmitSignal(OptionButton.SignalName.ItemSelected, index);
    }

    private void Scroll(float share)
    {
        foreach (ScrollContainer s in _menu!.Tabs!.GetCurrentTabControl().FindChildren("*", nameof(ScrollContainer), true, false).OfType<ScrollContainer>())
            s.ScrollVertical = (int)(s.GetVScrollBar().MaxValue * share);
    }

    private void CheckNames()
    {
        string[] keys =
        [
            "access.team_colours", "access.high_contrast", "access.text_size", "access.flash_colour", "access.reduce_flashing",
            "access.reduce_motion", "access.captions", "access.mono", "access.speak_chat", "access.speak_volume", "access.toggle_use",
        ];
        foreach (string key in keys)
        {
            Control? control = Find(key);
            Expect(control is not null, key + " is on the page");
            if (control is not null) Expect(control.AccessibilityName.Length > 0, key + " has a name for a screen reader");
        }
    }

    private void CheckFlash()
    {
        var filter = new HudAccessibilityFilter();
        var white = new MagmaDrawItem { Path = "Flash/Flash/plein", Points = new Vector2[4], Uvs = new Vector2[4], Colors = [.. Enumerable.Repeat(new Color(1f, 1f, 1f, 0.5f), 4)] };
        MagmaDrawItem[] items = [white];
        Expect(ReferenceEquals(filter.Apply(items, new Vector2(1280, 720), null, null), items), "the original flash is left alone");
        foreach ((string mode, float level) in new[] { (AccessibilitySettings.FlashBlack, 0f), (AccessibilitySettings.FlashGrey, 46f / 255f) })
        {
            AccessibilityView.Apply(new AccessibilitySettings { FlashbangColour = mode });
            Color shown = filter.Apply(items, new Vector2(1280, 720), null, null)[0].Colors[0];
            Expect(Math.Abs(shown.R - level) < 0.01f, $"{mode} flash is {level} ({shown.R})");
            Expect(shown.A > 0.5f && shown.A < 1f, $"{mode} flash hides at least as much as white ({shown.A})");
        }

        Expect(white.Colors[0].R == 1f, "the page's own flash item is not changed");
        Expect(HudAccessibilityFilter.DarkFill(0f) == 0f && HudAccessibilityFilter.DarkFill(1f) == 1f, "a dark flash starts and ends with the white one");
        AccessibilityView.Apply(SettingsStore.Current.Accessibility);
    }

    private void CheckCaptions()
    {
        var captions = new HudCaptions { Clock = () => 10d };
        captions.Heard("Interface.Objectifs.Alarme", null, false);
        Expect(captions.Feed.Count == 0, "no captions unless they are on");
        AccessibilityView.Apply(new AccessibilitySettings { Captions = AccessibilitySettings.CaptionsImportant });
        captions.Heard("Interface.Objectifs.Alarme", null, false);
        Expect(captions.Feed.Count == 1, "an alarm has a caption");
        AccessibilityView.Apply(SettingsStore.Current.Accessibility);
    }

    private void CheckMono()
    {
        int Effects() => Enumerable.Range(0, AudioServer.GetBusEffectCount(0)).Count(i => AudioServer.GetBusEffect(0, i) is AudioEffectStereoEnhance);
        int before = Effects();
        GameSettings settings = SettingsStore.Current.Clone();
        settings.Accessibility.MonoAudio = true;
        SettingsApplier.ApplyAudio(settings);
        SettingsApplier.ApplyAudio(settings);
        Expect(Effects() == before + 1, "mono adds one effect");
        Expect(AudioServer.GetBusEffect(0, AudioServer.GetBusEffectCount(0) - 1) is AudioEffectStereoEnhance { PanPullout: 0f }, "mono comes last");
        SettingsApplier.ApplyAudio(SettingsStore.Current);
        Expect(Effects() == before, "mono goes away again");
    }

    private void CheckTextSize(Window root)
    {
        float before = root.ContentScaleFactor;
        AccessibilityView.Apply(new AccessibilitySettings { TextSize = 150 });
        float after = root.ContentScaleFactor;
        Vector2 page = root.GetVisibleRect().Size;
        Expect(after >= before, $"menus grow with the text size ({before} to {after})");
        Expect(after == before || (page.X >= 1151f && page.Y >= 647f), $"menus keep room for a page ({page})");
        AccessibilityView.Apply(new AccessibilitySettings { TextSize = 50 });
        Expect(root.ContentScaleFactor == 0.5f, $"menus shrink with the text size ({root.ContentScaleFactor})");
    }

    private void Expect(bool condition, string what)
    {
        if (!condition) _failures.Add(what);
    }
}
