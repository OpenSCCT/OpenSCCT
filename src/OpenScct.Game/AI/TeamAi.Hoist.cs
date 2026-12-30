using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

// The second part of a co-op boost (spec/movement/coop.md, "Hoist"): the spy who was boosted hangs from the ledge, bends
// his legs up with the co-op key and holds still; the one who boosted him climbs up over him. docs/AI.md, "Helping team
// mates".
public static class TeamHoistK
{
    /// <summary>The hang settles this long before the key (s).</summary>
    public const float SettleSeconds = 0.4f;

    /// <summary>The key must have brought the waiting hang after this long (s); it is never pressed again.</summary>
    public const float AskSeconds = 1.5f;

    /// <summary>He hangs ready this long at most (s), longer only while the mate is already on his way up.</summary>
    public const float WaitSeconds = 12f, MoveSeconds = 12f;

    /// <summary>A mate this far from the climber's spot (uu), or busy with something else, for this long (s) is not coming.</summary>
    public const float AwayRange = 600f, AwaySeconds = 1.5f;

    /// <summary>The bot that boosted a mate waits this long for him to offer the hoist (s), and this long once he stands on top.</summary>
    public const float AwaitSeconds = 8f, OnTopSeconds = 1.5f;

    /// <summary>A merc believed this near either of them ends it (uu).</summary>
    public const float DangerRange = 900f;

    /// <summary>
    /// With somebody standing on the edge above he waits, shimmies one way along the ledge from the first time (s), the
    /// other way from the second, and lets go of the ledge at the third.
    /// </summary>
    public const float ShimmySeconds = 1.5f, ShimmyBackSeconds = 3.5f, BlockedSeconds = 8f;

    /// <summary>Up over the mate the bot walks this far from him (uu), for this long at most (s), so that he has room to follow.</summary>
    public const float ClearRange = 150f, ClearSeconds = 2f;

    /// <summary>The climber's spot from the hanging mate: behind and below (HoistOffsetX, HoistOffsetZ).</summary>
    public const float SpotBack = 130.7f, SpotDown = 296.7f;
}

public sealed partial class TeamAi
{
    private enum HoistPhase : byte { Settle, Asked, Ready, Up }

    private HoistPhase _hoistPhase;
    private float _hoistAt;
    private float _mateAwaySince = -1f;
    private float _mateOnTopSince = -1f;
    private bool _hoisted;

    /// <summary>The mate's boost threw the bot up: a ledge it hangs from now is the one of the boost.</summary>
    private bool _thrown;

    /// <summary>A mate climbs the bot's boost now: he is the one who may help it up next.</summary>
    private SBasePawn? _boosted;

    /// <summary>
    /// On the ledge: the ledge part has the bot until it stands again. The target is the mate who boosted it. Without
    /// <paramref name="offer"/> it goes straight to climbing out.
    /// </summary>
    private void BeginOfferHoist(float now, bool offer)
    {
        Goal = TeamGoal.OfferHoist;
        _since = _hoistAt = now;
        _hoistPhase = offer ? HoistPhase.Settle : HoistPhase.Up;
        _mateAwaySince = -1f;
        _hoisted = false;
    }

