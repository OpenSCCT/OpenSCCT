using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

// Asking for a two-man climb and waiting for the partner, and answering what the others ask for (docs/AI.md, "What they
// ask for").
public sealed partial class TeamAi
{
    // ---- answering ------------------------------------------------------------------------------------------------

    /// <summary>What a help is worth more to him when he was asked for it.</summary>
    private const float CalledWorth = 1.3f;

    private SBasePawn? _calledBy;
    private float _calledUntil = -100f;

    /// <summary>How far he goes for a mate who asked (uu).</summary>
    internal float AskedRange => HelpRange * AiRequestK.AskedRange;

    /// <summary>Nothing keeps him from helping: on his feet, no enemy near, no work no wound can wait for, no other help under way.</summary>
    internal bool FreeToHelp(float now) =>
        !_bot.Held && !_bot.Stopped && _bot.Route is null && Goal == TeamGoal.None && OrderRequester is null &&
        _bot.Pawn is { Health: > 0, bDeleteMe: false, bSleeping: false, bLyingOnGround: false, bStickyShocking: false, CarriedFlag: null } pawn &&
        ReferenceEquals(_bot.Controller.Pawn, pawn) && now - _gaveUpAt >= TeamAiK.GoalCooldown * 3f && now - _bot.HurtAt > TeamAiK.HoldQuietSeconds &&
        !EnemyClose(pawn) && !WorkFirst(pawn, now) && _bot.Brain is not (SpyAi { Hunted: true } or MercAi { Goal: MercAi.GEngage });

    /// <summary>He is the one who sees to <paramref name="mate"/>: he goes at once, and farther than unasked.</summary>
    internal void Answer(TeamGoal goal, SBasePawn mate, float now)
    {
        _calledBy = mate;
        _calledUntil = now + AiRequestK.AskedSeconds;
        _nextDecision = 0f;
    }

    private bool CalledFor(SBasePawn mate, float now) => ReferenceEquals(mate, _calledBy) && now < _calledUntil;

    private bool HealedByOther(SBasePawn mate, float now) =>
        _bot.World.Teams[_bot.Team & 1].Requests.TakenByOther(AiRequest.Heal, mate, _bot, now);

    /// <summary>A mate whose back pack holds what the bot has run out of, a person within reach, or null.</summary>
    internal SBasePawn? PersonWithRefill(SBasePawn pawn) =>
        _bot.World.PersonNear(_bot.Team, pawn.Location, AiRequestK.MateRange) is { } person && PackHoldsMine(pawn, person) ? person : null;

    /// <summary>A bot of his side is on its way to heal him.</summary>
    internal bool HealerComes(SBasePawn pawn)
    {
        foreach (AiController mate in _bot.World.Bots)
            if (mate.Team == _bot.Team && mate.TeamPlay.Goal == TeamGoal.Heal && ReferenceEquals(mate.TeamPlay.Target, pawn)) return true;
        return false;
    }

    private void ThankPartner()
    {
        if (_target is not { bDeleteMe: false, Health: > 0 } mate || _bot.Pawn is not { } pawn) return;
        if (Goal == TeamGoal.ClimbHoist && pawn.Location.Z > mate.Location.Z || Goal == TeamGoal.OfferHoist && _thrown ||
            Goal == TeamGoal.Refill && mate.Physics == EPhysics.PHYS_Walking && !PackHoldsMine(pawn, mate)) _bot.Thank(mate);
    }

    // ---- a ledge for two --------------------------------------------------------------------------------------------

    private AiWorld.BoostPlace? _askPlace;
    private SObjectiveTrigger? _askFor;
    private FVector _askSpot;
    private float _nextBoostLook;
    private float _askArrived = -1f;
    private bool _askChecked;
    private AiController? _booster;
    private SBasePawn? _standing;
    private float _standingSince;
    private readonly Dictionary<FVector, float> _placeRest = new();

    /// <summary>The ledge he waits at for a partner, or null.</summary>
    internal FVector? BoostWantedAt => Goal == TeamGoal.AskBoost && _askArrived >= 0f ? _askPlace?.Ledge : null;

    private void ForgetRequests()
    {
        _calledBy = null;
        _calledUntil = -100f;
        _askPlace = null;
        _askFor = null;
        _booster = null;
        _standing = null;
        _askArrived = -1f;
        _nextBoostLook = 0f;
    }

