using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Core.Engine;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScct.Net.Scoreboards;

namespace OpenScctGame.UI;

/// <summary>One player of the "In the light" scoreboard: rank, name and counts. Keys and a click choose the row.</summary>
public partial class LightPlayerRow : LightButton
{
    private readonly HBoxContainer _line = new() { Name = "Line", MouseFilter = MouseFilterEnum.Ignore };
    private readonly TextureRect _icon;
    private readonly Label _level, _name;
    private readonly List<Label> _values = [];
    private readonly PlayerRank _rank;
    private bool _hovering;

    public LightPlayerRow() : this(new ScoreboardPlayer(), own: false, [], static () => { }) { }

    public LightPlayerRow(ScoreboardPlayer player, bool own, IReadOnlyList<string> values, Action chosen) : base("Player" + player.ParticipantId, chosen, UiLight.Slate)
    {
        ArgumentNullException.ThrowIfNull(values);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        FocusEntered += () =>
        {
            if (!_hovering) chosen();
        };
        _rank = PlayerRank.Unpack(player.Rank);
        _line.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _line.AddThemeConstantOverride("separation", 0);
        AddChild(_line);
        _icon = new TextureRect
        {
            Name = "RankIcon", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore,
        };
        _line.AddChild(_icon);
        _level = Cell("Level", _rank.IsNone ? string.Empty : _rank.Level.ToString(CultureInfo.InvariantCulture));
        _name = UiLight.Trimmed(Cell("PlayerName", player.Name + (player.LeftEarly ? ", left" : player.Bot ? ", bot" : string.Empty), own ? UiLight.Bold : UiLight.Semi));
        foreach (string value in values)
        {
            Label cell = Cell("Value", value);
            cell.HorizontalAlignment = HorizontalAlignment.Right;
            _values.Add(cell);
        }

        AccessibilityName = player.Name;
        TooltipText = _rank.IsNone ? player.Name : player.Name + ", " + RankBadge.Describe(_rank);
        Relit = lit =>
        {
            _name.AddThemeColorOverride("font_color", lit ? UiLight.Ink : own ? UiLight.Text : UiLight.Note);
            _level.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Dim);
            foreach (Label value in _values) value.AddThemeColorOverride("font_color", lit ? UiLight.Ink : value.Text is "0" or "—" ? UiLight.Dim : UiLight.Text);
        };
        Relight();

        Label Cell(string name, string text, Font? font = null)
        {
            Label label = UiLight.Label(name, text, 16, UiLight.Text, font);
            label.VerticalAlignment = VerticalAlignment.Center;
            label.SizeFlagsVertical = SizeFlags.Fill;
            _line.AddChild(label);
            return label;
        }
    }

    public string PlayerName => _name.Text;

    protected override void Hovered()
    {
        _hovering = true;
        GrabFocus();
        _hovering = false;
    }

    public void Fit(LightBoardSize size)
    {
        CustomMinimumSize = new Vector2(0f, size.Row);
        _line.OffsetLeft = size.Edge;
        _line.OffsetRight = -size.Edge;
        float icon = size.Row - 6f;
        _icon.CustomMinimumSize = new Vector2(icon, icon);
        if (!_rank.IsNone) _icon.Texture = RankIcons.For(_rank, (int)icon);
        _level.CustomMinimumSize = new Vector2(size.Rank - icon, 0f);
        _level.AddThemeStyleboxOverride("normal", new StyleBoxEmpty { ContentMarginLeft = 5f });
        foreach (Label label in _values.Append(_name).Append(_level)) label.AddThemeFontSizeOverride("font_size", size.Letters);
        foreach (Label value in _values) value.CustomMinimumSize = new Vector2(size.Column, 0f);
    }
}

/// <summary>The measures of a scoreboard at one window size.</summary>
public readonly record struct LightBoardSize(float Row, float Edge, float Rank, float Column, int Letters);

/// <summary>
/// A finished round in the "In the light" look (docs/MENUS.md): both teams with the counts that matter, the own team first,
/// and beside them everything that is known of the chosen player. A round with a timeline can show that there instead.
/// </summary>
public partial class LightScoreboard : HBoxContainer
{
    private const int EventsAtOnce = 100;

