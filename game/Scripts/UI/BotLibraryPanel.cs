using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Server.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// The Bot profiles page (an OpenSCCT addition, docs/MENUS.md): the player's saved bots, to make, change, share and
/// delete. It opens over the main menu, without any session, and over Customize bots, where a profile can be used for the
/// selected bot. Nothing changes until Save profiles.
/// </summary>
public partial class BotLibraryPanel : BotDialog
{
    private readonly Dictionary<string, Button> _rows = new(StringComparer.Ordinal);
    private readonly System.Random _random = new();
    private BoxContainer? _columns;
    private Control? _editorCard;
    private VBoxContainer? _list;
    private Label? _heading, _status, _titleProblem;
    private LineEdit? _title;
    private OptionButton? _side;
    private BotEditorView? _editor;
    private Button? _use, _share;
    private bool _showing;

    public BotLibraryPanel(BotLibraryModel model)
        : base("BotLibrary", "Bot profiles", new Vector2(1240, 860)) => Model = model;

    public BotLibraryModel Model { get; }

    /// <summary>The bot a profile can be used for: its side and its name.</summary>
    public (byte Team, string Name)? UseFor { get; init; }

    public Action<SavedBotProfile>? Used { get; init; }

    /// <summary>Called after the library was saved.</summary>
    public Action? Saved { get; init; }

    /// <summary>The page over a menu, without a session.</summary>
    public static void Open(Node over)
    {
        ArgumentNullException.ThrowIfNull(over);
        if (over.GetNodeOrNull("BotLibrary") is null) over.AddChild(new BotLibraryPanel(new BotLibraryModel(BotProfileStore.Reload())));
    }

