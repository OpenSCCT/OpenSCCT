using System;
using System.Collections.Generic;

namespace OpenScct.Core.Engine;

/// <summary>
/// The carried merc pistols of releases up to 0.8.172. Nobody can carry one now. Their ids stay reserved, because
/// saved settings, account records, cosmetic bits and the join ticket's kill counters refer to them.
/// Never reorder or reuse them (spec/additions/retired-weapons.md).
/// </summary>
public enum RetiredSidearmKind { Suppressed, Automatic, Magnum44, DesertEagle, Unsuppressed }

/// <param name="Level">The level that opened the pistol. Its two level finishes came 5 and 10 levels later.</param>
public sealed record RetiredSidearm(RetiredSidearmKind Kind, string Id, string Name, int Level)
{
    /// <summary>The equipment id in saved loadouts and in the requests of older clients.</summary>
    public string CarryId => "OpenScct.Sidearm_" + Id;
}

public static class RetiredSidearms
{
    public static IReadOnlyList<RetiredSidearm> All { get; } =
    [
        new(RetiredSidearmKind.Suppressed, "suppressed", "Suppressed pistol", 25),
        new(RetiredSidearmKind.Automatic, "automatic", "Automatic pistol", 15),
        new(RetiredSidearmKind.Magnum44, "magnum44", ".44 Magnum", 30),
        new(RetiredSidearmKind.DesertEagle, "desert_eagle", "Desert Eagle", 45),
        new(RetiredSidearmKind.Unsuppressed, "unsuppressed", "Unsuppressed pistol", 1),
    ];

    /// <summary>True for the equipment id of a retired pistol.</summary>
    public static bool Is(string? equipment)
    {
        foreach (var pistol in All)
            if (string.Equals(pistol.CarryId, equipment, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
