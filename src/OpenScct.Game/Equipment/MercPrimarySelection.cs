using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.SBase;

namespace OpenScct.Game.Equipment;

/// <summary>
/// The primary weapons mercs get. Normally these are the original game's three guns. The host's "Extra weapons" rule
/// (<c>SvmRifles</c>, off by default) replaces them with the added guns. Either way a request for a gun of the other
/// set gives its counterpart, so saved loadouts, bot profiles and older clients need no change.
/// </summary>
public static class MercPrimarySelection
{
    public const string Rifle = "SBase.SWeaponDefense";
    public const string Uzi = "SBase.SWeaponDefense_Uzi";
    public const string OriginalShotgun = "SBase.SWeaponDefense_Shotgun";
    public const string Smg = "Svm.CompactSMG";
    public const string Shotgun = "Svm.PumpShotgun";

    private static readonly Dictionary<string, string> Replacements = new(StringComparer.OrdinalIgnoreCase)
    {
        [Rifle] = WeaponAttachments.M4,
        [Uzi] = Smg,
        [OriginalShotgun] = Shotgun,
    };

    public static bool IsLegacy(string? path) => path is not null && Replacements.ContainsKey(path);

    /// <summary>Whether the match has the added guns.</summary>
    public static bool ExtraWeapons(PlayerController? controller) => controller?.GameReplicationInfo?.RiflesEnabled == true;

    /// <summary>The saved choice, or the original rifle when nothing is saved. An added gun stays saved while a match cannot use it.</summary>
    public static string SavedPreference(string? path) => path?.Trim() is { Length: > 0 } chosen ? chosen : Rifle;

    /// <summary>The original gun an added one stands for: the Uzi, the shotgun or, for every rifle, the rifle.</summary>
    public static string Original(string? path)
    {
        string chosen = SavedPreference(path);
        if (MercRifles.Find(chosen) is not { } added) return chosen;
        return ReferenceEquals(added, MercRifles.CompactSmg) ? Uzi :
            ReferenceEquals(added, MercRifles.PumpShotgun) ? OriginalShotgun : Rifle;
    }

    /// <summary>True for the added guns, which a match has only with the "Extra weapons" rule.</summary>
    public static bool RequiresRifleOption(string? path) => MercRifles.Find(path) is not null;

    /// <summary>The guns a side's list offers under the rule: the original ones in the team's order, or the added ones.</summary>
    public static string[] Catalogue(IEnumerable<string> teamWeapons, bool riflesEnabled)
    {
        var weapons = teamWeapons.Where(w => !string.IsNullOrEmpty(w) && Offered(w, riflesEnabled));
        return riflesEnabled
            ? weapons.OrderBy(w => MercRifles.Find(w) is { IsStandard: false }).ThenBy(EquipmentUnlocks.RequiredLevel).ToArray()
            : weapons.ToArray();
    }

    private static bool Offered(string path, bool extraWeapons) => extraWeapons ? !IsLegacy(path) : !RequiresRifleOption(path);

    /// <summary>
    /// The player's selection or its counterpart in the match's set. When that is not allowed: the original rifle, or
    /// with the added guns an eligible M4 or the compact SMG.
    /// </summary>
    public static string Choose(string? requested, IEnumerable<string> candidates, Func<string, bool> allowed, bool extraWeapons)
    {
        requested = SavedPreference(requested);
        requested = extraWeapons ? Replacements.GetValueOrDefault(requested, requested) : Original(requested);
        string fallback = "";
        int priority = int.MaxValue;
        foreach (string path in candidates)
        {
            if (string.IsNullOrEmpty(path) || !Offered(path, extraWeapons) || !allowed(path)) continue;
            if (string.Equals(requested, path, StringComparison.OrdinalIgnoreCase)) return path;
            int rank = string.Equals(path, extraWeapons ? WeaponAttachments.M4 : Rifle, StringComparison.OrdinalIgnoreCase) ? 0 :
                string.Equals(path, Smg, StringComparison.OrdinalIgnoreCase) ? 1 : 2;
            if (rank < priority)
            {
                fallback = path;
                priority = rank;
            }
        }
        return fallback;
    }

    public static ClassRef Resolve(ClassRef requested, STeamInfo team, PlayerController? controller)
    {
        bool Allowed(string path) => EquipmentUnlocks.Available(controller, path);
        string chosen = Choose(requested.Path, team.ClassWeapon.Select(w => w.Path ?? ""), Allowed,
            ExtraWeapons(controller));
        if (chosen.Length > 0) return new(chosen);

        // A custom team may explicitly contain only a legacy weapon.
        if (!requested.IsNone && team.ClassWeapon.Contains(requested) && Allowed(requested.Path!)) return requested;
        return team.ClassWeapon.FirstOrDefault(w => !w.IsNone && Allowed(w.Path!));
    }
}
