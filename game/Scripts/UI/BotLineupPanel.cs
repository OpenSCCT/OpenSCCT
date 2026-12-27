using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Game.AI;
using OpenScct.Net.Cosmetics;
using OpenScct.Server.Online;

namespace OpenScctGame.UI;

/// <summary>
/// The Customize bots page (an OpenSCCT addition, docs/MENUS.md) over Create Session or the Lobby Room: the bots of
/// both sides in a list, and the selected one's name, skill, style, kit and cosmetics beside it. Nothing changes until
/// Save bots.
/// </summary>
public partial class BotLineupPanel : Control
{
    private readonly Action<BotLineup>? _save;
    private readonly Dictionary<Control, FocusModeEnum> _backgroundFocus = new();
    private readonly Dictionary<(byte, int), Button> _rows = new();
    private readonly System.Random _random = new();
    private Control? _previousFocus;
    private PanelContainer? _panel;
    private BoxContainer? _columns, _editorColumns;
    private Control? _listCard;
    private VBoxContainer? _kit, _look;
    private Label? _heading, _kitNote;
    private LineEdit? _name;
    private (byte Team, int Number)? _namedSlot;
    private OptionButton? _skill, _style;
    private CosmeticPreview? _preview;
    private CosmeticSlot _shown = CosmeticSlot.Body;
    private bool _showing;

    public BotLineupPanel(BotLineupModel model, Action<BotLineup>? save)
    {
        Model = model;
        _save = save;
        Name = "BotLineup";
    }

