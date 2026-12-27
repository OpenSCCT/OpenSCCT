using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScctGame.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// The Account page in the "In the light" look (docs/MENUS.md): one thing to do over a picture until somebody is signed in,
/// then the rank, the account's own actions, the career in six numbers and the titles. Signing in, claiming a name and the
/// rest of the talk with the master are in AccountScreen.cs.
/// </summary>
public partial class AccountScreen
{
    private readonly List<LightTitleRow> _titleRows = [];
    private bool _light, _leavingLight;
    private LightPageFrame? _frame;
    private LightBackdrop? _backdrop;
    private MarginContainer? _lightContent;
    private LightScroll? _titleScroll, _profileScroll;
    private Label? _titleNote, _loadNote, _appearanceStatus;
    private LightButton? _retry;
    private Control? _appearanceChoices, _lightEntry;
    private string? _wornTitle;

    /// <summary>Isolated runs: what the appearance sync says and whether it asks which look to keep.</summary>
    internal (string Status, bool Conflict)? PreviewAppearance { get; init; }

    /// <summary>Isolated runs: how often the question before a prestige was answered with yes.</summary>
    internal int PreviewPrestiges { get; private set; }

    private void BuildLight()
    {
        _light = true;
        BuildCanvas(responsive: true);
        _frame = new LightPageFrame(this, PageCanvas, "Account", new LightTopBar(LightTab.Career + 1, () => { }) { AccountStay = EnterLight }, StepBack,
            ("Page Up / Down", "Right stick", "Scroll"), ("Enter", "A", "Select"), ("Tab", string.Empty, "Next group"));
        _frame.Bar!.AccountButton.Mark(LightEdge.Bottom);
        _backdrop = new LightBackdrop(MainMenu.LightPicture(GetTree()));
        // Words stand anywhere over it on a wide window, so it is darker than behind the main menu.
        var shade = new ColorRect { Name = "Dusk", Color = UiLight.Ink with { A = 0.4f }, MouseFilter = MouseFilterEnum.Ignore };
        shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _backdrop.AddChild(shade);
        _frame.Behind.AddChild(_backdrop);
        _status = _frame.Beside;
        _lightContent = new MarginContainer { Name = "Content" };
        _frame.Add(_lightContent);
        _frame.Enter = EnterLight;
        _frame.Groups = LightGroups;
        AddChild(_frame);
        _frame.FitPage();

        if (Preview is { } preview)
        {
            _link = preview.Link;
            _changingName = preview.ChangingName;
            ShowView(preview.View);
            if (preview.Status is { } status) ShowStatus(status);
            if (preview.PrestigeArmed) AskPrestige();
            ShowLoading();
            return;
        }

        _service = AccountService.Get(GetTree());
        _service.Changed += OnAccountUpdated;
        _service.AppearanceChanged += ShowAppearance;
        TreeExiting += () => _service.AppearanceChanged -= ShowAppearance;
        AccountSettings account = AccountSettings.Current;
        if (!AccountService.HasMaster) ShowView(View.NoMaster);
        else if (!account.SignedIn) ShowView(View.SignedOut);
        else
        {
            _refresh = AccountService.Call(c => c.AccountAsync());
            ShowView(account.Name.Length == 0 ? View.PickName : View.SignedIn);
        }
    }

    /// <summary>Escape and Back: out of a name change first, then to the main menu.</summary>
    private void StepBack()
    {
        if (_changingName) CancelName();
        else if (!_leavingLight)
        {
            _leavingLight = true;
            FrontEnd.ShowMainMenu(GetTree());
        }
    }

    private void CancelName()
    {
        _changingName = false;
        ShowStatus(string.Empty);
        ShowView(View.SignedIn);
    }

    // ---- views ------------------------------------------------------------------------------------------------------

