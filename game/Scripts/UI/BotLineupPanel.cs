using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Server.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// The Customize bots page (an OpenSCCT addition, docs/MENUS.md) over Create Session or the Lobby Room: the session's
/// bots in a list, and the selected one's profile, name, skill, style, kit and cosmetics beside it. Nothing changes until
/// Save bots. The owner calls <see cref="BotLineupModel.Update"/> when the session's bots change meanwhile.
/// </summary>
public partial class BotLineupPanel : BotDialog
{
    private readonly Action<BotLineup>? _save;
    private readonly Dictionary<(byte, int), Button> _rows = new();
    private readonly System.Random _random = new();
    private (byte, int)[] _listed = [];
    private BoxContainer? _columns;
    private VBoxContainer? _list;
    private Label? _heading;
    private BotEditorView? _editor;
    private OptionButton? _profile;
    private Button? _saveProfile;
    private SavedBotProfile[] _profiles = [];
    private bool _stale;

    public BotLineupPanel(BotLineupModel model, Action<BotLineup>? save)
        : base("BotLineup", "Customize bots", new Vector2(1240, 860))
    {
        Model = model;
        _save = save;
    }

    public BotLineupModel Model { get; }

    /// <summary>A line about whose bots these are, under the page's own.</summary>
    public string? Note { get; init; }

