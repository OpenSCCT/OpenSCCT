using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Game.AI;
using OpenScct.Net.Cosmetics;
using OpenScct.Server.Online;

namespace OpenScctGame.UI;

/// <summary>What a row can be set to. One that is not allowed can be looked at and says why.</summary>
internal sealed record LightOption(string Text, string Note = "", bool Allowed = true, Texture2D? Icon = null);

/// <summary>The choices of a row, which one is in use, and what choosing one does.</summary>
/// <param name="Look">Shows the option on the model while it is lit. Nothing changes by that.</param>
internal sealed record LightOptions(string Title, IReadOnlyList<LightOption> Items, int Chosen, Action<int> Choose, Action<int>? Look = null);

/// <summary>
/// One bot in the "In the light" Customize bots and Bot profiles: a row for each thing that can be set, and beside them the
/// bot itself. A row's choices open in the bot's place. The rules are <see cref="BotEditModel"/>.
/// </summary>
public partial class LightBotEditor : HBoxContainer
{
    private static readonly string[] Edges = ["margin_left", "margin_right", "margin_top", "margin_bottom"];

    private readonly BotEditModel _model;
    private readonly LineEdit _name;
    private readonly VBoxContainer _middle, _rows, _sideColumn, _choices, _words;
    private readonly LightScroll _rowScroll, _choiceScroll;
    private readonly PanelContainer _side;
    private readonly MarginContainer _sideMargin = new() { Name = "Margin" };
    private readonly HBoxContainer _choiceHead;
    private readonly CosmeticPreview _preview;
    private readonly PanelContainer _stage;
    private readonly LightOptionRow _skill, _style, _weapon, _varied;
    private readonly List<LightOptionRow> _gadgets = [], _looks = [], _choiceRows = [];
    private readonly List<Label> _captions = [], _sections = [];
    private readonly List<LineEdit> _fields = [];
    private readonly VBoxContainer _kit, _look;
    private readonly Label _kitTitle, _botName, _botSide, _botNote, _replaced, _kitNote, _choiceTitle;
    private readonly LightButton _closeChoices;
    private (LightOptionRow Row, Func<LightOptions>? Make, object? Of)? _open;
    private LightOptions? _shownChoices;
    private object? _namedBot;
    private CosmeticSlot _shown = CosmeticSlot.Body;
    private bool _showing, _compact;
    private int _reveal = -1;

    public LightBotEditor() : this(new BotLibraryModel(BotProfileLibrary.Empty), string.Empty) { }

