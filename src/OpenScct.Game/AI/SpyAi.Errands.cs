using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>Computers that switch off the mercs' devices, and health stations (docs/AI.md, "Errands").</summary>
public sealed partial class SpyAi
{
    public const int GErrand = 8;

    /// <summary>True while using the computer or the station. Gadgets, rolls and motion tracker tricks wait.</summary>
    private bool AtErrand => Goal == GErrand && ErrandAtWork;

    /// <summary>Score of the errand, or 0. Only for a spy who is unseen and unhurt with no merc about.</summary>
    private float ErrandOption(float now, float exposure)
    {
        if (NewErrandLife(now)) _wall = null;
        if (exposure > 0.1f || now - Bot.HurtAt < AiErrandK.AfterHurtSeconds ||
            Pawn.Physics != EPhysics.PHYS_Walking && (Errand == AiErrand.None || Goal != GErrand) || // Allow hops.
            Pawn.CarriedFlag is not null || Bot.Gadgets.Active != SpyGadgetAct.None || AtTerminal && !AtErrand || MercsAbout(now)) return 0f;
        if (Errand == AiErrand.None)
        {
            _wall = null;
            if (!Plays.IsHelper(Bot, now) && LookForWall(now) is > 0f and var score) return score;
        }

        // No detours when time is short or the other spy counts on this one.
        if (Errand == AiErrand.None && (Nerve > 0.35f && !NeedsCharge || Plays.IsHelper(Bot, now))) return 0f;
        if (Errand == AiErrand.None && _target is { } target && Goal == GHack && (target.Location - Pawn.Location).SizeSquared() < 700f * 700f) return 0f;
        return ErrandChoice(now);
    }
}
