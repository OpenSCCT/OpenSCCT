using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

// The second part of a co-op boost (spec/movement/coop.md, "Hoist"; docs/AI.md, "Helping team mates"). The boosted spy
// hangs from the ledge and bends their legs up with the co-op key. The partner climbs up over them.
public static class TeamHoistK
{
    /// <summary>How long the hang settles before the key is pressed (s).</summary>
    public const float SettleSeconds = 0.4f;

    /// <summary>Time within which the key must have started the waiting hang (s). It is never pressed again.</summary>
    public const float AskSeconds = 1.5f;

    /// <summary>Longest wait in the ready hang, and the extra time while the teammate climbs (s).</summary>
    public const float WaitSeconds = 12f, MoveSeconds = 12f;

    /// <summary>A teammate this far away (uu), or busy for this long (s), is not coming.</summary>
    public const float AwayRange = 600f, AwaySeconds = 1.5f;

    /// <summary>Longest wait for the teammate's hoist, and after they stop hanging (s).</summary>
    public const float AwaitSeconds = 8f, OnTopSeconds = 1.5f;

    /// <summary>A merc believed this close to either of them ends it (uu).</summary>
    public const float DangerRange = 900f;

    /// <summary>With the way up blocked: when to move right, when to move left and when to let go (s).</summary>
    public const float ShimmySeconds = 1.5f, ShimmyBackSeconds = 3.5f, BlockedSeconds = 8f;

    /// <summary>How far the bot walks away from the edge to make room (uu), and how long at most (s).</summary>
    public const float ClearRange = 150f, ClearSeconds = 2f;

    /// <summary>The climber's spot, behind and below the hanging teammate (HoistOffsetX, HoistOffsetZ).</summary>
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

    /// <summary>True when a teammate's boost threw the bot up to the ledge it catches next.</summary>
    private bool _thrown;

    /// <summary>The teammate climbing the bot's boost now, who may pull the bot up next.</summary>
    private SBasePawn? _boosted;

    /// <summary>Starts the ledge part. Without <paramref name="offer"/> the bot only climbs out.</summary>
    private void BeginOfferHoist(float now, bool offer)
    {
        Goal = TeamGoal.OfferHoist;
        _since = _hoistAt = now;
        _hoistPhase = offer ? HoistPhase.Settle : HoistPhase.Up;
        _mateAwaySince = -1f;
        _hoisted = false;
    }

    /// <summary>
    /// The hanging helper: presses the co-op key once and then nothing, because a second press, the stick, jump, fire
    /// or reload takes the offer back.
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
                // A hit took the offer back, or the teammate is up.
                if (!offering || _hoisted) return PullUp(now);
                float limit = TeamHoistK.WaitSeconds + (OnHisWay(_target) ? TeamHoistK.MoveSeconds : 0f);
                if (HoistCalledOff(pawn, now) || now - _hoistAt > limit) return PullUp(now);
                return true;

            default:
                if (!hanging && !offering) return now - _hoistAt < TeamAiK.GoalTimeout || EndHoist(now);
                // Forward first takes the offer back, then climbs where the ledge has room.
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

    /// <summary>Ends the goal, done when the teammate was pulled up. Sets no cooldown.</summary>
    private bool EndHoist(float now)
    {
        float gaveUpAt = _gaveUpAt;
        Finish(now, gaveUp: !_hoisted);
        _gaveUpAt = gaveUpAt;
        return false;
    }

    /// <summary>True when the key would offer a hoist here: room, and no other teammate waiting.</summary>
    private bool CanOfferHoist(SBasePawn pawn) =>
        Pc.eventCanHoistClimbHelp() && pawn.FindHoistClimbType(true) > 0 &&
        Pc.CheckIfCanInteractWithMate(out _, true) == SPlayerController.CA_None;

    private static FVector HoistSpot(SBasePawn hanging)
    {
        hanging.Rotation.GetAxes(out FVector x, out _, out FVector z);
        return hanging.Location - (x * TeamHoistK.SpotBack) - (z * TeamHoistK.SpotDown);
    }

    /// <summary>True when the move walks the teammate to the climber's spot, or they are climbing.</summary>
    private static bool OnHisWay(SBasePawn? mate) =>
        mate?.Controller is SPlayerController pc && pc.GetStateName().ToString().StartsWith("s_Hoist_S", StringComparison.Ordinal);

    /// <summary>True when the teammate is gone, down, away or busy, or a merc threatens either of them.</summary>
    private bool HoistCalledOff(SBasePawn pawn, float now)
    {
        if (_target is not { bDeleteMe: false, Health: > 0, bLyingOnGround: false } mate) return true;
        if (OnHisWay(mate)) return false;
        if (EnemyClose(pawn) || now - _bot.HurtAt < TeamAiK.HoldQuietSeconds || EnemyBelievedNear(pawn.Location, TeamHoistK.DangerRange) ||
            EnemyBelievedNear(mate.Location, TeamHoistK.DangerRange)) return true;
        // The teammate is still finishing the boost and has not turned away.
        bool boosting = mate.Controller is SPlayerController pc &&
            pc.GetStateName().ToString().StartsWith("s_ShortLadder_P_WaitForShortLadder", StringComparison.Ordinal);
        bool away = !boosting && (mate.bReadyForShortLadder || mate.Physics is not (EPhysics.PHYS_Walking or EPhysics.PHYS_RootMotion) ||
            (mate.Location - HoistSpot(pawn)).SizeSquared() > TeamHoistK.AwayRange * TeamHoistK.AwayRange);
        if (!away) _mateAwaySince = -1f;
        else if (_mateAwaySince < 0f) _mateAwaySince = now;
        return away && now - _mateAwaySince > TeamHoistK.AwaySeconds;
    }

    private float _clearSince = -1f;

    /// <summary>Walks away from the edge above <paramref name="mate"/>. True while it walks.</summary>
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

    /// <summary>Notes whom the bot's boost is throwing up. The climber's pawn names its helper.</summary>
    private void NoteBoosted(SBasePawn pawn)
    {
        foreach (SBasePawn mate in _bot.World.Level.DynamicActors<SBasePawn>())
        {
            if (!mate.bDeleteMe && mate.SPawnType == pawn.SPawnType && ReferenceEquals(mate.m_InteractionTarget, pawn) &&
                mate.Controller is SPlayerController pc && pc.IsInState(MovementStateNames.s_ShortLadder_S_Jump)) _boosted = mate;
        }
    }

    /// <summary>Makes the bot stay for the teammate's hoist after the boost.</summary>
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

    /// <summary>Waits under the hanging teammate for the hoist, then starts the normal climb.</summary>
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

        // The boost's own last steps still control the pawn.
        if (!Walking()) return true;
        plan.Crouched = false;
        if (mate.Physics != EPhysics.PHYS_Ledge)
        {
            // Not hanging: moving up or down. Give them a moment before deciding that they left.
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
