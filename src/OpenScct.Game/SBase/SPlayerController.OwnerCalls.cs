using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Combat;
using OpenScct.Provenance;
using K = OpenScct.Game.Combat.K;

namespace OpenScct.Game.SBase;

// What the server allows a remote owner to say about himself and about the players he touches (an intentional
// OpenSCCT deviation: spec/combat/damage-pipeline.md, "Owner calls"). The original applies these calls as they come.
public partial class SPlayerController
{
    private PendingBlasts _blasts;
    private SBasePawn? _dyingPushTaken;
    private SBasePawn? _corpseFallHit;
    private CallAllowance _fallHits;
    private CallAllowance _dropHits;

    /// <summary>
    /// Damage an owner reports for his own pawn: the landing of a blast or knock-out fall, a ledge pull, a sticky
    /// blast, the charge into a shocking spy, a crush and his own suicide. The server keeps the kind and, for a fall,
    /// the amount. Everything else comes from its own pawns, so the call can neither heal nor hand out a kill.
    /// </summary>
    private void ReceiveOwnerSelfDamage(in CombatCall c)
    {
        if (SBPawn is not { Health: > 0, bDeleteMe: false } pawn)
        {
            return;
        }

        if (c.Int1 <= 0)
        {
            OwnerCallGuard.Refuse(this, OwnerCheck.SelfDamage);
            return;
        }

        int damage = SvmMath.Min(c.Int1, pawn.Health + GameFlow.K.ResignExtraDamage);
        int refillable = 0;
        Pawn? by = pawn;
        switch (c.DamageType)
        {
            case SDamageType.SFell:
            case SDamageType.Suicided:
                break;
            case SDamageType.SDTBase:
                by = c.Actor1 is null ? null : pawn;
                break;
            case SDamageType.DamTypeGrabBreak:
                damage = K.LedgeGrabFallDamage;
                by = pawn.m_AttackedBy is SPawnAttaque puller ? puller : pawn;
                break;
            case SDamageType.SDTStickyBlast:
                damage = K.StickyBlastDamage;
                by = TouchedSpy(pawn, c.Actor1);
                AllowBlastFlight();
                break;
            case SDamageType.SDTStickyShocker:
                damage = (int)iChargeDamage;
                refillable = K.MeleeRefillable;
                by = TouchedSpy(pawn, c.Actor1);
                break;
            default:
                OwnerCallGuard.Refuse(this, OwnerCheck.SelfDamage);
                return;
        }

        DamagePawn_C2S(pawn, damage, by, pawn.Location, c.Vector2, c.DamageType, 0, refillable);
    }

    // The spy whose suit hurt this pawn. His shock may have ended on the server by the time the report arrives, so
    // only his side, his life and his distance are tested.
    private static Pawn TouchedSpy(SBasePawn pawn, Actor? claimed) =>
        claimed is SPawnAttaque { Health: > 0, bDeleteMe: false } spy && !ReferenceEquals(spy, pawn) &&
        OwnerCallGuard.Met(pawn, spy, K.ElbowServerReach, -K.ElbowServerReach, K.ElbowServerReach) ? spy : pawn;

    /// <summary>The owner is about to report one blast flight.</summary>
    private void AllowBlastFlight() => _blasts.Add(OwnerCallGuard.Now(this) + K.OwnerBlastWindow);

    /// <summary>The owner's blast flight: one for each blast the server knows of, no faster than a blast throws.</summary>
    private void ReceiveOwnerBlastFlight(FVector V)
    {
        if (!_blasts.Take(OwnerCallGuard.Now(this)))
        {
            OwnerCallGuard.Refuse(this, OwnerCheck.BlastFlight);
            return;
        }

        ServerSetVelocityAndOrientationForBlast(Capped(V, BlastSpeedMax * K.BlastVelocityWireScale));
    }

    /// <summary>The push off a ladder, pipe or fence: once for each dead body.</summary>
    private void ReceiveOwnerDyingPush(FVector V)
    {
        if (SBPawn is not { Health: <= 0, bDeleteMe: false } pawn || ReferenceEquals(_dyingPushTaken, pawn))
        {
            OwnerCallGuard.Refuse(this, OwnerCheck.DyingPush);
            return;
        }

        _dyingPushTaken = pawn;
        ServerSetVelocityForDyingPawn(Capped(V, K.DyingPushBack * K.BlastVelocityWireScale));
    }

    private static FVector Capped(FVector v, float most)
    {
        float size = v.Size();
        return size > most ? v * (most / size) : v;
    }

    /// <summary>
    /// A limp body fell on someone: the sender's body really is limp in the air, it is over the player it names, and
    /// it has not hit anyone yet in this fall.
    /// </summary>
    private void ReceiveOwnerFallHit(SBasePawn other)
    {
        if (SBPawn is not { bDeleteMe: false } me || !IsOnTopOf(me, other))
        {
            OwnerCallGuard.Refuse(this, OwnerCheck.FallHit);
            return;
        }

        if (me.Health <= 0)
        {
            if (ReferenceEquals(_corpseFallHit, me))
            {
                OwnerCallGuard.Refuse(this, OwnerCheck.FallHit);
                return;
            }

            _corpseFallHit = me;
        }
        else if (!(StateNode is PlayerFallingKO && ReferenceEquals(_chargeLandingPawn, me)) &&
            !(StateNode is s_FallAfterGrabbedFromLedge && me.m_AttackedBy is SPawnAttaque))
        {
            OwnerCallGuard.Refuse(this, OwnerCheck.FallHit);
            return;
        }
        else if (!OwnerCallGuard.Take(ref _fallHits, this, K.OwnerFallHitInterval, K.OwnerFallHitInterval, OwnerCheck.FallHit))
        {
            return;
        }

        TellServerToFallAttack(other);
    }

