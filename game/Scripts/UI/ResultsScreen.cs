using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScctGame.Online;
using OpenScctGame.Options;
using OpenScctGame.Hud;
using OpenScctGame.Hud.Magma;

namespace OpenScctGame.UI;

/// <summary>
/// The results of a match: first the game's own full-screen "You Win" / "You Lose" banner (P_EndGame) when the UI
/// content is there, for <see cref="BannerSeconds"/> or until a key or click; then the winner and the reason, the
/// players' scores, and Rematch / Main menu.
/// </summary>
public partial class ResultsScreen : Control
{
    /// <summary>How long the end banner plays before the table: its opening and the "You Win" text (f0 to f33).</summary>
    public const float BannerSeconds = 3.5f;

    private EndGamePage? _banner;
    private MagmaCanvas? _canvas;
    private VBoxContainer? _column;
    private float _bannerTime;
    private Control? _demoPanel;
    private Label? _demoStatus;
    private Label? _demoHint;
    private Button? _demoFolder;

    public MatchResult? Result { get; set; }

    /// <summary>
    /// The online visit the results belong to, or null offline. Online, Rematch says the player is ready for the next
    /// round (the next game of the series, or the same match again), the host (or an admin) may send everyone back to
    /// the lobby, and Main menu leaves the server.
    /// </summary>
    public OpenScct.Server.Online.OnlineClient? Online { get; set; }

    /// <summary>Online: the host's Back to lobby.</summary>
    public Button? LobbyButton { get; private set; }

    /// <summary>Online: who the next round waits for.</summary>
    public Label? Waiting { get; private set; }

    public GridContainer? Table { get; private set; }

    public Label? Headline { get; private set; }

    public Button? RematchButton { get; private set; }

    public Button? MenuButton { get; private set; }

    /// <summary>The end banner page while it plays, else null.</summary>
    public EndGamePage? Banner => _banner;

    public bool BannerShowing => _banner is not null;

    public override void _Ready()
    {
        Theme = UiStyle.MenuTheme;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MatchResult result = Result ?? new MatchResult { Reason = MatchEndReason.Aborted };

        // Online the banner already played over the world for the 10 s before the end menu (the HUD's P_EndGame,
        // spec/game/end-of-round.md rules 17 and 18), so the end menu opens on the table.
        if (UiStyle.Assets is { } assets && result.Winner is not null && Online is null)
        {
            _banner = new EndGamePage(assets, result.LocalWon);
            _canvas = new MagmaCanvas { Name = "Banner", Assets = assets };
            AddChild(_canvas);
        }

        BuildLight(result);
    }

    /// <summary>Online and signed in: notes what the account had, to tell what the round earned. False when nobody is asked.</summary>
    private bool RememberAward()
    {
        if (Online is null || !AccountService.HasMaster || !AccountSettings.Current.SignedIn || AccountService.Get(GetTree()).Account is not { } known) return false;
        // OpenSCCT's own: the round reaches the master a moment after it ends; ask twice for what it earned.
        _earnedBefore = new HashSet<string>(known.Achievements.Where(a => a.Earned is not null).Select(a => a.Id), StringComparer.Ordinal);
        _xpBefore = known.Progress?.TotalXp;
        _awardBefore = known.Progress?.LastAward?.When;
        _askAt = [5f, 15f];
        return true;
    }

    /// <summary>Online and signed in: the achievements this round earned, once the master has them.</summary>
    public Label? Unlocks { get; private set; }

    private HashSet<string>? _earnedBefore;

    /// <summary>The account's XP and last award time before the round (null: the master had no levels then).</summary>
    private long? _xpBefore;
    private DateTimeOffset? _awardBefore;

    /// <summary>Online and signed in: the round's XP, level and new titles, once the master has them.</summary>
    public VBoxContainer? XpPanel { get; private set; }
    private float[] _askAt = [];
    private float _time;
    private Task<AccountInfo>? _ask;

    private bool _offlineShown;

    /// <summary>
    /// A round that belongs to no account: what it earned on this PC, once the final scoreboard is counted. It can
    /// arrive just after the results themselves.
    /// </summary>
    private void ShowOfflineAward()
    {
        if (_offlineShown || (_column is null && _round is null) || OfflineProgressStore.LastCounted is not { } counted ||
            Result?.Scoreboard?.RoundId is not { Length: > 0 } round || counted.RoundId != round)
        {
            return;
        }

        _offlineShown = true;
        AccountInfo account = OfflineProgressStore.Account;
        ShowXp(counted.Award, account, "Offline progress, kept on this PC", account.Achievements.Where(a => counted.Achievements.Contains(a.Id)));
    }

