using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScctGame.Online;
using OpenScctGame.Play;

namespace OpenScctGame.UI;

/// <summary>
/// The In-Game Menu in the "In the light" look (docs/MENUS.md): the same pages, actions and rules of
/// <see cref="InGameMenuModel"/> in one column (<see cref="LightPauseMenu"/>). A question takes the place of the list and
/// opens on the answer that changes nothing.
/// </summary>
public partial class InGameMenu
{
    private LightPauseMenu? _column;
    private InGameMenuPage _columnPage;
    private object? _columnEntries;
    private string? _lastLine;

    /// <summary>A new window size alone keeps the column, so the focus stays where it is.</summary>
    private bool KeepLight(InGameMenuPage page)
    {
        if (_column is not { } column || !IsInstanceValid(column) || column.GetParent() != this ||
            page != _columnPage || !ReferenceEquals(_columnEntries, Model.Entries)) return false;
        column.Inset = _shownInset;
        return true;
    }

    /// <summary>Remembers the line in use before the page changes: coming back returns to it.</summary>
    private void LeaveLight()
    {
        if (_column is not { } column || !IsInstanceValid(column)) return;
        if (_columnPage == InGameMenuPage.Main && column.Rows.FirstOrDefault(r => r.HasFocus()) is { } row) _lastLine = row.Name;
        _column = null;
    }

    /// <summary>Draws the pages this look has its own drawing of. False for the pages that are screens of their own.</summary>
    private bool BuildLight(InGameMenuPage page)
    {
        CurrentMatch match = Match ?? ReadMatch();
        switch (page)
        {
            case InGameMenuPage.Closed:
                _lastLine = null;
                return true;
            case InGameMenuPage.Main:
                (string heading, string line) = About(match);
                Column(heading, line, [.. Lines()], _lastLine);
                return true;
            case InGameMenuPage.ConfirmQuit:
                (string question, string after) = match.Replay ? ("Close the replay?", string.Empty)
                    : Model.Context.Net == InGameMenuNet.None ? ("Leave the match?", "The match ends when you leave.")
                    : Model.Context.IAmServer ? ("End the session?", "It ends for everyone in it.")
                    : ("Leave the session?", "The others go on without you.");
                Column(question, after,
                [
                    Stay("Keep playing"),
                    new("EndSession", QuitTitle(), string.Empty, () => Act(Model.EndSession(Now())), Apart: true),
                    new("QuitGame", "Quit to desktop", "Closes OpenSCCT", () => Act(Model.QuitGame())),
                ]);
                return true;
            case InGameMenuPage.ConfirmLobby:
                Column("Return to the lobby?", "The round ends and everyone goes back with you.",
                    [Stay("Keep playing"), new("ReturnToLobby", "Return to the lobby", string.Empty, () => Act(Model.ConfirmLobby()), Apart: true)]);
                return true;
            case InGameMenuPage.ConfirmResign:
                Column("Resign from this round?", "You give up your remaining lives.",
                    [Stay("Keep playing"), new("Resign", "Resign", string.Empty, () => Act(Model.ConfirmResign()), Apart: true)]);
                return true;
            case InGameMenuPage.Leaving:
                Column("Leaving the session", "One moment.", []);
                return true;
            default:
                return false;
        }

        void Column(string heading, string line, IReadOnlyList<LightPauseChoice> choices, string? enter = null)
        {
            _columnPage = page;
            _columnEntries = Model.Entries;
            _column = new LightPauseMenu(heading, line, choices) { Name = "LightColumn", Enter = enter, Inset = _shownInset, Live = () => page != InGameMenuPage.Main || Model.KeysLive(Now()) };
            AddChild(_column);
        }

        LightPauseChoice Stay(string title) => new("Cancel", title, LightPauseMenu.CloseKey, () =>
        {
            Model.Cancel();
            Sync();
        });
    }

    /// <summary>A hosted page that takes no focus itself gets it, so keys and the controller work there at once.</summary>
    private static void FocusHosted(Control page)
    {
        Callable.From(() =>
        {
            if (!IsInstanceValid(page) || !page.IsVisibleInTree() || page.GetViewport().GuiGetFocusOwner() is not null) return;
            // Not a text field: Escape would only end the typing there.
            Control? first = page.FindNextValidFocus();
            for (int i = 0; i < 8 && first is LineEdit; i++) first = first.FindNextValidFocus();
            if (first is not null && page.IsAncestorOf(first)) first.GrabFocus();
        }).CallDeferred();
    }

    /// <summary>Where the player is. The menu never stops the game, so it says so.</summary>
    private (string Heading, string Line) About(CurrentMatch match)
    {
        const string goesOn = "The game goes on behind this menu.";
        string heading = match.Map is { Length: > 0 } map ? LightRoundPage.MapName(map, null) : "In-game menu";
        if (match.Replay) return (heading, "A replay");
        string mode = Model.Context.Tutorial || match.Mode is not { Length: > 0 } key ? string.Empty
            : OpenScct.Server.Online.LobbySetup.ModeName(LoadingScreen.ModeOf(key)) + ". ";
        return (heading, mode + goesOn);
    }

    private CurrentMatch ReadMatch()
    {
        SceneTree tree = GetTree();
        var play = tree.CurrentScene as PlayRoot;
        var settings = play?.Session?.Settings;
        var client = tree.Root.GetNodeOrNull<OnlineService>(OnlineService.NodeName)?.Client;
        return new CurrentMatch(play?.Config.Demo is not null,
            CurrentMatch.MapId(settings?.Map ?? client?.CurrentMap ?? client?.Lobby.Setup.Map),
            settings?.Mode ?? (client is null ? null : OpenScct.Server.Online.LobbySetup.ModeName(client.Lobby.Setup.Mode)));
    }

    private string QuitTitle() => Model.Context.Net == InGameMenuNet.None ? "Leave the match" : Model.Context.IAmServer ? "End the session" : "Leave the session";

    /// <summary>The model's actions in its order. The ways out stand apart.</summary>
    private IEnumerable<LightPauseChoice> Lines()
    {
        bool apart = false;
        foreach (InGameMenuEntry entry in Model.Entries)
        {
            bool leaves = entry.Button is InGameMenuButton.Resign or InGameMenuButton.ReturnToLobby or InGameMenuButton.QuitSession;
            (string title, string note) = entry.Button switch
            {
                InGameMenuButton.Back => ("Back to the game", LightPauseMenu.CloseKey),
                InGameMenuButton.ChangeGear => ("Change gear", string.Empty),
                InGameMenuButton.SwitchTeam => ("Switch team", string.Empty),
                InGameMenuButton.StrategicMap => ("Strategic map", string.Empty),
                InGameMenuButton.Resign => ("Resign", "Give up this round"),
                InGameMenuButton.ReturnToLobby => ("Return to the lobby", "For everyone"),
                InGameMenuButton.QuitSession => (QuitTitle(), Model.Context is { IAmServer: true, Net: InGameMenuNet.Lan } ? "For everyone" : string.Empty),
                _ => (entry.Caption, string.Empty),
            };
            yield return Line(entry.Button, title, note, leaves && !apart);
            apart |= leaves;
        }

        LightPauseChoice Line(InGameMenuButton which, string title, string note, bool gap = false) => new(which.ToString(), title, note, () => Click(which), gap);
    }
}