    /// <summary>A zip line rider ran into someone: the two touch, and the rider is at his line.</summary>
    private void ReceiveOwnerDrop(SBasePawn victim)
    {
        if (SBPawn is not { Health: > 0, bDeleteMe: false } me || StateNode is not (s_ZipLine or s_DropAttack_Landing) ||
            !IsTouching(me, victim) || !IsAtZipLine(me))
        {
            OwnerCallGuard.Refuse(this, OwnerCheck.Drop);
            return;
        }

        if (!OwnerCallGuard.Take(ref _dropHits, this, K.OwnerDropInterval, K.OwnerDropInterval, OwnerCheck.Drop))
        {
            return;
        }

        TellServerForDropAttack(victim);
    }

    // The line's end points come with the owner's movement, which checks them (spec/movement/zip-line.md).
    private static bool IsAtZipLine(SBasePawn me)
    {
        FVector line = me.ZipP2 - me.ZipP1;
        float length = line.SizeSquared();
        if (length <= 1f)
        {
            return false;
        }

        for (int i = 0; i < me.RecentPlaceCount; i++)
        {
            FVector place = me.RecentPlace(i);
            float along = SvmMath.Clamp(((place - me.ZipP1) | line) / length, 0f, 1f);
            if (FVector.Dist(place, me.ZipP1 + line * along) < me.CollisionHeight * 2f + K.OwnerContactSlack)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True when the attacker's feet were about at the other's head, with room for the lag between the two.</summary>
    private static bool IsOnTopOf(SBasePawn me, SBasePawn other) => IsOther(me, other) && OwnerCallGuard.Met(me, other,
        me.CollisionRadius + other.CollisionRadius + K.OwnerContactSlack,
        me.CollisionHeight + other.CollisionHeight * K.LedgeFallHeadShare - K.OwnerContactSlack,
        me.CollisionHeight + other.CollisionHeight + K.OwnerContactSlack);

    /// <summary>True when the two bodies met, give or take what one of them moves during the lag.</summary>
    private static bool IsTouching(SBasePawn me, SBasePawn other)
    {
        float tall = me.CollisionHeight + other.CollisionHeight + K.OwnerContactSlack;
        return IsOther(me, other) &&
            OwnerCallGuard.Met(me, other, me.CollisionRadius + other.CollisionRadius + K.OwnerContactSlack, -tall, tall);
    }

    private static bool IsOther(SBasePawn me, SBasePawn other) => !ReferenceEquals(me, other) &&
        other is { Health: > 0, bDeleteMe: false } && ReferenceEquals(me.XLevel, other.XLevel);

    /// <summary>
    /// True when a remote spy may end his grab this way. A release that hurts the merc needs a merc he really holds:
    /// during the approach nothing is held yet, and after a release the merc's state has moved on. Only the server
    /// itself ends a grab because the merc got away.
    /// </summary>
    private bool CanReleaseGrab(GrabReleaseMethode_ way)
    {
        if (IsReleasePossible(way))
        {
            return true;
        }

        if (SBPawn is SPawnAttaque)
        {
            CombatNet.ClientCall(this, new CombatCall(GNAME_GrabReleaseRefused));
        }

        return OwnerCallGuard.Refuse(this, OwnerCheck.GrabRelease);
    }

    private bool IsReleasePossible(GrabReleaseMethode_ way)
    {
        if (SBPawn is not SPawnAttaque { bDeleteMe: false } spy)
        {
            return false;
        }

        SBasePawn? merc = spy.m_AttackTarget;
        bool held = merc is not null && ReferenceEquals(merc.m_AttackedBy, spy) &&
            merc.Controller is SPlayerController { StateNode: s_GrabbedByPlayer };
        return way switch
        {
            GrabReleaseMethode_.Normal or GrabReleaseMethode_.KO or GrabReleaseMethode_.Strangled or GrabReleaseMethode_.Timed => held,
            GrabReleaseMethode_.GrabbedDamaged => held || merc is { Health: <= 0 },
            GrabReleaseMethode_.BothDie => spy.Health <= 0,
            GrabReleaseMethode_.GrabbedAvoid => false,
            _ => System.Enum.IsDefined(way),
        };
    }

    /// <summary>A remote owner's grab: he has not been on the ground for longer than the call can be under way.</summary>
    private bool CanGrab() =>
        SBPawn?.HasBeenDownFor(K.OwnerDownGrace) != true || OwnerCallGuard.Refuse(this, OwnerCheck.Grab);

    /// <summary>
    /// A remote owner's elbow: he is not already striking and has not been on the ground for long, and nothing stood
    /// between him and any place his victim was at in the last second.
    /// </summary>
    private bool CanElbow(SBasePawn victim)
    {
        if (SBPawn is not { } me || ReferenceEquals(me, victim))
        {
            return false;
        }

        if (!me.HasBeenDownFor(K.OwnerDownGrace) && StateNode is not s_ElbowShooting && HasSeen(me, victim))
        {
            return true;
        }

        AnswerElbowRefused();
        return OwnerCallGuard.Refuse(this, OwnerCheck.Elbow);
    }

    /// <summary>True when nothing stood between the attacker and some place his victim was at in the last second.</summary>
    private static bool HasSeen(SBasePawn me, SBasePawn victim)
    {
        for (int i = 0; i < victim.RecentPlaceCount; i++)
        {
            if (OwnerCallGuard.Sees(me, victim.RecentPlace(i)))
            {
                return true;
            }
        }

        return false;
    }
}
