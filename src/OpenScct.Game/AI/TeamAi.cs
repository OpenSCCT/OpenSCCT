using System;
using System.Collections.Generic;
using System.Globalization;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Provenance;
using CombatK = OpenScct.Game.Combat.K;

namespace OpenScct.Game.AI;

/// <summary>What a bot does for a team mate (docs/AI.md, "Helping team mates").</summary>
public enum TeamGoal : byte
{
    None,

    /// <summary>Revive a teammate who is knocked out: walk up, face them, press Use (FindPawnToReanimate).</summary>
    Revive,

    /// <summary>Heal a hurt teammate: stand in front, face to face, and choose Heal Mate in the Use menu.</summary>
    Heal,

    /// <summary>Remove a teammate's spy mark: the same with Unspy Mate.</summary>
    Unspy,

    /// <summary>Climb on a teammate who crouches ready to boost: walk up and press the co-op key.</summary>
    ClimbBoost,

    /// <summary>Climb over a teammate who hangs ready to hoist: stand under them and press the co-op key.</summary>
    ClimbHoist,

    /// <summary>Boost a person who waits below a high ledge: take the boost spot and press the co-op key.</summary>
    OfferBoost,
    Watch,
    Check,

    /// <summary>Take a charge for an empty gadget from a teammate's back pack: Refill in the Use menu.</summary>
    Refill,

    /// <summary>Hand over a charge the teammate has used up and the bot has two of: Give in the Use menu.</summary>
    Give,

    /// <summary>Boosted up by a teammate: hang with bent legs so that they can climb over the bot.</summary>
    OfferHoist,

    /// <summary>After boosting a teammate: stand ready below for the hoist they may offer.</summary>
    AwaitHoist,

    /// <summary>Wait for a partner under a two-man ledge and do the move together.</summary>
    AskBoost,
}

/// <summary>Tuning of the bots' team play. These are bot choices, not game values (docs/AI.md).</summary>
public static class TeamAiK
{
    /// <summary>Share of class health below which a teammate is worth healing.</summary>
    public const float HealBelow = 0.8f;

    /// <summary>How far the bot goes to help (path start distance, uu).</summary>
    public const float HelpRange = 2500f;

    /// <summary>How far the bot goes to share gadget charges (uu), and the least teamwork for it.</summary>
    public const float SupplyRange = 1200f, SupplyTeamwork = 0.4f;

    /// <summary>Time without a hit before sharing, and between two times (s).</summary>
    public const float SupplyQuietSeconds = 8f, SupplyRestSeconds = 60f;

    /// <summary>Distance at which a bot stops for a helping bot, and for a person looking at it (uu).</summary>
    public const float HoldRange = 500f, HumanHoldRange = 260f;

    /// <summary>Longest wait for a helper, the pause after it, and the time after a hit (s).</summary>
    public const float HoldSeconds = 9f, HoldRestSeconds = 20f, HoldQuietSeconds = 3f;

    /// <summary>A downed teammate is not approached while an enemy is believed this close to them (uu).</summary>
    public const float ReviveDangerRange = 800f;

    /// <summary>A teammate lying this close is revived even during an alarm (uu).</summary>
    public const float BesideRange = 300f;

    /// <summary>How long a bot without any teamwork takes to leave its own work (s).</summary>
    public const float HelpDelaySeconds = 2.2f;

    /// <summary>Time between two plans to a teammate who is walking (s).</summary>
    public const float ReplanSeconds = 0.4f;

    /// <summary>How long a teammate must block the bot before it backs off, and for how long (s).</summary>
    public const float PressOnSeconds = 1f, StepBackSeconds = 1.2f;

    /// <summary>Without room to back off the bot steps slowly toward the teammate, up to this distance (uu).</summary>
    public const float CloseStep = 100f;

    /// <summary>A merc believed this close makes a spy crouch in the dark (uu).</summary>
    public const float SneakRange = 1400f;

    /// <summary>How far the bot goes to climb on a waiting teammate (uu).</summary>
    public const float ClimbRange = 1500f;

    /// <summary>Distance in front of a teammate at which the bot uses the Use menu (uu).</summary>
    public const float MenuStandOff = 110f;

    /// <summary>Distance in front of a teammate at which the bot starts the straight walk up (uu).</summary>
    public const float MenuStaging = 190f;

    /// <summary>The starting distances tried, farthest first (uu).</summary>
    public static readonly float[] MenuStagingSteps = [MenuStaging, 165f, 145f];

    /// <summary>How far off that line the bot may be and still walk straight up (uu).</summary>
    public const float MenuLaneWidth = 45f;

    /// <summary>How far behind itself the bot checks for floor before backing off (uu): a body and a step.</summary>
    public const float BackOffProbe = 60f;

    /// <summary>Distance at which the bot stops (uu). Walking into the teammate starts a vault.</summary>
    public const float MenuClosest = 125f;

    /// <summary>How long a Use press is held (s), then released for <see cref="UseReleaseSeconds"/>.</summary>
    public const float UsePressSeconds = 0.4f;

    public const float UseReleaseSeconds = 0.15f;

    /// <summary>How far a bot that is too close with its body turned away backs off (uu).</summary>
    public const float MenuBackOff = 175f;

    /// <summary>Largest yaw error at which the body faces the teammate (65536 a turn, about 16 degrees).</summary>
    public const int BodyFacingTolerance = 3000;

    /// <summary>Where the bot stops before a downed teammate (uu). The revive search reaches 250.</summary>
    public const float ReviveStandOff = 110f;

    /// <summary>How long a person must wait at a boost spot, looking up, to be offered a boost (s).</summary>
    public const float OfferWaitSeconds = 1.0f;

    /// <summary>How close to the boost spot that person must be (horizontal, uu).</summary>
    public const float OfferRadius = 260f;

    /// <summary>How far along the wall from the person the bot takes its boost spot (uu).</summary>
    public const float OfferBeside = 90f;