    private void AskForAchievements(float delta)
    {
        if (_earnedBefore is null)
        {
            return;
        }

        _time += delta;
        if (_ask is null && _askAt.Length > 0 && _time >= _askAt[0])
        {
            _askAt = _askAt[1..];
            _ask = AccountService.Call(c => c.AccountAsync());
        }

        if (_ask is not { IsCompleted: true } ask)
        {
            return;
        }

        _ask = null;
        if (!ask.IsCompletedSuccessfully)
        {
            return;
        }

        AccountService.Get(GetTree()).Update(ask.Result);
        List<AchievementInfo> fresh = ask.Result.Achievements.Where(a => a.Earned is not null && !_earnedBefore.Contains(a.Id)).ToList();
        XpAward? award = ask.Result.Progress is { LastAward: { } last } p && (p.TotalXp != _xpBefore || last.When != _awardBefore) ? last : null;
        if (award is not null)
        {
            ShowXp(award, ask.Result);
        }

        if (fresh.Count == 0 || Unlocks is null)
        {
            if (award is not null)
            {
                _askAt = [];
            }

            return;
        }

        _askAt = [];
        Unlocks.Text = string.Join("\n", fresh.Select(a =>
        {
            string rewards = CosmeticCatalog.DescribeAll(a.Rewards);
            return "Achievement unlocked: " + a.Title + (rewards.Length > 0 ? " - " + rewards : string.Empty);
        }));
        Unlocks.Visible = true;
    }

