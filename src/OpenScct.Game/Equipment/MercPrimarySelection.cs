using System;
using System.Collections.Generic;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.SBase;

namespace OpenScct.Game.Equipment;

/// <summary>The merc's primary gun: one of the original game's three.</summary>
public static class MercPrimarySelection
{
    public const string Rifle = "SBase.SWeaponDefense";
    public const string Uzi = "SBase.SWeaponDefense_Uzi";
    public const string Shotgun = "SBase.SWeaponDefense_Shotgun";

    /// <summary>The guns a host can switch off (Alternate Mode), in the order of their bits.</summary>
    public static IReadOnlyList<string> Guns { get; } = [Rifle, Uzi, Shotgun];

    private const int AllGuns = 0b111;

    /// <summary>A mask of switched off guns that always leaves one. The rifle stays when all are off.</summary>
    public static byte KeepOne(int off) => (byte)((off & AllGuns) == AllGuns ? AllGuns & ~1 : off & AllGuns);

    /// <summary>
    /// Whether a mask of switched off guns leaves this one. True for anything not in <see cref="Guns"/>.
    /// </summary>
    public static bool IsAllowed(int off, string? path)
    {
        for (int i = 0; i < Guns.Count; i++)
        {
            if (string.Equals(Guns[i], path, StringComparison.OrdinalIgnoreCase)) return ((KeepOne(off) >> i) & 1) == 0;
        }

        return true;
    }

    /// <summary>Whether the host lets this side use the gun.</summary>
    public static bool IsAllowed(STeamInfo team, string? path) => IsAllowed((team as STeamDefenseur)?.WeaponsOff ?? 0, path);

    /// <summary>The saved choice, or the rifle when nothing is saved or the gun is retired.</summary>
    public static string SavedPreference(string? path) =>
        path?.Trim() is { Length: > 0 } chosen && RetiredGuns.Find(chosen) is null ? chosen : Rifle;

    /// <summary>The requested gun when allowed, else the rifle, else the team's first allowed gun.</summary>
    public static ClassRef Resolve(ClassRef requested, STeamInfo team)
    {
        if (team.ClassWeapon.Count == 0) return requested;
        int option = Allowed(requested);
        if (option < 0) option = Allowed(new ClassRef(Rifle));
        if (option < 0) option = team.ClassWeapon.FindIndex(gun => IsAllowed(team, gun.Path));
        // A custom team whose only gun is switched off keeps it, so a merc always has one.
        return team.ClassWeapon[option < 0 ? 0 : option];

        int Allowed(ClassRef gun) => IsAllowed(team, gun.Path) ? Loadouts.IndexOfClass(team.ClassWeapon, gun) : -1;
    }
}