    /// <summary>A side spot has floor when a graph node is this close horizontally (uu) ...</summary>
    public const float SideFloorReach = 48f;

    /// <summary>... and this near its height (uu).</summary>
    public const float SideFloorStep = 24f;

    /// <summary>View pitch above which a person is looking up (65536 a turn, about 11 degrees).</summary>
    public const int OfferLookUpPitch = 2000;

    /// <summary>How long a bot waits ready with nobody climbing (s).</summary>
    public const float OfferGiveUpSeconds = 20f;

    /// <summary>Pause before the same goal on the same teammate (s).</summary>
    public const float GoalCooldown = 3f;

    /// <summary>An enemy seen this close stops healing, unspying and climbing, but not reviving (uu).</summary>
    public const float DangerRange = 1500f;

    /// <summary>A goal without a route or an open line for this long is given up for a while (s).</summary>
    public const float NoRouteSeconds = 3f;

    /// <summary>A goal not finished after this long is given up for a while (s).</summary>
    public const float GoalTimeout = 25f;

    /// <summary>Wait after a teammate loses health before healing or unspying them (s).</summary>
    public const float MateUnderFireSeconds = 6f;

    /// <summary>
    /// Margin inside the game's reach for Use (revive 250, menu 200), which acts a tick later (uu). A merc's Use that
    /// finds nothing is the berserk spin or the elbow.
    /// </summary>
    public const float ReachMargin = 25f;

    /// <summary>How directly the body must face for a revive. The game accepts over -0.5.</summary>
    public const float ReviveFacingDot = -0.2f;

    /// <summary>How directly both must face for the menu. The game accepts over 0.75.</summary>
    public const float MenuFacingDot = 0.8f;

    /// <summary>Highest speed of either pawn for the menu press (uu/s).</summary>
    public const float MenuStillSpeed = 40f;
}

/// <summary>One bot's team play, asked before its side's brain (docs/AI.md, "Helping team mates").</summary>
public sealed partial class TeamAi
{
    private static readonly Name NAME_s_MenuInteraction = new("s_MenuInteraction");
    private static readonly Name NAME_OnLedge = new("OnLedge");

    private readonly AiController _bot;
    private NavFollower? _follower;
    private SBasePawn? _target;
    private float _since;
    private float _nextDecision;
    private float _failedPlanAt = -10f;
    private float _lastUse = -10f;
    private float _offerWatch = -1f;
    private SBasePawn? _offerFor;
    private bool _menuDownHeld;
    private bool _backingOff;
    private float _stuckSince = -1f;
    private float _readySince = -1f;
    private float _pressSince = -1f;
    private bool _pressedCoop;
    private float _doneAt = -10f;
    private TeamGoal _doneGoal;
    private SBasePawn? _doneTarget;
    private float _gaveUpAt = -100f;
    private readonly Dictionary<SBasePawn, (int Health, float HurtAt)> _mateHealth = new();

    public TeamAi(AiController bot)
    {
        _bot = bot ?? throw new ArgumentNullException(nameof(bot));
    }

    public TeamGoal Goal { get; private set; }

    public SBasePawn? Target => _target;

    /// <summary>Goals finished, by goal (diagnostics).</summary>
    public int[] Done { get; } = new int[(int)TeamGoal.AskBoost + 1];

    public string Status => Goal == TeamGoal.None
        ? "team none"
        : string.Create(CultureInfo.InvariantCulture, $"team {Goal} {_target?.PlayerReplicationInfo?.PlayerName ?? _target?.ToString()} {_bot.World.Now - _since:F1}s route {_follower?.NextIndex}/{_follower?.Path.Count}{(_follower?.Failed == true ? " failed" : "")}");

    private SPlayerController Pc => _bot.Controller;

    /// <summary>One tick. True when a team goal controls the bot, false for the side's brain.</summary>
    public bool Think(float now, ref AiPlan plan)
    {
        if (_bot.Pawn is not { } pawn || _bot.Difficulty.Teamwork <= 0f)
        {
            Goal = TeamGoal.None;
            return false;
        }

        if (_bot.World.FreeForAll)
        {
            // Everyone on this side is a rival, so there is nobody to help.
            if (Goal != TeamGoal.None) CallOff();
            return false;
        }

        // A hunted spy neither helps nor stands still for anyone.
        if (_bot.Brain is SpyAi fleeing && (fleeing.Hunted || now - _bot.HurtAt < TeamAiK.HoldQuietSeconds) && !Committed(pawn) &&
            pawn.Physics is not (EPhysics.PHYS_OnPipe or EPhysics.PHYS_OnLadder))
        {
            if (OrderRequester is not null) CancelOrder(now);
            if (Goal != TeamGoal.None) CallOff();
            return false;
        }

        if (_follower is null || !ReferenceEquals(_follower.Graph, _bot.World.NavFor(pawn is SPawnAttaque)))
            _follower = Follow(new NavFollower(_bot.World, pawn is SPawnAttaque), pawn is SPawnAttaque);
        if (pawn.Physics is EPhysics.PHYS_OnPipe or EPhysics.PHYS_OnLadder)
        {
            // Finish the climb with the follower that planned it. A new team goal can wait for the landing.
            return Goal != TeamGoal.None && _follower.HasGoal && !_follower.Failed &&
                Route(pawn, _follower.Goal, now, ref plan);
        }
        if (OrderRequester is not null && !Committed(pawn) && !OrderStillValid(pawn, now))
            CancelOrder(now);
        if (OrderRequester is null && now >= _nextDecision && !Committed(pawn))
        {
            _nextDecision = now + _bot.DecisionPeriod;
            bool waited = Goal == TeamGoal.AskBoost;
            Choose(pawn, now);
            if (waited && Goal != TeamGoal.AskBoost && _askPlace is { } place) Rest(place, now);
        }

        if (Goal == TeamGoal.None && !LookForBoost(pawn, now))
        {
            return HoldForHelper(pawn, now, ref plan);
        }

        // No route and no open line for a while, or too long on this goal: give it up for a while.
        bool stuck = _stuckSince >= 0f && now - _stuckSince > TeamAiK.NoRouteSeconds;
        if ((stuck || now - _since > TeamAiK.GoalTimeout && Goal != TeamGoal.AskBoost) && !Committed(pawn))
        {
            _stuckSince = -1f;
            Finish(now, gaveUp: true);
            return false;
        }

        bool keep = Goal switch
        {
            TeamGoal.Revive => Revive(pawn, now, ref plan),
            TeamGoal.Heal => Menu(pawn, now, ref plan, slot: 2),
            TeamGoal.Unspy => Menu(pawn, now, ref plan, slot: 1),
            TeamGoal.Refill => Menu(pawn, now, ref plan, slot: 0),
            TeamGoal.Give => Menu(pawn, now, ref plan, slot: 3),
            TeamGoal.ClimbBoost => Climb(pawn, now, ref plan, hoist: false),
            TeamGoal.ClimbHoist => Climb(pawn, now, ref plan, hoist: true),
            TeamGoal.OfferBoost => Offer(pawn, now, ref plan),
            TeamGoal.OfferHoist => OfferHoist(pawn, now, ref plan),
            TeamGoal.AwaitHoist => AwaitHoist(pawn, now, ref plan),
            TeamGoal.Watch or TeamGoal.Check => ActOnPing(pawn, now, ref plan),
            TeamGoal.AskBoost => AskBoost(pawn, now, ref plan),
            _ => false,
        };

        if (!keep && Goal != TeamGoal.None)
        {
            Finish(now, gaveUp: false);
        }

        return keep;
    }

