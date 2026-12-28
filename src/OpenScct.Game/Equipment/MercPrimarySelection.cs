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

    /// <summary>A mask of switched off guns that leaves one to carry: the rifle stays when all of them are off.</summary>
    public static byte KeepOne(int off) => (byte)((off & AllGuns) == AllGuns ? AllGuns & ~1 : off & AllGuns);

    /// <summary>Whether a mask of switched off guns leaves this one. Anything that is not one of <see cref="Guns"/> is not its business.</summary>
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

    /// <summary>
    /// The saved choice, or the original rifle when nothing is saved or the choice is a gun that left the game
    /// (<see cref="RetiredGuns"/>).
    /// </summary>
    public static string SavedPreference(string? path) =>
        path?.Trim() is { Length: > 0 } chosen && RetiredGuns.Find(chosen) is null ? chosen : Rifle;

    /// <summary>
    /// The requested gun when the team has it and the host allows it. Otherwise the original rifle, or the team's first
    /// allowed gun when the rifle is off or a custom team has none. Older clients, saved loadouts and bot profiles can ask for a gun that left the game.
    /// </summary>
    public static ClassRef Resolve(ClassRef requested, STeamInfo team)
    {
        if (team.ClassWeapon.Count == 0) return requested;
        int option = Allowed(requested);
        if (option < 0) option = Allowed(new ClassRef(Rifle));
        if (option < 0) option = team.ClassWeapon.FindIndex(gun => IsAllowed(team, gun.Path));
        // A custom team whose only gun is switched off keeps it: a merc is never without one.
        return team.ClassWeapon[option < 0 ? 0 : option];

        int Allowed(ClassRef gun) => IsAllowed(team, gun.Path) ? Loadouts.IndexOfClass(team.ClassWeapon, gun) : -1;
    }
}
