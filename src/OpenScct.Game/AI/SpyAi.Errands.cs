using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>A spy's errands: the computers that switch the mercs' devices off, and health stations (docs/AI.md, "Errands").</summary>
public sealed partial class SpyAi
{
    public const int GErrand = 8;

    /// <summary>Standing at the computer or the station: no gadget, no roll, no motion tracker play.</summary>
    private bool AtErrand => Goal == GErrand && ErrandAtWork;

    /// <summary>The errand option's score, or 0: unseen, unhurt, no merc about, and not next to the objective he came for.</summary>
    private float ErrandOption(float now, float exposure)
    {
        if (NewErrandLife(now)) _wall = null;
        if (exposure > 0.1f || now - Bot.HurtAt < AiErrandK.AfterHurtSeconds ||
            Pawn.Physics != EPhysics.PHYS_Walking && (Errand == AiErrand.None || Goal != GErrand) || // A hop on the way there ends nothing.
            Pawn.CarriedFlag is not null || Bot.Gadgets.Active != SpyGadgetAct.None || AtTerminal && !AtErrand || MercsAbout(now)) return 0f;
        if (Errand == AiErrand.None)
        {
            _wall = null;
            if (!Plays.IsHelper(Bot, now) && LookForWall(now) is > 0f and var score) return score;
        }

        // No detours with the clock against him, nor while the other spy counts on him.
        if (Errand == AiErrand.None && (Nerve > 0.35f && !NeedsCharge || Plays.IsHelper(Bot, now))) return 0f;
        if (Errand == AiErrand.None && _target is { } target && Goal == GHack && (target.Location - Pawn.Location).SizeSquared() < 700f * 700f) return 0f;
        return ErrandChoice(now);
    }
}
