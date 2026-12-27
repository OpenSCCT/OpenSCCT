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
    private readonly System.Random _random = new();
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
        RefreshLight();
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