    protected override void Build(VBoxContainer column)
    {
        column.AddChild(LobbyPanels.Text("Profiles are saved on this PC. Use them for any bot of their side in Customize bots, whatever the size of the session."));
        _status = StatusLine(column);
        Tell(_status, BotProfileStore.Problem);
        _columns = new BoxContainer { Name = "Columns", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _columns.AddThemeConstantOverride("separation", 14);
        Scroll(column).AddChild(_columns);
        VBoxContainer card = LobbyPanels.Card(_columns, "Profiles", "Your profiles");
        ((Control)card.GetParent()).SizeFlagsStretchRatio = 0.55f;
        HFlowContainer make = Buttons(card, "New", end: false);
        Action(make, "New spy", () => New(0), "NewSpy");
        Action(make, "New mercenary", () => New(1), "NewMerc");
        _list = new VBoxContainer { Name = "List" };
        _list.AddThemeConstantOverride("separation", 4);
        card.AddChild(_list);

        VBoxContainer editor = LobbyPanels.Card(_columns, "Editor", "Profile");
        _editorCard = (Control)editor.GetParent();
        _heading = editor.GetNode<Label>("Heading");
        _editor = new BotEditorView(Model, "Bot name");
        editor.AddChild(_editor);
        _title = new LineEdit { Name = "ProfileName", MaxLength = SavedBotProfile.MaxTitleLength, CustomMinimumSize = new Vector2(0, 38) };
        _title.TextChanged += text => { if (!_showing) Tell(_titleProblem, Model.Rename(text)); };
        _title.FocusExited += ShowTitle;
        BotEditorView.Row(_editor.Top, "Profile", _title);
        _titleProblem = StatusLine(_editor.Top);
        _titleProblem.Name = "ProfileNameProblem";
        _side = BotEditorView.Choice("ProfileSide", ["Spy", "Mercenary"], i => Model.SetSide((byte)i));
        _side.TooltipText = "The other side has its own gadgets and cosmetics. The profile starts with the usual ones there.";
        BotEditorView.Row(_editor.Top, "Side", _side);
        HFlowContainer actions = Buttons(editor, "ProfileActions", end: false);
        _use = Action(actions, "Use", Use, "UseProfile", primary: true);
        Action(actions, "Duplicate", Duplicate, "DuplicateProfile");
        Action(actions, "Randomize", () => Model.Randomize(_random), "RandomizeProfile");
        Action(actions, "Delete", AskDelete, "DeleteProfile");

        HFlowContainer buttons = Buttons(column);
        Action(buttons, "Import", () => { if (!Covered) AddChild(new BotImportDialog(Import)); }, "ImportProfiles");
        _share = Action(buttons, "Share", () => { if (!Covered) AddChild(new BotShareDialog(Model.Library, Model.Selected?.Title)); }, "ShareProfiles");
        Action(buttons, "Cancel", RequestClose, "ProfilesCancel");
        Action(buttons, "Save profiles", () => { if (Save()) Close(); }, "ProfilesSave", primary: true);
        Model.Changed += Refresh;
        Refresh();
        FocusSelected();
    }

    protected override void Fit(float width)
    {
        _columns!.Vertical = width < 820;
        _editor!.Vertical = width < 1040;
    }

    public override void _ExitTree()
    {
        Model.Changed -= Refresh;
        base._ExitTree();
    }

    private void FocusSelected()
    {
        if (Model.Selected is { } profile) _rows[profile.Title].GrabFocus();
        else if (_light is not null) _newSpy!.GrabFocus();
        else _list!.GetParent().GetNode<Button>("New/NewSpy").GrabFocus();
    }

    private void Refresh()
    {
        if (_light is not null)
        {
            RefreshLight();
            return;
        }

        ListProfiles();
        _editorCard!.Visible = Model.Selected is not null;
        _share!.Disabled = Model.Library.Profiles.Count == 0;
        if (Model.Selected is not { } profile) return;
        _showing = true;
        _heading!.Text = (profile.Bot.Team == 0 ? "Spy: " : "Mercenary: ") + profile.Title;
        if (!_title!.HasFocus()) ShowTitle();
        _side!.Select(profile.Bot.Team);
        _use!.Visible = UseFor?.Team == profile.Bot.Team;
        _use.Text = "Use for " + UseFor?.Name;
        _editor!.Refresh();
        _showing = false;
    }

    private void ShowTitle()
    {
        _title!.Text = Model.Selected?.Title ?? string.Empty;
        Tell(_titleProblem, null);
    }

    private void ListProfiles()
    {
        // The rows are only text and order, so they are made anew. The page scrolls to the focus, which stays.
        string? focused = GetViewport().GuiGetFocusOwner() is { } owner && _list!.IsAncestorOf(owner) ? owner.Name : null;
        foreach (Node child in _list!.GetChildren())
        {
            _list.RemoveChild(child);
            child.QueueFree();
        }

        _rows.Clear();
        int n = 0;
        foreach (var side in Model.Library.Profiles.GroupBy(p => p.Bot.Team))
        {
            _list.AddChild(new Label { Text = side.Key == 0 ? "Spies" : "Mercenaries", Modulate = UiStyle.MenuFocus });
            foreach (SavedBotProfile profile in side)
            {
                Button row = BotDialogList.Row(_list, "Profile" + n++, () => Select(profile.Title));
                string about = BotEditModel.Describe(profile.Bot with { Name = string.Empty });
                row.Text = profile.Title + "\n" + (profile.Bot.Name.Length > 0 ? profile.Bot.Name + ", " + about.ToLowerInvariant() : about);
                row.TooltipText = row.Text;
                row.SetPressedNoSignal(profile == Model.Selected);
                _rows[profile.Title] = row;
            }
        }

        if (n == 0) _list.AddChild(LobbyPanels.Text("You have no profiles. Make or import one here. You can also save a bot from Customize bots."));
        if (focused is not null) (_list.GetNodeOrNull<Button>(focused) ?? _rows.Values.LastOrDefault())?.GrabFocus();
    }

    private void Select(string title)
    {
        Tell(_status, null);
        Model.Select(title);
        _rows[title].SetPressedNoSignal(true);
        if (_columns!.Vertical) BotDialogList.GoTo(_columns, _editor!);
    }

    /// <summary>A new profile is named first: its name field takes the focus with the text selected.</summary>
    private void New(byte team) => Make(() => Model.New(team));

    private void Duplicate() => Make(Model.Duplicate);

    private void Make(Action make)
    {
        if (Model.Library.IsFull)
        {
            Tell(_status, $"You have {BotProfileLibrary.MaxProfiles} profiles, which is the most. Delete one first.");
            return;
        }

        Tell(_status, null);
        make();
        _title!.GrabFocus();
        _title.SelectAll();
    }

    private void AskDelete()
    {
        if (Model.Selected is not { } profile) return;
        ConfirmBox.Open(this, new ConfirmBox
        {
            Name = "DeleteProfileConfirmation", Question = $"Delete the profile \"{profile.Title}\"?", YesCaption = "Delete", NoCaption = "Keep",
            Yes = () =>
            {
                Model.Remove();
                Tell(_status, $"\"{profile.Title}\" is deleted once you save your profiles.");
                FocusSelected();
            },
            No = () => _editorCard!.FindChild("DeleteProfile", true, false).Call(Control.MethodName.GrabFocus),
        });
    }

    private void Import(BotProfileCodeResult code)
    {
        BotLibraryImport result = Model.Import(code.Profiles);
        Tell(_status, BotLibraryModel.Tell(result) + (result.Added.Count > 0 ? " Save your profiles to keep them." : string.Empty));
    }

    private void Use()
    {
        if (Model.Selected is not { } profile || !Save()) return;
        Close();
        Used?.Invoke(profile);
    }

    private bool Save()
    {
        if (!Model.IsChanged) return true;
        if (!BotProfileStore.Save(Model.Library))
        {
            Tell(_status, BotProfileStore.Problem);
            return false;
        }

        Model.MarkSaved();
        Saved?.Invoke();
        return true;
    }

    protected override void RequestClose()
    {
        if (Model.IsChanged)
            ConfirmBox.Open(this, new ConfirmBox
            {
                Question = "Discard the changes to your bot profiles?", YesCaption = "Discard", NoCaption = "Keep editing", Yes = Close,
            });
        else Close();
    }
}