    /// <summary>
    /// A ledge on his way that takes two, with somebody there to do it with: he goes there. True when he has just made up
    /// his mind to.
    /// </summary>
    private bool LookForBoost(SBasePawn pawn, float now)
    {
        if (pawn is not SPawnAttaque || now < _nextBoostLook || _bot.Teamwork < AiRequestK.AnswerTeamwork || pawn.Physics != EPhysics.PHYS_Walking ||
            _bot.Brain is not SpyAi spy || now - _gaveUpAt < TeamAiK.GoalCooldown || now - _bot.HurtAt < AiRequestK.QuietSeconds || EnemyClose(pawn) ||
            _bot.Gadgets.Active != SpyGadgetAct.None || spy.Follower.ActiveLink >= 0) return false;
        _nextBoostLook = now + (AiRequestK.BoostLookSeconds * _bot.Personality.Tempo);
        SBasePawn? mate = _bot.World.PersonNear(_bot.Team, pawn.Location, AiRequestK.MateRange);
        bool person = mate is not null;
        if (!person && !_bot.World.BoosterAbout(_bot) ||
            person && !_bot.World.Teams[_bot.Team & 1].Requests.MayAsk(_bot, AiRequest.Boost, _bot, now) ||
            !spy.WantsBoost(now, person, p => !_placeRest.TryGetValue(p.Ledge, out float until) || now >= until, out AiWorld.BoostPlace place, out SObjectiveTrigger? goal) ||
            mate is not null && (mate.Location - place.Ledge).SizeSquared() > AiRequestK.MateRange * AiRequestK.MateRange) return false;
        BeginAsk(place, goal, now);
        return true;
    }

    /// <summary>He makes for <paramref name="place"/> to ask for a boost there.</summary>
    internal void BeginAsk(AiWorld.BoostPlace place, SObjectiveTrigger? goal, float now)
    {
        Goal = TeamGoal.AskBoost;
        _target = null;
        _since = now;
        _askPlace = place;
        _askFor = goal;
        _askSpot = WaitingSpot(place);
        _askArrived = -1f;
        _askChecked = false;
        _booster = null;
        _standing = null;
        _boostLedge = null;
        _pressedCoop = false;
        _follower?.Clear();
    }

    /// <summary>A little out from the wall, in the open from the ledge's own floor point: the partner has the wall.</summary>
    private FVector WaitingSpot(AiWorld.BoostPlace place)
    {
        NavGraph graph = _bot.World.SpyNav;
        FVector floor = graph.Node(place.Floor).Floor;
        int node = graph.NearestNode(floor + place.Out * AiRequestK.BoostStandOut + new FVector(0f, 0f, 10f), below: 24f);
        var knee = new FVector(0f, 0f, 60f);
        return node >= 0 && graph.Node(node).Standing && _bot.World.LineOpen(floor + knee, graph.Node(node).Floor + knee) ? graph.Node(node).Floor : floor;
    }

