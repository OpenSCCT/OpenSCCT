using System;

namespace OpenScct.Net;

/// <summary>A server check that can refuse, change or delay what a player's machine asked for.</summary>
public enum NetGuard
{
    CombatBadNumber,
    CombatSelfDamage,
    CombatBlastFlight,
    CombatDyingPush,
    CombatFallHit,
    CombatDrop,
    CombatGrabRelease,
    CombatElbow,
    CombatShotRate,
    CombatShotBurst,
    CombatShotNumber,
    CombatShotHolstered,
    CombatShotBattery,
    CombatShotMuzzle,
    CombatWeaponSound,
    CombatFireMode,
    CombatGadgetState,
    CombatGadgetRate,
    CombatGadgetCharge,
    CombatGadgetPlace,
    CombatGadgetMuzzle,
    CombatChargeReport,
    CombatRefill,
    CombatCloak,
    CombatCamera,
    CombatThrow,
    CombatTorch,
    CombatModem,
    CombatGift,
    CombatViewTime,
    CombatViewTimeCeiling,
}

/// <summary>
/// How often each server check acted. An honest player on a bad link must leave every count at 0, so a count that
/// rises on a live server points at a check that is too tight or at a modified client.
/// </summary>
public sealed class NetGuardStats
{
    private static readonly NetGuard[] All = Enum.GetValues<NetGuard>();

    private readonly long[] _counts = new long[All.Length];

    public long this[NetGuard guard] => _counts[(int)guard];

    public void Count(NetGuard guard) => _counts[(int)guard]++;

    /// <summary>The checks that acted, "name=count" separated by spaces; empty when none did.</summary>
    public string Describe()
    {
        string text = "";
        foreach (NetGuard g in All)
        {
            if (this[g] != 0)
            {
                text += (text.Length == 0 ? "" : " ") + g + "=" + this[g];
            }
        }

        return text;
    }
}
