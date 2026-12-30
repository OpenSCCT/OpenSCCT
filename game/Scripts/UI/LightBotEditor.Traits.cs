using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Server.Online;

namespace OpenScctGame.UI;

/// <summary>
/// The bot's traits: a slider each, in the bot's place like the choices of a row. A slider nobody moved stands where the
/// skill and the play style put it. What the lit one does is written over the list.
/// </summary>
public partial class LightBotEditor
{
    private sealed record TraitSlider(BotTraitRow Trait, LightSetting Setting, NotchedSlider Slider, Label Value);

    private readonly List<TraitSlider> _sliders = [];
    private readonly List<Label> _traitGroups = [];
    private readonly LightOptionRow _traits;
    private readonly LightButton _resetTraits;
    private readonly Label _traitNote;
    private readonly VBoxContainer _traitList;
    private readonly LightScroll _traitScroll;
    private TraitSlider? _litTrait;

    /// <summary>The sliders are shown.</summary>
    private bool TraitsShown => _open is { Make: null };

    private void BuildTraits()
    {
        string group = string.Empty;
        foreach (BotTraitRow trait in BotTraitRow.All)
        {
            if (trait.Group != group)
            {
                group = trait.Group;
                Label head = UiLight.Label("TraitGroup" + _traitGroups.Count, group, 18, UiLight.Text, UiLight.Bold);
                _traitGroups.Add(head);
                _traitList.AddChild(head);
            }

            Label name = UiLight.Label("Caption", trait.Name, 17, UiLight.Text, UiLight.Semi), value = UiLight.Label("Value", string.Empty, 16, UiLight.Note);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            var words = new HBoxContainer { Name = "Words", MouseFilter = MouseFilterEnum.Ignore };
            words.AddChild(name);
            words.AddChild(value);
            var slider = new NotchedSlider
            {
                Name = "Trait" + trait.Trait, MinValue = 0, MaxValue = 100, Step = 5, Notches = NotchedSlider.ForSetting("trait", 0, 100),
                Scrollable = false, SizeFlagsHorizontal = SizeFlags.ExpandFill,
            };
            var room = new VBoxContainer { Name = "Room", MouseFilter = MouseFilterEnum.Ignore };
            room.AddThemeConstantOverride("separation", 0);
            room.AddChild(words);
            room.AddChild(slider);
            var panel = new PanelContainer { Name = "Row" + trait.Trait, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            panel.AddChild(room);
            _traitList.AddChild(panel);
            // The value takes the row's colour from its theme.
            value.RemoveThemeColorOverride("font_color");
            var row = new TraitSlider(trait, new LightSetting(panel, name), slider, value);
            slider.ValueChanged += now =>
            {
                if (!_showing) _model.SetTrait(trait.Trait, (int)slider.Resolve(now));
            };
            slider.GuiInput += input =>
            {
                if (!input.IsActionPressed("ui_accept")) return;
                slider.AcceptEvent();
                _model.SetTrait(trait.Trait, null);
            };
            row.Setting.Lit += () =>
            {
                _litTrait = row;
                RevealTrait();
                TellTrait();
            };
            _sliders.Add(row);
            LockTrait(row, words);
        }
    }

    private void ShowTraits()
    {
        if (_open is { } before) before.Row.Mark(LightEdge.None);
        _open = (_traits, null, _model.EditKey);
        _shownChoices = null;
        _traits.Mark(LightEdge.Left);
        _words.Visible = _choiceScroll.Visible = _stage.Visible = false;
        _choiceHead.Visible = _traitScroll.Visible = _resetTraits.Visible = _allTraits!.Visible = _traitNote.Visible = true;
        _sideMargin.SizeFlagsVertical = SizeFlags.ExpandFill;
        _choiceTitle.Text = "Traits";
        FillTraits();
        FirstTrait().GrabFocus();
        TellTrait();
        _reveal = 0;
    }

    /// <summary>The whole row of the lit trait comes into view, not only its slider. Over the first one its heading does too.</summary>
    private void RevealTrait()
    {
        if (!TraitsShown || _litTrait is not { } lit) return;
        if (lit == _sliders.First(s => s.Setting.Panel.Visible)) _traitScroll.ScrollVertical = 0;
        else _traitScroll.EnsureControlVisible(lit.Setting.Panel);
    }

    private void HideTraits() => _traitScroll.Visible = _resetTraits.Visible = _allTraits!.Visible = _traitNote.Visible = false;

    private Control FirstTrait() => (_litTrait is { } lit && lit.Setting.Panel.Visible ? lit : _sliders.First(s => s.Setting.Panel.Visible)).Slider;

    private void ShowTraitRow(BotProfile bot)
    {
        int own = BotTraitRow.Of(bot.Team).Count(t => bot.Traits[t.Trait] is not null);
        _traits.Set("Traits", own == 0 ? "From skill and style" : own + " set by hand");
        if (TraitsShown) FillTraits();
    }

    private void FillTraits()
    {
        BotProfile bot = _model.Bot;
        bool showing = _showing;
        _showing = true;
        Control above = _resetTraits.Disabled ? _closeChoices : _resetTraits;
        foreach (TraitSlider row in _sliders)
        {
            string note = row.Trait.Note(bot.Team);
            row.Setting.Panel.Visible = note.Length > 0;
            if (note.Length == 0) continue;
            int value = _model.TraitOf(bot, row.Trait.Trait);
            bool own = bot.Traits[row.Trait.Trait] is not null;
            row.Slider.SetValueNoSignal(value);
            row.Value.Text = (own ? string.Empty : "Preset ") + value.ToString(CultureInfo.InvariantCulture);
            row.Setting.Help = note;
            LightWindow.Link(above, row.Slider);
            above = row.Slider;
        }

        LinkTraitLocks();
        _showing = showing;
        bool none = bot.Traits.IsEmpty;
        if (none && _resetTraits.HasFocus()) FirstTrait().GrabFocus();
        _resetTraits.Disabled = none;
        TellTrait();
    }

    private void TellTrait()
    {
        if (!TraitsShown || _litTrait is not { } lit) return;
        BotProfile bot = _model.Bot;
        _traitNote.Text = lit.Trait.Note(bot.Team) + (bot.Traits[lit.Trait.Trait] is null ? string.Empty : " Select puts it back to the preset.");
    }

    private void FitTraits(bool compact, bool medium)
    {
        _traits.Fit(compact);
        _traitList.AddThemeConstantOverride("separation", compact ? 3 : 5);
        _traitNote.AddThemeFontSizeOverride("font_size", compact ? 13 : medium ? 15 : 17);
        // It keeps its height, so that the list does not move from one trait to the next.
        _traitNote.CustomMinimumSize = new Vector2(0f, compact ? 54f : medium ? 66f : 72f);
        LightWindow.Sized(_resetTraits, compact ? 30f : 38f, compact ? 9f : 14f, compact ? 14 : 16);
        foreach (Label head in _traitGroups) head.AddThemeFontSizeOverride("font_size", compact ? 15 : 18);
        foreach (TraitSlider row in _sliders)
        {
            row.Setting.Fit(compact);
            row.Slider.CustomMinimumSize = new Vector2(0f, compact ? 20f : 24f);
            foreach (Label label in row.Setting.Panel.FindChildren("*", nameof(Label), true, false).OfType<Label>()) label.AddThemeFontSizeOverride("font_size", compact ? 14 : 17);
        }
    }
}