    /// <summary>
    /// To the ledge, a word to the others, and there for a while facing it. A mate who crouches ready is climbed on (that
    /// goal takes over by itself). For a person who comes and only stands there the bot gives the boost. With nobody coming
    /// it goes on alone.
    /// </summary>
    private bool AskBoost(SBasePawn pawn, float now, ref AiPlan plan)
    {
        if (_askPlace is not { } place) return false;
        AiWorld world = _bot.World;
        if (_askArrived < 0f)
        {
            // First under the ledge: the game's own search says whether the move works here, before anybody is called for it.
            FVector to = _askChecked ? _askSpot : world.SpyNav.Node(place.Floor).Floor;
            float off = NavFollower.Horizontal(NavFollower.Feet(pawn) - to);
            if (off > (_askChecked ? 40f : 60f))
            {
                if (now - _since > AiRequestK.BoostWalk / 100f) return EndAsk(now);
                MoveTo(pawn, to, now, ref plan);
                return true;
            }

            if (!_askChecked)
            {
                if (!BoostWorks(pawn, place)) return EndAsk(now);
                _askChecked = true;
                _follower?.Clear();
                return true;
            }

            _askArrived = now;
            _follower?.Clear();
            // Somebody of his side who hears it is about: else there is nothing to wait for.
            _bot.Request(AiRequest.Boost, _askFor ?? (object)world, place.Ledge, _askFor, AiMark.Boost);
        }

        SBasePawn? person = world.PersonNear(_bot.Team, pawn.Location, AiRequestK.MateRange * 1.3f);
        bool coming = _booster is { TeamPlay: { } mate } && ReferenceEquals(mate.OrderRequester, pawn);
        float waited = now - _askArrived;
        if (!coming && (person is null || waited > AiRequestK.BoostPersonFirst && !Near(person, 900f)) && now >= _nextBoostLook)
        {
            _nextBoostLook = now + 2f;
            _booster = world.SendBooster(_bot, place, now);
            coming = _booster is not null;
            if (coming) _bot.AnswerFor(AiRequest.Boost, _booster!, now);
            else if (person is null && waited > AiRequestK.BoostPersonFirst) return EndAsk(now);
        }

        if (waited > AiRequestK.BoostWaitSeconds + (AiRequestK.BoostWaitTeamwork * SvmMath.Min(1f, _bot.Teamwork)) && !coming &&
            (person is null || !Near(person, 500f) || waited > 45f) || waited > 60f) return EndAsk(now);

        // He came and stands there: he wants up first, or does not know what to press.
        if (person is not null && Near(person, TeamAiK.OfferRadius) && person.Physics == EPhysics.PHYS_Walking && !person.bReadyForShortLadder &&
            person.Velocity.SizeSquared() < 25f * 25f)
        {
            if (!ReferenceEquals(person, _standing))
            {
                _standing = person;
                _standingSince = now;
            }
            else if (now - _standingSince >= AiRequestK.BoostStandSeconds)
            {
                Rest(place, now);
                Goal = TeamGoal.OfferBoost;
                _target = person;
                _since = now;
                _orderArrived = _readySince = -1f;
                _pressedCoop = false;
                // Beside him along the wall when he stands at it, else on the ledge's own spot.
                bool his = BoostSpot(person, out FVector at, out _) && (at - person.Location).SizeSquared() < 130f * 130f;
                _boostLedge = his ? null : place.Ledge;
                _orderFloor = world.SpyNav.Node(place.Floor).Floor;
                _follower?.Clear();
                _bot.Request(AiRequest.Lift, person, null, null);
                return Offer(pawn, now, ref plan);
            }
        }
        else
        {
            _standing = null;
        }

        // Waiting: back to the spot when he was pushed off it, else still, with his eyes on the ledge.
        if (NavFollower.Horizontal(NavFollower.Feet(pawn) - _askSpot) > 90f) return MoveTo(pawn, _askSpot, now, ref plan) || waited < 60f;
        LookAt(pawn, place.Ledge, ref plan);
        int yaw = plan.Yaw ?? 0;
        if (NavFollower.YawError(pawn.Rotation.Yaw & 0xFFFF, yaw) > TeamAiK.BodyFacingTolerance && waited < 1.5f)
        {
            // A spy's body follows his steps, not his view.
            plan.Tolerance = 2500;
            plan.Keys.BT_Up = 1;
            plan.Keys.FastSpeed = false;
        }

        return true;

        bool Near(SBasePawn mate, float range) =>
            NavFollower.Horizontal(mate.Location - pawn.Location) < range && MathF.Abs(mate.Location.Z - pawn.Location.Z) < 100f;
    }

    private void Rest(AiWorld.BoostPlace place, float now)
    {
        _placeRest[place.Ledge] = now + AiRequestK.BoostPlaceRest;
        _nextBoostLook = now + AiRequestK.BoostRest;
    }

    private bool EndAsk(float now)
    {
        if (_askPlace is { } place) Rest(place, now);
        return false;
    }

    /// <summary>The game would let a helper boost here, onto this ledge.</summary>
    private static bool BoostWorks(SBasePawn pawn, AiWorld.BoostPlace place) =>
        MovementNatives.Driver(pawn) is { } driver && driver.CheckIfCanStartSHL(pawn, true, out FVector loc, out _, out _, out _) &&
        NavFollower.Horizontal(loc - place.Ledge) < 200f;
}
