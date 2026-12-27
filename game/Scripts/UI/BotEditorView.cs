using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Game.AI;
using OpenScct.Net.Cosmetics;
using OpenScct.Server.Online;

namespace OpenScctGame.UI;

/// <summary>
/// The fields of one bot (docs/MENUS.md): name, skill, play style, kit and cosmetics with a picture of the bot. The
/// Customize bots and Bot profiles pages put their own rows into <see cref="Top"/>.
/// </summary>
public partial class BotEditorView : BoxContainer
{
    private readonly BotEditModel _model;
    private readonly LineEdit _name;
    private readonly OptionButton _skill, _style;
    private readonly VBoxContainer _kit, _look;
    private readonly Label _styleNote, _kitNote, _replaced;
    private readonly CosmeticPreview _preview;
    private object? _namedBot;
    private CosmeticSlot _shown = CosmeticSlot.Body;
    private bool _showing;

    public BotEditorView(BotEditModel model, string nameLabel)
    {
        _model = model;
        Name = "EditorColumns";
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddThemeConstantOverride("separation", 16);
        var play = new VBoxContainer { Name = "Play", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        play.AddThemeConstantOverride("separation", 6);
        AddChild(play);
        Top = new VBoxContainer { Name = "Top" };
        Top.AddThemeConstantOverride("separation", 6);
        play.AddChild(Top);
        _name = new LineEdit { Name = "BotName", MaxLength = BotProfile.MaxNameLength, CustomMinimumSize = new Vector2(0, 38) };
        _name.TextChanged += text => { if (!_showing) _model.Set(_model.Bot with { Name = text }); };
        _name.FocusExited += () => _name.Text = _model.Bot.Name; // Shows the name as it will be used.
        Row(play, nameLabel, _name);
        _skill = Choice("BotSkill", ["Session skill", .. OnlineBotRoster.SkillNames],
            i => _model.Set(_model.Bot with { Skill = i == 0 ? null : (AiSkill)(i - 1) }));
        Row(play, "Skill", _skill);
        _style = Choice("BotStyle", BotEditModel.StyleNames, i => _model.Set(_model.Bot with { Style = i == 0 ? null : (AiStyle)(i - 1) }));
        Row(play, "Play style", _style);
        _styleNote = LobbyPanels.Text();
        _styleNote.Name = "StyleNote";
        _styleNote.Modulate = UiStyle.Dim;
        _styleNote.AddThemeFontSizeOverride("font_size", 14);
        play.AddChild(_styleNote);
        _kit = new VBoxContainer { Name = "Kit" };
        _kit.AddThemeConstantOverride("separation", 6);
        play.AddChild(_kit);
        _replaced = LobbyPanels.Text();
        _replaced.Name = "KitReplaced";
        _replaced.Modulate = UiStyle.MenuFocus;
        play.AddChild(_replaced);
        _kitNote = LobbyPanels.Text();
        _kitNote.Name = "KitNote";
        _kitNote.Modulate = UiStyle.Dim;
        _kitNote.AddThemeFontSizeOverride("font_size", 14);
        play.AddChild(_kitNote);

        var look = new VBoxContainer { Name = "Look", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        look.AddThemeConstantOverride("separation", 6);
        AddChild(look);
        _preview = new CosmeticPreview(new Vector2(220, 210)) { Name = "BotPreview", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        look.AddChild(_preview);
        _look = new VBoxContainer { Name = "LookRows" };
        _look.AddThemeConstantOverride("separation", 6);
        look.AddChild(_look);
    }

    /// <summary>The page's own rows, above the bot's.</summary>
    public VBoxContainer Top { get; }

    /// <summary>The first control that is no text field, which would start typing.</summary>
    public void FocusFirst() => _skill.GrabFocus();

    public void Refresh()
    {
        BotProfile bot = _model.Bot;
        _showing = true;
        _name.PlaceholderText = _model.NameHint;
        if (!_name.HasFocus() || !Equals(_namedBot, _model.EditKey)) _name.Text = bot.Name; // While typing, the field keeps what was typed.
        _namedBot = _model.EditKey;
        _skill.Select(bot.Skill is { } skill ? (int)skill + 1 : 0);
        _style.Select(bot.Style is { } style ? (int)style + 1 : 0);
        _styleNote.Text = BotEditModel.StyleNotes[_style.Selected];
        ShowKit(bot);
        ShowLook(bot);
        _showing = false;
    }

    public static void Row(Container parent, string label, Control control)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 10);
        row.AddChild(new Label { Text = label, CustomMinimumSize = new Vector2(112, 0) });
        control.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(control);
        parent.AddChild(row);
    }

    public static OptionButton Choice(string name, IEnumerable<string> items, Action<int> chosen)
    {
        // Not fitted to the longest item, which would push the page wider than its panel.
        var choice = new OptionButton
        {
            Name = name, FitToLongestItem = false, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            CustomMinimumSize = new Vector2(0, 38),
        };
        foreach (string item in items) choice.AddItem(item);
        choice.ItemSelected += i => chosen((int)i);
        return choice;
    }

    /// <summary>The weapon and gadget choices are rebuilt, as they depend on the side; the focus stays on its row.</summary>
    private void ShowKit(BotProfile bot)
    {
        GearMenuModel gear = _model.Gear(bot);
        string? focused = Clear(_kit);
        if (bot.Team == 1)
        {
            OptionButton weapon = Choice("BotWeapon", ["Usual weapon", .. gear.Weapons.Select(GearMenuModel.NameOf)],
                i => _model.ChooseWeapon(i == 0 ? string.Empty : gear.Weapons[i - 1]));
            int own = IndexOf(gear.Weapons, bot.Weapon);
            if (bot.Weapon.Length > 0 && (own < 0 || !gear.IsAllowed(bot.Weapon)))
            {
                // Shown as the bot's choice, which it keeps for sessions that allow it.
                weapon.AddItem($"{GearMenuModel.NameOf(bot.Weapon)} ({_model.OffMark})");
                own = weapon.ItemCount - 2;
                weapon.SetItemDisabled(own + 1, true);
            }

            weapon.Select(own + 1);
            Row(_kit, "Weapon", weapon);
        }

        var usual = new CheckBox { Name = "UsualGadgets", Text = "Usual gadgets", ButtonPressed = bot.Gadgets.Count == 0, CustomMinimumSize = new Vector2(0, 34) };
        usual.Toggled += on =>
        {
            if (on) _model.UseUsualGadgets();
            else if (gear.Slots > 0) _model.ChooseGadget(0, gear.Gadgets[0]);
        };
        usual.Visible = gear.Slots > 0;
        _kit.AddChild(usual);
        IReadOnlyList<string> options = gear.Options;
        for (int s = 0; s < gear.Slots; s++)
        {
            int slot = s;
            OptionButton choice = Choice("BotGadget" + (s + 1), options.Select(GearMenuModel.NameOf), i => _model.ChooseGadget(slot, options[i]));
            for (int i = 0; i < options.Count; i++)
            {
                bool allowed = gear.IsAllowed(options[i]);
                choice.SetItemDisabled(i, !allowed);
                if (!allowed) choice.SetItemText(i, GearMenuModel.NameOf(options[i]) + $" ({_model.OffMark})");
                else if (!BotEditModel.IsUsed(options[i])) choice.SetItemText(i, GearMenuModel.NameOf(options[i]) + " (bots do not use it)");
            }

            choice.Select(IndexOf(options, gear.Gadgets[s]));
            choice.Disabled = bot.Gadgets.Count == 0;
            choice.FocusMode = choice.Disabled ? FocusModeEnum.None : FocusModeEnum.All;
            Row(_kit, "Gadget " + (s + 1), choice);
        }

        _kitNote.Text = gear.Slots == 0 ? "This session's rules give this side no gadgets."
            : _model.KitRule;
        _replaced.Text = string.Join("\n", _model.Replaced(bot));
        _replaced.Visible = _replaced.Text.Length > 0;
        Refocus(_kit, focused);
    }

    private void ShowLook(BotProfile bot)
    {
        string? focused = Clear(_look);
        IReadOnlyList<CosmeticSlot> slots = _model.LookSlots;
        if (!slots.Contains(_shown)) _shown = slots[^1];
        foreach (CosmeticSlot slot in slots)
        {
            CosmeticItem[] items = CosmeticCatalog.For(bot.Side, slot).ToArray();
            OptionButton choice = Choice("BotLook" + slot, ["Standard", .. items.Select(i => i.Name)], i =>
            {
                _shown = slot;
                _model.Wear(slot, i == 0 ? null : items[i - 1]);
            });
            for (int i = 0; i < items.Length; i++)
                if (CosmeticThumbs.For(items[i], 24) is { } picture) choice.SetItemIcon(i + 1, picture);
            choice.Select(Array.IndexOf(items, bot.Look[slot]) + 1);
            choice.FocusEntered += () => Preview(slot);
            Row(_look, CosmeticCatalog.SlotName(slot, bot.Side), choice);
        }

        Preview(_shown);
        Refocus(_look, focused);
    }

    private void Preview(CosmeticSlot slot)
    {
        _shown = slot;
        _preview.ShowLook(_model.Bot.Side, _model.Bot.Look, slot);
    }

    private static int IndexOf(IReadOnlyList<string> list, string path)
    {
        for (int i = 0; i < list.Count; i++)
            if (string.Equals(list[i], path, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private static string? Clear(Container rows)
    {
        Control? owner = rows.GetViewport()?.GuiGetFocusOwner();
        string? focused = owner is not null && rows.IsAncestorOf(owner) ? owner.Name : null;
        foreach (Node child in rows.GetChildren())
        {
            rows.RemoveChild(child);
            child.QueueFree();
        }

        return focused;
    }

    private void Refocus(Container rows, string? name)
    {
        if (name is null) return;
        if (rows.FindChild(name, true, false) is Control { FocusMode: not FocusModeEnum.None } again) again.GrabFocus();
        else _style.GrabFocus();
    }
}