    private void ShowLightView(bool sameView)
    {
        Control? focus = GetViewport().GuiGetFocusOwner();
        bool inside = focus is null || !PageCanvas.IsAncestorOf(focus) && !IsAncestorOf(focus) || _lightContent!.IsAncestorOf(focus);
        string? before = sameView ? focus?.Name.ToString() : null;
        int titles = sameView ? _titleScroll?.ScrollVertical ?? 0 : 0, profile = sameView ? _profileScroll?.ScrollVertical ?? 0 : 0;
        // Typing goes on when an update builds the page anew.
        string? typed = sameView ? _nameEdit?.Text : null;
        bool fromName = _nameEdit is not null && _view == View.SignedIn;
        foreach (Node child in _lightContent!.GetChildren())
        {
            _lightContent.RemoveChild(child);
            child.QueueFree();
        }

        _frame!.Forget();
        _titleRows.Clear();
        _nameEdit = null;
        _titleSummary = _titleNote = _loadNote = _appearanceStatus = null;
        _appearanceChoices = null;
        _retry = null;
        _titleScroll = _profileScroll = null;
        // A message stands under the words here and beside the heading there.
        string said = _status!.Text;
        _frame.Beside.Text = string.Empty;
        _status = _frame.Beside;
        _backdrop!.Visible = _view != View.SignedIn;
        switch (_view)
        {
            case View.NoMaster:
                LightNoMaster();
                break;
            case View.SignedOut:
                LightSignedOut();
                break;
            case View.Waiting:
                LightWaiting();
                break;
            case View.PickName:
                LightPickName(typed);
                break;
            default:
                LightSignedIn();
                if (titles > 0) _titleScroll?.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, titles);
                if (profile > 0) _profileScroll?.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, profile);
                break;
        }

        ShowStatus(said);
        if (!inside) return;
        if (fromName) before = "ChangeName";
        if (before is not null && _lightContent.FindChild(before, true, false) is Control again && again.FocusMode != FocusModeEnum.None && again.IsVisibleInTree()) again.GrabFocus();
        else EnterLight();
    }

    private void EnterLight() => (_lightEntry is { } entry && IsInstanceValid(entry) && entry.IsVisibleInTree() ? entry : _frame!.Keys.BackButton).GrabFocus();

    private IEnumerable<(Control Entry, Control[] Parts)> LightGroups()
    {
        if (_view != View.SignedIn)
        {
            if (_lightEntry is { } entry) yield return (entry, [_lightContent!]);
            yield break;
        }

        foreach ((string group, string first) in new[] { ("AccountButtons", "ChangeName"), ("CareerActions", "FullStats") })
            yield return ((Control)_lightContent!.FindChild(first, true, false), [(Control)_lightContent.FindChild(group, true, false)]);
        if (_titleRows.Count > 0) yield return (_titleRows.FirstOrDefault(r => r.Title == _wornTitle) ?? _titleRows[0], [_titleScroll!]);
    }

    /// <summary>The page before somebody is signed in: words and what to do about them, at the left over the picture.</summary>
    private VBoxContainer Door(string name, string heading, string help)
    {
        var column = new VBoxContainer { Name = name };
        _lightContent!.AddChild(column);
        var words = new VBoxContainer { Name = "Words", SizeFlagsHorizontal = SizeFlags.ShrinkBegin, SizeFlagsVertical = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center };
        column.AddChild(words);
        _frame!.Fit(s => words.CustomMinimumSize = new Vector2(LightPageFrame.Pick(s, 440f, 560f, 660f), 0f));
        _frame.Gap(words, 8, 12, 16);
        _frame.Gap(column, 8, 16, 24);
        bool notice = !string.IsNullOrWhiteSpace(Notice);
        if (notice) _frame.Text(words, "Notice", Notice!, (15, 17, 19), UiLight.Text, UiLight.Semi)
            .AddThemeStyleboxOverride("normal", UiLight.Fill(UiLight.Line with { A = 0.92f }, 16f, 8f));
        Label title = _frame.Text(words, "Heading", heading, (28, 38, 48), UiLight.Text, UiLight.Wide);
        title.AddThemeConstantOverride("line_spacing", -6);
        // The reason this page opened says more than the usual words, and a small window has no room for both.
        if (!notice || _view != View.SignedOut) _frame.Text(words, "Help", help, (15, 18, 20), UiLight.Note);
        return words;
    }

    /// <summary>A door's last words. What the page answers takes their place, so that an answer moves nothing.</summary>
    private void Answers(Container words, string name, string note)
    {
        var room = new MarginContainer { Name = "Answer" };
        words.AddChild(room);
        _frame!.Fit(s => room.CustomMinimumSize = new Vector2(0f, LightPageFrame.Pick(s, 50f, 60f, 70f)));
        Label usual = _frame.Note(room, name, note);
        usual.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        _status = _frame.Text(room, "Status", string.Empty, (15, 17, 19), UiLight.Text, UiLight.Semi);
        _status.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        _status.AddThemeConstantOverride("line_spacing", -3);
        _status.AddThemeStyleboxOverride("normal", UiLight.Fill(UiLight.Line with { A = 0.92f }, 16f, 6f));
        Label answer = _status;
        answer.VisibilityChanged += () => usual.Visible = !answer.Visible;
    }

    private LightRow Large(Container parent, string name, string title, string note, Action pressed)
    {
        var row = new LightRow(name, pressed, large: true);
        row.Set(title, note);
        parent.AddChild(row);
        _frame!.Fit(s => row.Fit(s == PlayRowSize.Compact, tight: false));
        return row;
    }

    private void LightNoMaster()
    {
        VBoxContainer words = Door("NoMaster", "Connect your account", "Choose a server for accounts under Find a session. Then you can sign in and keep your progress.");
        _lightEntry = Large(words, "FindSession", "Find a session", "You choose the server there", () => FrontEnd.Show(GetTree(), new ServerBrowserScreen()));
        Answers(words, "OfflineHelp", "Offline and local network play need no account.");
    }

    private void LightSignedOut()
    {
        VBoxContainer words = Door("SignedOut", "Make your progress count", "Sign in with Discord to claim your player name and keep your career with you.");
        _lightEntry = Large(words, "SignIn", "Sign in with Discord", "Opens your browser", SignIn);
        Answers(words, "GuestHelp", "Without an account you can still play offline, on a local network and on servers that allow guests.");
        var gains = new HBoxContainer { Name = "AccountBenefits" };
        _frame!.Gap(gains, 6, 10, 12);
        words.GetParent().AddChild(gains);
        Gain("Identity", "Your name", "Nobody else can use it. Servers that ask for an account let you in.");
        Gain("Progress", "Your career", "Stats, levels and achievements count. They unlock looks for the Armoury.");
        Gain("Settings", "Your settings", "Your controls and preferences come with you to another PC.");

        void Gain(string name, string caption, string text)
        {
            VBoxContainer column = _frame!.Panel(gains, name);
            var panel = (PanelContainer)column.GetParent();
            panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _frame.Caption(column, caption);
            _frame.Note(column, "Description", text);
        }
    }

    private void LightWaiting()
    {
        VBoxContainer words = Door("Waiting", "Finish in your browser", "Check that the browser shows this code. Then sign in with Discord there. This page goes on by itself.");
        Label code = UiLight.Label("Code", _link?.Code ?? string.Empty, 64, UiLight.Text, UiLight.Wide);
        code.HorizontalAlignment = HorizontalAlignment.Center;
        code.AddThemeStyleboxOverride("normal", UiLight.Fill(UiLight.Slate, 16f, 10f));
        words.AddChild(code);
        _frame!.Fit(s => code.AddThemeFontSizeOverride("font_size", LightPageFrame.Pick(s, 40, 54, 66)));
        _frame.Note(words, "UrlHelp", "If the browser did not open, open this address yourself:");
        var url = new LineEdit { Name = "Url", AccessibilityName = "Sign-in address", Text = _link?.Url ?? string.Empty, Editable = false, VirtualKeyboardEnabled = false, SelectAllOnFocus = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        UiLight.StyleReadOnly(url);
        words.AddChild(url);
        FitField(url);
        HBoxContainer buttons = Row(words, "WaitingActions");
        _lightEntry = _frame.Button(buttons, "CopyAddress", "Copy address", () =>
        {
            DisplayServer.ClipboardSet(_link?.Url ?? string.Empty);
            ShowStatus("Address copied.");
        }, UiLight.Line);
        _frame.Button(buttons, "CancelSignIn", "Cancel sign-in", CancelSignIn, UiLight.Line);
        Answers(words, "WaitingStatus", "Waiting for Discord…");
    }

    private void LightPickName(string? typed)
    {
        VBoxContainer words = Door("PickName", _changingName ? "Change your player name" : "Choose your player name",
            $"This is the name other players see. It has {PlayerNames.MinClaimLength} to {PlayerNames.MaxClaimLength} letters, digits, _ - or . characters. Nobody else can use it while it is yours.");
        string start = typed ?? (Preview is { } preview ? preview.Account?.Name ?? string.Empty : AccountSettings.Current.Name);
        if (typed is null && start.Length == 0 && PlayerNames.ClaimProblem(SettingsStore.Current.PlayerName) is null) start = SettingsStore.Current.PlayerName;
        _nameEdit = new LineEdit { Name = "Name", AccessibilityName = "Player name", Text = start, MaxLength = PlayerNames.MaxClaimLength, PlaceholderText = "Your name", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        UiLight.StyleField(_nameEdit);
        _nameEdit.CaretColumn = start.Length;
        _nameEdit.TextSubmitted += _ => Claim();
        words.AddChild(_nameEdit);
        FitField(_nameEdit);
        _lightEntry = _nameEdit;
        HBoxContainer buttons = Row(words, "NameButtons");
        _frame!.Button(buttons, "Claim", _changingName ? "Save name" : "Claim name", Claim, UiLight.Line);
        if (_changingName) _frame.Button(buttons, "CancelName", "Cancel", CancelName, UiLight.Line);
        else _frame.Button(buttons, "SignOut", "Sign out", SignOut, UiLight.Line);
        Answers(words, "NameNote", string.Empty);
    }

    private void FitField(LineEdit field) => _frame!.Fit(s =>
    {
        field.CustomMinimumSize = new Vector2(0f, LightPageFrame.Pick(s, 40f, 48f, 54f));
        field.AddThemeFontSizeOverride("font_size", LightPageFrame.Pick(s, 16, 18, 21));
    });

    private HBoxContainer Row(Container parent, string name)
    {
        var row = new HBoxContainer { Name = name };
        parent.AddChild(row);
        _frame!.Gap(row, 4, 6, 8);
        return row;
    }

    // ---- signed in --------------------------------------------------------------------------------------------------

    private void LightSignedIn()
    {
        AccountSettings settings = AccountSettings.Current;
        AccountInfo? info = Preview is { } preview ? preview.Account : _service?.Account;
        string name = Preview is not null ? info?.Name ?? "Your account" : settings.Name;
        bool admin = Preview is not null ? info?.Admin == true : settings.Admin;
        var body = new HBoxContainer { Name = "SignedIn" };
        _lightContent!.AddChild(body);
        _frame!.Gap(body, 12, 28, 32);

        var side = new VBoxContainer { Name = "ProfileSide", SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 0.8f };
        body.AddChild(side);
        _frame.Gap(side, 5, 8, 10);
        var facts = new VBoxContainer { Name = "ProfileFacts", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _frame.Gap(facts, 6, 10, 14);
        _profileScroll = new LightScroll("ProfileScroll", facts);
        _profileScroll.AddChild(new CareerScroll());
        side.AddChild(_profileScroll);
        LightRank(facts, info, name, admin);
        _appearanceStatus = _frame.Note(facts, "AppearanceStatus", string.Empty);
        HBoxContainer choices = Row(facts, "AppearanceChoices");
        _appearanceChoices = choices;
        _frame.Button(choices, "ReloadAppearance", "Take the account’s look", () => _service?.ReloadAppearance());
        _frame.Button(choices, "ReapplyAppearance", "Keep this PC’s look", () => _service?.ReapplyAppearance());
        ShowAppearance();
        var notes = new VBoxContainer { Name = "ProfileNotes", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _frame.Gap(notes, 6, 10, 14);
        facts.AddChild(_frame.Measured(notes, 610, 650, 740));
        if (info?.Progress is not null)
        {
            _frame.Note(notes, "XpHelp", $"A finished round gives {ProgressionK.FinishXp} XP and {ProgressionK.ScoreXp} for each point of score. A win gives {ProgressionK.WinXp}, an objective {ProgressionK.ObjectiveXp} " +
                $"and an achievement {ProgressionK.AchievementXp} to {ProgressionK.MetaAchievementXp}. Rounds against bots count too.");
        }

        _frame.Note(notes, "SettingsHelp", "Your settings and controls follow your account. Display and microphone settings stay on this PC.");

        var buttons = new VBoxContainer { Name = "AccountButtons" };
        side.AddChild(buttons);
        _frame.Gap(buttons, 2, 4, 4);
        bool resting = info?.NameChangeAllowed is { } allowed && allowed > DateTimeOffset.UtcNow;
        string from = resting ? info!.NameChangeAllowed!.Value.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture) : string.Empty;
        var change = new LightValueRow("ChangeName", () =>
        {
            if (resting)
            {
                ShowStatus("You can change your name again on " + from + ".");
                return;
            }

            _changingName = true;
            ShowStatus(string.Empty);
            ShowView(View.PickName);
        });
        change.Set("Change name", resting ? "From " + from : string.Empty);
        buttons.AddChild(change);
        _frame.Fit(s => change.Fit(s == PlayRowSize.Compact));
        _frame.Button(buttons, "SignOut", "Sign out", SignOut).Alignment = HorizontalAlignment.Left;

        var career = new VBoxContainer { Name = "CareerSide", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        body.AddChild(career);
        _frame.Gap(career, 5, 8, 10);
        LightCareer(career, info);
        if (info?.Progress is { } progress) LightTitles(career, progress);
        _lightEntry = _titleRows.FirstOrDefault(r => r.Title == _wornTitle) ?? (Control)change;
        ShowLoading();
    }

    private void LightRank(Container parent, AccountInfo? info, string name, bool admin)
    {
        PlayerRank rank = RankBadge.OfAccount(info);
        VBoxContainer panel = _frame!.Panel(parent, "Rank");
        HBoxContainer line = Row(panel, "Person");
        _frame.Gap(line, 10, 14, 20);
        var emblem = new TextureRect
        {
            Name = "Badge",
            Texture = RankIcons.For(rank, 96),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            Visible = !rank.IsNone,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        line.AddChild(emblem);
        _frame.Fit(s => emblem.CustomMinimumSize = Vector2.One * LightPageFrame.Pick(s, 48f, 64f, 84f));
        var names = new VBoxContainer { Name = "Names", SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center };
        names.AddThemeConstantOverride("separation", 0);
        line.AddChild(names);
        Label player = UiLight.Trimmed(UiLight.Label("AccountName", name, 28, UiLight.Text, UiLight.Bold));
        player.TooltipText = name;
        player.MouseFilter = MouseFilterEnum.Pass;
        names.AddChild(player);
        // Sixteen wide letters get a smaller size before they lose their end.
        player.Resized += FitName;
        _frame.Fit(_ => FitName());
        string level = rank.IsNone ? "Signed in" : rank.IsMaster ? $"Master prestige, level {rank.Level}" : rank.Prestige > 0 ? $"Prestige {rank.Prestige}, level {rank.Level}" : $"Level {rank.Level}";
        _frame.Text(names, "Level", admin ? level + ". Administrator" : level, (15, 18, 21), UiLight.Note, UiLight.Semi);

        if (info?.Progress is not { } progress)
        {
            _loadNote = _frame.Note(panel, info is null ? "LoadingRank" : "LegacyRank", info is null ? string.Empty : "This server does not count levels yet.");
            _retry = _frame.Button(panel, "TryAgain", "Try again", Retry, UiLight.Line);
            _retry.Visible = false;
        }
        else
        {
            var bar = new LightBar("XpBar", UiLight.Paper) { Value = rank.Fraction };
            panel.AddChild(bar);
            _frame.Fit(s => bar.CustomMinimumSize = new Vector2(0f, LightPageFrame.Pick(s, 6f, 9f, 12f)));
            _frame.Text(panel, "NextLevel", rank.AtCap ? string.Create(CultureInfo.InvariantCulture, $"This is the top level. {progress.TotalXp:N0} XP in all.")
                : string.Create(CultureInfo.InvariantCulture, $"{rank.XpIntoLevel:N0} of {rank.XpForNext:N0} XP to level {rank.Level + 1}. {progress.TotalXp:N0} XP in all."), (14, 16, 18), UiLight.Text);
            if (rank.CanPrestige)
            {
                _frame.Text(panel, "PrestigeHelp", $"You can start again at level 1 for the prestige {rank.Prestige + 1} emblem and a new title.", (14, 16, 18), UiLight.Text, UiLight.Semi);
                _frame.Button(panel, "Prestige", $"Enter prestige {rank.Prestige + 1}", AskPrestige, UiLight.Line);
            }
            else if (rank.IsMaster) _frame.Text(panel, "MasterRank", "Master prestige is the highest rank there is.", (14, 16, 18), UiLight.Text, UiLight.Semi);

            LightEmblems(parent, rank);
        }

        void FitName()
        {
            if (_frame is null || player.Size.X < 1f) return;
            int most = LightPageFrame.Pick(_frame.Size, 20, 26, 32), size = most;
            float needs = player.GetThemeFont("font").GetStringSize(name, HorizontalAlignment.Left, -1f, most).X;
            if (needs > player.Size.X - 2f) size = Math.Max(14, (int)(most * (player.Size.X - 2f) / needs));
            if (player.GetThemeFontSize("font_size") != size) player.AddThemeFontSizeOverride("font_size", size);
        }
    }

    private void LightEmblems(Container parent, PlayerRank rank)
    {
        var column = new VBoxContainer { Name = "Emblems" };
        parent.AddChild(column);
        _frame!.Gap(column, 3, 5, 8);
        int reached = rank.IsMaster ? ProgressionK.MaxPrestige + 1 : rank.Prestige;
        _frame.Caption(column, $"Prestige emblems, {reached} of {ProgressionK.MaxPrestige + 1}");
        // Equal cells, so that the row fills the column at any width.
        var row = new HBoxContainer { Name = "EmblemRow" };
        column.AddChild(row);
        _frame.Gap(row, 2, 4, 6);
        for (int p = 1; p <= ProgressionK.MaxPrestige + 1; p++)
        {
            bool master = p > ProgressionK.MaxPrestige, have = p <= reached;
            var icon = new TextureRect
            {
                Name = "Emblem" + p,
                Texture = master ? RankIcons.Master(64) : RankIcons.Prestige(p, 64),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Modulate = have ? Colors.White : new Color(1f, 1f, 1f, 0.22f),
                MouseFilter = MouseFilterEnum.Stop,
                TooltipText = (master ? "Master prestige" : Progression.PrestigeNames[p]) + (have ? string.Empty
                    : master ? $". Reach level {ProgressionK.MaxLevel} at prestige {ProgressionK.MaxPrestige}." : ". Not reached yet."),
            };
            row.AddChild(icon);
            _frame.Fit(s => icon.CustomMinimumSize = new Vector2(0f, LightPageFrame.Pick(s, 24f, 32f, 40f)));
        }
    }

    private void LightCareer(Container parent, AccountInfo? info)
    {
        _frame!.Caption(parent, "Career so far");
        if (info is not null)
        {
            AccountStats stats = info.Stats;
            var grid = new GridContainer { Name = "Stats", Columns = 3 };
            parent.AddChild(grid);
            _frame.Gap(grid, 4, 6, 8);
            Number("Matches", "Matches played", stats.Matches, UiLight.Text);
            Number("SpyWins", "Spy wins", stats.SpyWins, UiLight.Spy);
            Number("MercWins", "Mercenary wins", stats.MercWins, UiLight.Merc);
            Number("Losses", "Losses", stats.Losses, UiLight.Text);
            Number("Kills", "Kills", stats.Kills, UiLight.Text);
            Number("Deaths", "Deaths", stats.Deaths, UiLight.Text);
            _frame.Note(parent, "CountingHelp", stats.Matches == 0 ? "Your career starts with your first counted round on an official server." : "Counted rounds on official servers.");

            void Number(string name, string caption, int value, Color colour)
            {
                var cell = new PanelContainer { Name = name, SizeFlagsHorizontal = SizeFlags.ExpandFill };
                grid.AddChild(cell);
                _frame!.Fit(s => cell.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Slate, LightPageFrame.Pick(s, 8f, 14f, 18f), LightPageFrame.Pick(s, 3f, 6f, 10f))));
                var column = new VBoxContainer { Name = "Column" };
                column.AddThemeConstantOverride("separation", -2);
                cell.AddChild(column);
                Label number = UiLight.Label("Value", StatsModel.Number(value), 26, colour, UiLight.Bold), words = UiLight.Label("Label", caption, 16, UiLight.Note);
                column.AddChild(number);
                column.AddChild(words);
                _frame.Fit(s =>
                {
                    number.AddThemeFontSizeOverride("font_size", LightPageFrame.Pick(s, 17, 22, 28));
                    words.AddThemeFontSizeOverride("font_size", LightPageFrame.Pick(s, 13, 15, 17));
                });
            }
        }

        else _frame.Note(parent, "NoStats", "Your record and titles show here once your account has loaded.");

        HBoxContainer actions = Row(parent, "CareerActions");
        _frame.Button(actions, "FullStats", "All stats", () => FrontEnd.ShowStats(GetTree()));
        _frame.Button(actions, "MatchHistory", "Match history", () => FrontEnd.ShowMatchHistory(GetTree()));
        _frame.Button(actions, "AchievementsPage", "Achievements", () => FrontEnd.ShowAchievements(GetTree()));
    }

    private void LightTitles(Container parent, ProgressInfo progress)
    {
        _wornTitle = SettingsStore.Current.Title is { } chosen && progress.Titles.Contains(chosen) ? chosen : null;
        _frame!.Caption(parent, $"Player title, {progress.Titles.Count} of {TitleCatalog.All.Count} unlocked").Name = "TitleCaption";
        var list = new GridContainer { Name = "TitleList", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _titleScroll = new LightScroll("TitleScroll", list);
        parent.AddChild(_titleScroll);
        _frame.Gap(list, 3, 4, 6);
        _frame.Fit(s => list.Columns = s == PlayRowSize.Compact ? 1 : 2);
        Add(null, "No title", "Nothing stands under your name.", have: true);
        foreach (TitleItem title in TitleCatalog.All.OrderByDescending(t => progress.Titles.Contains(t.Id)))
        {
            bool have = progress.Titles.Contains(title.Id);
            Add(title.Id, title.Text, have ? title.HowToUnlock.Replace("Reach", "Reached", StringComparison.Ordinal).Replace("Earn the", "Earned the", StringComparison.Ordinal) : title.HowToUnlock, have);
        }

        _titleNote = _frame.Note(parent, "TitleNote", TitleHelp);
        MarkTitles();

        void Add(string? id, string text, string how, bool have)
        {
            LightTitleRow? row = null;
            row = new LightTitleRow("Title_" + (id ?? "none"), id, have, () =>
            {
                if (!have)
                {
                    ShowStatus(text + " is locked. " + how);
                    return;
                }

                _wornTitle = id;
                Equip(id, text);
                MarkTitles();
            }) { TooltipText = how };
            row.FocusEntered += () => _titleNote!.Text = how;
            row.FocusExited += () =>
            {
                if (_titleNote is { } note) note.Text = TitleHelp;
            };
            row.Set(text, string.Empty);
            _titleRows.Add(row);
            list.AddChild(row);
            _frame!.Fit(s => row.Fit(s == PlayRowSize.Compact));
        }
    }

    private const string TitleHelp = "Your title stands under your name in lobbies and the hub.";

    private void MarkTitles()
    {
        foreach (LightTitleRow row in _titleRows)
        {
            row.Mark(row.Title == _wornTitle ? LightEdge.Left : LightEdge.None);
            string state = row.Title == _wornTitle ? "In use" : row.Unlocked ? string.Empty : "Locked";
            row.Set(row.AccessibilityName, state);
            row.AccessibilityDescription = state.Length > 0 ? state + ". " + row.TooltipText : row.TooltipText;
        }
    }

    // ---- actions ----------------------------------------------------------------------------------------------------

    private void AskPrestige()
    {
        AccountInfo? info = Preview is { } preview ? preview.Account : _service?.Account;
        if (_prestige is not null || !RankBadge.OfAccount(info).CanPrestige) return;
        int next = RankBadge.OfAccount(info).Prestige + 1;
        ConfirmBox.Open(this, new ConfirmBox
        {
            Name = "PrestigeConfirmation",
            Question = $"Enter prestige {next}? You go back to level 1 with a new emblem and title. Pistols and finishes that need a level lock again. Your achievements, mastery rewards, titles and stats stay.",
            YesCaption = $"Enter prestige {next}",
            NoCaption = "Cancel",
            Yes = () =>
            {
                if (Preview is not null) PreviewPrestiges++;
                SendPrestige();
            },
        });
    }

    private void Retry()
    {
        if (Preview is not null || _refresh is not null) return;
        ShowStatus(string.Empty);
        _refresh = AccountService.Call(c => c.AccountAsync());
    }

    private void ShowAppearance()
    {
        if (_appearanceStatus is null || _appearanceChoices is null) return;
        bool managed = PreviewAppearance is not null || AccountSettings.Current.SignedIn && _service is { AppearanceManaged: true };
        _appearanceStatus.Text = PreviewAppearance?.Status ?? _service?.AppearanceStatus ?? string.Empty;
        _appearanceStatus.Visible = managed && _appearanceStatus.Text.Length > 0;
        _appearanceChoices.Visible = managed && (PreviewAppearance?.Conflict ?? _service?.AppearanceConflict == true);
    }

    private void ShowLoading()
    {
        AccountInfo? info = Preview is { } preview ? preview.Account : _service?.Account;
        if (_loadNote is null || _retry is null || info is not null) return;
        bool failed = Preview is { } shown ? shown.Status is not null : _refresh is null;
        string text = failed ? "Your account has not loaded." : "Asking the server for your account…";
        if (_loadNote.Text != text) _loadNote.Text = text;
        _retry.Visible = failed;
    }

    private void ProcessLight()
    {
        ShowLoading();
        _frame!.Keys.Unused = _profileScroll is { } scroll && scroll.GetVScrollBar().Visible ? string.Empty : "Page Up / Down";
    }
}

/// <summary>A title in the list. A locked one can be lit to read how it is unlocked.</summary>
public partial class LightTitleRow : LightValueRow
{
    public LightTitleRow() : this("LightTitleRow", null, true, static () => { }) { }

    public LightTitleRow(string name, string? title, bool unlocked, Action pressed) : base(name, pressed)
    {
        Title = title;
        Unlocked = unlocked;
    }

    public string? Title { get; }

    public bool Unlocked { get; }
}
