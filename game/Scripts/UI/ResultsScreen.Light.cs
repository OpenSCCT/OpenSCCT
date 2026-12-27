using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScct.Net.Scoreboards;
using OpenScctGame.Hud;

namespace OpenScctGame.UI;

/// <summary>The results in the "In the light" look (docs/MENUS.md): how it went, what it earned, the scoreboard and what is next.</summary>
public partial class ResultsScreen
{
    private const string Unlocked = "Achievement unlocked: ";
    private LightRoundPage? _round;
    private PlayRowSize _roundSize = PlayRowSize.Medium;
    private readonly List<(Label Label, int Compact, int Medium, int Wide)> _roundWords = [];

    private void BuildLight(MatchResult result)
    {
        MoveChild(Ground(), 0);
        RoundScoreboard board = result.Scoreboard ?? BoardOf(result);
        int own = result.Scoreboard is null ? result.Rows.FindIndex(r => r.IsLocal) : result.LocalParticipantId;
        int? side = board.Rows.FirstOrDefault(p => p.ParticipantId == own)?.Team is 0 or 1 ? board.Rows.First(p => p.ParticipantId == own).Team : null;
        int? winner = result.Winner switch { HudSide.Spy => 0, HudSide.Merc => 1, _ => null };
        string title = result.DeathmatchLine() ?? (winner is null ? "Nobody won" : side is null ? winner == 0 ? "Spies won" : "Mercenaries won" : side == winner ? "You won" : "You lost");
        string facts = MatchResult.ReasonText(result.Reason);
        if (result.ObjectivesTotal > 0) facts += string.Create(CultureInfo.InvariantCulture, $", {result.ObjectivesTaken} of {result.ObjectivesTotal} objectives");
        facts += ". " + LightRoundPage.FactsOf(board, Online?.Maps, map: true);
        _round = new LightRoundPage(board, own, title, facts, ToMainMenu) { Name = "Round", Visible = _banner is null };
        // One side only, or said by the title already.
        _round.Outcome.Visible = result.DeathmatchLine() is null && winner is not null && side is not null;
        _round.Fitted = FitLight;
        Headline = _round.Title;
        if (Online is { } visit)
        {
            LobbyButton = _round.Button("BackToLobby", "Back to lobby", visit.BackToLobby);
            LobbyButton.Visible = visit.Lobby.CanControl;
        }

        RematchButton = _round.Button("Rematch", Online is null ? "Rematch" : "Next", Rematch);
        RematchButton.Disabled = result.Request is null && Online is null;
        MenuButton = _round.Keys.BackButton;
        MenuButton.Text = Online is null ? "Main menu" : "Leave";
        if (Online is { } online)
        {
            _round.Notes.Visible = true;
            _round.Notes.AddThemeConstantOverride("separation", 16);
            Waiting = Words("Waiting", 14, 16, 18, UiLight.Text);
            UiLight.Trimmed(Waiting);
            _round.Notes.AddChild(Waiting);
            var demo = new HBoxContainer { Name = "MatchDemo" };
            demo.AddThemeConstantOverride("separation", 12);
            _demoPanel = demo;
            _round.Notes.AddChild(demo);
            _demoStatus = Words("DemoStatus", 14, 16, 18, UiLight.Note);
            demo.AddChild(_demoStatus);
            _demoHint = Words("DemoHint", 14, 16, 18, UiLight.Note);
            _demoHint.Text = "Stay until it is saved.";
            demo.AddChild(_demoHint);
            var folder = new LightButton("DemoFolder", () => OS.ShellOpen(Play.Demo.DemoLibrary.SavedFolder), UiLight.Slate) { Text = "Open demos folder", Padding = 12f };
            folder.Relight();
            _demoFolder = folder;
            demo.AddChild(folder);
            online.Changed += RefreshWaiting;
            RefreshWaiting();
        }

        if (RememberAward())
        {
            Unlocks = Words("Unlocks", 14, 16, 18, UiLight.Text);
            Unlocks.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            Unlocks.Visible = false;
            _round.Extras.AddChild(Unlocks);
            Unlocks.VisibilityChanged += () => _round.Extras.Visible = true;
        }

        AddChild(_round);

        static ColorRect GroundRect() => new() { Name = "Ground", Color = UiLight.Base, MouseFilter = MouseFilterEnum.Ignore };

        ColorRect Ground()
        {
            ColorRect ground = GroundRect();
            ground.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            AddChild(ground);
            return ground;
        }
    }

