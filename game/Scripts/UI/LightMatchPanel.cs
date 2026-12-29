using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Net.Scoreboards;

namespace OpenScctGame.UI;

/// <summary>The chosen match of the "In the light" Match history: its map, how it ended, who played, and what can be opened.</summary>
public partial class LightMatchPanel : PanelContainer
{
    private readonly TextureRect _picture;
    private readonly MarginContainer _margin = new() { Name = "Margin" };
    private readonly VBoxContainer _text = new() { Name = "Text" };
    private readonly Label _map, _outcome, _note;
    private readonly List<Label> _captions = [], _facts = [];
    private readonly HBoxContainer _teams = new() { Name = "Teams" }, _actions = new() { Name = "Actions" };
    private ArchivedScoreboard? _entry;
    private PlayRowSize? _size;
    private int _names;

    public LightMatchPanel() : this(static () => { }, static () => { }) { }

    public LightMatchPanel(Action scoreboard, Action watch)
    {
        Name = "MatchPanel";
        AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Slate));
        var column = new VBoxContainer { Name = "Column" };
        column.AddThemeConstantOverride("separation", 0);
        AddChild(column);
        var stage = new PanelContainer { Name = "Stage", SizeFlagsVertical = SizeFlags.ExpandFill, ClipContents = true };
        stage.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Ink));
        column.AddChild(stage);
        _picture = new TextureRect
        {
            Name = "Picture",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            TextureFilter = TextureFilterEnum.LinearWithMipmaps,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        stage.AddChild(_picture);
        column.AddChild(_margin);
        _margin.AddChild(_text);
        _map = UiLight.Trimmed(UiLight.Label("PanelMap", string.Empty, 28, UiLight.Text, UiLight.Bold));
        _text.AddChild(_map);
        _outcome = UiLight.Label("PanelOutcome", string.Empty, 19, UiLight.Text, UiLight.Semi);
        _text.AddChild(_outcome);
        foreach (string caption in new[] { "Mode", "Played", "Lasted", "Server" })
        {
            var line = new HBoxContainer { Name = caption };
            Label a = UiLight.Label("Caption", caption, 18, UiLight.Dim), b = UiLight.Trimmed(UiLight.Label("Fact", string.Empty, 18, UiLight.Text));
            line.AddChild(a);
            line.AddChild(b);
            _captions.Add(a);
            _facts.Add(b);
            _text.AddChild(line);
        }

        _text.AddChild(_teams);
        _note = UiLight.Label("PanelNote", string.Empty, 16, UiLight.Note);
        _note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _text.AddChild(_note);
        _text.AddChild(_actions);
        Scoreboard = new LightButton("Scoreboard", scoreboard, UiLight.Line) { Text = "Scoreboard", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        Watch = new LightButton("WatchDemo", watch, UiLight.Line) { Text = "Watch demo", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _actions.AddChild(Scoreboard);
        _actions.AddChild(Watch);
    }

    public static string Played(RoundScoreboard board)
    {
        ArgumentNullException.ThrowIfNull(board);
        return board.StartedUtc.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
    }

    public LightButton Scoreboard { get; }

    public LightButton Watch { get; }

    public void Show(CareerMatch match, ArchivedScoreboard entry, string map, string mode, string lasted, Texture2D? picture, string note, string? demo, bool busy)
    {
        ArgumentNullException.ThrowIfNull(match);
        ArgumentNullException.ThrowIfNull(entry);
        _entry = entry;
        RoundScoreboard board = entry.Scoreboard;
        _picture.Texture = picture;
        _map.Text = _map.TooltipText = map;
        _outcome.Text = (match.Team, match.Outcome) switch
        {
            (int team, _) => match.Outcome + (team == 0 ? " as a spy" : " as a mercenary"),
            (_, "Mercs won") => "Mercenaries won",
            _ => match.Outcome,
        };
        _facts[0].Text = mode + (board.Practice ? ", practice" : string.Empty);
        _facts[1].Text = Played(board);
        _facts[2].Text = lasted;
        _facts[3].Text = _facts[3].TooltipText = string.IsNullOrWhiteSpace(board.Server) ? "Offline game" : board.Server;
        _note.Text = note;
        // A focused button must not go away under the focus.
        if (demo is null && Watch.HasFocus()) Scoreboard.GrabFocus();
        Watch.Visible = demo is not null;
        Watch.Text = demo ?? string.Empty;
        Scoreboard.Text = busy ? "Loading…" : "Scoreboard";
        ShowTeams();
    }

    private void ShowTeams()
    {
        foreach (Node old in _teams.GetChildren())
        {
            _teams.RemoveChild(old);
            old.QueueFree();
        }

        RoundScoreboard? board = _entry?.Scoreboard;
        _teams.Visible = _names > 0 && board?.Rows.Any(r => r.Team is 0 or 1) == true;
        if (!_teams.Visible || _size is not { } size) return;
        int letters = size == PlayRowSize.Medium ? 15 : 17;
        foreach (int team in new[] { 0, 1 })
        {
            ScoreboardPlayer[] players = [.. board!.Rows.Where(r => r.Team == team).OrderByDescending(r => r.ParticipantId == _entry!.LocalParticipantId).ThenByDescending(r => r.Kills)];
            var column = new VBoxContainer { Name = team == 0 ? "Spies" : "Mercs", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            column.AddThemeConstantOverride("separation", 0);
            _teams.AddChild(column);
            Line("Side", team == 0 ? "Spies" : "Mercs", "Kills", team == 0 ? UiLight.Spy : UiLight.Merc, UiLight.Dim, UiLight.Bold);
            // The last line says how many more there are.
            int shown = players.Length > _names ? _names - 1 : players.Length;
            foreach (ScoreboardPlayer player in players.Take(shown))
            {
                bool own = player.ParticipantId == _entry!.LocalParticipantId;
                Line("Player", player.Name, StatsModel.Number(player.Kills), own ? UiLight.Text : UiLight.Note, own ? UiLight.Text : UiLight.Note, own ? UiLight.Bold : null);
            }

            if (players.Length > shown) Line("More", string.Create(CultureInfo.InvariantCulture, $"and {players.Length - shown} more"), string.Empty, UiLight.Dim, UiLight.Dim, null);

            void Line(string name, string left, string right, Color colour, Color value, Font? font)
            {
                var line = new HBoxContainer { Name = name };
                Label a = UiLight.Trimmed(UiLight.Label("Name", left, letters, colour, font));
                a.TooltipText = left;
                line.AddChild(a);
                line.AddChild(UiLight.Label("Kills", right, letters, value, name == "Side" ? null : font));
                column.AddChild(line);
            }
        }
    }

    public void Fit(PlayRowSize size, float height)
    {
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        // The players need the height. The scoreboard has them all.
        int names = compact || height < 790f ? 0 : medium ? 3 : 5;
        if (_size == size && _names == names) return;
        _size = size;
        _names = names;
        CustomMinimumSize = new Vector2(compact ? 216f : medium ? 344f : 460f, 0f);
        ((Control)_picture.GetParent()).CustomMinimumSize = new Vector2(0f, compact ? 80f : 110f);
        foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) _margin.AddThemeConstantOverride(side, compact ? 12 : medium ? 16 : 24);
        _text.AddThemeConstantOverride("separation", compact ? 3 : medium ? 5 : 8);
        _teams.AddThemeConstantOverride("separation", medium ? 18 : 30);
        _actions.AddThemeConstantOverride("separation", compact ? 6 : 10);
        _map.AddThemeFontSizeOverride("font_size", compact ? 18 : medium ? 24 : 28);
        _outcome.AddThemeFontSizeOverride("font_size", compact ? 15 : 18);
        _note.AddThemeFontSizeOverride("font_size", compact ? 13 : medium ? 15 : 16);
        foreach (Label label in _captions)
        {
            label.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 16 : 18);
            label.CustomMinimumSize = new Vector2(compact ? 52f : 84f, 0f);
        }

        foreach (Label label in _facts) label.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 16 : 18);
        foreach (LightButton button in new[] { Scoreboard, Watch })
        {
            LightCareerFrame.FitButton(button, compact);
            button.Padding = compact ? 4f : 10f;
            button.AddThemeFontSizeOverride("font_size", compact ? 14 : 17);
            button.Relight();
        }

        ShowTeams();
    }
}