    /// <summary>True inside a move that a goal started (the menu, a revive, a co-op move).</summary>
    private bool Committed(SBasePawn pawn)
    {
        string state = Pc.GetStateName().ToString();
        return state == "s_MenuInteraction" || state.StartsWith("s_ReanimateFriend", StringComparison.Ordinal) ||
            state.StartsWith("s_ShortLadder", StringComparison.Ordinal) || state.StartsWith("s_Hoist", StringComparison.Ordinal) ||
            state.StartsWith("s_Coop", StringComparison.Ordinal) || state.StartsWith("s_ItTarget", StringComparison.Ordinal) ||
            Goal is TeamGoal.OfferHoist or TeamGoal.AwaitHoist ||
            (Goal is TeamGoal.ClimbBoost or TeamGoal.ClimbHoist && _pressedCoop && pawn.Physics != EPhysics.PHYS_Walking);
    }

    // ---- choosing ---------------------------------------------------------------------------------------------

    private void Choose(SBasePawn pawn, float now)
    {
        // A charge that is this merc's to remove comes before everything, even a teammate at their feet.
        bool bomb = pawn is SPAWNDEFENSE && _bot.World.NeededForBomb(_bot);
        bool busy = bomb || WorkFirst(pawn, now);
        if (busy && Goal != TeamGoal.None && (bomb || !AtTheBody(pawn)))
        {
            CallOff();
        }

        if (bomb) return;

        if (now - _gaveUpAt < TeamAiK.GoalCooldown * 3f)
        {
            return;
        }

        bool danger = EnemyClose(pawn);
        bool spy = pawn is SPawnAttaque;

        // A visible enemy near the bot calls off a help on the way, except a revive. A move already started is
        // finished, because this is not reached while committed.
        if (danger && Goal is not (TeamGoal.None or TeamGoal.Revive))
        {
            CallOff();
        }

        // Call off a revive too when a merc turns up at the body.
        if (Goal == TeamGoal.Revive && _target is { } reviving && (reviving.Location - pawn.Location).Size() >= 150f &&
            EnemyBelievedNear(reviving.Location, TeamAiK.ReviveDangerRange))
        {
            CallOff();
        }

        TeamGoal best = TeamGoal.None;
        SBasePawn? bestTarget = null;
        float bestScore = 0f;
        float range = HelpRange, healBelow = HealBelow;
        // The goal in progress is not weighed against the bot's own work again.
        float work = Goal is TeamGoal.None or TeamGoal.AskBoost ? Work(pawn) : 0f;
        foreach (SBasePawn mate in _bot.World.Level.DynamicActors<SBasePawn>())
        {
            if (mate.bDeleteMe || ReferenceEquals(mate, pawn) || mate.SPawnType != pawn.SPawnType || mate.Health <= 0)
            {
                continue;
            }

            float d = (mate.Location - pawn.Location).Size();
            if (busy && (spy || d >= TeamAiK.BesideRange)) continue;
            bool called = CalledFor(mate, now);
            float reach = called ? AskedRange : range;
            // A merc beside a downed teammate uses them as bait. Wait until the merc has moved away, unless the bot is
            // already at the body.
            Consider(TeamGoal.Revive, mate, mate.bLyingOnGround && mate.bSleeping && d < reach &&
                (d < 150f || !EnemyBelievedNear(mate.Location, TeamAiK.ReviveDangerRange)), 1.2f, d);
            if (danger || busy)
            {
                continue;
            }

            // A teammate who just lost health is in a fight. Do not walk into it to heal.
            if (UnderFire(mate, now))
            {
                continue;
            }

            // The menu's entries need the teammate on their feet in front of the bot, so wait while they hang, climb or
            // fall.
            int full = SHealMateInteraction.DefaultHealth(mate);
            bool onFeet = mate.Physics == EPhysics.PHYS_Walking && !mate.bLyingOnGround;
            Consider(TeamGoal.Unspy, mate, mate.bSpyBulletOn && onFeet && d < range, 0.75f, d);
            Consider(TeamGoal.Heal, mate, mate.Health < full * healBelow && onFeet && d < reach && (called || !HealedByOther(mate, now)),
                0.6f + (0.4f * (1f - (mate.Health / (float)Math.Max(1, full)))), d);
            ConsiderSupplies(mate, onFeet, d);
            if (spy && pawn.Physics == EPhysics.PHYS_Walking)
            {
                Consider(TeamGoal.ClimbBoost, mate, mate.bReadyForShortLadder && d < TeamAiK.ClimbRange, 0.7f, d);
                Consider(TeamGoal.ClimbHoist, mate, mate.bReadyForHoistClimb && d < TeamAiK.ClimbRange, 0.7f, d);
                Consider(TeamGoal.OfferBoost, mate, WantsBoost(pawn, mate, now), 0.55f, d);
            }
        }

        if (best == Goal && ReferenceEquals(bestTarget, _target))
        {
            return;
        }

        if (!Noticed(best, bestTarget, now))
        {
            return;
        }

        if (best == TeamGoal.None && Goal != TeamGoal.None)
        {
            // Keep a goal that ends itself. It may still need its last step.
            return;
        }

        Goal = best;
        _target = bestTarget;
        _since = now;
        _pressedCoop = false;
        _menuDownHeld = false;
        _gave = false;
        _follower?.Clear();

        void ConsiderSupplies(SBasePawn mate, bool onFeet, float d)
        {
            if (!onFeet || d >= TeamAiK.SupplyRange || !SupplyTime(now)) return;
            Consider(TeamGoal.Refill, mate, PackHoldsMine(pawn, mate), 0.4f, d);
            Consider(TeamGoal.Give, mate, GadgetToGive(pawn, mate) is not null, 0.35f, d);
        }

        void Consider(TeamGoal goal, SBasePawn mate, bool wanted, float score, float d)
        {
            if (!wanted || (goal == _doneGoal && ReferenceEquals(mate, _doneTarget) && now - _doneAt < TeamAiK.GoalCooldown))
            {
                return;
            }

            // Teamwork decides how much a help is worth against the bot's own work, nearer teammates first. Answer one
            // who holds a boost or waits for one, because they have asked.
            float s = Will(score, d);
            bool asked = goal is TeamGoal.ClimbBoost or TeamGoal.ClimbHoist or TeamGoal.OfferBoost;
            if (CalledFor(mate, now)) s *= CalledWorth;
            if (s > bestScore && (asked || s > work))
            {
                best = goal;
                bestTarget = mate;
                bestScore = s;
            }
        }
    }

