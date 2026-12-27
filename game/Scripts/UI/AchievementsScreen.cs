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

namespace OpenScctGame.UI;

/// <summary>
/// Achievements (OpenSCCT's own): every achievement the game knows as a grid of tiles by group (picture of what it
/// unlocks, title, progress bar), and beside it the picked one in detail: what to do, how far along the signed-in
/// account is, and a turning 3D preview of each cosmetic it unlocks. The list comes from the shared catalogue, so it is
/// complete even when the master is older; progress and earned dates come from the master's account answer.
/// </summary>
public partial class AchievementsScreen : MenuPage
{
    /// <summary>An achievement opened from the main menu's next-unlock card.</summary>
    public string? InitialAchievement { get; init; }
    private const float DetailWidth = 448f;

    protected override Vector2 ResponsiveReference => new(1600f, 900f);

    private readonly ButtonGroup _filterGroup = new();
    private readonly ButtonGroup _rewardGroup = new();
    private readonly Dictionary<string, Button> _tiles = new(StringComparer.Ordinal);
    private VBoxContainer? _detail;
    private CosmeticPreview? _preview;
    private Label? _itemName;
    private AccountService? _service;
    private Task<AccountInfo>? _refresh;
    private AchievementCategory? _filter;
    private string? _selected;
    private string? _shown;
    private Dictionary<string, AchievementInfo> _reported = new(StringComparer.Ordinal);
    private AccountProgress _local = new();

    public override void _Ready()
    {
        Name = "Achievements";
        BuildLight();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        ProcessLight();
        FitHeight();
        if (_refresh is { IsCompleted: true } refresh)
        {
            _refresh = null;
            if (refresh.IsCompletedSuccessfully)
            {
                _service!.Update(refresh.Result);
                Rebuild();
            }
        }
    }

    /// <summary>The menu's button for this page.</summary>
    public static Button MenuButton(Node from) =>
        UiStyle.MenuButton("Achievements", () => FrontEnd.ShowAchievements(from.GetTree()), "AchievementsPage");

    public static string CategoryName(AchievementCategory c) => c switch
    {
        AchievementCategory.Spy => "Spy",
        AchievementCategory.Merc => "Mercenary",
        AchievementCategory.Weapons => "Weapons",
        AchievementCategory.Gadgets => "Gadgets",
        AchievementCategory.Map => "Maps",
        _ => "General",
    };

    private static string CategoryNote(AchievementCategory c) => c switch
    {
        AchievementCategory.Weapons => "A camo ladder per merc gun, then Gilded for the golden guns",
        AchievementCategory.Gadgets => "Both kits, Change Gear gadgets too, then a side's whole kit for its Mastercraft suit and guns",
        AchievementCategory.Map => "Win on each map 3 times as a spy and 3 times as a mercenary",
        _ => string.Empty,
    };

    /// <summary>The list and the detail fill the page's height and scroll on their own, so the preview stays in view.</summary>
    private void FitHeight()
    {
    }

    private Button Filter(string text, AchievementCategory? category)
    {
        Button b = UiStyle.MenuButton(text, () =>
        {
            _filter = category;
            Rebuild();
        }, "Filter" + text);
        b.ToggleMode = true;
        b.ButtonGroup = _filterGroup;
        b.SetPressedNoSignal(category == _filter);
        b.CustomMinimumSize = new Vector2(0f, 34f);
        b.AddThemeFontSizeOverride("font_size", 14);
        return b;
    }

    // ---- progress ---------------------------------------------------------------------------------------------

    private readonly record struct Progress(bool Done, int Current, int Target, DateTimeOffset? Earned)
    {
        public float Fraction => Done ? 1f : Target > 0 ? Math.Min(Current, Target) / (float)Target : 0f;
    }

    private Progress ProgressOf(Achievement a)
    {
        AchievementInfo? reported = _reported.GetValueOrDefault(a.Id);
        if (reported?.Earned is { } earned)
        {
            return new Progress(true, 1, 1, earned);
        }

        (int current, int target) = reported is { Target: > 0 } r ? (r.Current, r.Target) : a.Goal(_local);
        return new Progress(false, current, target, null);
    }

    private static string StatusText(Progress p, bool longDate) =>
        p.Done
            ? "Earned " + p.Earned!.Value.ToLocalTime().ToString(longDate ? "d MMMM yyyy" : "d MMM yyyy", CultureInfo.InvariantCulture)
            : p.Target > 1
            ? string.Create(CultureInfo.InvariantCulture, $"{Math.Min(p.Current, p.Target)} / {p.Target}")
            : "Not earned yet";

    private static List<CosmeticItem> RewardsOf(Achievement a) =>
        a.Rewards.Select(CosmeticCatalog.Find).Where(i => i is not null).Select(i => i!).ToList();

    // ---- the list ---------------------------------------------------------------------------------------------

    private void Rebuild()
    {
        RebuildLight();
    }

    // ---- the detail -------------------------------------------------------------------------------------------

