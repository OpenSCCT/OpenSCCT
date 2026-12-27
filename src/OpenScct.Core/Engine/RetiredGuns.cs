using System;
using System.Collections.Generic;

namespace OpenScct.Core.Engine;

/// <param name="Id">The name in kill counters, achievements and finishes.</param>
/// <param name="Family">The original gun's ladder its kills also counted for ("ar", "smg" or "shotgun").</param>
/// <param name="HasSkinRewards">It had finishes of its own. Those cosmetic slots stay reserved.</param>
public sealed record RetiredGun(string ClassPath, string Id, string Name, string Family, bool HasSkinRewards);

/// <summary>
/// The added merc guns of releases up to 0.8.172. Mercs have only the original game's three guns now. The ids stay
/// reserved, because saved settings, account records, cosmetic bits and the join ticket's kill counters refer to them.
/// Never reorder or reuse them (spec/additions/retired-weapons.md).
/// </summary>
public static class RetiredGuns
{
    public static IReadOnlyList<RetiredGun> All { get; } =
    [
        new("Svm.M4A1S", "m4a1s", "M4A1-S", "ar", true),
        new("Svm.AK47", "ak47", "AK-47", "ar", true),
        new("Svm.Galil", "galil", "GALIL", "ar", true),
        new("Svm.Famas", "famas", "FAMAS", "ar", true),
        new("Svm.CompactSMG", "compactsmg", "Compact SMG", "smg", false),
        new("Svm.PumpShotgun", "pumpshotgun", "SPAS-12", "shotgun", false),
        new("Svm.BoltRifle", "boltrifle", "Bolt-Action Sniper", "ar", false),
        new("Svm.DesignatedMarksman", "designatedmarksman", "Semi-Auto DMR", "ar", false),
    ];

    public static RetiredGun? Find(string? classPath)
    {
        foreach (var gun in All)
            if (string.Equals(gun.ClassPath, classPath, StringComparison.OrdinalIgnoreCase)) return gun;
        return null;
    }
}