    /// <summary>
    /// The hanging helper: the co-op key once, then no key at all (a second press, the stick, jump, fire or reload takes
    /// the offer back) until the mate has climbed over him or does not come, then up over the edge.
    /// </summary>
    private bool OfferHoist(SBasePawn pawn, float now, ref AiPlan plan)
    {
        string state = Pc.GetStateName().ToString();
        bool offering = state == "s_Hoist_P_Waiting", pulling = state == "s_Hoist_P_WaitForHoist";
        bool hanging = Pc.IsInState(NAME_OnLedge);
        if (!offering && !pulling && !hanging && pawn.Physics == EPhysics.PHYS_Walking) return EndHoist(now);

        plan.Keys = default;
        plan.Crouched = null;
        if (pulling)
        {
            _hoisted = true;
            return true;
        }

        switch (_hoistPhase)
        {
            case HoistPhase.Settle:
                if (!hanging) return now - _hoistAt < TeamHoistK.AskSeconds || PullUp(now);
                if (HoistCalledOff(pawn, now) || !CanOfferHoist(pawn)) return PullUp(now);
                if (now - _hoistAt < TeamHoistK.SettleSeconds) return true;
                plan.Keys.Press(AiCommand.PerformCoopMvt);
                EnterHoist(HoistPhase.Asked, now);
                return true;

            case HoistPhase.Asked:
                if (offering && pawn.bReadyForHoistClimb)
                {
                    EnterHoist(HoistPhase.Ready, now);
                    if (_target is { } below && _bot.World.IsPerson(below)) _bot.Request(AiRequest.Hoist, below, null, null);
                }
                else if (now - _hoistAt > TeamHoistK.AskSeconds) return PullUp(now);
                return true;

            case HoistPhase.Ready:
                // Taken back by a hit, or over: the mate is up.
                if (!offering || _hoisted) return PullUp(now);
                float limit = TeamHoistK.WaitSeconds + (OnHisWay(_target) ? TeamHoistK.MoveSeconds : 0f);
                if (HoistCalledOff(pawn, now) || now - _hoistAt > limit) return PullUp(now);
                return true;

            default:
                if (!hanging && !offering) return now - _hoistAt < TeamAiK.GoalTimeout || EndHoist(now);
                // Forward takes the offer back first, then climbs, wherever along the ledge there is room.
                if (offering || Pc.TestTopLedge(false) != 0)
                {
                    plan.Keys.BT_Up = 1;
                    plan.Yaw = pawn.Rotation.Yaw & 0xFFFF;
                    plan.Tolerance = 65536;
                }
                else if (now - _hoistAt is var blocked && blocked > TeamHoistK.BlockedSeconds) plan.Keys.BT_Down = 1;
                else if (blocked > TeamHoistK.ShimmyBackSeconds) plan.Keys.BT_Left = 1;
                else if (blocked > TeamHoistK.ShimmySeconds) plan.Keys.BT_Right = 1;

                return true;
        }
    }

    private void EnterHoist(HoistPhase phase, float now)
    {
        _hoistPhase = phase;
        _hoistAt = now;
    }

    private bool PullUp(float now)
    {
        EnterHoist(HoistPhase.Up, now);
        return true;
    }

    /// <summary>Over: counted when the mate was pulled up. Nothing is held against the next help.</summary>
    private bool EndHoist(float now)
    {
        float gaveUpAt = _gaveUpAt;
        Finish(now, gaveUp: !_hoisted);
        _gaveUpAt = gaveUpAt;
        return false;
    }

    /// <summary>The key would offer a hoist here: room for the climber's move under and above the hang, and no other mate waiting.</summary>
    private bool CanOfferHoist(SBasePawn pawn) =>
        Pc.eventCanHoistClimbHelp() && pawn.FindHoistClimbType(true) > 0 &&
        Pc.CheckIfCanInteractWithMate(out _, true) == SPlayerController.CA_None;

    private static FVector HoistSpot(SBasePawn hanging)
    {
        hanging.Rotation.GetAxes(out FVector x, out _, out FVector z);
        return hanging.Location - (x * TeamHoistK.SpotBack) - (z * TeamHoistK.SpotDown);
    }

    /// <summary>The mate is walking onto the climber's spot by the move itself, or already climbing.</summary>
    private static bool OnHisWay(SBasePawn? mate) =>
        mate?.Controller is SPlayerController pc && pc.GetStateName().ToString().StartsWith("s_Hoist_S", StringComparison.Ordinal);

    /// <summary>The mate is gone, down, away or busy, or a merc threatens one of them.</summary>
    private bool HoistCalledOff(SBasePawn pawn, float now)
    {
        if (_target is not { bDeleteMe: false, Health: > 0, bLyingOnGround: false } mate) return true;
        if (OnHisWay(mate)) return false;
        if (EnemyClose(pawn) || now - _bot.HurtAt < TeamAiK.HoldQuietSeconds || EnemyBelievedNear(pawn.Location, TeamHoistK.DangerRange) ||
            EnemyBelievedNear(mate.Location, TeamHoistK.DangerRange)) return true;
        // Still finishing the boost he gave, he has not turned away.
        bool boosting = mate.Controller is SPlayerController pc &&
            pc.GetStateName().ToString().StartsWith("s_ShortLadder_P_WaitForShortLadder", StringComparison.Ordinal);
        bool away = !boosting && (mate.bReadyForShortLadder || mate.Physics is not (EPhysics.PHYS_Walking or EPhysics.PHYS_RootMotion) ||
            (mate.Location - HoistSpot(pawn)).SizeSquared() > TeamHoistK.AwayRange * TeamHoistK.AwayRange);
        if (!away) _mateAwaySince = -1f;
        else if (_mateAwaySince < 0f) _mateAwaySince = now;
        return away && now - _mateAwaySince > TeamHoistK.AwaySeconds;
    }