    private Label Words(string name, int compact, int medium, int wide, Color colour, Font? font = null)
    {
        Label label = UiLight.Label(name, string.Empty, wide, colour, font);
        label.VerticalAlignment = VerticalAlignment.Center;
        _roundWords.Add((label, compact, medium, wide));
        FitWords(label, compact, medium, wide);
        return label;
    }

    private void FitWords(Label label, int compact, int medium, int wide) =>
        label.AddThemeFontSizeOverride("font_size", _roundSize == PlayRowSize.Compact ? compact : _roundSize == PlayRowSize.Medium ? medium : wide);

    private void FitLight(PlayRowSize size)
    {
        _roundSize = size;
        foreach ((Label label, int compact, int medium, int wide) in _roundWords) FitWords(label, compact, medium, wide);
        if (_demoFolder is { } folder) folder.AddThemeFontSizeOverride("font_size", size == PlayRowSize.Compact ? 14 : 16);
    }

    /// <summary>A server without scoreboards still says who scored what.</summary>
    private static RoundScoreboard BoardOf(MatchResult result) => new()
    {
        Map = result.Map, Mode = (int)(result.Mode ?? OpenScct.Core.EGameMode.GM_Multi), Completed = true,
        Winner = result.Winner switch { HudSide.Spy => 0, HudSide.Merc => 1, _ => 255 },
        Rows =
        [
            .. result.Rows.Select((r, i) => new ScoreboardPlayer
            {
                ParticipantId = i, Name = r.Name, Team = r.Side == HudSide.Merc ? 1 : 0, Score = r.Score, Kills = r.Kills, Deaths = r.Deaths,
                Objectives = r.Objectives, Rank = r.Rank, Lives = -2, PingMs = -1, StatsVersion = 0,
            }),
        ],
    };

    /// <summary>What the round earned, in one bar over the scoreboard: the total and its parts, the level, and what is new.</summary>
    private void ShowXpLight(XpAward award, AccountInfo account, string? heading, IEnumerable<AchievementInfo>? achievements)
    {
        PlayerRank rank = RankBadge.OfAccount(account);
        XpPanel = new VBoxContainer { Name = "Xp" };
        XpPanel.AddThemeConstantOverride("separation", 6);
        var frame = new PanelContainer { Name = "XpFrame" };
        frame.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Slate, 16f, 10f));
        frame.AddChild(XpPanel);
        var head = new HBoxContainer { Name = "XpHead" };
        head.AddThemeConstantOverride("separation", 16);
        XpPanel.AddChild(head);
        head.AddChild(new TextureRect
        {
            Name = "RankIcon", Texture = RankIcons.For(rank, 34), CustomMinimumSize = new Vector2(34f, 34f), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, SizeFlagsVertical = SizeFlags.ShrinkCenter,
        });
        Label total = Words("XpTotal", 18, 22, 26, UiLight.Text, UiLight.Bold), parts = Words("XpParts", 14, 16, 18, UiLight.Note), level = Words("XpLevel", 14, 16, 18, UiLight.Text, UiLight.Semi);
        total.Text = string.Create(CultureInfo.InvariantCulture, $"+{award.Total:N0} XP");
        parts.Text = string.Join(", ", XpParts(award));
        UiLight.Trimmed(parts);
        parts.TooltipText = parts.Text;
        level.Text = RankBadge.Describe(rank) + (heading is null ? string.Empty : ", offline");
        level.TooltipText = heading ?? string.Empty;
        head.AddChild(total);
        head.AddChild(parts);
        head.AddChild(level);
        var bar = new LightBar("XpBar", UiLight.Paper);
        bar.Value = rank.Fraction;
        XpPanel.AddChild(bar);
        List<string> notes = XpNotes(award, rank, heading is not null, achievements);
        if (notes.Count > 0)
        {
            Label news = Words("XpNotes", 14, 16, 18, UiLight.Text, UiLight.Semi);
            string[] unlocked = [.. notes.Where(n => n.StartsWith(Unlocked, StringComparison.Ordinal)).Select(n => n[Unlocked.Length..])];
            IEnumerable<string> rest = notes.Where(n => !n.StartsWith(Unlocked, StringComparison.Ordinal));
            news.Text = string.Join(". ", unlocked.Length > 1 ? [$"{unlocked.Length} achievements unlocked: {string.Join(", ", unlocked)}", .. rest] : notes);
            news.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            XpPanel.AddChild(news);
        }

        _round!.Extras.Visible = true;
        _round.Extras.AddChild(frame);
        _round.Extras.MoveChild(frame, 0);
    }
}