    public BotLineupModel Model { get; }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Theme = UiStyle.MenuTheme;
        _previousFocus = GetViewport().GuiGetFocusOwner();
        foreach (Node node in GetParent().FindChildren("*", nameof(Control), true, false))
            if (node is Control control && control != this && !IsAncestorOf(control) && control.FocusMode != FocusModeEnum.None)
            {
                _backgroundFocus[control] = control.FocusMode;
                control.FocusMode = FocusModeEnum.None;
            }
        var dim = new ColorRect { Name = "Dim", Color = new Color(0, 0, 0, 0.8f), MouseFilter = MouseFilterEnum.Stop };
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        _panel = new PanelContainer { Name = "BotPanel", MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel", UiStyle.MenuPanelBox());
        AddChild(_panel);
        var margin = new MarginContainer();
        foreach (string edge in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride("margin_" + edge, 12);
        _panel.AddChild(margin);
        var column = new VBoxContainer { Name = "Column" };
        column.AddThemeConstantOverride("separation", 10);
        margin.AddChild(column);
        var title = new Label { Name = "Title", Text = "Customize bots", Modulate = UiStyle.MenuFocus };
        title.AddThemeFontSizeOverride("font_size", 26);
        column.AddChild(title);
        column.AddChild(LobbyPanels.Text("These bots are kept with your host settings and play on every map. Everyone sees their names and cosmetics."));

        var scroll = new ScrollContainer
        {
            Name = "Scroll", FollowFocus = true, SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        column.AddChild(scroll);
        _columns = new BoxContainer { Name = "Columns", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _columns.AddThemeConstantOverride("separation", 14);
        scroll.AddChild(_columns);
        BuildList();
        BuildEditor();
        BuildButtons(column);
        Model.Changed += Show;
        Show();
        FitPanel();
        _rows[Model.Selected].GrabFocus();
    }

    private void BuildList()
    {
        VBoxContainer list = LobbyPanels.Card(_columns!, "Bots", "Bots");
        _listCard = (Control)list.GetParent();
        _listCard.SizeFlagsStretchRatio = 0.55f;
        list.AddThemeConstantOverride("separation", 4);
        byte? side = null;
        foreach ((byte Team, int Number) slot in Model.Slots)
        {
            if (side != slot.Team)
            {
                side = slot.Team;
                list.AddChild(new Label { Text = slot.Team == 0 ? "Spies" : "Mercenaries", Modulate = UiStyle.MenuFocus });
            }

            var row = new Button
            {
                Name = $"Bot{slot.Team}_{slot.Number}", ToggleMode = true, Alignment = HorizontalAlignment.Left, ClipText = true,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, CustomMinimumSize = new Vector2(0, 52),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
            };
            row.Pressed += () =>
            {
                Model.Select(slot);
                row.SetPressedNoSignal(true);
                if (_columns!.Vertical) GoToEditor();
            };
            _rows[slot] = row;
            list.AddChild(row);
        }
    }

    /// <summary>Under the list on a narrow window: go to the bot. Not to the name, which would start typing.</summary>
    private void GoToEditor()
    {
        _skill!.GrabFocus();
        var editor = (Control)_columns!.GetNode("Editor");
        Callable.From(() => ((ScrollContainer)_columns.GetParent()).ScrollVertical = (int)editor.Position.Y).CallDeferred();
    }

    private void BuildEditor()
    {
        VBoxContainer editor = LobbyPanels.Card(_columns!, "Editor", "Bot");
        _heading = editor.GetNode<Label>("Heading");
        _editorColumns = new BoxContainer { Name = "EditorColumns", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _editorColumns.AddThemeConstantOverride("separation", 16);
        editor.AddChild(_editorColumns);
        var play = new VBoxContainer { Name = "Play", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        play.AddThemeConstantOverride("separation", 6);
        _editorColumns.AddChild(play);
        _name = new LineEdit { Name = "BotName", MaxLength = BotProfile.MaxNameLength, CustomMinimumSize = new Vector2(0, 38) };
        _name.TextChanged += text => { if (!_showing) Model.Set(Model.Bot with { Name = text }); };
        _name.FocusExited += () => _name.Text = Model.Bot.Name; // Shows the name as it will be used.
        Row(play, "Name", _name);
        _skill = Choice("BotSkill", ["Session skill", .. OnlineBotRoster.SkillNames],
            i => Model.Set(Model.Bot with { Skill = i == 0 ? null : (AiSkill)(i - 1) }));
        Row(play, "Skill", _skill);
        _style = Choice("BotStyle", BotLineupModel.StyleNames, i => Model.Set(Model.Bot with { Style = i == 0 ? null : (AiStyle)(i - 1) }));
        _style.TooltipText = "Patient waits and watches. Aggressive presses the fight. Support stays with teammates and uses more gadgets. Scout explores.";
        Row(play, "Play style", _style);
        _kit = new VBoxContainer { Name = "Kit" };
        _kit.AddThemeConstantOverride("separation", 6);
        play.AddChild(_kit);
        _kitNote = LobbyPanels.Text();
        _kitNote.Name = "KitNote";
        _kitNote.Modulate = UiStyle.Dim;
        _kitNote.AddThemeFontSizeOverride("font_size", 14);
        play.AddChild(_kitNote);

        var look = new VBoxContainer { Name = "Look", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        look.AddThemeConstantOverride("separation", 6);
        _editorColumns.AddChild(look);
        _preview = new CosmeticPreview(new Vector2(220, 210)) { Name = "BotPreview", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        look.AddChild(_preview);
        _look = new VBoxContainer { Name = "LookRows" };
        _look.AddThemeConstantOverride("separation", 6);
        look.AddChild(_look);
        var actions = new HFlowContainer { Name = "BotActions" };
        actions.AddThemeConstantOverride("h_separation", 10);
        editor.AddChild(actions);
        actions.AddChild(Action("Randomize this bot", () => Model.Randomize(_random), "RandomizeBot"));
        actions.AddChild(Action("Reset this bot", Model.Reset, "ResetBot"));
    }

    private void BuildButtons(Container column)
    {
        var buttons = new HFlowContainer { Name = "Buttons", Alignment = FlowContainer.AlignmentMode.End };
        buttons.AddThemeConstantOverride("h_separation", 10);
        column.AddChild(buttons);
        buttons.AddChild(Action("Randomize all", () => Model.RandomizeAll(_random), "RandomizeAll"));
        buttons.AddChild(Action("Reset all", Model.ResetAll, "ResetAll"));
        buttons.AddChild(Action("Cancel", RequestClose, "BotsCancel"));
        Button save = Action("Save bots", Save, "BotsSave");
        save.AddThemeColorOverride("font_color", UiStyle.MenuFocus);
        buttons.AddChild(save);
    }

    private static Button Action(string text, Action action, string name)
    {
        Button button = UiStyle.MenuButton(text, action, name);
        button.CustomMinimumSize = new Vector2(130, 40);
        return button;
    }

    private static void Row(Container parent, string label, Control control)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 10);
        row.AddChild(new Label { Text = label, CustomMinimumSize = new Vector2(112, 0) });
        control.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(control);
        parent.AddChild(row);
    }

    private static OptionButton Choice(string name, IEnumerable<string> items, Action<int> chosen)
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

    private new void Show()
    {
        BotProfile bot = Model.Bot;
        _showing = true;
        foreach (((byte Team, int Number) slot, Button row) in _rows)
        {
            BotProfile listed = Model.Lineup[slot.Team, slot.Number];
            row.Text = BotLineupModel.NameOf(listed) + "\n" + BotLineupModel.Describe(listed);
            row.TooltipText = row.Text;
            row.SetPressedNoSignal(slot == Model.Selected);
        }

        _heading!.Text = (bot.Team == 0 ? "Spy: " : "Mercenary: ") + BotLineupModel.NameOf(bot);
        _name!.PlaceholderText = BotLineupModel.UsualName(bot);
        if (!_name.HasFocus() || _namedSlot != Model.Selected) _name.Text = bot.Name; // While typing, the field keeps what was typed.
        _namedSlot = Model.Selected;
        _skill!.Select(bot.Skill is { } skill ? (int)skill + 1 : 0);
        _style!.Select(bot.Style is { } style ? (int)style + 1 : 0);
        ShowKit(bot);
        ShowLook(bot);
        _showing = false;
    }

    /// <summary>The weapon and gadget choices are rebuilt, as they depend on the side; the focus stays on its row.</summary>
    private void ShowKit(BotProfile bot)
    {
        GearMenuModel gear = Model.Gear(bot);
        string? focused = Clear(_kit!);
        if (bot.Team == 1)
        {
            OptionButton weapon = Choice("BotWeapon", ["Usual weapon", .. gear.Weapons.Select(GearMenuModel.NameOf)],
                i => Model.ChooseWeapon(i == 0 ? string.Empty : gear.Weapons[i - 1]));
            weapon.Select(bot.Weapon.Length == 0 ? 0 : IndexOf(gear.Weapons, gear.ChosenWeapon) + 1);
            Row(_kit!, "Weapon", weapon);
        }

        var usual = new CheckBox { Name = "UsualGadgets", Text = "Usual gadgets", ButtonPressed = bot.Gadgets.Count == 0, CustomMinimumSize = new Vector2(0, 34) };
        usual.Toggled += on =>
        {
            if (on) Model.UseUsualGadgets();
            else if (gear.Slots > 0) Model.ChooseGadget(0, gear.Gadgets[0]);
        };
        usual.Visible = gear.Slots > 0;
        _kit!.AddChild(usual);
        IReadOnlyList<string> options = gear.Options;
        for (int s = 0; s < gear.Slots; s++)
        {
            int slot = s;
            OptionButton choice = Choice("BotGadget" + (s + 1), options.Select(GearMenuModel.NameOf), i => Model.ChooseGadget(slot, options[i]));
            for (int i = 0; i < options.Count; i++)
            {
                bool allowed = gear.IsAllowed(options[i]);
                choice.SetItemDisabled(i, !allowed);
                if (!allowed) choice.SetItemText(i, GearMenuModel.NameOf(options[i]) + " (off in this session)");
                else if (!BotLineupModel.IsUsed(options[i])) choice.SetItemText(i, GearMenuModel.NameOf(options[i]) + " (bots do not use it)");
            }

            choice.Select(IndexOf(options, gear.Gadgets[s]));
            choice.Disabled = bot.Gadgets.Count == 0;
            choice.FocusMode = choice.Disabled ? FocusModeEnum.None : FocusModeEnum.All;
            Row(_kit, "Gadget " + (s + 1), choice);
        }

        _kitNote!.Text = gear.Slots == 0 ? "This session's rules give this side no gadgets."
            : "The session's rules decide what is allowed. A gadget that is off is replaced when the bot spawns.";
        Refocus(_kit, focused);
    }

    private void ShowLook(BotProfile bot)
    {
        string? focused = Clear(_look!);
        IReadOnlyList<CosmeticSlot> slots = Model.LookSlots;
        if (!slots.Contains(_shown)) _shown = slots[^1];
        foreach (CosmeticSlot slot in slots)
        {
            CosmeticItem[] items = CosmeticCatalog.For(bot.Side, slot).ToArray();
            OptionButton choice = Choice("BotLook" + slot, ["Standard", .. items.Select(i => i.Name)], i =>
            {
                _shown = slot;
                Model.Wear(slot, i == 0 ? null : items[i - 1]);
            });
            for (int i = 0; i < items.Length; i++)
                if (CosmeticThumbs.For(items[i], 24) is { } picture) choice.SetItemIcon(i + 1, picture);
            choice.Select(Array.IndexOf(items, bot.Look[slot]) + 1);
            choice.FocusEntered += () => Preview(slot);
            Row(_look!, CosmeticCatalog.SlotName(slot, bot.Side), choice);
        }

        Preview(_shown);
        Refocus(_look!, focused);
    }

    private void Preview(CosmeticSlot slot)
    {
        _shown = slot;
        _preview!.ShowLook(Model.Bot.Side, Model.Bot.Look, slot);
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
        else _style!.GrabFocus();
    }

    public override void _Process(double delta) => FitPanel();

    private void FitPanel()
    {
        if (_panel is null || _columns is null) return;
        LobbyPanels.FitDialog(_panel, Size, new Vector2(1240, 860));
        float width = _panel.Size.X;
        _columns.Vertical = width < 820;
        _editorColumns!.Vertical = width < 1040;
    }

    public override void _ExitTree()
    {
        Model.Changed -= Show;
        foreach (var entry in _backgroundFocus)
            if (IsInstanceValid(entry.Key)) entry.Key.FocusMode = entry.Value;
        if (IsInstanceValid(_previousFocus) && _previousFocus!.IsVisibleInTree()) _previousFocus.GrabFocus();
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) return;
        GetViewport().SetInputAsHandled();
        RequestClose();
    }

    private void RequestClose()
    {
        if (Model.IsChanged)
            ConfirmBox.Open(this, new ConfirmBox
            {
                Question = "Discard the changes to your bots?", YesCaption = "Discard", NoCaption = "Keep editing", Yes = QueueFree,
            });
        else QueueFree();
    }

    private void Save()
    {
        _save?.Invoke(Model.Lineup);
        QueueFree();
    }
}