    private float _clearSince = -1f;

    /// <summary>
    /// Climbed up over <paramref name="mate"/>, who still hangs there: away from the edge, where the floor goes on. True
    /// while it walks.
    /// </summary>
    private bool ClearTheEdge(SBasePawn pawn, SBasePawn mate, float now, ref AiPlan plan)
    {
        if (pawn.Physics != EPhysics.PHYS_Walking || mate.Physics != EPhysics.PHYS_Ledge || pawn.Location.Z < mate.Location.Z ||
            NavFollower.Horizontal(pawn.Location - mate.Location) > TeamHoistK.ClearRange || !GroundBehind(pawn, mate))
        {
            _clearSince = -1f;
            return false;
        }

        if (_clearSince < 0f || now < _clearSince) _clearSince = now;
        if (now - _clearSince > TeamHoistK.ClearSeconds) return false;
        FVector away = new FVector(pawn.Location.X - mate.Location.X, pawn.Location.Y - mate.Location.Y, 0f).SafeNormal();
        plan.Yaw = NavFollower.YawTo(mate.Location, mate.Location + away);
        plan.Tolerance = 4000;
        plan.Keys.BT_Up = 1;
        plan.Keys.FastSpeed = true;
        return true;
    }

    // ---- the one who gave the boost -------------------------------------------------------------------------------

    /// <summary>Whoever is being thrown up by the bot's boost (the climber names his helper).</summary>
    private void NoteBoosted(SBasePawn pawn)
    {
        foreach (SBasePawn mate in _bot.World.Level.DynamicActors<SBasePawn>())
        {
            if (!mate.bDeleteMe && mate.SPawnType == pawn.SPawnType && ReferenceEquals(mate.m_InteractionTarget, pawn) &&
                mate.Controller is SPlayerController pc && pc.IsInState(MovementStateNames.s_ShortLadder_S_Jump)) _boosted = mate;
        }
    }

    /// <summary>The boost is over: the bot stays for the mate's hoist.</summary>
    private void BeginAwaitHoist(SBasePawn mate, float now)
    {
        OrderRequester = null;
        _doors?.Reset();
        _boostLedge = null;
        _follower?.Clear();
        _boosted = null;
        Goal = TeamGoal.AwaitHoist;
        _target = mate;
        _since = now;
        _mateOnTopSince = -1f;
        _pressedCoop = false;
    }

    /// <summary>
    /// Up on its feet at the climber's spot under the hanging mate, looking at him, until he bends his legs up. Then the
    /// ordinary climb takes over. Over when he goes on up, drops, or does nothing for a while.
    /// </summary>
    private bool AwaitHoist(SBasePawn pawn, float now, ref AiPlan plan)
    {
        if (_target is not { bDeleteMe: false, Health: > 0 } mate || EnemyClose(pawn) ||
            EnemyBelievedNear(mate.Location, TeamHoistK.DangerRange) || now - _since > TeamHoistK.AwaitSeconds) return EndHoist(now);
        if (mate.bReadyForHoistClimb)
        {
            Goal = TeamGoal.ClimbHoist;
            _since = now;
            return Climb(pawn, now, ref plan, hoist: true);
        }

        // The boost's own last steps still own the pawn.
        if (!Walking()) return true;
        plan.Crouched = false;
        if (mate.Physics != EPhysics.PHYS_Ledge)
        {
            // Not hanging: on his way up or down for a moment, then he has made up his mind.
            if (_mateOnTopSince < 0f) _mateOnTopSince = now;
            return now - _mateOnTopSince < TeamHoistK.OnTopSeconds || EndHoist(now);
        }

        _mateOnTopSince = -1f;
        FVector spot = Floor(HoistSpot(mate), pawn);
        if (NavFollower.Horizontal(spot - pawn.Location) > 40f) MoveTo(pawn, spot, now, ref plan);
        else LookAt(pawn, mate.Location, ref plan);
        plan.Crouched = false;
        return true;
    }
}