    public LightBotEditor(BotEditModel model, string nameLabel)
    {
        _model = model;
        _model.Locks = BotLockStore.Current;
        Name = "BotEditor";
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _middle = new VBoxContainer { Name = "Middle", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        AddChild(_middle);
        _rows = new VBoxContainer { Name = "Rows", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rowScroll = new LightScroll("RowScroll", _rows);
        _middle.AddChild(_rowScroll);
        Top = Group("Top");
        _name = Field("BotName", BotProfile.MaxNameLength, text => { if (!_showing) _model.Set(_model.Bot with { Name = text }); });
        _name.FocusExited += () => _name.Text = _model.Bot.Name; // Shows the name as it will be used.
        _rows.AddChild(Locked(FieldRow(nameLabel, _name), "LockName", "the name", () => _model.Locks[BotLock.Name], () => _model.Locks.Toggle(BotLock.Name)));
        _locks[0] = _locks[0] with { Row = _name };
        _skill = Row("BotSkill", () => new LightOptions("Skill",
            [new LightOption("Session skill", "As the session sets it for every bot."), .. OnlineBotRoster.SkillNames.Select(n => new LightOption(n))],
            _model.Bot.Skill is { } skill ? (int)skill + 1 : 0, i => _model.ChooseSkill(i == 0 ? null : (AiSkill)(i - 1))));
        _style = Row("BotStyle", () => new LightOptions("Play style", [.. BotEditModel.StyleNames.Select((n, i) => new LightOption(n, BotEditModel.StyleNotes[i]))],
            _model.Bot.Style is { } style ? (int)style + 1 : 0, i => _model.ChooseStyle(i == 0 ? null : (AiStyle)(i - 1))));
        _rows.AddChild(Locked(_skill, "the skill", BotLock.Skill));
        _rows.AddChild(Locked(_style, "the play style", BotLock.Style));
        _traits = new LightOptionRow("BotTraits", ShowTraits, longValue: true);
        _rows.AddChild(Locked(_traits, "LockTraits", "the traits", () => _model.Locks.Traits(_model.Bot.Team), () => _model.Locks.ToggleTraits(_model.Bot.Team)));
        _kitTitle = Section("Equipment");
        _kit = Group("Kit");
        _weapon = Row("BotWeapon", Weapons);
        _kit.AddChild(Locked(_weapon, "the weapon", BotLock.Weapon));
        _varied = new LightOptionRow("VariedGadgets", ToggleVaried);
        _kit.AddChild(Locked(_varied, "the gadgets", BotLock.Gadgets));
        Section("Appearance");
        _look = Group("LookRows");
        Actions = new HFlowContainer { Name = "BotActions" };
        _middle.AddChild(Actions);

        _side = new PanelContainer { Name = "BotSide" };
        _side.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Base));
        AddChild(_side);
        _sideColumn = new VBoxContainer { Name = "Column" };
        _sideColumn.AddThemeConstantOverride("separation", 0);
        _side.AddChild(_sideColumn);
        _stage = new PanelContainer { Name = "Stage", SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 0.7f };
        _stage.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Ink));
        _sideColumn.AddChild(_stage);
        _preview = new CosmeticPreview(new Vector2(180f, 130f)) { Name = "BotPreview" };
        _stage.AddChild(_preview);
        _sideColumn.AddChild(_sideMargin);
        var side = new VBoxContainer { Name = "SideRoom" };
        _sideMargin.AddChild(side);
        _words = new VBoxContainer { Name = "BotWords" };
        side.AddChild(_words);
        _botName = UiLight.Trimmed(UiLight.Label("BotTitle", string.Empty, 26, UiLight.Text, UiLight.Bold));
        _botSide = UiLight.Label("BotSideName", string.Empty, 17, UiLight.Text, UiLight.Semi);
        _botNote = LightWindow.Words("BotNote", UiLight.Note);
        _replaced = LightWindow.Words("KitReplaced", UiLight.Text);
        _kitNote = LightWindow.Words("KitNote", UiLight.Dim);
        foreach (Label label in new[] { _botName, _botSide, _botNote, _replaced, _kitNote }) _words.AddChild(label);

        _choiceHead = new HBoxContainer { Name = "ChoiceHead", Visible = false };
        side.AddChild(_choiceHead);
        _choiceTitle = UiLight.Trimmed(UiLight.Label("ChoiceTitle", string.Empty, 22, UiLight.Text, UiLight.Bold));
        _choiceHead.AddChild(_choiceTitle);
        _allTraits = new BotLockButton("LockAllTraits", "the traits", () => _model.Locks.ToggleTraits(_model.Bot.Team)) { Visible = false };
        _choiceHead.AddChild(_allTraits);
        _resetTraits = new LightButton("ResetTraits", _model.ResetTraits, UiLight.Line) { Text = "Reset", Visible = false };
        _resetTraits.TooltipText = "Every trait follows the skill and the play style again.";
        _choiceHead.AddChild(_resetTraits);
        _closeChoices = new LightButton("CloseChoices", () => CloseChoices(), UiLight.Line) { Text = "Close" };
        _choiceHead.AddChild(_closeChoices);
        _choices = new VBoxContainer { Name = "Choices", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _choiceScroll = new LightScroll("ChoiceScroll", _choices) { Visible = false };
        side.AddChild(_choiceScroll);
        _traitNote = LightWindow.Words("TraitNote", UiLight.Note);
        side.AddChild(_traitNote);
        _traitList = new VBoxContainer { Name = "TraitList", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _traitScroll = new LightScroll("TraitScroll", _traitList) { Visible = false };
        side.AddChild(_traitScroll);
        BuildTraits();

        VBoxContainer Group(string name)
        {
            var group = new VBoxContainer { Name = name };
            _rows.AddChild(group);
            return group;
        }

        Label Section(string text)
        {
            Label label = UiLight.Label("Section", text, 20, UiLight.Text, UiLight.Bold);
            _sections.Add(label);
            _rows.AddChild(label);
            _rows.MoveChild(label, _rows.GetChildCount() - 1);
            return label;
        }
    }

    /// <summary>The window's own rows, above the bot's.</summary>
    public VBoxContainer Top { get; }

    /// <summary>What can be done with the whole bot, under its rows.</summary>
    public HFlowContainer Actions { get; }

    /// <summary>A line under the bot's side, such as that the session does not have it.</summary>
    public string Standing { get; set; } = string.Empty;

    /// <summary>What the bot is called beside its picture. Its own name when this is empty.</summary>
    public string Heading { get; set; } = string.Empty;

    /// <summary>A row's choices are shown (tests).</summary>
    internal bool IsChoosing => _open is not null;

    /// <summary>The first row that is no text field, which would start typing.</summary>
    public void FocusFirst() => FirstRow().GrabFocus();

    private Control FirstRow() => LightWindow.Entry(Top) ?? _skill;

    public IEnumerable<(Control Entry, Control[] Parts)> Groups()
    {
        if (!IsVisibleInTree()) yield break;
        yield return (_open?.Row ?? FirstRow(), [_rowScroll]);
        if (_open is not null) yield return (TraitsShown ? FirstTrait() : Chosen() ?? _closeChoices, [_side]);
        if (LightWindow.Entry(Actions) is { } action) yield return (action, [Actions]);
    }

    public LightButton Action(string name, string text, Action pressed)
    {
        var button = new LightButton(name, pressed, UiLight.Line) { Text = text };
        Actions.AddChild(button);
        return button;
    }

    public LineEdit Field(string name, int most, Action<string> changed)
    {
        var field = new LineEdit { Name = name, MaxLength = most };
        UiLight.StyleField(field);
        field.TextChanged += text => changed(text);
        _fields.Add(field);
        return field;
    }

    public HBoxContainer FieldRow(string caption, Control field)
    {
        ArgumentNullException.ThrowIfNull(field);
        var line = new HBoxContainer { Name = field.Name + "Line" };
        line.AddThemeConstantOverride("separation", 0);
        Label label = UiLight.Label("Caption", caption, 18, UiLight.Text, UiLight.Semi);
        label.VerticalAlignment = VerticalAlignment.Center;
        _captions.Add(label);
        field.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        if (field is LineEdit) field.AccessibilityName = caption;
        line.AddChild(label);
        line.AddChild(field);
        return line;
    }

    /// <summary>A row whose press shows its choices.</summary>
    internal LightOptionRow Row(string name, Func<LightOptions> make)
    {
        LightOptionRow? row = null;
        row = new LightOptionRow(name, () => ShowChoices(row!, make), longValue: true);
        return row;
    }

    // ---- values -----------------------------------------------------------------------------------------------------

    public void Refresh()
    {
        BotProfile bot = _model.Bot;
        _showing = true;
        _name.PlaceholderText = _model.NameHint;
        if (!_name.HasFocus() || !Equals(_namedBot, _model.EditKey)) _name.Text = bot.Name; // While typing, the field keeps what was typed.
        _namedBot = _model.EditKey;
        _skill.Set("Skill", bot.Skill is { } skill ? OnlineBotRoster.SkillNames[(int)skill] : "Session skill");
        _style.Set("Play style", BotEditModel.StyleNames[bot.Style is { } style ? (int)style + 1 : 0]);
        ShowTraitRow(bot);
        ShowKit(bot);
        ShowLook(bot);
        ShowLocks();
        _botName.Text = _botName.TooltipText = Heading.Length > 0 ? Heading : BotEditModel.NameOf(bot);
        _botSide.Text = bot.Team == 0 ? "Spy" : "Mercenary";
        _botSide.AddThemeColorOverride("font_color", bot.Team == 0 ? UiLight.Spy : UiLight.Merc);
        LightWindow.Write(_botNote, Standing);
        LightWindow.Write(_replaced, string.Join("\n", _model.Replaced(bot)));
        // The choices follow what changed under them. Those of another bot or of a row that is gone close.
        if (_open is { } open)
        {
            if (!Equals(open.Of, _model.EditKey) || !open.Row.Visible) CloseChoices();
            else if (open.Make is { } make) FillChoices(make());
        }

        // The rows scroll and the actions stand still, so the keys need to know what follows the last row.
        LightButton[] actions = [.. Actions.GetChildren().OfType<LightButton>().Where(b => b.Visible && !b.Disabled)];
        if (_looks.LastOrDefault(r => r.Visible) is { } last)
        {
            foreach (LightButton action in actions.Reverse()) LightWindow.Link(last, action);
            BotLockButton padlock = _locks.First(l => l.Row == last).Button;
            foreach (Padlock other in _locks) other.Button.FocusNeighborBottom = new NodePath();
            if (actions.Length > 0) padlock.FocusNeighborBottom = padlock.GetPathTo(actions[0]);
            for (int i = 0; i + 1 < actions.Length; i++)
            {
                actions[i].FocusNeighborRight = actions[i].GetPathTo(actions[i + 1]);
                actions[i + 1].FocusNeighborLeft = actions[i + 1].GetPathTo(actions[i]);
            }
        }

        _showing = false;
    }

    private void ShowKit(BotProfile bot)
    {
        GearMenuModel gear = _model.Gear(bot);
        Show(_weapon, bot.Team == 1);
        if (_weapon.Visible)
        {
            bool off = bot.Weapon.Length > 0 && !gear.IsAllowed(bot.Weapon);
            _weapon.Set("Weapon", bot.Weapon.Length == 0 ? "Usual weapon" : GearMenuModel.NameOf(bot.Weapon) + (off ? ", " + _model.OffMark : string.Empty), quiet: off);
        }

        bool varied = bot.Gadgets.Count == 0;
        Show(_varied, gear.Slots > 0);
        _varied.Set("Varied gadgets", LightRules.OnOff(varied));
        while (_gadgets.Count < gear.Slots)
        {
            int slot = _gadgets.Count;
            LightOptionRow row = Row("BotGadget" + (slot + 1), () => Gadgets(slot));
            row.Fit(_compact);
            _gadgets.Add(row);
            _kit.AddChild(Locked(row, "LockGadget" + (slot + 1), "the gadgets", () => _model.Locks[BotLock.Gadgets], () => _model.Locks.Toggle(BotLock.Gadgets)));
        }

        for (int i = 0; i < _gadgets.Count; i++)
        {
            Show(_gadgets[i], i < gear.Slots && !varied);
            if (i < gear.Slots) _gadgets[i].Set("Gadget " + (i + 1), GearMenuModel.NameOf(gear.Gadgets[i]));
        }

        _kitTitle.Visible = _weapon.Visible || gear.Slots > 0;
        LightWindow.Write(_kitNote, gear.Slots == 0 ? "This session's rules give this side no gadgets."
            : varied ? "Each match gives this bot a different mix of the gadgets it allows. Switch this off to choose them." : _model.KitRule);
    }

    private void ToggleVaried()
    {
        BotProfile bot = _model.Bot;
        GearMenuModel gear = _model.Gear(bot);
        if (bot.Gadgets.Count > 0) _model.UseVariedGadgets();
        else if (gear.Slots > 0) _model.ChooseGadget(0, gear.Gadgets[0]);
    }

    private LightOptions Weapons()
    {
        BotProfile bot = _model.Bot;
        GearMenuModel gear = _model.Gear(bot);
        // The bot keeps a choice this session does not allow, for sessions that do.
        string[] guns = [.. gear.Weapons];
        if (bot.Weapon.Length > 0 && !guns.Contains(bot.Weapon, StringComparer.OrdinalIgnoreCase)) guns = [.. guns, bot.Weapon];
        return new LightOptions("Weapon",
            [new LightOption("Usual weapon"), .. guns.Select(g => gear.IsAllowed(g) ? new LightOption(GearMenuModel.NameOf(g)) : new LightOption(GearMenuModel.NameOf(g), Sentence(_model.OffMark), Allowed: false))],
            Array.FindIndex(guns, g => string.Equals(g, bot.Weapon, StringComparison.OrdinalIgnoreCase)) + 1, i => _model.ChooseWeapon(i == 0 ? string.Empty : guns[i - 1]));
    }

    private LightOptions Gadgets(int slot)
    {
        GearMenuModel gear = _model.Gear(_model.Bot);
        IReadOnlyList<string> options = gear.Options;
        string held = slot < gear.Slots ? gear.Gadgets[slot] : string.Empty;
        return new LightOptions("Gadget " + (slot + 1), [.. options.Select(Option)],
            options.ToList().FindIndex(o => string.Equals(o, held, StringComparison.OrdinalIgnoreCase)), i => _model.ChooseGadget(slot, options[i]));

        LightOption Option(string gadget)
        {
            bool allowed = gear.IsAllowed(gadget);
            return new LightOption(GearMenuModel.NameOf(gadget), allowed ? string.Empty : Sentence(_model.OffMark), allowed);
        }
    }

    private void ShowLook(BotProfile bot)
    {
        IReadOnlyList<CosmeticSlot> slots = _model.LookSlots;
        if (!slots.Contains(_shown)) _shown = slots[^1];
        while (_looks.Count < slots.Count)
        {
            int at = _looks.Count;
            LightOptionRow row = Row("BotLook" + (at + 1), () => Looks(at));
            row.FocusEntered += () =>
            {
                if (at < _model.LookSlots.Count) Preview(_model.LookSlots[at]);
            };
            row.Fit(_compact);
            _looks.Add(row);
            _look.AddChild(LockedLook(row, at));
        }

        for (int i = 0; i < _looks.Count; i++)
        {
            Show(_looks[i], i < slots.Count);
            if (i < slots.Count) _looks[i].Set(CosmeticCatalog.SlotName(slots[i], bot.Side), bot.Look[slots[i]]?.Name ?? CosmeticCatalog.UsualName(slots[i], "Standard"));
        }

        Preview(_shown);
    }

    private LightOptions Looks(int at)
    {
        BotProfile bot = _model.Bot;
        CosmeticSlot slot = _model.LookSlots[Math.Min(at, _model.LookSlots.Count - 1)];
        CosmeticItem[] items = [.. CosmeticCatalog.For(bot.Side, slot)];
        return new LightOptions(CosmeticCatalog.SlotName(slot, bot.Side), [new LightOption(CosmeticCatalog.UsualName(slot, "Standard"), Icon: slot == CosmeticSlot.Headwear ? CosmeticThumbs.Face(null, 28) : null), .. items.Select(i => new LightOption(i.Name, Icon: CosmeticThumbs.For(i, 28)))],
            Array.IndexOf(items, bot.Look[slot]) + 1, i => _model.Wear(slot, Item(i)), i => _preview.ShowLook(bot.Side, bot.Look.With(slot, Item(i)), slot));

        CosmeticItem? Item(int i) => i == 0 ? null : items[i - 1];
    }

    private void Preview(CosmeticSlot slot)
    {
        _shown = slot;
        _preview.ShowLook(_model.Bot.Side, _model.Bot.Look, slot);
    }

    private static string Sentence(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    // ---- choices ----------------------------------------------------------------------------------------------------

    private void ShowChoices(LightOptionRow row, Func<LightOptions> make)
    {
        if (_open is { } before) before.Row.Mark(LightEdge.None);
        LightOptions options = make();
        _open = (row, make, _model.EditKey);
        row.Mark(LightEdge.Left);
        HideTraits();
        _words.Visible = false;
        _choiceHead.Visible = _choiceScroll.Visible = true;
        // The model stays where the choices change how it looks. Everything else takes its room.
        _stage.Visible = options.Look is not null;
        _sideMargin.SizeFlagsVertical = SizeFlags.ExpandFill;
        FillChoices(options);
        (Chosen() ?? _choiceRows.FirstOrDefault(r => r.Visible) ?? (Control)_closeChoices).GrabFocus();
        _reveal = 0;
    }

    private void FillChoices(LightOptions options)
    {
        _shownChoices = options;
        _choiceTitle.Text = options.Title;
        while (_choiceRows.Count < options.Items.Count)
        {
            int at = _choiceRows.Count;
            var row = new LightOptionRow("Choice" + at, () => Choose(at));
            row.FocusEntered += () =>
            {
                if (_open is not null && at < _shownChoices?.Items.Count) _shownChoices.Look?.Invoke(at);
            };
            row.Fit(_compact);
            _choiceRows.Add(row);
            _choices.AddChild(row);
        }

        for (int i = 0; i < _choiceRows.Count; i++)
        {
            LightOptionRow row = _choiceRows[i];
            row.Visible = i < options.Items.Count;
            if (!row.Visible) continue;
            LightOption option = options.Items[i];
            row.Set(option.Text, string.Empty, option.Note, quiet: !option.Allowed, option.Icon);
            row.Mark(i == options.Chosen ? LightEdge.Left : LightEdge.None);
        }
    }

    private LightOptionRow? Chosen() => _shownChoices is { Chosen: >= 0 } shown && shown.Chosen < shown.Items.Count ? _choiceRows[shown.Chosen] : null;

    private void Choose(int at)
    {
        if (_shownChoices is not { } options || at >= options.Items.Count || !options.Items[at].Allowed) return;
        CloseChoices();
        options.Choose(at);
    }

    /// <summary>Back to the bot. True when choices were shown.</summary>
    public bool CloseChoices()
    {
        if (_open is not { } open) return false;
        bool inside = GetViewport().GuiGetFocusOwner() is { } focus && _side.IsAncestorOf(focus);
        _open = null;
        _shownChoices = null;
        HideTraits();
        open.Row.Mark(LightEdge.None);
        _choiceHead.Visible = _choiceScroll.Visible = false;
        _stage.Visible = _words.Visible = true;
        _sideMargin.SizeFlagsVertical = SizeFlags.Fill;
        Preview(_shown);
        if (inside) (open.Row.IsVisibleInTree() ? open.Row : _skill).GrabFocus();
        return true;
    }

    // ---- size -------------------------------------------------------------------------------------------------------

    public void Fit(PlayRowSize size)
    {
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        _compact = compact;
        AddThemeConstantOverride("separation", compact ? 10 : 20);
        _middle.AddThemeConstantOverride("separation", compact ? 8 : 12);
        foreach (VBoxContainer rows in new[] { _rows, Top, _kit, _look, _choices }) rows.AddThemeConstantOverride("separation", compact ? 3 : 5);
        _side.CustomMinimumSize = new Vector2(compact ? 236f : medium ? 330f : 420f, 0f);
        foreach (string edge in Edges) _sideMargin.AddThemeConstantOverride(edge, compact ? 8 : medium ? 14 : 20);
        _words.AddThemeConstantOverride("separation", compact ? 3 : 6);
        _sideMargin.GetChild<VBoxContainer>(0).AddThemeConstantOverride("separation", compact ? 6 : 10);
        foreach (LightOptionRow row in new[] { _skill, _style, _weapon, _varied }.Concat(_gadgets).Concat(_looks).Concat(_choiceRows).Concat(Top.GetChildren().OfType<LightOptionRow>())) row.Fit(compact);
        FitTraits(compact, medium);
        FitLocks(compact);
        foreach (Label caption in _captions)
        {
            caption.AddThemeFontSizeOverride("font_size", compact ? 15 : 18);
            caption.AddThemeStyleboxOverride("normal", new StyleBoxEmpty { ContentMarginLeft = compact ? 10f : 14f });
            caption.CustomMinimumSize = new Vector2(compact ? 92f : 150f, 0f);
        }

        foreach (Label section in _sections)
        {
            section.AddThemeFontSizeOverride("font_size", compact ? 16 : 20);
            section.AddThemeStyleboxOverride("normal", new StyleBoxEmpty { ContentMarginTop = compact ? 4f : 10f });
        }

        foreach (LineEdit field in _fields)
        {
            field.CustomMinimumSize = new Vector2(0f, compact ? 34f : 44f);
            field.AddThemeFontSizeOverride("font_size", compact ? 15 : 17);
        }

        Actions.AddThemeConstantOverride("h_separation", compact ? 5 : 8);
        Actions.AddThemeConstantOverride("v_separation", compact ? 4 : 8);
        foreach (LightButton button in Actions.GetChildren().OfType<LightButton>()) LightWindow.Sized(button, compact ? 34f : 44f, compact ? 9f : 16f, compact ? 14 : 17);
        LightWindow.Sized(_closeChoices, compact ? 30f : 38f, compact ? 9f : 14f, compact ? 14 : 16);
        _choiceTitle.AddThemeFontSizeOverride("font_size", compact ? 17 : 22);
        _botName.AddThemeFontSizeOverride("font_size", compact ? 19 : medium ? 23 : 28);
        _botSide.AddThemeFontSizeOverride("font_size", compact ? 14 : 17);
        foreach (Label label in new[] { _botNote, _replaced, _kitNote }) label.AddThemeFontSizeOverride("font_size", compact ? 13 : medium ? 15 : 17);
    }

    public override void _Process(double delta)
    {
        // The list needs a few frames to find its sizes before it can show the chosen one.
        if (_reveal < 0 || ++_reveal < 3) return;
        _reveal = -1;
        if (TraitsShown) RevealTrait();
        else if (_open is not null && _choiceRows.FirstOrDefault(r => r.HasFocus()) is { } row) _choiceScroll.EnsureControlVisible(row);
    }
}
