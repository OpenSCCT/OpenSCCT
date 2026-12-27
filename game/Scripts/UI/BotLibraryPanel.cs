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
    private Label? _status, _titleProblem;
    private LineEdit? _title;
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

    public override void _ExitTree()
    {
        Model.Changed -= Refresh;
        base._ExitTree();
    }

    private void FocusSelected()
    {
        if (Model.Selected is { } profile) _rows[profile.Title].GrabFocus();
        else _newSpy!.GrabFocus();
    }

    private void Refresh()
    {
        RefreshLight();
    }

    private void ShowTitle()
    {
        _title!.Text = Model.Selected?.Title ?? string.Empty;
        Tell(_titleProblem, null);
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