    private static readonly (string Head, Func<RoundScoreboard, ScoreboardPlayer, string> Read)[] SpyColumns =
    [
        ("Kills", static (_, p) => RoundScoreboardModel.Number(p.Kills)), ("Deaths", static (_, p) => RoundScoreboardModel.Number(p.Deaths)),
        ("Objectives", static (_, p) => RoundScoreboardModel.Objectives(p)), Count("Neutralised", "spy.neutralisations"),
        Count("Camera", FeatKeys.SpyStickyKos), Count("Stuns", "spy.shocker_stuns"), Count("Flashes", FeatKeys.SpyFlashes),
    ];

    private static readonly (string Head, Func<RoundScoreboard, ScoreboardPlayer, string> Read)[] MercColumns =
    [
        SpyColumns[0], SpyColumns[1], Count("Damage", "career.damagegiven"), Count("Mines", FeatKeys.MercMineKills),
        Count("Grenades", FeatKeys.MercGrenadeKills), Count("Headshots", FeatKeys.MercHeadshots), Count("Taser", FeatKeys.MercTaserHits),
    ];

    private readonly RoundScoreboard _board;
    private readonly int _own;
    private readonly IReadOnlyList<MatchTimelineEvent>? _timeline;
    private readonly VBoxContainer _teams = new() { Name = "Teams", SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly LightScroll _scroll;
    private readonly PanelContainer _panel = new() { Name = "PlayerPanel" };
    private readonly MarginContainer _margin = new() { Name = "Margin" };
    private readonly VBoxContainer _side = new() { Name = "Side" }, _details = new() { Name = "Details", SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly LightScroll _detailScroll;
    private readonly Label _name, _who;
    private readonly LightChoices? _parts;
    private readonly List<LightPlayerRow> _rows = [];
    private PlayRowSize? _size;
    private int _chosen = -1, _part;

    public LightScoreboard() : this(new RoundScoreboard(), -1, null, withTimeline: false) { }

    /// <param name="withTimeline">Offers the timeline. Without <paramref name="timeline"/> it says that there is none.</param>
    public LightScoreboard(RoundScoreboard board, int own, IReadOnlyList<MatchTimelineEvent>? timeline, bool withTimeline)
    {
        ArgumentNullException.ThrowIfNull(board);
        Name = "Scoreboard";
        SizeFlagsVertical = SizeFlags.ExpandFill;
        _board = board;
        _own = own;
        _timeline = timeline;
        _scroll = new LightScroll("TeamScroll", _teams) { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        AddChild(_scroll);
        _panel.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Slate));
        AddChild(_panel);
        _panel.AddChild(_margin);
        _margin.AddChild(_side);
        if (withTimeline)
        {
            _parts = new LightChoices("BoardPart", part =>
            {
                _part = part;
                ShowSide();
            });
            _parts.Set(["Player", "Timeline"], 0);
            _side.AddChild(_parts);
        }

        _name = UiLight.Trimmed(UiLight.Label("ChosenName", string.Empty, 24, UiLight.Text, UiLight.Bold));
        _side.AddChild(_name);
        _who = UiLight.Trimmed(UiLight.Label("ChosenSide", string.Empty, 17, UiLight.Text, UiLight.Semi));
        _side.AddChild(_who);
        _detailScroll = new LightScroll("DetailScroll", _details);
        _detailScroll.AddChild(new CareerScroll());
        _side.AddChild(_detailScroll);
        _chosen = (board.Rows.FirstOrDefault(p => p.ParticipantId == own && p.Team is 0 or 1) ?? board.Rows.FirstOrDefault(p => p.Team is 0 or 1))?.ParticipantId ?? -1;
        _panel.Visible = _chosen >= 0 || withTimeline;
    }

    /// <summary>The chosen player's row, or null in a round without players.</summary>
    public Control? Current => _rows.FirstOrDefault(r => r.Name == "Player" + _chosen);

    public LightScroll DetailScroll => _detailScroll;

    /// <summary>The parts of the board for Tab.</summary>
    public IEnumerable<(Control Entry, Control[] Parts)> Groups()
    {
        if (Current is { } row) yield return (row, [_scroll]);
        if (_parts?.Current is { } part) yield return (part, [_panel]);
    }

    private static (string Head, Func<RoundScoreboard, ScoreboardPlayer, string> Read) Count(string head, string key) => (head, (board, player) => RoundScoreboardModel.Stat(board, player, key));

    private void ShowTeams(LightBoardSize size, bool few)
    {
        bool held = _rows.Any(r => r.HasFocus());
        Clear(_teams);
        _rows.Clear();
        int first = RoundScoreboardModel.FirstTeam(_board, _own);
        foreach (int team in new[] { first, 1 - first })
        {
            IReadOnlyList<ScoreboardPlayer> players = RoundScoreboardModel.Team(_board, team);
            if (players.Count == 0) continue;
            var columns = team == 0 ? SpyColumns : MercColumns;
            if (few) columns = columns[..3];
            var head = new HBoxContainer { Name = team == 0 ? "SpyHead" : "MercHead", CustomMinimumSize = new Vector2(0f, size.Row) };
            head.AddThemeConstantOverride("separation", 0);
            var padded = new MarginContainer { Name = "Head" };
            padded.AddThemeConstantOverride("margin_left", (int)size.Edge);
            padded.AddThemeConstantOverride("margin_right", (int)size.Edge);
            padded.AddChild(head);
            _teams.AddChild(padded);
            Label side = UiLight.Trimmed(UiLight.Label("Side", team == 0 ? "Spies" : "Mercenaries", size.Letters + 3, team == 0 ? UiLight.Spy : UiLight.Merc, UiLight.Bold));
            side.VerticalAlignment = VerticalAlignment.Bottom;
            head.AddChild(side);
            foreach (string column in columns.Select(c => c.Head))
            {
                Label label = UiLight.Label("Column", column, size.Letters - 2, UiLight.Dim);
                label.HorizontalAlignment = HorizontalAlignment.Right;
                label.VerticalAlignment = VerticalAlignment.Bottom;
                label.CustomMinimumSize = new Vector2(size.Column, 0f);
                head.AddChild(label);
            }

            foreach (ScoreboardPlayer player in players)
            {
                int id = player.ParticipantId;
                var row = new LightPlayerRow(player, id == _own, [.. columns.Select(c => c.Read(_board, player))], () => Choose(id));
                _rows.Add(row);
                _teams.AddChild(row);
                row.Fit(size);
            }
        }

        string[] watching = [.. _board.Rows.Where(p => p.Team is not (0 or 1)).Select(p => p.Name)];
        if (watching.Length > 0) _teams.AddChild(Words("Watching", "Watching: " + string.Join(", ", watching), size.Letters));
        if (_rows.Count == 0) _teams.AddChild(Words("NoPlayers", "No player scores were recorded.", size.Letters + 1));
        MarkChosen();
        if (held) Current?.GrabFocus();
    }

    private static Label Words(string name, string text, int letters)
    {
        Label label = UiLight.Label(name, text, letters, UiLight.Note);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        return label;
    }

    private void Choose(int player)
    {
        if (_chosen == player && _part == 0) return;
        _chosen = player;
        _part = 0;
        MarkChosen();
        ShowSide();
    }

    private void MarkChosen()
    {
        foreach (LightPlayerRow row in _rows) row.Mark(row.Name == "Player" + _chosen ? LightEdge.Left : LightEdge.None);
    }

    private void ShowSide()
    {
        if (_size is not { } size) return;
        int letters = size == PlayRowSize.Compact ? 14 : size == PlayRowSize.Medium ? 15 : 17;
        Clear(_details);
        _detailScroll.ScrollVertical = 0;
        _parts?.Set(["Player", "Timeline"], _part);
        ScoreboardPlayer? player = _board.Rows.FirstOrDefault(p => p.ParticipantId == _chosen);
        _name.Visible = _who.Visible = _part == 0 && player is not null;
        if (_part == 1)
        {
            ShowTimeline(letters);
            return;
        }

        if (player is null) return;
        _name.Text = _name.TooltipText = player.Name;
        PlayerRank rank = PlayerRank.Unpack(player.Rank);
        _who.Text = (player.Team == 0 ? "Spy" : "Mercenary") + (rank.IsNone ? string.Empty : ", " + RankBadge.Describe(rank)) + (player.Bot ? ", bot" : string.Empty) + (player.LeftEarly ? ", left early" : string.Empty);
        _who.TooltipText = _who.Text;
        _who.AddThemeColorOverride("font_color", player.Team == 0 ? UiLight.Spy : UiLight.Merc);
        Heading("Round");
        if (player.Score != 0) Line("Score", player.Score.ToString("N0", CultureInfo.InvariantCulture));
        Line("Kills", RoundScoreboardModel.Number(player.Kills));
        Line("Deaths", RoundScoreboardModel.Number(player.Deaths));
        if (player.Lives >= -1) Line("Lives left", RoundScoreboardModel.Lives(player));
        RoundScoreboardModel.Detail[] details = [.. RoundScoreboardModel.Details(_board, player)];
        if (player.Stats is null && details.All(d => d.Value == "—" || d.Group == "Objectives"))
        {
            if (player.Team == 0 && player.Objectives >= 0) Line("Objectives completed", RoundScoreboardModel.Objectives(player));
            Note("NoCounts", "Nothing more was recorded for this player.");
            return;
        }

        foreach (var group in details.GroupBy(d => d.Group))
        {
            Heading(group.Key);
            foreach (RoundScoreboardModel.Detail detail in group) Line(detail.Label, detail.Value);
        }

        Note("Counting", "A kill can count in more than one line. A dash means it was not recorded.");

        void Heading(string text)
        {
            if (_details.GetChildCount() > 0) _details.AddChild(new Control { Name = "Gap", CustomMinimumSize = new Vector2(0f, letters * 0.6f), MouseFilter = MouseFilterEnum.Ignore });
            _details.AddChild(UiLight.Label("Heading", text, letters + 1, UiLight.Text, UiLight.Bold));
        }

        void Line(string caption, string value)
        {
            var line = new HBoxContainer { Name = "Line", MouseFilter = MouseFilterEnum.Ignore };
            bool none = value is "0" or "—" or "0.0%";
            Label left = Words("Caption", caption, letters), right = UiLight.Label("Count", value, letters, none ? UiLight.Dim : UiLight.Text, none ? null : UiLight.Semi);
            if (none) left.AddThemeColorOverride("font_color", UiLight.Dim);
            line.AddChild(left);
            line.AddChild(right);
            _details.AddChild(line);
        }

        void Note(string name, string text)
        {
            Label note = Words(name, text, letters - 1);
            note.AddThemeColorOverride("font_color", UiLight.Dim);
            _details.AddChild(new Control { Name = "Gap", CustomMinimumSize = new Vector2(0f, letters * 0.6f), MouseFilter = MouseFilterEnum.Ignore });
            _details.AddChild(note);
        }
    }

    private void ShowTimeline(int letters)
    {
        if (_timeline is not { Count: > 0 } events)
        {
            _details.AddChild(Words("NoTimeline", _timeline is null ? "The timeline of this match is not kept any more, or was never recorded." : "Nothing was recorded in this match.", letters));
            return;
        }

        int shown = 0;
        LightButton? more = null;
        more = new LightButton("MoreEvents", Append, UiLight.Line) { Text = "Show more" };
        LightCareerFrame.FitButton(more, _size == PlayRowSize.Compact);
        _details.AddChild(more);
        Append();

        void Append()
        {
            int end = Math.Min(shown + EventsAtOnce, events.Count);
            for (; shown < end; shown++)
            {
                var line = new HBoxContainer { Name = "Event", MouseFilter = MouseFilterEnum.Ignore };
                Label time = UiLight.Label("Time", RoundScoreboardModel.Clock(events[shown].Seconds), letters, UiLight.Dim);
                time.VerticalAlignment = VerticalAlignment.Top;
                time.CustomMinimumSize = new Vector2(letters * 3.4f, 0f);
                line.AddChild(time);
                line.AddChild(Words("Text", events[shown].Text, letters));
                _details.AddChild(line);
            }

            more!.Visible = shown < events.Count;
            _details.MoveChild(more, -1);
            if (!more.Visible && more.HasFocus()) _parts?.Current?.GrabFocus();
        }
    }

    public void Fit(PlayRowSize size)
    {
        if (_size == size) return;
        _size = size;
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        AddThemeConstantOverride("separation", compact ? 10 : 28);
        _teams.AddThemeConstantOverride("separation", 2);
        _panel.CustomMinimumSize = new Vector2(compact ? 250f : medium ? 330f : 420f, 0f);
        foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) _margin.AddThemeConstantOverride(side, compact ? 12 : medium ? 16 : 22);
        _side.AddThemeConstantOverride("separation", compact ? 4 : 8);
        _details.AddThemeConstantOverride("separation", compact ? 0 : 2);
        _parts?.Fit(compact);
        _name.AddThemeFontSizeOverride("font_size", compact ? 18 : medium ? 22 : 26);
        _who.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 15 : 17);
        ShowTeams(compact ? new(26f, 8f, 50f, 70f, 14) : medium ? new(28f, 10f, 56f, 78f, 15) : new(32f, 14f, 66f, 96f, 17), few: compact);
        ShowSide();
    }

    private static void Clear(Container parent)
    {
        foreach (Node child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }
}