    /// <summary>True when the bot stands at the teammate it came to revive.</summary>
    private bool AtTheBody(SBasePawn pawn) => Goal == TeamGoal.Revive && _target is { } mate &&
        (mate.Location - pawn.Location).SizeSquared() < TeamAiK.BesideRange * TeamAiK.BesideRange;

    /// <summary>True when an enemy is believed (over 0.5) within <paramref name="range"/> of a place.</summary>
    private bool EnemyBelievedNear(FVector at, float range)
    {
        foreach (AiContact c in _bot.Memory.Contacts)
        {
            if (c.Confidence > 0.5f && (c.Position - at).SizeSquared() < range * range)
            {
                return true;
            }
        }

        return false;
    }
    /// <summary>True when the teammate's health on the HUD dropped a moment ago.</summary>
    private bool UnderFire(SBasePawn mate, float now)
    {
        if (!_mateHealth.TryGetValue(mate, out (int Health, float HurtAt) seen))
        {
            _mateHealth[mate] = (mate.Health, -100f);
            return false;
        }

        if (mate.Health < seen.Health)
        {
            seen.HurtAt = now;
        }

        seen.Health = mate.Health;
        _mateHealth[mate] = seen;
        return now - seen.HurtAt < TeamAiK.MateUnderFireSeconds;
    }

