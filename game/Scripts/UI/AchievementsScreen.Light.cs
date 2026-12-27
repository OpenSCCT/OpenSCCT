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
/// The achievements as a part of the "In the light" Career page (docs/MENUS.md): the groups at the left, the achievements as
/// pictures of what they unlock, and the lit one with that look on the model.
/// </summary>
public partial class AchievementsScreen
{
    private readonly List<(Achievement Item, LightCosmeticTile Tile)> _lightTiles = [];
    private readonly List<(AchievementCategory? Category, LightValueRow Row)> _groupRows = [];
    private bool _light;
    private LightCareerFrame? _frame;
    private HBoxContainer? _lightBody;
    private VBoxContainer? _groupList, _tileSide;
    private GridContainer? _tileGrid;
    private LightScroll? _tileScroll;
    private Label? _lightNote;
    private LightItemPanel? _itemPanel;
    private LightValueRow? _progressRow;
    private Achievement? _lit;
    private int _reward;

    private void BuildLight()
    {
        _light = true;
        BuildCanvas(responsive: true);
        ProgressSourceBar.FollowSession(GetTree());
        _service = AccountService.Get(GetTree());
        _frame = new LightCareerFrame(this, PageCanvas, CareerPart.Achievements, OpenPart, FocusTile,
            ("Drag", string.Empty, "Turn the model"), ("Enter", "A", "Next look"), ("Tab", string.Empty, "Next group"));
        _frame.Groups = LightGroups;
        _lightBody = new HBoxContainer { Name = "Achievements" };
        _frame.Add(_lightBody);
        var nav = new VBoxContainer { Name = "GroupNav" };
        _lightBody.AddChild(nav);
        _groupList = new VBoxContainer { Name = "Groups", SizeFlagsVertical = SizeFlags.ExpandFill };
        nav.AddChild(_groupList);
        Group("All", null);
        foreach (AchievementCategory category in Enum.GetValues<AchievementCategory>()) Group(CategoryName(category), category);
        _progressRow = LightCareerFrame.ProgressRow(() =>
        {
            if (!ProgressSourceBar.Offline && _refresh is null) AskAccount();
            Rebuild();
        });
        nav.AddChild(_progressRow);
        _tileSide = new VBoxContainer { Name = "TileSide", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _lightBody.AddChild(_tileSide);
        _tileGrid = new GridContainer { Name = "Tiles", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _tileScroll = new LightScroll("TileScroll", _tileGrid);
        _tileSide.AddChild(_tileScroll);
        _lightNote = UiLight.Label("AchievementsNote", string.Empty, 17, UiLight.Note);
        _lightNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _tileSide.AddChild(_lightNote);
        _itemPanel = new LightItemPanel { LongNames = true };
        _lightBody.AddChild(_itemPanel);
        AskAccount();
        _lit = Listed(null).FirstOrDefault(a => a.Id == InitialAchievement);
        ShowTiles();
        Rebuild();
        FitLight();
        FocusTile();

        void Group(string text, AchievementCategory? category)
        {
            var row = new LightValueRow("Filter" + text, () =>
            {
                _filter = category;
                _lit = null;
                ShowTiles();
                Rebuild();
                FocusTile();
            });
            row.Set(text, string.Empty);
            _groupRows.Add((category, row));
            _groupList!.AddChild(row);
        }
    }

    private void AskAccount()
    {
        if (AccountService.HasMaster && AccountSettings.Current.SignedIn) _refresh = AccountService.Call(c => c.AccountAsync());
    }

    private void OpenPart(CareerPart part)
    {
        if (part == CareerPart.Achievements) FocusTile();
        else if (part == CareerPart.Matches) FrontEnd.ShowMatchHistory(GetTree());
        else FrontEnd.Show(GetTree(), new StatsScreen { AllStats = part == CareerPart.Stats });
    }

    /// <summary>What can be earned. An achievement whose every look belongs to equipment that left the game is not among it.</summary>
    internal static IEnumerable<Achievement> Listed(AchievementCategory? category) => Achievements.All.Where(a =>
        (category is null || a.Category == category) && (a.Rewards.Count == 0 || CareerModel.Rewards(a, ArmouryScreen.Wearable).Count > 0));

    private void ShowTiles()
    {
        foreach ((_, LightCosmeticTile old) in _lightTiles)
        {
            _tileGrid!.RemoveChild(old);
            old.QueueFree();
        }

        _lightTiles.Clear();
        foreach (Achievement achievement in Listed(_filter))
        {
            var tile = new LightCosmeticTile("Achievement_" + achievement.Id, achievement.Title, NextReward)
            {
                Item = CareerModel.Rewards(achievement, ArmouryScreen.Wearable).FirstOrDefault(),
                TooltipText = achievement.Title,
                TwoLines = true,
            };
            tile.FocusEntered += () =>
            {
                if (ReferenceEquals(_lit, achievement)) return;
                _lit = achievement;
                _reward = 0;
                ShowLit();
            };
            _lightTiles.Add((achievement, tile));
            _tileGrid!.AddChild(tile);
            if (_frame!.Size is { } size) tile.Fit(size);
        }

        _tileScroll!.ScrollVertical = 0;
        _lit ??= _lightTiles.FirstOrDefault().Item;
    }

    private void FocusTile() => (_lightTiles.FirstOrDefault(t => ReferenceEquals(t.Item, _lit)).Tile ?? (Control)_frame!.Head.Current).GrabFocus();

    /// <summary>Many achievements unlock something for several weapons or for both sides. A press shows the next.</summary>
    private void NextReward()
    {
        _reward++;
        ShowLit();
    }

    private void RebuildLight()
    {
        AccountInfo? account = ProgressSourceBar.Offline ? OfflineProgressStore.Account : _service?.Account;
        _reported = account?.Achievements.GroupBy(a => a.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal) ?? [];
        _local = new AccountProgress
        {
            Stats = account?.Stats ?? new AccountStats(),
            Earned = new HashSet<string>(_reported.Values.Where(a => a.Earned is not null).Select(a => a.Id), StringComparer.Ordinal),
        };
        foreach ((AchievementCategory? category, LightValueRow row) in _groupRows)
        {
            Achievement[] listed = [.. Listed(category)];
            row.Set(category is { } c ? CategoryName(c) : "All", string.Create(CultureInfo.InvariantCulture, $"{listed.Count(a => ProgressOf(a).Done)} of {listed.Length}"));
            row.Mark(category == _filter ? LightEdge.Left : LightEdge.None);
        }

        foreach ((Achievement achievement, LightCosmeticTile tile) in _lightTiles)
        {
            Progress p = ProgressOf(achievement);
            tile.Set(p.Done ? "Earned" : p.Target > 1 ? Count(p) : "Not earned", p.Done);
        }

        string note = _filter is { } filter ? CategoryNote(filter) : string.Empty;
        _lightNote!.Text = (note.Length > 0 ? note + ". " : string.Empty) + (ProgressSourceBar.Offline ? "Earned in offline matches on this PC."
            : account is not null ? "Earned in finished matches against players or bots on servers that use your account."
            : AccountSettings.Current.SignedIn ? "Your progress has not loaded." : "Sign in on the Account page to earn these online.");
        ShowLit();
    }

    private static string Count(Progress p) => string.Create(CultureInfo.InvariantCulture, $"{Math.Min(p.Current, p.Target):N0} of {p.Target:N0}");

    private void ShowLit()
    {
        if (_lit is not { } achievement) return;
        Progress p = ProgressOf(achievement);
        _itemPanel!.Set(achievement.Title, achievement.Description, p.Done ? StatusText(p, true) : "Not earned yet",
            !p.Done && p.Target > 1 ? Count(p) : string.Empty, p.Fraction);
        IReadOnlyList<CosmeticItem> rewards = CareerModel.Rewards(achievement, ArmouryScreen.Wearable);
        CosmeticItem? shown = rewards.Count > 0 ? rewards[_reward % rewards.Count] : null;
        _itemPanel.Preview.ShowItem(shown);
        _itemPanel.Wears(shown is null ? "Unlocks no look" : RewardName(shown),
            rewards.Count > 1 ? $"{(_reward % rewards.Count) + 1} of {rewards.Count}" : string.Empty);
        _frame!.Keys.Unused = rewards.Count > 1 ? string.Empty : "Enter";
    }

    /// <summary>"Sand, spy suit", "Woodland, suppressed pistol": only what both sides wear needs the side.</summary>
    private static string RewardName(CosmeticItem item)
    {
        string side = item.Slot is CosmeticSlot.Body or CosmeticSlot.Light ? item.Side == CosmeticSide.Spy ? "spy " : "merc " : string.Empty;
        return $"{item.Name}, {side}{CosmeticCatalog.SlotName(item.Slot, item.Side).ToLowerInvariant()}";
    }

    private void FitLight()
    {
        if (_frame!.Fit(LayoutSize))
        {
            PlayRowSize size = _frame.Size!.Value;
            bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
            _lightBody!.AddThemeConstantOverride("separation", compact ? 10 : 28);
            ((Control)_groupList!.GetParent()).CustomMinimumSize = new Vector2(compact ? 162f : medium ? 200f : 226f, 0f);
            _groupList.AddThemeConstantOverride("separation", compact ? 2 : 4);
            foreach ((_, LightValueRow row) in _groupRows) row.Fit(compact);
            _progressRow!.Fit(compact);
            _tileSide!.AddThemeConstantOverride("separation", compact ? 6 : 12);
            _tileGrid!.AddThemeConstantOverride("h_separation", compact ? 6 : 10);
            _tileGrid.AddThemeConstantOverride("v_separation", compact ? 6 : 10);
            foreach ((_, LightCosmeticTile tile) in _lightTiles) tile.Fit(size);
            _lightNote!.AddThemeFontSizeOverride("font_size", compact ? 13 : medium ? 15 : 17);
            _itemPanel!.Fit(size);
        }

        int columns = Math.Max(2, (int)(_tileScroll!.Size.X / (_frame.Size == PlayRowSize.Compact ? 145f : 185f)));
        if (_tileGrid!.Columns != columns) _tileGrid.Columns = columns;
    }

    private void ProcessLight()
    {
        FitLight();
        LightCosmeticTile.LoadSome(_lightTiles.Select(t => t.Tile));
        _frame!.Process();
    }

    private IEnumerable<(Control Entry, Control[] Parts)> LightGroups()
    {
        yield return (_groupRows.First(g => g.Category == _filter).Row, [_groupList!]);
        if (_lightTiles.FirstOrDefault(t => ReferenceEquals(t.Item, _lit)).Tile is { } tile) yield return (tile, [_tileScroll!]);
        yield return (_progressRow!, [_progressRow!]);
    }

    public override void _Input(InputEvent @event) => _frame?.Input(@event);

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (_frame is { } frame) frame.Escape(@event);
        else base._UnhandledKeyInput(@event);
    }

    public override void _ExitTree() => _frame?.Release();
}
