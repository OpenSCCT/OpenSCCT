using System;
using Godot;
using OpenScctGame.Chat;
using OpenScctGame.Controls;
using OpenScctGame.Play.Session;
using OpenScctGame.UI;

namespace OpenScctGame.Options;

/// <summary>The Accessibility page (spec/additions/accessibility.md).</summary>
public partial class OptionsMenu
{
    private Control AccessibilityPage()
    {
        GridContainer g = Grid("Accessibility");
        AccessibilitySettings now = _edit.Accessibility;

        Section(g, "Colours");
        Choice(g, "Team colours", "access.team_colours", AccessibilitySettings.TeamColourModes, now.TeamColours, v =>
        {
            _edit.Accessibility.TeamColours = v;
            Callable.From(RebuildPages).CallDeferred();
        }, v => v switch
        {
            AccessibilitySettings.Deuteranopia => "Deuteranopia (green-blind)",
            AccessibilitySettings.Protanopia => "Protanopia (red-blind)",
            AccessibilitySettings.Tritanopia => "Tritanopia (blue-blind)",
            AccessibilitySettings.Custom => "My own colours",
            _ => "Original",
        });
        Describe("access.team_colours", "Used on the HUD, in chat, on scoreboards and in lobbies. Each colour blindness profile uses colours that stay easy to tell apart with it. They also help with its weaker form.");
        if (now.TeamColours == AccessibilitySettings.Custom)
        {
            TeamColour(g, "Spies", "access.spy_colour", now.SpyColour, v => _edit.Accessibility.SpyColour = v);
            TeamColour(g, "Mercenaries", "access.merc_colour", now.MercColour, v => _edit.Accessibility.MercColour = v);
            TeamColour(g, "Teammate markers", "access.teammate_colour", now.TeammateColour, v => _edit.Accessibility.TeammateColour = v);
        }

        Section(g, "Reading");
        Check(g, "High contrast HUD", "access.high_contrast", now.HighContrastHud, v => _edit.Accessibility.HighContrastHud = v);
        Describe("access.high_contrast", "Puts solid dark backings behind HUD text and icons.");
        Slider(g, "Text size (%)", "access.text_size", AccessibilitySettings.MinTextSize, AccessibilitySettings.MaxTextSize, 5f, now.TextSize, v => _edit.Accessibility.TextSize = (int)MathF.Round(v), "0");
        Describe("access.text_size", "Smaller or larger text on the HUD, in chat, in the activity feed and in menus. Larger text grows as far as there is room for it.");

        Section(g, "Flashing and motion");
        Choice(g, "Flashbang colour", "access.flash_colour", AccessibilitySettings.FlashColours, now.FlashbangColour,
            v => _edit.Accessibility.FlashbangColour = v, v => v switch
            {
                AccessibilitySettings.FlashGrey => "Dark grey",
                AccessibilitySettings.FlashBlack => "Black",
                _ => "White (original)",
            });
        Describe("access.flash_colour", "What fills your screen when a flashbang blinds you. You are blinded for the same time with every colour.");
        Check(g, "Reduce flashing", "access.reduce_flashing", now.ReduceFlashing, v => _edit.Accessibility.ReduceFlashing = v);
        Describe("access.reduce_flashing", "Lights that blink, flicker or strobe shine steadily. A white flashbang becomes dark grey.");
        Check(g, "Reduce camera motion", "access.reduce_motion", now.ReduceMotion, v => _edit.Accessibility.ReduceMotion = v);
        Describe("access.reduce_motion", "Less camera shake and walking sway, and no moving menu backgrounds. Weapon recoil stays the same.");

        Section(g, "Sound and speech");
        Choice(g, "Sound captions", "access.captions", AccessibilitySettings.CaptionModes, now.Captions, v =>
            {
                // Captions that the HUD editor hides would seem not to work.
                if (_edit.Accessibility.Captions == AccessibilitySettings.CaptionsOff) HudAreas.Show(_edit, "Captions", HudAreas.Both);
                _edit.Accessibility.Captions = v;
            },
            v => v switch
            {
                AccessibilitySettings.CaptionsImportant => "Important sounds",
                AccessibilitySettings.CaptionsAll => "All sounds",
                _ => "Off",
            });
        Describe("access.captions", "Names the sounds you can hear. All sounds adds footsteps and equipment. Move the captions or change their size in the HUD editor.");
        Check(g, "Caption arrows", "access.caption_arrows", now.CaptionArrows, v => _edit.Accessibility.CaptionArrows = v);
        Describe("access.caption_arrows", "An arrow beside each caption points to where you hear the sound. Up is straight ahead of you. A double mark on the right means above or below you. Needs sound captions.");
        Check(g, "Mono audio", "access.mono", now.MonoAudio, v => _edit.Accessibility.MonoAudio = v);
        Describe("access.mono", "Plays the same sound in both ears. You can no longer hear which side a sound comes from.");
        Check(g, "Read chat aloud", "access.speak_chat", now.SpeakChat, v => _edit.Accessibility.SpeakChat = v);
        Describe("access.speak_chat", "Your system's voice reads the messages other players send.");
        Slider(g, "Chat voice volume (%)", "access.speak_volume", 0f, 100f, 5f, now.SpeakChatVolume, v => _edit.Accessibility.SpeakChatVolume = (int)MathF.Round(v), "0");
        Slider(g, "Chat voice speed (%)", "access.speak_speed", 50f, 300f, 10f, now.SpeakChatSpeed, v => _edit.Accessibility.SpeakChatSpeed = (int)MathF.Round(v), "0");
        g.AddChild(new Label { Text = "Try the chat voice" });
        g.AddChild(UiStyle.MenuButton("Play a sample", () =>
        {
            if (!ChatSpeech.Test(_edit.Accessibility) && _note is not null) _note.Text = "No system voice was found.";
        }, "SpeakSample"));
        g.AddChild(new Control());

        Section(g, "One-handed controls", "Ready-made key layouts for playing with one hand.");
        const string once = " You press once to interact or talk, instead of holding the key.";
        PresetRow(g, "Left hand on the keyboard", OneHandedLayouts.LeftKeys, "Use this layout",
            "Walk with W A S D. Keys on the far side move within reach of your left hand.",
            "Hacking moves to G, cloak to Ctrl, the laser to Alt and teammate names to F3." + once);
        PresetRow(g, "Right hand on the keyboard", OneHandedLayouts.RightKeys, "Use this layout",
            "Walk with I J K L. The other keys move around them.",
            "Interact is P. Gadgets 1 to 4 are on 7, 8, 9 and 0." + once);
        PresetRow(g, "Mouse only", OneHandedLayouts.MouseOnly, "Use this layout",
            "Walk, jump, interact, shoot and crouch with the mouse buttons. No keyboard needed for these.",
            "Right: start or stop walking. Double right: jump. Middle: interact. Double middle: scope. First side button: gadget, twice to reload. "
            + "Second side button: crouch, twice to switch vision. You need a mouse with two side buttons for all of it." + once);
        PresetRow(g, "Back to two hands", OneHandedLayouts.Standard, "Restore standard keys",
            "Undoes the layouts above and puts the standard keys back.", "");

        Section(g, "Press instead of hold", "Press once to start and once more to stop. Walk, scope, first person and cloak have the same choice with their key bindings.");
        foreach (ToggleAction action in ToggleActions.All)
        {
            string id = action.Id, key = "access.toggle_" + id;
            Check(g, action.Label, key, now.Toggled(id), v => _edit.Accessibility.SetToggle(id, v));
            string whose = action.Merc && !action.Spy ? " Mercenary only." : "";
            Describe(key, id switch
            {
                "use" => "Press once to open the interaction menu and once more to choose.",
                "forward" => "Press once to keep moving. Press again, or move back, to stop.",
                _ => "Press once to start and once more to stop.",
            } + whose);
        }

        return CreateSettingsEditor("Accessibility", g);
    }