    private bool EnemyClose(SBasePawn pawn)
    {
        foreach (AiContact c in _bot.Memory.Contacts)
        {
            if (c.Visible && c.Confirmed && (c.Position - pawn.Location).Size() < TeamAiK.DangerRange)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True when a person stands at a boost spot and looks up for a moment.</summary>
    private bool WantsBoost(SBasePawn pawn, SBasePawn mate, float now)
    {
        bool candidate = mate.Controller is SPlayerController { Player: not AiViewport } human && mate.Physics == EPhysics.PHYS_Walking &&
            mate.Velocity.SizeSquared() < 25f * 25f && Pitch(human.Rotation) > TeamAiK.OfferLookUpPitch && BoostSpot(mate, out _, out _);
        if (!candidate)
        {
            if (ReferenceEquals(_offerFor, mate))
            {
                _offerWatch = -1f;
                _offerFor = null;
            }

            return false;
        }

        if (!ReferenceEquals(_offerFor, mate) || _offerWatch < 0f)
        {
            _offerFor = mate;
            _offerWatch = now;
        }

        return now - _offerWatch >= TeamAiK.OfferWaitSeconds && Goal != TeamGoal.ClimbBoost;
    }

    private static int Pitch(FRotator r) => ((r.Pitch + 32768) & 0xFFFF) - 32768;

    /// <summary>The boost spot near <paramref name="mate"/> (CheckIfCanStartSHL from their place).</summary>
    private static bool BoostSpot(SBasePawn mate, out FVector loc, out FVector dir)
    {
        loc = default;
        dir = default;
        return MovementNatives.Driver(mate) is { } driver && driver.CheckIfCanStartSHL(mate, true, out loc, out dir, out _, out _) &&
            NavFollower.Horizontal(loc - mate.Location) < TeamAiK.OfferRadius;
    }

    private void Finish(float now, bool gaveUp)
    {
        if (Goal != TeamGoal.None && !gaveUp)
        {
            Done[(int)Goal]++;
            ThankPartner();
        }

        if (gaveUp)
        {
            _gaveUpAt = now;
        }

        _stuckSince = -1f;
        _readySince = -1f;
        OrderRequester = null;
        _doors?.Reset();
        _boostLedge = null;
        _boosted = null;
        _askPlace = null;
        _doneGoal = Goal;
        _doneTarget = _target;
        _doneAt = now;
        Goal = TeamGoal.None;
        _target = null;
        _pressedCoop = false;
        _follower?.Clear();
    }

    /// <summary>Forgets everything from the last life.</summary>
    internal void Reset()
    {
        Goal = TeamGoal.None;
        _target = null;
        OrderRequester = null;
        ForgetRequests();
        _doors?.Reset();
        _needGoal = TeamGoal.None;
        _needFor = null;
        _boostLedge = null;
        _boosted = null;
        _doneTarget = null;
        _offerFor = null;
        _doneGoal = TeamGoal.None;
        _doneAt = _failedPlanAt = _lastUse = -10f;
        _gaveUpAt = _holdSince = _holdRestUntil = _stepBackUntil = _noRoomUntil = -100f;
        _pressedOnSince = _heldUpSince = -1f;
        _offerWatch = _stuckSince = _readySince = _pressSince = -1f;
        _pressedCoop = _menuDownHeld = _backingOff = _gave = _thrown = _hoisted = false;
        _nextDecision = 0f;
        _mateHealth.Clear();
        _follower?.Clear();
    }

    // ---- acting -------------------------------------------------------------------------------------------------

    private bool Revive(SBasePawn pawn, float now, ref AiPlan plan)
    {
        if (_target is not { } mate || mate.bDeleteMe || mate.Health <= 0)
        {
            return false;
        }

        string state = Pc.GetStateName().ToString();
        if (state.StartsWith("s_ReanimateFriend", StringComparison.Ordinal))
        {
            // The revive clip plays. Stand still and watch.
            LookAt(pawn, mate.Location, ref plan);
            return true;
        }

        // Lying but no longer asleep: somebody has revived them. A press now would find nobody, and a merc's Use would
        // then hit the teammate with the spin or the elbow.
        if (!mate.bLyingOnGround || !mate.bSleeping)
        {
            return false;
        }

        FVector to = mate.Location - pawn.Location;
        float d = NavFollower.Horizontal(to);
        if (d > TeamAiK.ReviveStandOff + 60f)
        {
            FVector stop = mate.Location - (new FVector(to.X, to.Y, 0f).SafeNormal() * TeamAiK.ReviveStandOff);
            MoveTo(pawn, Floor(stop, mate), now, ref plan);
            return true;
        }

        LookAt(pawn, mate.Location, ref plan);
        if (to.Size() >= CombatK.ReviveRange - TeamAiK.ReachMargin && d > 40f)
        {
            // Close horizontally but out of the search's 3D reach, because the teammate lies lower or higher. Step
            // closer.
            if (WalkStraight(pawn, Floor(mate.Location, pawn), ref plan))
            {
                plan.Yaw = NavFollower.YawTo(pawn.Location, mate.Location);
            }

            return true;
        }

        if (now - _lastUse > 0.4f && AimError(pawn, mate.Location) < 30f && Walking() && ReviveReach(pawn, mate))
        {
            // The walking states act on the rising edge of Use. No stick on that tick, because a merc's Use with
            // forward is the charge.
            _lastUse = now;
            plan.Keys = default;
            plan.Keys.bUsing = 1;
        }

        return true;
    }

    /// <summary>
    /// The revive search's own test for this teammate (FindPawnToReanimate, knockout-and-terminate.md rule 33), with
    /// <see cref="TeamAiK.ReachMargin"/> and a stricter facing.
    /// </summary>
    public static bool ReviveReach(SBasePawn me, SBasePawn mate)
    {
        ArgumentNullException.ThrowIfNull(me);
        ArgumentNullException.ThrowIfNull(mate);
        return !ReferenceEquals(me, mate) && mate.SPawnType == me.SPawnType && mate.Health > 0 && mate.bSleeping &&
            FVector.Dist(mate.Location, me.Location) < CombatK.ReviveRange - TeamAiK.ReachMargin &&
            ((mate.Location - me.Location).SafeNormal() | me.Rotation.Vector().SafeNormal()) > TeamAiK.ReviveFacingDot;
    }

    /// <summary>
    /// The reach of the menu's teammate entries (<see cref="SMateInteraction.MateInReach"/>) with a margin and both
    /// nearly still, so that the press opens the menu and never the spin.
    /// </summary>
    private static bool MenuReach(SBasePawn me, SBasePawn mate)
    {
        FVector to = mate.Location - me.Location;
        if (to.Size() >= SMateInteraction.MateRange - TeamAiK.ReachMargin ||
            me.Velocity.SizeSquared() > TeamAiK.MenuStillSpeed * TeamAiK.MenuStillSpeed ||
            mate.Velocity.SizeSquared() > TeamAiK.MenuStillSpeed * TeamAiK.MenuStillSpeed)
        {
            return false;
        }

        FVector facing = me.Rotation.Vector();
        return (to.SafeNormal() | facing) > TeamAiK.MenuFacingDot && -(mate.Rotation.Vector().SafeNormal() | facing) > TeamAiK.MenuFacingDot;
    }

    /// <summary>True in a walking state. Only those act on the Use press.</summary>
    private bool Walking() => Pc.GetStateName().ToString().StartsWith("s_PlayerWalking", StringComparison.Ordinal);

    /// <summary>Works the Use menu on the teammate: Heal, Unspy, Refill or Give.</summary>
    private bool Menu(SBasePawn pawn, float now, ref AiPlan plan, int slot)
    {
        if (_target is not { } mate || mate.bDeleteMe || mate.Health <= 0 || mate.bLyingOnGround ||
            (mate.Physics != EPhysics.PHYS_Walking && !Pc.IsInState(NAME_s_MenuInteraction)))
        {
            return false;
        }

        // The open menu may belong to a door switch on the way. The door keeps the keys until it is open.
        if (_doors is { Busy: true } && _follower is { HasGoal: true, Failed: false } way)
        {
            MoveTo(pawn, way.Goal, now, ref plan);
            return true;
        }

        bool wanted = slot switch
        {
            0 => PackHoldsMine(pawn, mate),
            1 => mate.bSpyBulletOn,
            2 => mate.Health != SHealMateInteraction.DefaultHealth(mate),
            _ => !_gave && GadgetToGive(pawn, mate) is not null,
        };
        // Touched objects are inserted before the built-in entries. Find the entry by class.
        SInteractObject? entry = Pc.IManager is { } manager
            ? Array.Find(manager.Interactions, e => slot switch
            {
                0 => e is SBackPackInteraction,
                1 => e is SRemoveSpyBulletInteraction,
                2 => e is SHealMateInteraction,
                _ => e is SShareObjectInteraction,
            })
            : null;
        if (Pc.IsInState(NAME_s_MenuInteraction))
        {
            _pressSince = -1f;
            plan.Keys.bUsing = 1;
            LookAt(pawn, mate.Location, ref plan);
            if (!wanted || entry is null)
            {
                // Nothing left to do here. Releasing Use leaves the menu.
                plan.Keys.bUsing = 0;
                return wanted;
            }

            SInteractObject? selected = Pc.IManager?.GetCurrentInteraction();
            if (ReferenceEquals(selected, entry))
            {
                plan.Keys.bUsing = 0;
                _gave = slot == 3;
                return true;
            }

            // S moves the selection on its rising edge: press, release, press.
            _menuDownHeld = !_menuDownHeld;
            plan.Keys.BT_Down = _menuDownHeld ? (byte)1 : (byte)0;
            return true;
        }

        if (!wanted)
        {
            return false;
        }

        if (pawn.Physics == EPhysics.PHYS_Ledge)
        {
            // Caught a ledge on the way. Keep the route's goal, or climb up or let go toward the teammate. Do not plan
            // anew from a hang: the first point would be the floor below and the bot would let go each time.
            MoveTo(pawn, _follower is { HasGoal: true, Failed: false } onRoute ? onRoute.Goal : Floor(mate.Location, mate), now, ref plan);
            return true;
        }

        if (!Pc.GetStateName().ToString().StartsWith("s_PlayerWalking", StringComparison.Ordinal))
        {
            return true;
        }

        if (SMateInteraction.MateInReach(pawn, mate) && (_pressSince >= 0f || MenuReach(pawn, mate)))
        {
            // The walking states act on a fresh press of Use, so release one that opened nothing and try again. At the
            // edge of the reach a merc's press could become the spin or the elbow, and with the stick forward the
            // charge.
            LookAt(pawn, mate.Location, ref plan);
            plan.Keys = default;
            if (slot == 3 && SelectGift(pawn, mate, now, ref plan)) return true;
            if (_pressSince >= 0f || entry?.CanUse(Pc) == true)
            {
                if (_pressSince < 0f)
                {
                    _pressSince = now;
                }

                float held = now - _pressSince;
                plan.Keys.bUsing = held < TeamAiK.UsePressSeconds ? (byte)1 : (byte)0;
                if (held > TeamAiK.UsePressSeconds + TeamAiK.UseReleaseSeconds)
                {
                    _pressSince = -1f;
                }
            }

            return true;
        }

        _pressSince = -1f;

        // The bot's pawn must face the teammate from the front, and a standing spy's body does not turn with the view.
        // So walk straight up along the line the teammate faces, from a point farther out.
        FVector facing = new FRotator(0, mate.Rotation.Yaw, 0).Vector();
        FVector staging = Staging(mate, facing);
        FVector fromMate = pawn.Location - mate.Location;
        float along = fromMate | facing;
        float across = NavFollower.Horizontal(fromMate - (facing * along));
        float d = NavFollower.Horizontal(fromMate);
        // Walk straight up to a teammate who already faces the bot. The line is for one who looks elsewhere.
        bool faced = along > 0f && across < along * FacedSlope && _bot.World.LineOpen(pawn.Location, mate.Location);
        if (!faced && (along < TeamAiK.MenuStandOff * 0.5f || across > TeamAiK.MenuLaneWidth))
        {
            if (StepBackFrom(pawn, mate, d, now, ref plan)) return true;

            // No route to that point, because the graph can miss a narrow way. Walk straight at the teammate while the
            // line is open.
            if (!MoveTo(pawn, Floor(staging, mate), now, ref plan) && WalkStraight(pawn, Floor(mate.Location, mate), ref plan))
            {
                _stuckSince = -1f;
                if (d < TeamAiK.MenuClosest)
                {
                    plan.Keys.BT_Up = 0;
                }
            }

            return true;
        }

        int yaw = NavFollower.YawTo(pawn.Location, mate.Location);
        plan.Yaw = yaw;
        plan.Pitch = 0;
        plan.Tolerance = 2500;
        plan.Crouched = false;
        // Too close with the body turned away. Back off with the view on the teammate, then walk up again so the body
        // turns.
        bool bodyAway = NavFollower.YawError(pawn.Rotation.Yaw & 0xFFFF, yaw) > TeamAiK.BodyFacingTolerance;
        if (d < TeamAiK.MenuClosest + 10f && bodyAway)
        {
            _backingOff = true;
        }
        else if (d > TeamAiK.MenuBackOff)
        {
            _backingOff = false;
        }

        if (_backingOff && !GroundBehind(pawn, mate))
        {
            // No floor behind, as at the edge of SteeE's pit. Walk to the starting point over the graph, which keeps to
            // floor.
            _backingOff = false;
            if (MoveTo(pawn, Floor(staging, mate), now, ref plan))
            {
                return true;
            }
        }

        if (_backingOff && NoRoomBehind(pawn, now))
        {
            // A wall behind. A slow step toward the teammate also turns the body.
            _backingOff = false;
        }

        if (bodyAway && now < _noRoomUntil)
        {
            plan.Keys.BT_Up = d > TeamAiK.CloseStep ? (byte)1 : (byte)0;
            plan.Keys.FastSpeed = false;
            return true;
        }

        if (_backingOff)
        {
            plan.Tolerance = 65536;
            plan.Keys.BT_Down = 1;
            return true;
        }

        plan.Keys.BT_Up = d > TeamAiK.MenuClosest ? (byte)1 : (byte)0;
        return true;
    }

    /// <summary>True when floor continues behind the bot, or a wall stops it.</summary>
    private bool GroundBehind(SBasePawn pawn, SBasePawn mate)
    {
        FVector away = new FVector(pawn.Location.X - mate.Location.X, pawn.Location.Y - mate.Location.Y, 0f).SafeNormal();
        FVector feet = NavFollower.Feet(pawn);
        foreach (float d in (ReadOnlySpan<float>)[TeamAiK.BackOffProbe * 0.5f, TeamAiK.BackOffProbe])
        {
            FVector p = feet + (away * d);
            if (_bot.World.LineOpen(p + new FVector(0f, 0f, 8f), p - new FVector(0f, 0f, OpenScct.Physics.K.MAXSTEPHEIGHT + 8f)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Where to start the walk up: the farthest step with an open line from the teammate.</summary>
    private FVector Staging(SBasePawn mate, FVector facing)
    {
        foreach (float d in TeamAiK.MenuStagingSteps)
        {
            FVector p = mate.Location + (facing * d);
            if (_bot.World.LineOpen(mate.Location, p))
            {
                return p;
            }
        }

        return mate.Location + (facing * TeamAiK.MenuStagingSteps[^1]);
    }

    /// <summary>Climbs on a ready teammate with the co-op key.</summary>
    private bool Climb(SBasePawn pawn, float now, ref AiPlan plan, bool hoist)
    {
        if (_target is not { } mate || mate.bDeleteMe || mate.Health <= 0)
        {
            return false;
        }

        string state = Pc.GetStateName().ToString();
        if (_pressedCoop)
        {
            if (state.StartsWith("s_ShortLadder", StringComparison.Ordinal) || state.StartsWith("s_Hoist", StringComparison.Ordinal) ||
                state.StartsWith("s_Coop", StringComparison.Ordinal) || state.StartsWith("s_ItTarget", StringComparison.Ordinal))
            {
                _thrown |= state == "s_ShortLadder_S_Jump";
                return true;
            }

            if (Pc.IsInState(NAME_OnLedge) || pawn.Physics == EPhysics.PHYS_Ledge)
            {
                // Boosted to the ledge: start the second part for the teammate below. On a ledge reached another way
                // only climb out.
                BeginOfferHoist(now, offer: !hoist && _thrown);
                return OfferHoist(pawn, now, ref plan);
            }

            if (hoist && ClearTheEdge(pawn, mate, now, ref plan)) return true;

            // Walking again, on top or back down after a failure: done.
            return pawn.Physics != EPhysics.PHYS_Walking && now - _since < TeamAiK.GoalTimeout;
        }

        if (hoist ? !mate.bReadyForHoistClimb : !mate.bReadyForShortLadder)
        {
            return false;
        }

        if (Pc.CheckIfCanInteractWithMate(out Actor? found, true) == (hoist ? SPlayerController.CA_HoistClimb : SPlayerController.CA_ShortLadder) &&
            ReferenceEquals(found, mate))
        {
            plan.Keys.Press(AiCommand.PerformCoopMvt);
            _pressedCoop = true;
            _thrown = false;
            return true;
        }

        mate.Rotation.GetAxes(out FVector x, out _, out FVector z);
        FVector spot;
        int faceYaw;
        if (hoist)
        {
            // Under the hanging teammate, facing the wall as they do.
            spot = mate.Location - (x * 130.7f) - (z * 296.7f);
            faceYaw = mate.Rotation.Yaw & 0xFFFF;
        }
        else
        {
            // In front of the helper, who faces away from the wall.
            spot = mate.Location + (new FVector(x.X, x.Y, 0f).SafeNormal() * 150f);
            faceYaw = NavFollower.YawTo(spot, mate.Location);
        }

        if (NavFollower.Horizontal(spot - pawn.Location) > 40f)
        {
            MoveTo(pawn, Floor(spot, pawn), now, ref plan);
            return true;
        }

        plan.Yaw = faceYaw;
        plan.Pitch = 0;
        plan.Tolerance = 1200;
        if (NavFollower.YawError(pawn.Rotation.Yaw & 0xFFFF, faceYaw) > 1500)
        {
            // A step in the facing direction turns the pawn.
            plan.Keys.BT_Up = 1;
        }

        return true;
    }

    /// <summary>Offers a boost: takes the spot, presses the co-op key and waits.</summary>
    private bool Offer(SBasePawn pawn, float now, ref AiPlan plan)
    {
        SBasePawn? mate = _target;
        bool requesterGone = mate is null || mate.bDeleteMe || mate.Health <= 0;
        string state = Pc.GetStateName().ToString();
        if (state.StartsWith("s_ShortLadder_P", StringComparison.Ordinal))
        {
            // Ready, or walking to the spot: hold still. Stand down when nobody comes.
            if (state == "s_ShortLadder_P_Waiting" && pawn.bReadyForShortLadder)
            {
                if (requesterGone)
                {
                    plan.Keys.Press(AiCommand.PerformCoopMvt);
                }
                else if (_readySince < 0f)
                {
                    _readySince = now;
                }
                else if (now - _readySince > TeamAiK.OfferGiveUpSeconds)
                {
                    plan.Keys.Press(AiCommand.PerformCoopMvt);
                }
            }

            if (state == "s_ShortLadder_P_WaitForShortLadder") NoteBoosted(pawn);
            _pressedCoop = true;
            return true;
        }

        if (_pressedCoop)
        {
            // The boost is over, or the offer was taken back.
            if (_boosted is not { } climber) return false;
            BeginAwaitHoist(climber, now);
            return AwaitHoist(pawn, now, ref plan);
        }

        if (!requesterGone && _boostLedge is { } ledge) return StageRemoteBoost(pawn, ledge, now, ref plan);

        if (requesterGone || mate is null || !BoostSpot(mate, out FVector loc, out FVector dir))
        {
            return false;
        }

        // A spot of the same ledge near the teammate. Any place along the wall gives one, because the spot is the ledge
        // point nearest to the helper. Press the co-op key, and the move walks the bot onto it.
        if (pawn.Physics == EPhysics.PHYS_Walking && pawn.CheckIfCanStartSHL(out FVector mine, out _) &&
            NavFollower.Horizontal(mine - mate.Location) < TeamAiK.OfferRadius && NavFollower.Horizontal(mine - pawn.Location) < 60f)
        {
            plan.Keys.Press(AiCommand.PerformCoopMvt);
            _pressedCoop = true;
            return true;
        }

        // Beside the teammate along the wall, on the bot's side. Between them and the wall there is no room to pass.
        FVector along = new FVector(-dir.Y, dir.X, 0f).SafeNormal();
        FVector a = loc + (along * TeamAiK.OfferBeside);
        FVector b = loc - (along * TeamAiK.OfferBeside);
        // Only a side with floor. Near the end of a ledge the far side can be past the floor's edge.
        bool okA = SideFloor(mate, a);
        bool okB = SideFloor(mate, b);
        FVector side = okA != okB ? (okA ? a : b)
            : NavFollower.Horizontal(a - pawn.Location) < NavFollower.Horizontal(b - pawn.Location) ? a : b;
        MoveTo(pawn, Floor(side, mate), now, ref plan);
        return true;
    }

    /// <summary>True when the spot has floor at the teammate's height and an open line from them.</summary>
    private bool SideFloor(SBasePawn mate, FVector spot)
    {
        FVector floor = Floor(spot, mate);
        NavGraph g = _bot.World.NavFor(spy: true);
        int node = g.NearestNode(floor + new FVector(0f, 0f, 1f));
        return node >= 0 && NavFollower.Horizontal(g.Node(node).Floor - floor) < TeamAiK.SideFloorReach &&
            MathF.Abs(g.Node(node).Floor.Z - floor.Z) < TeamAiK.SideFloorStep &&
            _bot.World.LineOpen(mate.Location, new FVector(spot.X, spot.Y, mate.Location.Z));
    }

    // ---- skills -------------------------------------------------------------------------------------------------

    private bool MoveTo(SBasePawn pawn, FVector floor, float now, ref AiPlan plan)
    {
        bool going = Route(pawn, floor, now, ref plan);
        if (going)
        {
            _stuckSince = -1f;
        }
        else if (_stuckSince < 0f)
        {
            _stuckSince = now;
        }

        return going;
    }

    private bool Route(SBasePawn pawn, FVector floor, float now, ref AiPlan plan)
    {
        NavFollower f = _follower!;
        bool moved = !f.HasGoal || NavFollower.Horizontal(f.Goal - floor) > 48f || MathF.Abs(f.Goal.Z - floor.Z) > 60f;
        // Follow a moving teammate along the last route for a moment instead of planning every tick. A door that is
        // being opened comes first.
        if (moved && f is { HasGoal: true, Failed: false, Arrived: false } && (_doors is { Busy: true } ||
            now - _plannedAt is >= 0f and < TeamAiK.ReplanSeconds && (f.Goal - floor).SizeSquared() < 300f * 300f))
        {
            moved = false;
        }

        if (moved || f.Failed)
        {
            if (!moved && now - _failedPlanAt < 1.5f)
            {
                return WalkStraight(pawn, floor, ref plan);
            }

            // The tick's budget is spent. Wait a few ticks at most.
            if (_bot.World.BudgetSpent && _planWaits < AiK.PlanWaitTicks)
            {
                _planWaits++;
                return true;
            }

            _planWaits = 0;
            _plannedAt = now;
            bool spy = pawn is SPawnAttaque;
            if (!f.SetGoal(pawn, floor, spy ? _bot.Difficulty.Stealth : 0f, spy ? Danger() : null))
            {
                _failedPlanAt = now;
                return WalkStraight(pawn, floor, ref plan);
            }
        }

        if (_doors?.Steer(now, ref plan) == true) return true;

        NavCommand c = f.Steer(pawn, now, Pc.Rotation.Yaw & 0xFFFF, Sneaks(pawn, now));
        plan.Keys = c.Keys;
        plan.Yaw = c.Yaw ?? plan.Yaw;
        plan.Tolerance = c.Tolerance;
        plan.Crouched = c.Crouched ?? false;
        return !f.Failed;
    }

    /// <summary>Walks straight at a goal without a route. False when the line is not open.</summary>
    private bool WalkStraight(SBasePawn pawn, FVector floor, ref AiPlan plan)
    {
        FVector at = new(floor.X, floor.Y, floor.Z + pawn.CollisionHeight);
        if (!_bot.World.LineOpen(pawn.Location, at))
        {
            return false;
        }

        plan.Yaw = NavFollower.YawTo(pawn.Location, at);
        plan.Tolerance = 3000;
        plan.Crouched = false;
        plan.Keys.BT_Up = NavFollower.Horizontal(at - pawn.Location) > 20f ? (byte)1 : (byte)0;
        return true;
    }

    private static void LookAt(SBasePawn pawn, FVector point, ref AiPlan plan)
    {
        FRotator r = (point - AiSight.Eye(pawn)).Rotation();
        plan.Yaw = r.Yaw & 0xFFFF;
        plan.Pitch = r.Pitch;
        plan.Tolerance = 65536;
        plan.Crouched = false;
    }

    private float AimError(SBasePawn pawn, FVector point)
    {
        FVector to = point - AiSight.Eye(pawn);
        float len = to.Size();
        if (len < 1f)
        {
            return 0f;
        }

        float cos = (to | Pc.Rotation.Vector()) / len;
        return SvmMath.Acos(SvmMath.Clamp(cos, -1f, 1f)) * (180f / MathF.PI);
    }

    /// <summary>The floor under <paramref name="point"/> at the height of <paramref name="standing"/>'s feet.</summary>
    private static FVector Floor(FVector point, Pawn standing) =>
        new(point.X, point.Y, standing.Location.Z - standing.CollisionHeight);
}
