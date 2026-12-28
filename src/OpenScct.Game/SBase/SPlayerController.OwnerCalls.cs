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
    private float _blastFlightUntil = float.MinValue;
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
        if (SBPawn is not { Health: > 0, bDeleteMe: false } pawn || c.Int1 <= 0)
        {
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
                return;
        }

        DamagePawn_C2S(pawn, damage, by, pawn.Location, c.Vector2, c.DamageType, 0, refillable);
    }

    // The spy whose suit hurt this pawn. His shock may have ended on the server by the time the report arrives, so
    // only his side, his life and his distance are tested.
    private static Pawn TouchedSpy(SBasePawn pawn, Actor? claimed) =>
        claimed is SPawnAttaque { Health: > 0, bDeleteMe: false } spy && !ReferenceEquals(spy, pawn) &&
        OwnerCallGuard.Within(pawn, spy.Location, K.ElbowServerReach) ? spy : pawn;

    /// <summary>The owner is about to report one blast flight.</summary>
    private void AllowBlastFlight() => _blastFlightUntil = OwnerCallGuard.Now(this) + K.OwnerBlastWindow;

    /// <summary>The owner's blast flight: one for each blast the server knows of, no faster than a blast throws.</summary>
    private void ReceiveOwnerBlastFlight(FVector V)
    {
        if (OwnerCallGuard.Now(this) > _blastFlightUntil)
        {
            return;
        }

        _blastFlightUntil = float.MinValue;
        ServerSetVelocityAndOrientationForBlast(Capped(V, BlastSpeedMax * K.BlastVelocityWireScale));
    }

    /// <summary>The push off a ladder, pipe or fence: once for each dead body.</summary>
    private void ReceiveOwnerDyingPush(FVector V)
    {
        if (SBPawn is not { Health: <= 0, bDeleteMe: false } pawn || ReferenceEquals(_dyingPushTaken, pawn))
        {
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
            return;
        }

        if (me.Health <= 0)
        {
            if (ReferenceEquals(_corpseFallHit, me))
            {
                return;
            }

            _corpseFallHit = me;
        }
        else if (!(StateNode is PlayerFallingKO && ReferenceEquals(_chargeLandingPawn, me)) &&
            !(StateNode is s_FallAfterGrabbedFromLedge && me.m_AttackedBy is SPawnAttaque) ||
            !_fallHits.Take(OwnerCallGuard.Now(this), K.OwnerFallHitInterval, K.OwnerFallHitInterval))
        {
            return;
        }

        TellServerToFallAttack(other);
    }

    /// <summary>A zip line rider ran into someone: the two touch, and the rider is at his line.</summary>
    private void ReceiveOwnerDrop(SBasePawn victim)
    {
        if (SBPawn is not { Health: > 0, bDeleteMe: false } me || StateNode is not (s_ZipLine or s_DropAttack_Landing) ||
            !IsTouching(me, victim, out _) || !IsAtZipLine(me) ||
            !_dropHits.Take(OwnerCallGuard.Now(this), K.OwnerDropInterval, K.OwnerDropInterval))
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

        float along = SvmMath.Clamp(((me.Location - me.ZipP1) | line) / length, 0f, 1f);
        return OwnerCallGuard.Within(me, me.ZipP1 + line * along, me.CollisionHeight * 2f + K.OwnerContactSlack);
    }

    /// <summary>True when the attacker's feet are about at the other's head, with room for the lag between the two.</summary>
    private static bool IsOnTopOf(SBasePawn me, SBasePawn other) =>
        IsTouching(me, other, out float rise) &&
        rise - me.CollisionHeight - other.CollisionHeight * K.LedgeFallHeadShare > -K.OwnerContactSlack;

    /// <summary>True when the two bodies meet, give or take what one of them moves during the lag.</summary>
    private static bool IsTouching(SBasePawn me, SBasePawn other, out float rise)
    {
        FVector d = me.Location - other.Location;
        rise = d.Z;
        d.Z = 0f;
        return !ReferenceEquals(me, other) && other is { Health: > 0, bDeleteMe: false } && ReferenceEquals(me.XLevel, other.XLevel) &&
            SvmMath.Abs(rise) < me.CollisionHeight + other.CollisionHeight + K.OwnerContactSlack &&
            d.Size() < me.CollisionRadius + other.CollisionRadius + K.OwnerContactSlack;
    }

    /// <summary>
    /// True when a remote spy may end his grab this way. A release that hurts the merc needs a merc he really holds:
    /// during the approach nothing is held yet, and after a release the merc's state has moved on. Only the server
    /// itself ends a grab because the merc got away.
    /// </summary>
    private bool CanReleaseGrab(GrabReleaseMethode_ way)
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

    /// <summary>A remote owner's elbow: he stands, is not already striking, and nothing is between him and his victim.</summary>
    private bool CanElbow(SBasePawn victim) =>
        SBPawn is { } me && !ReferenceEquals(me, victim) && !IsKnockedDown && StateNode is not s_ElbowShooting &&
        (TraceHitZones.CollisionOf(this) is not { } world || world.FastTrace(victim.Location, me.Location));
}