    private static List<string> XpParts(XpAward award)
    {
        var parts = new List<string>();
        void Part(string what, int xp)
        {
            if (xp > 0)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"{what} {xp:N0}"));
            }
        }

        Part("score", award.Score);
        Part("finish", award.Finish);
        Part("win", award.Win);
        Part("objectives", award.Objectives);
        Part("achievements", award.Achievements);
        return parts;
    }

    private static List<string> XpNotes(XpAward award, PlayerRank rank, bool offline, IEnumerable<AchievementInfo>? achievements)
    {
        List<string> notes = (achievements ?? []).Select(a => "Achievement unlocked: " + a.Title).ToList();
        if (award.LevelAfter > award.LevelBefore)
        {
            notes.Add(string.Create(CultureInfo.InvariantCulture, $"Level up! Level {award.LevelAfter}"));
        }

        notes.AddRange(award.NewTitles.Select(id => TitleCatalog.Find(id) is { } t ? "Title unlocked: " + t.Text : null).OfType<string>());
        if (rank.CanPrestige)
        {
            notes.Add($"Level {ProgressionK.MaxLevel}: you can enter prestige {rank.Prestige + 1} on the {(offline ? "Stats" : "Account")} page.");
        }
        return notes;
    }

    /// <summary>"+640 XP", the parts, the rank badge and bar, "Level up!", new titles and "Ready to prestige".</summary>
    private void ShowXp(XpAward award, AccountInfo account, string? heading = null, IEnumerable<AchievementInfo>? achievements = null)
    {
        if (XpPanel is not null || (_column is null && _round is null))
        {
            return;
        }

        if (_round is not null)
        {
            ShowXpLight(award, account, heading, achievements);
            return;
        }

        PlayerRank rank = RankBadge.OfAccount(account);
        XpPanel = new VBoxContainer { Name = "Xp", Alignment = BoxContainer.AlignmentMode.Center };
        if (heading is not null)
        {
            XpPanel.AddChild(new Label { Text = heading, Modulate = UiStyle.Dim, HorizontalAlignment = HorizontalAlignment.Center });
        }

        var head = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        head.AddThemeConstantOverride("separation", 16);
        head.AddChild(new RankBadge(40, 18).Show(rank, withTitle: true));
        var total = new Label { Text = string.Create(CultureInfo.InvariantCulture, $"+{award.Total:N0} XP"), Modulate = UiStyle.MenuTitle };
        total.AddThemeFontSizeOverride("font_size", 26);
        head.AddChild(total);
        XpPanel.AddChild(head);

        List<string> parts = XpParts(award);
        XpPanel.AddChild(new Label { Text = string.Join("    ", parts), Modulate = UiStyle.Dim, HorizontalAlignment = HorizontalAlignment.Center });
        XpPanel.AddChild(new UiProgress
        {
            Value = rank.Fraction, Fill = RankIcons.ColourOf(rank), CustomMinimumSize = new Vector2(520f, 6f),
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
        });

        List<string> notes = XpNotes(award, rank, heading is not null, achievements);
        if (notes.Count > 0)
        {
            XpPanel.AddChild(new Label
            {
                Text = string.Join("\n", notes), Modulate = UiStyle.MenuFocus, HorizontalAlignment = HorizontalAlignment.Center,
            });
        }

        _column!.AddChild(XpPanel);
        if (Unlocks is not null)
        {
            _column.MoveChild(XpPanel, Unlocks.GetIndex());
        }
    }

    public override void _Process(double delta)
    {
        AskForAchievements((float)delta);
        ShowOfflineAward();
        if (_banner is null || _canvas is null)
        {
            return;
        }

        _bannerTime += (float)delta;
        if (_bannerTime >= BannerSeconds)
        {
            SkipBanner();
            return;
        }

        _banner.Update((float)delta, GetViewportRect().Size);
        _canvas.Submit(_banner.DrawList.Items);
    }

    public override void _Input(InputEvent @event)
    {
        if (_banner is not null && @event is InputEventKey { Pressed: true } or InputEventMouseButton { Pressed: true })
        {
            SkipBanner();
            GetViewport().SetInputAsHandled();
        }
    }

    /// <summary>Ends the banner and shows the table.</summary>
    public void SkipBanner()
    {
        if (_banner is null)
        {
            return;
        }

        _banner = null;
        if (_canvas is not null)
        {
            _canvas.Visible = false;
        }

        if (_column is not null)
        {
            _column.Visible = true;
        }

        if (_round is not null)
        {
            _round.Visible = true;
            _round.Enter();
            return;
        }

        MenuButton?.GrabFocus();
    }

    public override void _ExitTree()
    {
        if (Online is { } online)
        {
            online.Changed -= RefreshWaiting;
        }
    }

    /// <summary>Online: the players the next round still waits for.</summary>
    private void RefreshWaiting()
    {
        if (Online is not { } online || Waiting is null)
        {
            return;
        }

        var waiting = new System.Collections.Generic.List<string>();
        foreach (OpenScct.Server.Online.LobbyPlayer p in online.Lobby.Players)
        {
            if (!p.IsSpectator && !p.Ready)
            {
                waiting.Add(p.Name);
            }
        }

        Waiting.Text = waiting.Count == 0 ? "Everyone is ready." : "Waiting for " + string.Join(", ", waiting) + ".";
        bool nextRound = online.Results is { GamesLeft: > 0 };
        if (RematchButton is not null)
        {
            RematchButton.Text = nextRound ? "Next round" : online.Lobby.CanControl ? "Return to lobby" : "Continue to lobby";
            RematchButton.TooltipText = nextRound ? "Ready for the next round. It starts when everyone is ready." :
                "The series is finished. Continue when everyone is ready to return to the lobby.";
            RematchButton.Disabled = online.Lobby.Local is { Ready: true };
        }
        if (LobbyButton is not null)
        {
            LobbyButton.Visible = nextRound && online.Lobby.CanControl;
            LobbyButton.Text = nextRound ? "End series & return to lobby" : "Return to lobby";
            LobbyButton.TooltipText = nextRound ? "Stop the remaining rounds and return everyone to the lobby." :
                "Return everyone to the lobby to choose the next match.";
        }
        if (_demoPanel is not null) _demoPanel.Visible = online.RecordDemos || online.PendingDemoSave;
        if (_demoStatus is not null) _demoStatus.Text = online.DemoRecordingStatus;
        if (_demoHint is not null) _demoHint.Visible = online.PendingDemoSave;
        if (_demoFolder is not null) _demoFolder.Visible = !online.PendingDemoSave && online.LastDemoPath is not null;
    }

    private void ToMainMenu()
    {
        if (Online is not null)
        {
            ConfirmBox.Open(this, new ConfirmBox
            {
                Question = Online.PendingDemoSave
                    ? "Your match demo is still being saved. Leaving now cancels the download. Leave the session?"
                    : "Leave the session?", YesCaption = "Leave", NoCaption = "Stay",
                Yes = () => OpenScctGame.Online.OnlineService.Get(GetTree()).Leave(),
            });
            return;
        }

        FrontEnd.ShowMainMenu(GetTree());
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (_round is not null) return; // The page has its own keys.
        if (@event is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) return;
        GetViewport().SetInputAsHandled();
        ToMainMenu();
    }

    private void Rematch()
    {
        if (Online is { } online)
        {
            online.SetReady(true);
            if (RematchButton is not null)
            {
                RematchButton.Disabled = true;
            }

            return;
        }

        if (Result?.Request is { } request)
        {
            FrontEnd.ShowLobby(GetTree(), PlayEntry.Current.CreateLobby(request, host: true) ?? new LocalLobby(request));
        }
    }
}