    private void Select(Achievement? a)
    {
        if (a is not null && _tiles.TryGetValue(a.Id, out Button? tile))
        {
            tile.SetPressedNoSignal(true);
        }

        // Focus and a click on the same tile both select it: build the detail (and load the preview) once.
        if (a?.Id == _shown)
        {
            return;
        }

        _selected = a?.Id;
        _shown = a?.Id;
        BuildDetail(a);
    }

    private void BuildDetail(Achievement? a)
    {
        foreach (Node child in _detail!.GetChildren())
        {
            _detail.RemoveChild(child);
            child.QueueFree();
        }

        _preview = null;
        _itemName = null;
        if (a is null)
        {
            return;
        }

        Progress p = ProgressOf(a);
        var caption = new Label { Name = "Category", Text = CategoryName(a.Category), Modulate = UiStyle.Dim, Uppercase = true };
        caption.AddThemeFontSizeOverride("font_size", 13);
        _detail.AddChild(caption);
        var title = new Label
        {
            Name = "Title", Text = a.Title, Modulate = p.Done ? UiStyle.MenuFocus : UiStyle.MenuTitle,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        title.AddThemeFontSizeOverride("font_size", 26);
        _detail.AddChild(title);
        _detail.AddChild(Wrapped(a.Description, UiStyle.MenuText));

        var status = new HBoxContainer { Name = "Status" };
        status.AddThemeConstantOverride("separation", 10);
        status.AddChild(new Label { Text = StatusText(p, true), Modulate = p.Done ? UiStyle.MenuFocus : UiStyle.MenuText });
        status.AddChild(new UiProgress
        {
            Name = "Bar", Value = p.Fraction, Fill = p.Done ? UiArt.Accent : UiArt.AccentDim, CustomMinimumSize = new Vector2(0f, 6f),
            SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter,
        });
        _detail.AddChild(status);

        List<CosmeticItem> rewards = RewardsOf(a);
        if (rewards.Count == 0)
        {
            _detail.AddChild(Wrapped("Unlocks no cosmetic: this one is for the record.", UiStyle.Dim));
            return;
        }

        var unlocks = new Label { Name = "UnlocksCaption", Text = p.Done ? "Unlocked" : "Unlocks", Modulate = UiStyle.Dim, Uppercase = true };
        unlocks.AddThemeFontSizeOverride("font_size", 13);
        _detail.AddChild(unlocks);

        var frame = new PanelContainer { Name = "PreviewFrame" };
        frame.AddThemeStyleboxOverride("panel", UiStyle.ThumbBox());
        _detail.AddChild(frame);
        var stack = new Control { Name = "Stack", CustomMinimumSize = new Vector2(0f, 250f), MouseFilter = MouseFilterEnum.Pass };
        frame.AddChild(stack);
        _preview = new CosmeticPreview(new Vector2(DetailWidth - 44f, 250f));
        _preview.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        stack.AddChild(_preview);
        if (!p.Done)
        {
            var locked = new Label
            {
                Name = "Locked", Text = "LOCKED", Modulate = UiStyle.Dim, MouseFilter = MouseFilterEnum.Ignore,
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            locked.AddThemeFontSizeOverride("font_size", 12);
            locked.SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight, LayoutPresetMode.Minsize, 8);
            stack.AddChild(locked);
        }

        _itemName = new Label { Name = "ItemName", Modulate = UiStyle.MenuFocus, HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _detail.AddChild(_itemName);

        if (rewards.Count > 1)
        {
            var chips = new HFlowContainer { Name = "Rewards" };
            chips.AddThemeConstantOverride("h_separation", 6);
            chips.AddThemeConstantOverride("v_separation", 6);
            _detail.AddChild(chips);
            foreach (CosmeticItem item in rewards)
            {
                chips.AddChild(RewardChip(item, ReferenceEquals(item, rewards[0])));
            }
        }

        ShowReward(rewards[0]);
    }

    private Button RewardChip(CosmeticItem item, bool first)
    {
        var chip = new Button
        {
            Name = "Reward_" + item.Id.Replace('.', '_'), Text = (item.Side == CosmeticSide.Spy ? "Spy " : "Merc ") +
                CosmeticCatalog.SlotName(item.Slot, item.Side).ToLowerInvariant(),
            ToggleMode = true, ButtonGroup = _rewardGroup, ButtonPressed = first, Icon = CosmeticThumbs.For(item, 24), ExpandIcon = false,
            CustomMinimumSize = new Vector2(0f, 36f), ThemeTypeVariation = UiStyle.TileVariation,
        };
        chip.AddThemeFontSizeOverride("font_size", 13);
        chip.Pressed += () => ShowReward(item);
        return chip;
    }

    private void ShowReward(CosmeticItem item)
    {
        _preview?.ShowItem(item);
        if (_itemName is not null)
        {
            _itemName.Text = CosmeticCatalog.Describe(item);
        }
    }

    private static Label Wrapped(string text, Color colour) => new()
    {
        Text = text, Modulate = colour, AutowrapMode = TextServer.AutowrapMode.WordSmart,
    };
}