    protected override void Build(VBoxContainer column)
    {
        column.AddChild(LobbyPanels.Text("These bots are kept with your host settings and play on every map. Everyone sees their names and cosmetics." +
            (Note is null ? string.Empty : " " + Note)));
        _columns = new BoxContainer { Name = "Columns", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _columns.AddThemeConstantOverride("separation", 14);
        Scroll(column).AddChild(_columns);
        VBoxContainer card = LobbyPanels.Card(_columns, "Bots", "Bots in this session");
        ((Control)card.GetParent()).SizeFlagsStretchRatio = 0.55f;
        _list = new VBoxContainer { Name = "List" };
        _list.AddThemeConstantOverride("separation", 4);
        card.AddChild(_list);

        VBoxContainer editor = LobbyPanels.Card(_columns, "Editor", "Bot");
        _heading = editor.GetNode<Label>("Heading");
        _editor = new BotEditorView(Model, "Name");
        editor.AddChild(_editor);
        _profile = BotEditorView.Choice("BotProfile", [], i =>
        {
            if (i > 0 && i <= _profiles.Length) Model.Apply(_profiles[i - 1]);
            else Refresh();
        });
        _profile.TooltipText = "Sets this bot from one of your saved profiles.";
        BotEditorView.Row(_editor.Top, "Profile", _profile);
        HFlowContainer actions = Buttons(editor, "BotActions", end: false);
        _saveProfile = Action(actions, "Save as profile", OpenSaveProfile, "SaveAsProfile");
        Action(actions, "Randomize this bot", () => Model.Randomize(_random), "RandomizeBot");
        Action(actions, "Reset this bot", Model.Reset, "ResetBot");

        HFlowContainer buttons = Buttons(column);
        Action(buttons, "Bot profiles", OpenProfiles, "BotProfiles");
        Action(buttons, "Randomize all", () => Model.RandomizeAll(_random), "RandomizeAll");
        Action(buttons, "Reset all", Model.ResetAll, "ResetAll").TooltipText = "Also resets the bots you set up for larger sessions.";
        Action(buttons, "Cancel", RequestClose, "BotsCancel");
        Action(buttons, "Save bots", Save, "BotsSave", primary: true);
        Model.Changed += Refresh;
        Refresh();
        _rows[Model.Selected].GrabFocus();
    }

    protected override void Fit(float width)
    {
        _columns!.Vertical = width < 820;
        _editor!.Vertical = width < 1040;
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        if (_stale && !Covered) Refresh();
    }

    public override void _ExitTree()
    {
        Model.Changed -= Refresh;
        base._ExitTree();
    }

    private void Refresh()
    {
        // New rows would take the focus from a page that is open over this one.
        _stale = Covered;
        if (_stale) return;
        if (_light is not null)
        {
            RefreshLight();
            return;
        }

        ListBots();
        BotProfile bot = Model.Bot;
        _heading!.Text = (bot.Team == 0 ? "Spy: " : "Mercenary: ") + BotEditModel.NameOf(bot) + (Model.InSession(Model.Selected) ? string.Empty : " (not in this session)");
        BotProfileLibrary library = BotProfileStore.Current;
        _profiles = library.Of(bot.Team).ToArray();
        _profile!.Clear();
        _profile.AddItem(_profiles.Length == 0 ? "None saved for this side" : bot.IsDefault ? "Choose a profile" : "Own settings");
        foreach (SavedBotProfile profile in _profiles) _profile.AddItem(profile.Title);
        _profile.Select(library.Matching(bot) is { } match ? Array.IndexOf(_profiles, match) + 1 : 0);
        _saveProfile!.Disabled = bot.IsDefault;
        _saveProfile.TooltipText = bot.IsDefault ? "Change something about this bot first." : "Keeps this bot under a name, for any session.";
        _editor!.Refresh();
    }

    private void ListBots()
    {
        (byte, int)[] listed = [.. Model.Slots.Select(s => Model.InSession(s) ? s : (s.Team, 0))];
        if (!listed.SequenceEqual(_listed)) BuildList();
        _listed = listed;
        foreach (((byte Team, int Number) slot, Button row) in _rows)
        {
            BotProfile bot = Model.Lineup[slot.Team, slot.Number];
            string about = BotEditModel.Describe(bot);
            row.Text = BotEditModel.NameOf(bot) + "\n" + (Model.InSession(slot) ? about : bot.IsDefault ? "Not in this session" : "Not in this session: " + about);
            row.TooltipText = Model.InSession(slot) ? row.Text : row.Text + "\nYou can prepare one bot for when the side has some.";
            row.SetPressedNoSignal(slot == Model.Selected);
        }
    }

    private void BuildList()
    {
        bool focused = GetViewport().GuiGetFocusOwner() is { } owner && _list!.IsAncestorOf(owner);
        foreach (Node child in _list!.GetChildren())
        {
            _list.RemoveChild(child);
            child.QueueFree();
        }

        _rows.Clear();
        foreach (var side in Model.Slots.GroupBy(s => s.Team))
        {
            int count = Model.Count(side.Key);
            _list.AddChild(new Label
            {
                Name = side.Key == 0 ? "SpyHeading" : "MercHeading", Modulate = UiStyle.MenuFocus, AutowrapMode = TextServer.AutowrapMode.WordSmart,
                Text = (side.Key == 0 ? "Spies" : "Mercenaries") + (count == 0 ? ": no bots" : $" ({count})"),
            });
            foreach ((byte Team, int Number) slot in side)
            {
                _rows[slot] = BotDialogList.Row(_list, $"Bot{slot.Team}_{slot.Number}", () =>
                {
                    Model.Select(slot);
                    _rows[slot].SetPressedNoSignal(true);
                    if (_columns!.Vertical) BotDialogList.GoTo(_columns, _editor!);
                });
            }
        }

        if (focused) _rows[Model.Selected].GrabFocus();
    }

    private void OpenSaveProfile()
    {
        if (!Covered) AddChild(new BotProfileNameDialog(Model.Bot, Refresh));
    }

    private void OpenProfiles()
    {
        if (Covered) return;
        AddChild(new BotLibraryPanel(new BotLibraryModel(BotProfileStore.Reload(), Model.Selected.Team))
        {
            Saved = Refresh, UseFor = (Model.Selected.Team, BotEditModel.NameOf(Model.Bot)), Used = Model.Apply,
        });
    }

    protected override void RequestClose()
    {
        if (Model.IsChanged)
            ConfirmBox.Open(this, new ConfirmBox
            {
                Question = "Discard the changes to your bots?", YesCaption = "Discard", NoCaption = "Keep editing", Yes = Close,
            });
        else Close();
    }

    private void Save()
    {
        _save?.Invoke(Model.Lineup);
        Close();
    }
}
