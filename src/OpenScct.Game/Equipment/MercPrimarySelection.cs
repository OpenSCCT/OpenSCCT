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

    /// <summary>
    /// The saved choice, or the original rifle when nothing is saved or the choice is a gun that left the game
    /// (<see cref="RetiredGuns"/>).
    /// </summary>
    public static string SavedPreference(string? path) =>
        path?.Trim() is { Length: > 0 } chosen && RetiredGuns.Find(chosen) is null ? chosen : Rifle;

    /// <summary>
    /// The requested gun when the team has it. Otherwise the original rifle, or the team's first gun in a custom team
    /// without one. Older clients, saved loadouts and bot profiles can ask for a gun that left the game.
    /// </summary>
    public static ClassRef Resolve(ClassRef requested, STeamInfo team)
    {
        int option = Loadouts.IndexOfClass(team.ClassWeapon, requested);
        if (option < 0) option = Loadouts.IndexOfClass(team.ClassWeapon, new ClassRef(Rifle));
        return team.ClassWeapon.Count == 0 ? requested : team.ClassWeapon[option < 0 ? 0 : option];
    }
}
