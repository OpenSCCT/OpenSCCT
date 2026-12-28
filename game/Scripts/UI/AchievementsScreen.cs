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

    protected override Vector2 ResponsiveReference => new(1600f, 900f);
    private AccountService? _service;
    private Task<AccountInfo>? _refresh;
    private AchievementCategory? _filter;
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

    // ---- the list ---------------------------------------------------------------------------------------------

    private void Rebuild()
    {
        RebuildLight();
    }
}