    private void Describe(string key, string text) => _controls[key].TooltipText = text;

    private void TeamColour(GridContainer g, string label, string key, string hex, Action<string> changed)
    {
        var colour = new Color(hex);
        ColourRow(g, label, key, colour.R8, colour.G8, colour.B8, 255, c => changed(c.ToHtml(false).ToUpperInvariant()));
        if (_controls[key] is ColorPickerButton picker) picker.EditAlpha = false;
    }

    private void PresetRow(GridContainer g, string label, string preset, string caption, string summary, string details)
    {
        var name = new Label { Text = label };
        name.SetMeta("options_summary", summary);
        g.AddChild(name);
        Button use = UiStyle.MenuButton(caption, () => Confirm(label,
            summary + " This replaces all your keys, for both teams. Nothing is saved until Apply.", () => UseLayout(preset), "Replace"), "OneHanded_" + preset);
        use.TooltipText = (summary + " " + details).TrimEnd() + "\n\nThis replaces all your keys, for both teams. You can change single keys afterwards on the Spy and Merc pages.";
        g.AddChild(use);
        g.AddChild(new Control());
    }

    private void UseLayout(string preset)
    {
        foreach (PlaySide side in new[] { PlaySide.Spy, PlaySide.Merc })
        {
            ResetBindings(side);
            OneHandedLayouts.Apply(ModelOf(side).Draft!.Layout, preset);
        }

        foreach (ToggleAction action in ToggleActions.All) _edit.Accessibility.SetToggle(action.Id, false);
        foreach (string id in OneHandedLayouts.Toggles(preset)) _edit.Accessibility.SetToggle(id, true);
        RebuildPages();
    }
}
