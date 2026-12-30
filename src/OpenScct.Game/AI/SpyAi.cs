using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>
/// A spy bot. Goals, scored every decision period:
/// <list type="bullet">
/// <item><b>Hack</b>: the terminal with the cheapest route (light and known mercs make a route dearer, by the
/// difficulty's stealth), not claimed by a teammate; it sneaks there crouched (silent: crouched steps play no sound)
/// or runs when no merc is about, uses the terminal (stand still, hold Use until the menu opens, release) and waits
/// while the terminal states hack.</item>
/// <item><b>Evade</b>: when a merc it sees faces it and it is lit, or it was hurt: run to the darkest nearby spot out
/// of the merc's line of sight, with a quick-launched smoke grenade at the feet when the merc is close.</item>
/// <item><b>Hide</b>: a merc in sight that does not face it while it stands in the dark: crouch, freeze and watch.</item>
/// <item><b>Shock</b>: a merc closing in, facing the spy at mid range, or guarding the target terminal: draw the
/// shocker (a tap of the fire-mode key), wait for the armed stance, aim, fire, holster.</item>
/// <item><b>Grab</b>: a merc alone, turned away and in reach (in the dark, guarding the target or in the way): creep
/// up behind him, press Use (the grab), then Use again (the neck break; Fire knocks out when there is no room).</item>
/// <item><b>Drop</b>: a merc standing under a drop of the spy's graph: walk to the edge and step off onto his head
/// (the drop attack knocks him down).</item>
/// </list>
/// Rolls (the roll key while running) dodge a merc that is shooting or watching, and speed up a run on a long straight
/// stretch with no merc about. A drawn shocker is holstered whenever no shock is under way.
/// Night vision goes on in the dark and off in the light, thermal when smoke is near.
/// </summary>
public sealed partial class SpyAi : AiBrain
{
    public const int GIdle = 0;
    public const int GHack = 1;
    public const int GEvade = 2;
    public const int GHide = 3;
    public const int GShock = 4;
    public const int GGrab = 5;
    public const int GDrop = 6;
    public const int GObjective = 7;

    private static readonly Name NAME_s_MenuInteraction = new("s_MenuInteraction");
    private static readonly Name NAME_s_PlayerWalkingWeapon_T_CrToSt = new("s_PlayerWalkingWeapon_T_CrToSt");
    private static readonly Name NAME_s_PlayerWalkingWeapon_T_StToCr = new("s_PlayerWalkingWeapon_T_StToCr");
    private static readonly Name NAME_s_PlayerWalkingMario_T_0HTo2H = new("s_PlayerWalkingMario_T_0HTo2H");
    private static readonly Name NAME_s_PlayerWalkingMario_T_2HToOH = new("s_PlayerWalkingMario_T_2HToOH");
    private static readonly Name NAME_s_GrabbingPlayer = new("s_GrabbingPlayer");

    private enum ShockPhase : byte
    {
        None,
        Draw,
        Aim,
        Check,
    }

    private enum GrabPhase : byte
    {
        Approach,
        Press,
        Hold,
    }

    private enum DropPhase : byte
    {
        Walk,
        Step,
        Fall,
    }

    private enum HackPhase : byte
    {
        Walk,
        Settle,
        PressUse,
        Asked,
        Hacking,
    }

    private SComputerObjectiveTrigger? _target;
    private HackPhase _hack;
    private float _hackAt;
    private int _asks;
    private int _useYaw;
    private readonly Dictionary<SComputerObjectiveTrigger, float> _givenUp = new(ReferenceEqualityComparer.Instance);
    private Pawn? _threat;
    private float _visionAt = -100f;
    private float _exposure;

    // Shock.
    private ShockPhase _shockPhase;
    private float _shockAt;
    private float _shockStart;
    private int _shockTries;
    private int _shots;
    private float _shockCooldownUntil;
    private SBasePawn? _shockTarget;
    private SBasePawn? _shockCandidate;
    private bool _shockUrgent;
    private float _shockRollAt = -100f;
    private bool _shockRollOk;
    private SBasePawn? _shockedPawn;
    private float _shockedAt = -100f;
    private float _exposedAt = -100f;
    private float _exposedLevel;
    private Pawn? _exposedBy;
    private float _holsterTapAt = -100f;

    // Grab and drop (melee). One decision for each opportunity: a merc met, until he is lost for a while.
    private readonly List<(Pawn Merc, bool Ok, float Since, float Seen)> _chances = new();
    private float? _nextChance;
    private float _grabNearest;
    private float _grabNearestAt;
    private SBasePawn? _grabTarget;
    private SBasePawn? _grabCandidate;
    private GrabPhase _grab;
    private float _grabAt;
    private int _grabPresses;
    private float _grabCooldownUntil;
    private SBasePawn? _dropTarget;
    private SBasePawn? _dropCandidate;
    private FVector _dropTop;
    private FVector _dropLand;
    private FVector _dropTopCand;
    private FVector _dropLandCand;
    private DropPhase _drop;
    private float _dropAt;
    private float _dropStart;
    private float _dropCooldownUntil;
    private float _dropSearchAt = -100f;
    private float _dropFound;
    private float _letGoAt = -100f;

    // Rolls.
    private float _rollAt = -100f;
    private float _rollLookAt = -100f;
    private int _rollTicks;

    private float _hideCooldownUntil;
    private int _failures;
    private float _lastFailAt = -10f;
    private FVector _wander;
    private float _wanderAt = -100f;
    private float _progressAt;
    private FVector _progressPosition;

    public SpyAi(AiController bot)
        : base(bot)
    {
        Follower.DeferLink = ExposedClimb;
        Follower.BreaksBoards = true;
    }

    public SpySecurity Security { get; } = new();

    protected override bool Spy => true;

    /// <summary>Terminals this spy saw taken while it hacked them.</summary>
    public int Hacked { get; private set; }

    /// <summary>Use requests sent (Use held until the menu opened).</summary>
    public int Requests { get; private set; }

    /// <summary>Smokes the gadget layer threw (SpyGadgets.cs plays the smoke now).</summary>
    public int SmokesThrown => Bot.Gadgets.Smokes;

    public int ShocksFired { get; private set; }

    /// <summary>The terminal the spy is going for, if any (SpyGadgets reads it).</summary>
    public SComputerObjectiveTrigger? Target => _target;
    internal bool ApproachingHack => Goal == GHack && _hack is HackPhase.Walk or HackPhase.Settle;
    internal bool HackUseSpot(SComputerObjectiveTrigger terminal, out FVector floor) => UseSpot(terminal, out floor, out _);

    /// <summary>At the terminal: settling, asking or hacking (no gadget then).</summary>
    public bool AtTerminal => Goal == GHack && _hack != HackPhase.Walk || Goal == GObjective && (_objectiveUseAt >= 0f || InOtherObjectiveState()) || AtErrand;

    /// <summary>In a melee move (a grab or a drop under way): no gadget then.</summary>
    public bool InMelee => (Goal == GGrab && _grabTarget is not null) || (Goal == GDrop && _dropTarget is not null) || InGrabStates();

    /// <summary>Shots that left the merc sticky-shocked.</summary>
    public int ShockHits { get; private set; }

    /// <summary>Use presses at a merc's back, grabs that held, and neck breaks asked for.</summary>
    public int GrabPresses { get; private set; }

    public int Grabs { get; private set; }

    public int NeckBreaks { get; private set; }

    /// <summary>Steps off a ledge onto a merc, and the drop attacks that landed.</summary>
    public int DropTries { get; private set; }

    public int DropAttacks { get; private set; }

    public int Rolls { get; private set; }

    public override string Status => string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"spy {GoalName(Goal)} {_hack} target {_target?.TriggerName ?? _otherObjective?.TriggerName ?? "-"} path {Follower.NextIndex}/{Follower.Path.Count} links {Follower.LinksDone}/{Follower.LinksFailed} hacked {Hacked} shock {ShockHits}/{ShocksFired} grab {NeckBreaks}/{Grabs}/{GrabPresses} drop {DropAttacks}/{DropTries} rolls {Rolls}");

    protected override string GoalText(int goal) => GoalName(goal);

    public static string GoalName(int goal) => goal switch
    {
        GHack => "hack",
        GEvade => "evade",
        GHide => "hide",
        GShock => "shock",
        GGrab => "grab",
        GDrop => "drop",
        GObjective => "objective",
        GErrand => "errand",
        GDivert => "divert",
        _ => "idle",
    };

    public override void Reset()
    {
        // The bot resets its brain at a death, again for the new pawn, and after every team goal. Only a death counts.
        SBasePawn? pawn = Bot.Pawn;
        if (_lifePawn is { } lived && (lived.Health <= 0 || lived.bDeleteMe || pawn is not null && !ReferenceEquals(pawn, lived)))
        {
            // He died on this one: the next life has a look at another first, when one is about as good.
            LastLifeTarget = Goal == GObjective ? _otherObjective : _target ?? (Actor?)_otherObjective;
            _lifePawn = null;
        }

        base.Reset();
        DropErrand();
        World.Teams[0].Release(Bot);
        Plays.GiveUp(Bot);
        _target = null;
        _leftTerminal = null;
        _awayUntil = _cloakUntil = _cloakCameraUntil = -100f;
        _sideGoal = null;
        _side = SideStage.Off;
        _doubleTried = null;
        _doubleSince = -1f;
        _chances.Clear();
        ForgetHideSpot();
        _huntedUntil = -100f;
        _hunter = null;
        _frag = null;
        _fromFrag = false;
        _blockedUntil = -100f;
        _straightTo = null;
        _flushedFrom = null;
        _exposedBy = null;
        _hack = HackPhase.Walk;
        _shockPhase = ShockPhase.None;
        _shockTarget = null;
        ForgetMateHelp();
        _grabTarget = null;
        _dropTarget = null;
        _rollTicks = 0;
        _attentionUntil = _nextAttention = -1f;
        _otherObjective = null;
        _objectiveUseAt = -1f;
    }

    // ---- choice ----------------------------------------------------------------------------------------------

    protected override int Choose(float now)
    {
        _lifePawn = Pawn;
        WeighMatch();
        bool hurt = now - Bot.HurtAt < 1.5f;
        if (Goal == GObjective && InOtherObjectiveState()) return GObjective;
        // A frag at his feet comes before everything else he could be doing with his hands free.
        _fromFrag = !InGrabStates() && RunsFromFrag(now);
        if (_fromFrag)
        {
            _huntedUntil = SvmMath.Max(_huntedUntil, now + (SpyAiK.HuntSeenSeconds * Difficulty.Stealth));
            return GEvade;
        }

        if (Goal == GHack && _hack == HackPhase.Hacking && _target is { } hacked)
        {
            if (GoOnHacking(hacked, now, hurt)) return GHack;
            _threat = _hackThreat;
            return GEvade;
        }

        // A shock, a grab or a drop under way is finished (each has its own time limit). A shock is broken off when he is
        // hit from beyond its sure range: a duel at a distance is lost.
        if (Goal == GShock && _shockPhase != ShockPhase.None && now - _shockStart < SpyAiK.ShockGiveUpSeconds && !ShotOutOfShock())
        {
            return GShock;
        }

        if (Goal == GGrab && _grabTarget is not null && _grab != GrabPhase.Approach || InGrabStates())
        {
            return GGrab;
        }

        if (Goal == GDrop && _dropTarget is not null && _drop != DropPhase.Walk)
        {
            return GDrop;
        }

        // The other spy is at an objective, or shot at: the merc in sight is held up with a shock, even in the middle of
        // creeping up on him.
        if (!hurt && ShockForMate(now)) return GShock;

        // So is the walk up to a grab or a drop: Grab and Drop end it when the merc turns, is lost or gets away. Only a
        // hit, or another merc with his eyes on the spy, breaks it off.
        if (!hurt && (Goal == GGrab && _grabTarget is not null && !CaughtByAnother(_grabTarget) ||
            Goal == GDrop && _dropTarget is not null && !CaughtByAnother(_dropTarget)))
        {
            return Goal;
        }

        float exposure = Exposure(now, out Pawn? threat, out float threatDistance, out bool threatFacing);
        _threat = threat;
        _exposure = exposure;
        NoteHunt(now, threat, threatDistance, threatFacing, exposure);
        FeelEyes(now);
        float myLight = World.LightOn(Pawn, threat is null ? AiSight.Eye(Pawn) + Pawn.Rotation.Vector() * 300f : AiSight.Eye(threat));
        AskForDiversion(now);
        HelpHuman(now);
        Span<AiOption> options = stackalloc AiOption[12];
        int n = 0;
        options[n++] = new AiOption(GIdle, 0.05f);
        bool hasTerminal = Pawn.CarriedFlag is null && (NextTerminal(now) is not null || _terminalPending);
        if (hasTerminal)
        {
            // The guard is out of action (shocked, blinded, down): the moment to hack. A hack by the other spy draws them off.
            bool window = now - _shockedAt < SpyAiK.StunHackWindow || _target is { } wanted && WindowAt(wanted, now);
            options[n++] = new AiOption(GHack, KeepsAway(now) ? 0.2f : 0.6f + (window ? 0.6f : MateHacks() ? 0.15f : 0f) + ObjectiveLean);
        }

        if (FindOtherObjective(now) is { } other)
            options[n++] = new AiOption(GObjective, (hasTerminal ? .65f : .8f) + (WindowAt(other, now) ? 0.5f : 0f) + ObjectiveLean);

        // Back from a hack left in time: out of sight until the merc has looked and gone, or shows his back.
        if (KeepsAway(now)) options[n++] = new AiOption(GEvade, 0.62f);
        else if (Plays.IsHelper(Bot, now)) options[n++] = new AiOption(GDivert, 1f);

        // A merc that faced the spy a moment ago is still a threat when the spy has turned its back to run: the
        // exposure is remembered for a few seconds while that merc is believed to have a line to the spy.
        if (exposure > 0.25f && threat is not null)
        {
            _exposedAt = now;
            _exposedLevel = exposure;
            _exposedBy = threat;
        }
        else if (exposure <= 0.25f && now - _exposedAt < SpyAiK.EvadeMemorySeconds && _exposedBy is { Health: > 0 } seenBy &&
            Bot.Memory.Find(seenBy) is { Confidence: > 0.4f } remembered && World.LineOpen(remembered.BelievedEye, AiSight.Eye(Pawn)))
        {
            exposure = _exposedLevel * 0.8f;
            _threat = seenBy;
            _exposure = exposure;
        }

        if (exposure > 0.25f || hurt)
        {
            options[n++] = new AiOption(GEvade, 0.4f + exposure + (hurt ? 0.8f - (0.4f * Traits.Lean(AiTrait.Composure)) : 0f) + (0.15f * Care));
        }
        else if ((HuntedAt(now) || !AtTerminal && MercComing(now)) && Pawn.CarriedFlag is null)
        {
            // Out of the merc's line is not away from him: he comes to look. A flag is carried on, at a run.
            options[n++] = new AiOption(GEvade, SpyAiK.HuntedEvade);
        }

        Resting = WantsRest(now) && Difficulty.Stealth > 0.3f;
        if (Resting) options[n++] = new AiOption(GEvade, SpyAiK.RestScore);

        // Melee: a grab from behind, or a drop onto a merc's head. Each opportunity is decided once.
        MeetChances(now);
        if (!hurt && Bot.Gadgets.Active == SpyGadgetAct.None)
        {
            float grab = GrabChoice(now, myLight);
            if (grab > 0f)
            {
                options[n++] = new AiOption(GGrab, grab);
            }

            float drop = DropChoice(now);
            if (drop > 0f)
            {
                options[n++] = new AiOption(GDrop, drop);
            }
        }

        // Freeze in the dark while a merc goes by, a few seconds at a time (then the plan goes on round it).
        if (threat is not null && !threatFacing && threatDistance < 1100f && myLight < 0.25f &&
            (Goal == GHide ? now - GoalSince < (5f + (3f * Care)) * Traits.Factor(AiTrait.Patience) : now > _hideCooldownUntil))
        {
            options[n++] = new AiOption(GHide, 0.75f - (0.5f * Rush));
        }

        // The shocker (it stuns, it does not kill): a merc closing in, one facing the spy at mid range, or one guarding
        // the terminal the spy wants.
        float shock = ShockChoice(now, exposure, hurt);
        // Under fire from beyond the shocker's sure range the spy breaks the line rather than stand still to draw.
        if (hurt && threatDistance > SpyAiK.ShockUnderFireRange)
        {
            shock = 0f;
        }

        if (shock > 0f)
        {
            options[n++] = new AiOption(GShock, shock);
        }

        if (ErrandOption(now, exposure) is > 0f and var errand) options[n++] = new AiOption(GErrand, errand);
        int pick = Pick(options[..n]);
        if (pick == GShock && Goal != GShock)
        {
            StartShock(now);
        }

        if (pick == GGrab && Goal != GGrab)
        {
            _grabTarget = _grabCandidate;
            _grab = GrabPhase.Approach;
            _grabNearest = float.MaxValue;
            _grabNearestAt = now;
            _grabAt = now;
            _grabPresses = 0;
        }

        if (pick == GDrop && Goal != GDrop)
        {
            _dropTarget = _dropCandidate;
            _dropTop = _dropTopCand;
            _dropLand = _dropLandCand;
            _drop = DropPhase.Walk;
            _dropStart = now;
            _dropAt = now;
        }

        return pick;
    }

    /// <summary>
    /// The shock's score, or 0. A merc in sight with an open line, not shocked already, and the spy with the gun and the
    /// energy for a shot (15): within 550 uu and facing the spy (closing in), within 350 (in its face), facing the spy
    /// at mid range while the spy is exposed, or guarding the target terminal. Looked at with the difficulty's gadget
    /// use once a second or so.
    /// </summary>
    private float ShockChoice(float now, float exposure, bool hurt)
    {
        _shockCandidate = null;
        if (!CanShock(now))
        {
            return 0f;
        }

        if (now - _shockRollAt > SpyAiK.ShockRollSeconds * Bot.Personality.Tempo)
        {
            _shockRollAt = now;
            _shockRollOk = Bot.Random.FRand() < (0.25f + Difficulty.GadgetUse * 0.75f) * Bot.Personality.Aggression;
        }

        if (!_shockRollOk)
        {
            return 0f;
        }

        FVector eye = AiSight.Eye(Pawn);
        float best = 0f;
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (!c.Visible || !c.Confirmed || c.Pawn is not SBasePawn m || !Shockable(m, now))
            {
                continue;
            }

            float d = (m.Location - Pawn.Location).Size();
            if (d > SpyAiK.ShockRange || !World.LineOpen(eye, AiSight.Eye(m)))
            {
                continue;
            }

            bool facing = Faces(m, Pawn.Location, 0.75f);
            float bonus = 0f;
            if (d < 550f && facing)
            {
                bonus = 0.6f + (hurt ? 0.5f : 0f);
            }
            else if (d < 350f)
            {
                bonus = 0.5f;
            }
            else if (facing && d < 1000f && exposure > 0.35f)
            {
                bonus = 0.3f + (hurt ? 0.3f : 0f);
            }

            if (_target is { } t && (m.Location - t.Location).Size() < 900f)
            {
                bonus = SvmMath.Max(bonus, facing ? 0.3f : 0.45f);
            }

            if (bonus > best)
            {
                best = bonus;
                _shockCandidate = m;
                _shockUrgent = facing && d < 700f;
            }
        }

        return _shockCandidate is null ? 0f : ((0.45f + Difficulty.GadgetUse * 0.5f + best) * Bot.Personality.Aggression) + HuntLean;
    }

    /// <summary>The spy has his gun, the energy for a shot and his hands free.</summary>
    private bool CanShock(float now) =>
        !ShockerOff && now >= _shockCooldownUntil && Bot.Gadgets.Active == SpyGadgetAct.None && Pawn.MyWeapon is SWeaponAttaque &&
        Pawn is SPawnAttaque { EnergyLevel: >= SpyAiK.ShotEnergy, Physics: EPhysics.PHYS_Walking, HandItem: null };

    /// <summary>A merc the shocker can stun: alive, on its feet, not shocked now nor by this spy in the last seconds.</summary>
    private bool Shockable(SBasePawn m, float now) =>
        m is SPAWNDEFENSE && m.Health > 0 && !m.bDeleteMe && !m.bStickyShocking && !m.bLyingOnGround && !m.bSleeping && !FallingDown(m) &&
        !(ReferenceEquals(m, _shockedPawn) && now - _shockedAt < SpyAiK.ReshockSeconds);

    /// <summary>A pawn going down (knocked out, gassed): its fall shows on screen.</summary>
    private static bool FallingDown(Pawn m) =>
        m.Controller is SPlayerController pc && pc.GetStateName().ToString().StartsWith("s_FallDown", StringComparison.Ordinal);

    /// <summary>True when <paramref name="m"/> faces <paramref name="point"/> (cosine above <paramref name="cos"/>).</summary>
    private static bool Faces(Pawn m, FVector point, float cos)
    {
        FVector to = point - m.Location;
        to.Z = 0f;
        float len = to.Size();
        if (len < 1f)
        {
            return true;
        }

        FVector view = m.Rotation.Vector();
        view.Z = 0f;
        float vl = view.Size();
        return vl > 0.01f && (to | view) / (len * vl) > cos;
    }

    /// <summary>
    /// The grab's score, or 0: a merc in sight on the spy's floor within 1400 uu, turned away from the spy, on his
    /// feet, alone (no other merc known within 1200 uu of him), not shocked in the last 5.5 s (the server refuses a
    /// grab within 5 s of a shock), and worth it: the spy in the dark, the merc guarding the target or in the way.
    /// </summary>
    private float GrabChoice(float now, float myLight)
    {
        _grabCandidate = null;
        if (now < _grabCooldownUntil || Pawn.Physics != EPhysics.PHYS_Walking || Pawn.HandItem is not null ||
            GameReplicationInfoGrabOff())
        {
            return 0f;
        }

        float bestScore = 0f;
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            // Seen now, or seen for sure a moment ago (the spy looked away on its walk).
            bool known = now - c.PoseTime < SpyAiK.GrabMemorySeconds && c.Confidence > 0.8f;
            if (!known || c.Pose is not { OnFeet: true } pose || c.Pawn is not SPAWNDEFENSE m ||
                (ReferenceEquals(m, _shockedPawn) && now - _shockedAt < SpyAiK.GrabAfterShockSeconds))
            {
                continue;
            }

            FVector to = Pawn.Location - pose.Position;
            float d = NavFollower.Horizontal(to);
            if (d > SpyAiK.GrabNoticeRange || MathF.Abs(Feet.Z - pose.Feet.Z) > 60f)
            {
                continue;
            }

            // Normal and better take a back within reach at once. Anything farther is the choice made for this merc.
            bool inReach = c.BodyVisible && to.SizeSquared() < Pc.fGrabDistance * Pc.fGrabDistance;
            if (!TakesChance(m) && !(inReach && Difficulty.MeleeUse >= SpyAiK.OpportunisticGrabSkill))
            {
                continue;
            }

            // Turned away: the spy in the rear half of his view, well behind him when close.
            // A blinded one may be walked round.
            bool blind = d < SpyAiK.BlindGrabRange && Bot.Gadgets.BlindFor(m, now) > SpyAiK.BlindGrabSeconds;
            if (!blind && d > 1f && (to | pose.Rotation.Vector()) / d > (d < 500f ? -0.3f : 0f) || !Alone(m, pose.Position, now))
            {
                continue;
            }

            bool guarding = _target is { } t && (pose.Position - t.Location).Size() < 900f;
            bool inTheWay = d < 500f;
            bool dark = myLight < 0.3f;
            if (!guarding && !inTheWay && !dark)
            {
                continue;
            }

            float score = 0.7f + Difficulty.MeleeUse * 0.5f - (0.3f * Care) + (blind ? 0.3f : 0f) + (guarding ? 0.3f : 0f) + (inTheWay ? 0.2f : 0f) - d / 4000f + HuntLean;
            if (inReach) score += 0.4f;
            if (score > bestScore)
            {
                bestScore = score;
                _grabCandidate = m;
            }
        }

        return bestScore;
    }

    private bool ShockerOff => Pc.HostRules is { ShockerDisabled: true };

    private bool GameReplicationInfoGrabOff() => Pc.GameReplicationInfo is { bAvlb_SPY_Grab: false };

    /// <summary>A merc walking on his feet (the grab and the drop want him there).</summary>
    private static bool OnFeet(SBasePawn m) =>
        m.Health > 0 && !m.bDeleteMe && !m.bStickyShocking && !m.bLyingOnGround && !m.bSleeping && !FallingDown(m) &&
        m.Physics == EPhysics.PHYS_Walking;

    /// <summary>No other merc the spy knows of within 1200 uu of <paramref name="m"/>.</summary>
    private bool Alone(Pawn m, FVector at, float now)
    {
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (!ReferenceEquals(c.Pawn, m) && c.Confidence > 0.35f && DisabledFor(c.Pawn, now) < 2f && (c.Position - at).Size() < 1200f)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The drop's score, or 0: a merc in sight standing below the spy (120 to 650 uu down, within 1000 uu across) on the
    /// landing of a drop edge of the spy's graph near the spy, not facing it, not wearing the shocker's sticky skin (a
    /// drop on him blasts the spy). Searched at most twice a second. What was found stands until the next search.
    /// </summary>
    private float DropChoice(float now)
    {
        if (now < _dropCooldownUntil || Pawn.Physics != EPhysics.PHYS_Walking)
        {
            _dropCandidate = null;
            return 0f;
        }

        if (now - _dropSearchAt < 0.5f && now >= _dropSearchAt)
        {
            return _dropCandidate is null ? 0f : _dropFound;
        }

        _dropCandidate = null;
        _dropSearchAt = now;
        FVector feet = Feet;
        float bestCost = float.MaxValue;
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (!c.Visible || !c.Confirmed || c.Pawn is not SPAWNDEFENSE m || !TakesChance(m) || !OnFeet(m) || m.bStickySkinned ||
                m.Velocity.Size() > 200f || Faces(m, Pawn.Location, 0.5f))
            {
                continue;
            }

            FVector mf = NavFollower.Feet(m);
            float below = feet.Z - mf.Z;
            if (below < SpyAiK.DropMinHeight || below > SpyAiK.DropMaxHeight || NavFollower.Horizontal(mf - feet) > 1000f)
            {
                continue;
            }

            if (FindDropOnto(mf, out FVector top, out FVector land, out float cost) && cost < bestCost)
            {
                bestCost = cost;
                _dropCandidate = m;
                _dropTopCand = top;
                _dropLandCand = land;
            }
        }

        return _dropCandidate is null ? 0f : _dropFound = 0.8f + Difficulty.MeleeUse * 0.5f - bestCost / 3000f - (0.3f * Care) + HuntLean;
    }

    /// <summary>What the host's traits add to going for the objectives, and to going for the mercs.</summary>
    internal float ObjectiveLean => 0.25f * Traits.Lean(AiTrait.Objective);

    internal float HuntLean => 0.25f * Traits.Lean(AiTrait.Hunting);

    /// <summary>Another merc than <paramref name="target"/> has the spy in his eyes.</summary>
    internal bool CaughtByAnother(Pawn target) =>
        Exposure(World.Now, out Pawn? threat, out _, out bool facing) > 0.35f && facing && !ReferenceEquals(threat, target);

    /// <summary>
    /// Decides for each merc met whether this spy goes for him, once: a merc lost for a while, or watched for long, is a
    /// new opportunity.
    /// </summary>
    private void MeetChances(float now)
    {
        // Rolled ahead: one draw at the first decision and one for each merc met.
        _nextChance ??= Bot.Random.FRand();
        for (int i = _chances.Count - 1; i >= 0; i--)
        {
            (Pawn _, bool _, float since, float seen) = _chances[i];
            if (now - seen > SpyAiK.ChanceLostSeconds || now - since > SpyAiK.ChanceSeconds || now < since) _chances.RemoveAt(i);
        }

        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (c.Pawn is not SPAWNDEFENSE || now - c.PoseTime > SpyAiK.GrabMemorySeconds) continue;
            int at = _chances.Count - 1;
            while (at >= 0 && !ReferenceEquals(_chances[at].Merc, c.Pawn)) at--;
            if (at < 0)
            {
                _chances.Add((c.Pawn, _nextChance < SpyAiK.ChanceUse * Difficulty.MeleeUse * Bot.Personality.Aggression * Traits.Factor(AiTrait.Hunting), now, now));
                _nextChance = Bot.Random.FRand();
            }
            else _chances[at] = _chances[at] with { Seen = now };
        }
    }

    private bool TakesChance(Pawn merc)
    {
        foreach ((Pawn pawn, bool ok, _, _) in _chances)
            if (ReferenceEquals(pawn, merc)) return ok;
        return false;
    }

    /// <summary>A drop edge near the spy whose landing is within 70 uu of <paramref name="mercFeet"/>.</summary>
    private bool FindDropOnto(FVector mercFeet, out FVector top, out FVector land, out float cost)
    {
        top = default;
        land = default;
        cost = float.MaxValue;
        NavGraph g = Follower.Graph;
        List<int> nodes = NodesAround(Pawn.Location, 1000f);
        for (int i = 0; i < nodes.Count; i++)
        {
            int n = nodes[i];
            foreach ((int to, NavEdgeKind kind, _, _) in g.EdgesOf(n))
            {
                if (kind != NavEdgeKind.Drop)
                {
                    continue;
                }

                FVector l = g.Node(to).Floor;
                if (NavFollower.Horizontal(l - mercFeet) > SpyAiK.DropLandingReach || MathF.Abs(l.Z - mercFeet.Z) > 40f)
                {
                    continue;
                }

                FVector f = g.Node(n).Floor;
                float c = (f - Pawn.Location).Size();
                if (c < cost)
                {
                    cost = c;
                    top = f;
                    land = l;
                }
            }
        }

        return cost < float.MaxValue;
    }

    /// <summary>
    /// How exposed the spy is: a merc it sees (confirmed) that faces it, by distance, with the light on the spy as
    /// that merc sees it. Every input is what the spy's own screen shows (the merc's body and torch).
    /// </summary>
    private float Exposure(float now, out Pawn? threat, out float distance, out bool facing)
    {
        threat = null;
        distance = float.MaxValue;
        facing = false;
        float best = 0f;
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            // A merc frozen by a shock (its sparks show), blinded or down cannot shoot. One without EMF hardly sees a suit that keeps still.
            if (!c.Visible || !c.Confirmed || c.Pawn is SBasePawn { bStickyShocking: true } || DisabledFor(c.Pawn, now) > 0.5f ||
                SuitHidesFrom(c.BelievedEye) && !WatchedInEmf())
            {
                continue;
            }

            FVector to = Pawn.Location - c.Pawn.Location;
            float d = to.Size();
            float cos = d > 1f ? (to | c.Pawn.Rotation.Vector()) / d : 1f;
            bool faces = cos > 0.75f;
            float light = World.LightOn(Pawn, AiSight.Eye(c.Pawn));
            float e = (faces ? 1f : 0.25f) * (light > 0.15f ? 1f : 0.35f) * SvmMath.Max(0f, 1f - d / 2500f);
            if (e > best || (e == best && d < distance))
            {
                best = e;
                threat = c.Pawn;
                distance = d;
                facing = faces;
            }
        }

        return best;
    }

    protected override void LeaveGoal(int from, int to, float now)
    {
        if (from == GHack) DropUnit();
        if (from == GHack && _hack is not HackPhase.Hacking)
        {
            _hack = HackPhase.Walk;
        }

        if (from == GErrand) LeaveErrand(now);
        if (to == GErrand) SetOutOnErrand(now);
        if (from == GObjective) _objectiveUseAt = -1f;
        if (to == GObjective)
        {
            _objectiveProgress = Pawn.Location;
            _objectiveProgressAt = now;
        }

        if (to == GEvade && from != GEvade) ForgetHideSpot();
        if (to == GDivert) BeginDivert();
        if (from == GDivert) Plays.GiveUp(Bot);

        // A drawn gun left by a shock is holstered by Act's holster check.
        if (from == GShock && _shockPhase != ShockPhase.None)
        {
            EndShock(now, SpyAiK.ShockAbortCooldown);
        }

        if (from == GGrab)
        {
            _grabTarget = null;
            _grabCooldownUntil = SvmMath.Max(_grabCooldownUntil, now + 3f);
        }

        if (from == GDrop)
        {
            _dropTarget = null;
            _dropCooldownUntil = SvmMath.Max(_dropCooldownUntil, now + 3f);
        }

        if (from == GHide)
        {
            _hideCooldownUntil = now + 8f;
        }

        // Chased off an objective (evading, or hit on the way): not straight back to the same one.
        if (from is GHack or GObjective && (from == GHack ? _target : (Actor?)_otherObjective) is { } left && (to == GEvade || now - Bot.HurtAt < 1.5f))
        {
            _flushedFrom = left;
            _flushedUntil = now + 30f;
        }

        // The claim goes with a change of objective, not with a detour: Hack and Objective claim theirs each tick.
        if (to is GHack or GObjective or GIdle)
        {
            World.Teams[0].Release(Bot);
        }

        Follower.Clear();
    }

    // ---- acting ----------------------------------------------------------------------------------------------

    protected override void Act(float now, ref AiPlan plan)
    {
        Security.Observe(Bot, now);
        Vision(now, ref plan);
        if (LetGoOntoMerc(now, ref plan))
        {
            return;
        }

        if (StandsInSuit(now, ref plan))
        {
            Cloak(now, ref plan);
            Holster(now, ref plan);
            AttendToContacts(now, ref plan);
            return;
        }

        switch (Goal)
        {
            case GObjective:
                OtherObjective(now, ref plan);
                break;
            case GHack:
                Hack(now, ref plan);
                break;
            case GEvade:
                Evade(now, ref plan);
                break;
            case GHide:
                Hide(ref plan);
                break;
            case GShock:
                Shock(now, ref plan);
                break;
            case GGrab:
                Grab(now, ref plan);
                break;
            case GDrop:
                Drop(now, ref plan);
                break;
            case GDivert:
                Divert(now, ref plan);
                break;
            case GErrand:
                RunErrand(now, ref plan, ShouldSneak(now));
                break;
            default:
                Wander(now, ref plan);
                break;
        }

        if (!InMelee && !AtTerminal && Goal != GShock)
        {
            // Nobody stops to shoot at a camera with a merc after him: an alarm is the smaller evil.
            if (Bot.Gadgets.Active != SpyGadgetAct.None)
            {
                if (!Fleeing(now)) Security.WaitForChaff(Bot, now, ref plan);
            }
            else if (Fleeing(now))
            {
                Security.Disengage();
                Security.ClearTheWay(Bot, now, ref plan);
            }
            else if (Security.Steer(Bot, now, ref plan)) return;
        }

        Cloak(now, ref plan);
        Roll(now, ref plan);
        Holster(now, ref plan);
        AttendToContacts(now, ref plan);
        WatchSurroundings(now, ref plan);
    }

    /// <summary>Running from a merc, just hit, or in no state to be seen again with a merc about.</summary>
    private bool Fleeing(float now) => Goal == GEvade || now - Bot.HurtAt < SpyAiK.FleeSeconds ||
        Pawn.Health <= SpyAiK.BadlyHurt && (_exposure > 0.1f || MercsAbout(now));

    /// <summary>
    /// A gun out with no shock under way (a goal changed mid-shock, a team goal took over, a roll with the fire-mode key)
    /// is holstered: one tick of the fire-mode key in the armed stance (a fresh press holsters, spy-shocker.md rule 5),
    /// then at least a second before the next try, so the key is seen released in between.
    /// </summary>
    private void Holster(float now, ref AiPlan plan)
    {
        // A gadget sequence (heartbeat sweep, aimed throw, cam) owns the fire-mode key and the drawn gun.
        if (Pawn.WeaponLoaded is not (1 or 2 or 7) || Pawn.bWeaponTransit || (Goal == GShock && _shockPhase != ShockPhase.None) ||
            Bot.Gadgets.Active != SpyGadgetAct.None || BreakingBoards ||
            // The key is lost while he stands up or crouches with the gun out.
            Pc.IsInState(NAME_s_PlayerWalkingWeapon_T_CrToSt) || Pc.IsInState(NAME_s_PlayerWalkingWeapon_T_StToCr) ||
            Pc.IsInState(NAME_s_PlayerWalkingMario_T_0HTo2H) || Pc.IsInState(NAME_s_PlayerWalkingMario_T_2HToOH) ||
            now - _holsterTapAt < SpyAiK.HolsterRetrySeconds)
        {
            return;
        }

        _holsterTapAt = now;
        plan.Keys.bFireMode = 1;
    }

    /// <summary>
    /// Hanging from a ledge right above a merc on his feet (not wearing sticky skin): let go onto his head (back on the
    /// stick, which OnLedge reads), when the melee roll allows it.
    /// </summary>
    private bool LetGoOntoMerc(float now, ref AiPlan plan)
    {
        if (Pawn.Physics != EPhysics.PHYS_Ledge)
        {
            return false;
        }

        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (c.Pawn is not SPAWNDEFENSE || !TakesChance(c.Pawn) || c.Pose is not { OnFeet: true, StickySkinned: false } pose || now - c.PoseTime > 1f)
            {
                continue;
            }

            float below = Pawn.Location.Z - pose.Position.Z;
            if (NavFollower.Horizontal(pose.Position - Pawn.Location) < SpyAiK.LetGoReach && below > 120f && below < SpyAiK.DropMaxHeight + 200f)
            {
                plan.Keys = default;
                plan.Keys.BT_Down = 1;
                plan.Yaw = null;
                if (now - _letGoAt > 2f)
                {
                    DropTries++;
                }

                _letGoAt = now;
                return true;
            }
        }

        return false;
    }

    /// <summary>Nothing to do (every terminal given up for now): walk to a nearby spot, so a stuck spy moves on.</summary>
    private void Wander(float now, ref AiPlan plan)
    {
        plan.Crouched = true;
        if (now - _wanderAt > 6f || (Feet - _wander).Size() < 40f)
        {
            // The sweep that says where it can walk is under way: picked next tick.
            if (ReachableAround(700f, SpyAiK.HideSpotCost) is not { } nodes)
            {
                return;
            }

            _wanderAt = now;
            if (nodes.Count == 0)
            {
                Follower.StartWiggle(now);
                return;
            }

            _wander = Follower.Graph.Node(nodes[Bot.Random.Rand(nodes.Count)]).Floor;
            Follower.Clear();
        }

        // Nothing chosen: he walks off the spot, not to the middle of the map.
        if (_wander.IsZero()) return;
        if (!MoveTo(_wander, now, ref plan, sneak: ShouldSneak(now)) && now - _lastFailAt > 1.2f)
        {
            _lastFailAt = now;
            Follower.StartWiggle(now);
        }
    }

    private bool ShouldSneak(float now, FVector? objective = null) =>
        _exposure <= 0.25f && now - Bot.HurtAt >= 2f && !HuntedAt(now) && World.LightAround(Feet) < EvasionK.LitLevel &&
        (MercsAbout(now) || Difficulty.Stealth >= 0.5f && Nerve < 0.6f && objective is { } goal &&
            (goal - Feet).SizeSquared() < SpyAiK.SneakApproach * SpyAiK.SneakApproach);

    private bool MercsAbout(float now)
    {
        FVector eye = AiSight.Eye(Pawn);
        // In a hurry only a near one makes him creep.
        float range = 1400f * (1f - (0.4f * Rush) + (0.2f * Care));
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (c.Confidence > 0.25f && DisabledFor(c.Pawn, now) <= 0f &&
                (c.Position - Pawn.Location).SizeSquared() < range * range && World.LineOpen(c.BelievedEye, eye))
            {
                return true;
            }
        }

        return false;
    }

    // A Merc's normal freeze is 3.5 seconds. The input timer truncates the absolute end to a whole second.
    internal float ConfirmedShockTimeLeft(Pawn enemy, float now) => ReferenceEquals(enemy, _shockedPawn)
        ? MathF.Max(0f, 2.5f - (now - _shockedAt)) : 0f;

    internal void NoteShock(SBasePawn enemy, float now)
    {
        _shockedPawn = enemy;
        _shockedAt = now;
        Plays.NoteDown(enemy, Bot, now, now + 2.5f);
    }

    private bool ExposedClimb(NavLink link, float now)
    {
        if (link.Kind is not (NavEdgeKind.LadderUp or NavEdgeKind.LadderDown)) return false;

        float clearIn = NavFollower.Horizontal(Pawn.Location - link.Start) / AiK.RunSpeed + link.Height / AiK.LadderSpeed + 1.5f;
        var body = new FVector(0f, 0f, AiK.StandingHeight);
        FVector entrance = link.Start + body;
        FVector exit = link.End + body;
        FVector middle = (entrance + exit) * 0.5f;
        foreach (AiContact contact in Bot.Memory.Contacts)
        {
            if (contact.Confidence < 0.4f || DisabledFor(contact.Pawn, now) > clearIn) continue;

            FVector eye = contact.BelievedEye;
            if (Threatens(eye, entrance) || Threatens(eye, middle) || Threatens(eye, exit))
                return true;
        }

        return false;

        bool Threatens(FVector eye, FVector at) => (eye - at).SizeSquared() < 1800f * 1800f && World.LineOpen(eye, at);
    }

    /// <summary><see cref="NextTerminal"/> gave no new terminal only because the sweep its choice reads is still under way.</summary>
    private bool _terminalPending;

    /// <summary>The last choice made found a terminal (true before the first).</summary>
    private bool _terminalFound = true;

    private SComputerObjectiveTrigger? NextTerminal(float now)
    {
        _terminalPending = false;
        if (World.Terminals.Count == 0) return null;
        // Asked for twice in a tick (what to do, then where to walk): the new choice holds for both.
        if (now == _rechosenAt && _rechosen is not null) return _rechosen;
        SComputerObjectiveTrigger? kept = null;
        if (_target is { bActive: true } current && !World.IsTaken(current) && !current.bLocked &&
            !(_givenUp.TryGetValue(current, out float gaveUp) && now - gaveUp < 25f))
        {
            // The terminal in hand is kept while nothing speaks against it. Chased off it, a merc believed beside
            // it or the mate hacking it: the choice is made again (every 2 s at most), and may come out the same.
            bool contested = (ReferenceEquals(current, _flushedFrom) && now < _flushedUntil) ||
                (current.bTriggering && _hack == HackPhase.Walk) || MercBelievedAt(current.Location, 700f) ||
                // A person of the team goes for it, and this spy is not there yet.
                World.IsHumanTarget(current, 0) && (current.Location - Pawn.Location).SizeSquared() > 600f * 600f;
            if (!contested || now < _retargetAt)
            {
                return current;
            }

            kept = current;
        }

        // The choice reads the sweep of the whole graph. While that is under way the terminal in hand stays, or
        // the spy waits for the choice (TerminalPending keeps it at the hack goal meanwhile).
        if (WholeGraphCosts() is not { } reachable)
        {
            // Pending only where the last choice found one: with none to be had the spy does not go back and
            // forth between waiting for a terminal and having nothing to do.
            _terminalPending = _terminalFound;
            return kept;
        }

        if (kept is not null)
        {
            _retargetAt = now + 2f;
        }

        SComputerObjectiveTrigger? best = null;
        float bestScore = float.MaxValue;
        foreach (SComputerObjectiveTrigger t in World.Terminals)
        {
            if (!t.bActive || World.IsTaken(t) || t.bLocked || t.bTriggering && !(ReferenceEquals(t, _target) && _hack != HackPhase.Walk) ||
                (_givenUp.TryGetValue(t, out float at) && now - at < 25f))
            {
                continue;
            }

            if (!UseSpot(t, out FVector useFloor, out _)) continue;
            int node = Follower.Graph.NearestNode(useFloor);
            if (node < 0 || !float.IsFinite(reachable[node])) continue;
            // Prefer reachable routes, including ladders, over a short straight line through a wall.
            float score = reachable[node] * Appeal(t);
            score += DangerAbout(t.Location, now) - ProgressWorth(t);

            if (World.Teams[0].IsClaimedByOther(t, Bot))
            {
                score += 4000f * (0.3f + Difficulty.Teamwork);
            }

            // The terminal it was just chased off: a merc who flushed the spy is likely still there.
            // The more of it is done, the sooner it is worth another try.
            if (ReferenceEquals(t, _flushedFrom) && now < _flushedUntil)
            {
                score += SpyAiK.FlushedCost * (1f - HackDone(t));
            }

            // The one in hand needs a clearly better rival, so the route is not swapped for a few units.
            if (ReferenceEquals(t, _target))
            {
                score -= 400f;
            }

            if (score < bestScore)
            {
                bestScore = score;
                best = t;
            }
        }

        _terminalFound = best is not null;
        if (kept is not null)
        {
            _rechosen = best;
            _rechosenAt = now;
        }

        return best;
    }

    /// <summary>How much farther than it is an objective seems to this spy in this life: 1 to 1.8, and the one of his last life 0.4 more.</summary>
    private float Appeal(Actor objective) => 1f + (SpyAiK.ObjectiveTaste * Bot.Taste.Of(((int)objective.Location.X * 31) ^ (int)objective.Location.Y)) +
        (ReferenceEquals(objective, LastLifeTarget) ? SpyAiK.LastLifeTargetCost : 0f);

    /// <summary>The objective the spy is after (diagnostics).</summary>
    public Actor? Objective => _target ?? (Actor?)_otherObjective;

    /// <summary>What the spy is on his way to now: a terminal, a flag, a place to put something. Null on any other errand.</summary>
    internal Actor? Wanted => Goal switch { GHack => _target, GObjective => _otherObjective, _ => null };

    /// <summary>What the spy was after when he last died.</summary>
    internal Actor? LastLifeTarget { get; private set; }

    /// <summary>The pawn of this life, once he has decided something.</summary>
    private SBasePawn? _lifePawn;

    private Actor? _flushedFrom;
    private float _flushedUntil = -100f;
    private float _retargetAt = -100f;
    private SComputerObjectiveTrigger? _rechosen;
    private float _rechosenAt = -100f;

    /// <summary>A merc the spy believes (confidence over 0.5) within <paramref name="range"/> of <paramref name="at"/>.</summary>
    private bool MercBelievedAt(FVector at, float range)
    {
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (c.Confidence > 0.5f && (c.Position - at).SizeSquared() < range * range)
            {
                return true;
            }
        }

        return false;
    }

    private void Hack(float now, ref AiPlan plan)
    {
        // An alarm has locked the terminal before the hack began: there is nothing to stand in front of it for.
        if (_hack is not (HackPhase.Walk or HackPhase.Hacking) && _target is { } locked && (locked.bLocked || !locked.bActive))
        {
            EnterHack(HackPhase.Walk, now);
            Follower.Clear();
        }

        switch (_hack)
        {
            case HackPhase.Walk:
            {
                DropUnit();
                SComputerObjectiveTrigger? t = NextTerminal(now);
                if (t is null)
                {
                    plan.Crouched = true;
                    return;
                }

                if (!ReferenceEquals(t, _target))
                {
                    _target = t;
                    _asks = 0;
                    _failures = 0;
                    _progressAt = now;
                    _progressPosition = Pawn.Location;
                    Follower.Clear();
                }

                // Claimed for as long as it is walked to (a detour to evade or shock does not drop it), so the
                // mate takes another terminal.
                World.Teams[0].Claim(t, Bot);

                // Standing still on purpose is not being stuck: a gadget in use, a door waited for, a freeze in the dark.
                if (Bot.Gadgets.Active != SpyGadgetAct.None || OpeningWay || Bot.Evasion.Last == SpyEvasionAct.Freeze)
                {
                    _progressAt = now;
                }

                if (!UseSpot(t, out FVector floor, out _useYaw))
                {
                    GiveUp(now);
                    return;
                }

                if (HoldForDiversion(t, now, ref plan)) return;
                if (RemotePlace(t, now))
                {
                    Follower.Clear();
                    EnterHack(HackPhase.Settle, now);
                    _useYaw = (t.Location - Pawn.Location).Rotation().Yaw & 0xFFFF;
                    AimUnit(ref plan);
                    return;
                }

                bool sneak = ShouldSneak(now, floor);
                SideRoute(floor, hurry: false, now);
                if (!MoveTo(floor, now, ref plan, sneak, Caution, WayCost(Caution, floor)))
                {
                    // No way from here: wiggle free a couple of times before the terminal is given up.
                    if (Follower.Failed && now - _lastFailAt > 1.2f)
                    {
                        _lastFailAt = now;
                        if (++_failures >= 3)
                        {
                            _failures = 0;
                            GiveUp(now);
                        }
                        else
                        {
                            Follower.StartWiggle(now);
                        }
                    }

                    return;
                }

                if ((Pawn.Location - _progressPosition).SizeSquared() > 120f * 120f)
                {
                    _progressPosition = Pawn.Location;
                    _progressAt = now;
                    _failures = 0;
                }
                else if (now - _progressAt > 12f && Follower.ActiveLink < 0)
                {
                    GiveUp(now);
                    return;
                }

                if (Follower.Arrived)
                {
                    EnterHack(HackPhase.Settle, now);
                    plan.Yaw = _useYaw;
                }

                return;
            }

            case HackPhase.Settle:
                plan.Yaw = _useYaw;
                plan.Crouched = null;
                if (_target is not null && Objectives.RemoteHacking.On(Pc)) _useYaw = (_target.Location - Pawn.Location).Rotation().Yaw & 0xFFFF;
                AimUnit(ref plan);
                if (_target is { } coverTarget && now - _hackAt < 4.5f && now - Bot.HurtAt > 1.5f &&
                    World.Teams[0].AwaitSmoke(coverTarget, Bot, now)) return;
                if (HoldForDouble(now, ref plan))
                {
                    _hackAt = now;
                    return;
                }

                // The gun out (the holster check puts it away): the Use key would not reach the terminal.
                if (now - _hackAt < 0.4f || Pawn.WeaponLoaded != 0 || !Pawn.Velocity.IsZero() || NavFollower.YawError(Pc.Rotation.Yaw & 0xFFFF, _useYaw) > 600)
                {
                    if (now - _hackAt > 3f)
                    {
                        EnterHack(HackPhase.Walk, now);
                        Follower.Clear();
                    }

                    return;
                }

                _asks++;
                Requests++;
                EnterHack(HackPhase.PressUse, now);
                plan.Keys.bUsing = 1;
                return;

            case HackPhase.PressUse:
                plan.Yaw = _useYaw;
                AimUnit(ref plan);
                if (HackingRemotely)
                {
                    // The unit is up. The key is let go.
                    EnterHack(HackPhase.Asked, now);
                    return;
                }

                if (Pc.IsInState(NAME_s_MenuInteraction) || now - _hackAt > 1f)
                {
                    EnterHack(HackPhase.Asked, now);
                    return;
                }

                plan.Keys.bUsing = 1;
                return;

            case HackPhase.Asked:
                plan.Yaw = _useYaw;
                AimUnit(ref plan);
                if (_target is null || World.IsTaken(_target))
                {
                    EnterHack(HackPhase.Walk, now);
                    return;
                }

                if (_target.bTriggering || InTerminalStates())
                {
                    // How well he judges the time he has: a weak player is off by half.
                    _hackJudgement = 1f + ((1f - Difficulty.Stealth) * Bot.Random.RandRange(-0.6f, 0.6f));
                    EnterHack(HackPhase.Hacking, now);
                }
                else if (now - _hackAt > 3f)
                {
                    if (_asks >= 3)
                    {
                        GiveUp(now);
                    }
                    else
                    {
                        // Back to the spot (the menu or a bump may have moved the spy) and ask again.
                        EnterHack(HackPhase.Walk, now);
                        Follower.Clear();
                    }
                }

                return;

            case HackPhase.Hacking:
                // The terminal states own the pawn while they walk it to the spot and hack: no input.
                plan.Yaw = null;
                plan.Crouched = null;
                AimUnit(ref plan);
                if (_target is null)
                {
                    EnterHack(HackPhase.Walk, now);
                    return;
                }

                if (_target.bTriggering) Plays.DrawByHack(Bot);
                if (World.IsTaken(_target))
                {
                    Hacked++;
                    World.Teams[0].Release(Bot);
                    _target = null;
                    EnterHack(HackPhase.Walk, now);
                    return;
                }

                if (!_target.bTriggering && !InTerminalStates() && now - _hackAt > 1f)
                {
                    EnterHack(HackPhase.Walk, now);
                    Follower.Clear();
                }

                // The walk to the use spot that never arrives (a terminal collider that keeps the pawn short of the
                // spot, docs/AI.md): the terminal is left for later.
                if (Pc.IsInState(NAME_s_Computer_GoTo) && now - _hackAt > 8f)
                {
                    GiveUp(now);
                }

                return;
        }
    }

    private static readonly Name NAME_s_Computer_GoTo = new("s_Computer_GoTo");

    private void EnterHack(HackPhase phase, float now)
    {
        _hack = phase;
        _hackAt = now;
    }

    private void GiveUp(float now)
    {
        if (_target is not null)
        {
            NoteFailure(Follower.Failed ? "no way" : _hack == HackPhase.Walk ? "stuck" : "no answer");
            _givenUp[_target] = now;
        }

        World.Teams[0].Release(Bot);
        _target = null;
        Follower.Clear();
        EnterHack(HackPhase.Walk, now);
    }

    private bool InTerminalStates() => HackingRemotely || Pc.GetStateName().ToString().StartsWith("s_Computer", StringComparison.Ordinal);

    private void Hide(ref AiPlan plan)
    {
        plan.Crouched = true;
        if (_threat is not null && Bot.Memory.Find(_threat) is { } contact)
        {
            LookAt(contact.Position, ref plan);
            plan.Tolerance = 65536;
        }
    }

    private void StartShock(float now)
    {
        _shockTarget = _shockCandidate;
        _shockPhase = ShockPhase.Draw;
        _shockStart = now;
        _shockAt = now;
        _shockTries = 0;
        _shots = 0;

        // A merc closing in: the quick draw (a tap), not the evasion's silent long press.
        if (_shockUrgent)
        {
            Bot.Evasion.QuickDrawUntil = now + SpyAiK.DrawWaitSeconds;
        }
    }

    private void EndShock(float now, float cooldown)
    {
        _shockPhase = ShockPhase.None;
        _shockTarget = null;
        _shockCooldownUntil = now + cooldown;
    }

    /// <summary>Drawn, armed and out of the draw: a Fire press reaches the pistol (spy-shocker.md rules 7 and 8).</summary>
    private bool ReadyToFire() =>
        Pawn.WeaponLoaded == 2 && !Pawn.bWeaponTransit && !Pc.IsInState(NAME_s_PlayerWalkingMario_T_0HTo2H) &&
        !Pc.IsInState(NAME_s_PlayerWalkingMario_T_2HToOH);

    /// <summary>
    /// The shock, through the keys: a tap of the fire-mode key draws (released inside 0.5 s: with the laser; the
    /// evasion may hold it past 0.5 s for the silent draw); Fire only once the armed stance is reached (the draw
    /// transition ignores Fire and the pistol refuses a shot in transit); one more shot on a miss; the holster check
    /// puts the gun away after.
    /// </summary>
    private void Shock(float now, ref AiPlan plan)
    {
        SBasePawn? target = _shockTarget;
        if (_shockPhase == ShockPhase.None)
        {
            // Done: keep still a moment while the holster check puts the gun away.
            plan.Crouched = null;
            return;
        }

        AiContact? contact = target is not null ? Bot.Memory.Find(target) : null;
        if (target is null || contact?.Pose is not { Alive: true } || now - _shockStart > SpyAiK.ShockGiveUpSeconds)
        {
            EndShock(now, SpyAiK.ShockAbortCooldown);
            return;
        }

        plan.Crouched = null;
        FVector aimPoint = contact.Position + new FVector(0f, 0f, SpyAiK.AimChestUp);
        LookAt(aimPoint, ref plan);
        plan.Tolerance = 65536;
        switch (_shockPhase)
        {
            case ShockPhase.Draw:
                if (ReadyToFire())
                {
                    _shockPhase = ShockPhase.Aim;
                    _shockAt = now;
                    return;
                }

                if (Pawn.WeaponLoaded != 0 || Pc.IsInState(NAME_s_PlayerWalkingMario_T_0HTo2H))
                {
                    // Drawing.
                    return;
                }

                if (now - _shockAt < SpyAiK.TapSeconds)
                {
                    plan.Keys.bFireMode = 1;
                    return;
                }

                if (now - _shockAt > SpyAiK.DrawWaitSeconds)
                {
                    // No draw (another state took the press): once more, then give up.
                    if (++_shockTries >= 2)
                    {
                        EndShock(now, SpyAiK.ShockAbortCooldown);
                        return;
                    }

                    _shockAt = now;
                }

                return;

            case ShockPhase.Aim:
                if (!contact.BodyVisible)
                {
                    EndShock(now, SpyAiK.ShockAbortCooldown);
                    return;
                }

                if (!ReadyToFire())
                {
                    if (Pawn.WeaponLoaded == 0)
                    {
                        _shockPhase = ShockPhase.Draw;
                        _shockAt = now;
                    }

                    return;
                }

                if (now - _shockAt < SvmMath.Min(Bot.ReactionTime, SpyAiK.MaxAimSettle))
                {
                    return;
                }

                // Seen through glass or a grate the shot would only hit the cover: the shock is called off.
                if (BodyShotBlocked(contact, aimPoint))
                {
                    EndShock(now, SpyAiK.ShockAbortCooldown);
                    return;
                }

                if (AimErrorTo(aimPoint) < 2f + Difficulty.AimSettledDegrees || now - _shockAt > SpyAiK.MaxAimSeconds)
                {
                    plan.Keys.Press(AiCommand.Fire);
                    plan.Keys.bFire = 1;
                    ShocksFired++;
                    _shots++;
                    _shockPhase = ShockPhase.Check;
                    _shockAt = now;
                }

                return;

            default:
                if (contact.BodyVisible && target.bStickyShocking)
                {
                    ShockHits++;
                    NoteShock(target, now);
                    EndShock(now, SpyAiK.ShockCooldown);
                    Bot.Gadgets.StartCombo(target, now);
                    return;
                }

                if (now - _shockAt > SpyAiK.HitWaitSeconds)
                {
                    if (_shots < 2 && Pawn is SPawnAttaque { EnergyLevel: >= SpyAiK.ShotEnergy })
                    {
                        _shockPhase = ShockPhase.Aim;
                        _shockAt = now - SpyAiK.MaxAimSettle;
                    }
                    else
                    {
                        EndShock(now, SpyAiK.ShockMissCooldown);
                    }
                }

                return;
        }
    }

    // ---- grab ------------------------------------------------------------------------------------------------

    /// <summary>
    /// The grab (spy-grab.md rules 1 to 4 and 13): creep to a spot behind the merc on the side the grab test favours
    /// (his yaw + iGrabAreaShift), walk the last steps straight at him so the spy faces him, press Use when the controller's own
    /// test passes (within 160 uu, he in front within 41 degrees, his shifted facing within 60 degrees of the spy's);
    /// held, release Use and press it again (the neck break); after a few presses with no room for it, Fire (the
    /// knock-out). The 15 s hold chokes him anyway.
    /// </summary>
    private void Grab(float now, ref AiPlan plan)
    {
        SBasePawn? m = _grabTarget;
        if (_grab == GrabPhase.Hold || InGrabStates())
        {
            GrabHold(now, ref plan);
            return;
        }

        AiContact? contact = m is not null ? Bot.Memory.Find(m) : null;
        if (m is null || contact?.Pose is not { OnFeet: true } pose || now - contact.PoseTime > SpyAiK.GrabMemorySeconds ||
            now - _grabNearestAt > SpyAiK.GrabStallSeconds)
        {
            EndGrab(now, SpyAiK.GrabFailCooldown);
            return;
        }

        FVector toSpy = Pawn.Location - pose.Position;
        float d = NavFollower.Horizontal(toSpy);

        // A patient walk is not given up while it gains on him.
        if (d < _grabNearest - 25f)
        {
            _grabNearest = d;
            _grabNearestAt = now;
        }

        // He turned round, or got away: no grab (the shocker or the evasion takes over).
        if (d > 1f && d < 800f && (toSpy | pose.Rotation.Vector()) / d > 0.3f && Bot.Gadgets.BlindFor(m, now) <= 0f || d > SpyAiK.GrabNoticeRange * 1.2f)
        {
            EndGrab(now, SpyAiK.GrabFailCooldown);
            return;
        }

        if (_grab == GrabPhase.Press)
        {
            plan.Crouched = null;
            plan.Yaw = NavFollower.YawTo(Pawn.Location, pose.Position);
            plan.Tolerance = 65536;
            if (now - _grabAt < SpyAiK.UsePressSeconds)
            {
                plan.Keys.bUsing = 1;
                return;
            }

            if (now - _grabAt > SpyAiK.GrabAnswerSeconds)
            {
                _grab = GrabPhase.Approach;
            }

            return;
        }

        FVector shifted = new FRotator(0, (pose.Rotation.Yaw + SpyAiK.GrabAreaShift) & 0xFFFF, 0).Vector();
        shifted.Z = 0f;
        FVector toMerc = pose.Position - Pawn.Location;
        toMerc.Z = 0f;
        bool lined = d > 1f && (shifted | toMerc) / d > SpyAiK.GrabLineCos;
        if (d > SpyAiK.GrabFinalReach || !lined)
        {
            FVector behind = pose.Position - shifted.SafeNormal() * SpyAiK.GrabBehind;
            FVector floor = new(behind.X, behind.Y, pose.Feet.Z);
            if (!MoveTo(floor, now, ref plan, sneak: true, Difficulty.Stealth, WayCost(Difficulty.Stealth * 0.5f)) && Follower.Failed)
            {
                EndGrab(now, SpyAiK.GrabFailCooldown);
            }

            return;
        }

        // The last steps: straight at him, standing at the walk (silent: walking steps play no sound), so the pawn
        // turns to face him. Standing, as the grab from a crouch first has to stand the spy up.
        plan.Crouched = false;
        int yaw = NavFollower.YawTo(Pawn.Location, pose.Position);
        plan.Yaw = yaw;
        plan.Tolerance = 3000;
        plan.Keys = default;
        // The holstered spy's body follows movement, not his free-look camera. Turn even if already close enough.
        bool bodyTurning = NavFollower.YawError(Pawn.Rotation.Yaw & 0xffff, yaw) > plan.Tolerance;
        plan.Keys.BT_Up = (byte)(d > SpyAiK.GrabStopDistance || bodyTurning ? 1 : 0);
        plan.Keys.FastSpeed = false;
        if (!Pawn.bIsCrouched && contact.BodyVisible && Pc.CanGrabPawn(m) &&
            (_grabPresses == 0 || now - _grabAt > SpyAiK.GrabAnswerSeconds))
        {
            _grab = GrabPhase.Press;
            _grabAt = now;
            _grabPresses++;
            GrabPresses++;
            plan.Keys.bUsing = 1;
            if (_grabPresses > 3)
            {
                EndGrab(now, SpyAiK.GrabFailCooldown);
            }
        }
    }

    private void GrabHold(float now, ref AiPlan plan)
    {
        plan.Crouched = null;
        plan.Yaw = null;
        if (_grab != GrabPhase.Hold)
        {
            _grab = GrabPhase.Hold;
            _grabAt = now;
            _grabPresses = 0;
            Grabs++;
        }

        if (!InGrabStates())
        {
            EndGrab(now, SpyAiK.GrabDoneCooldown);
            return;
        }

        if (!Pc.IsInState(NAME_s_GrabbingPlayer))
        {
            // Getting into the hold (or letting go): Use released so the next press is a fresh one.
            _grabAt = now;
            return;
        }

        float since = now - _grabAt;
        if (since < SpyAiK.GrabHoldWait)
        {
            return;
        }

        if (since < SpyAiK.GrabHoldWait + SpyAiK.UsePressSeconds)
        {
            if (_grabPresses < SpyAiK.NeckBreakPresses)
            {
                plan.Keys.bUsing = 1;
            }
            else if (since - SpyAiK.GrabHoldWait < Sim.DeltaTime * 1.5f)
            {
                // No room to drop him for the neck break: knock him out (Fire).
                plan.Keys.Press(AiCommand.Fire);
            }

            return;
        }

        _grabPresses++;
        if (_grabPresses <= SpyAiK.NeckBreakPresses)
        {
            NeckBreaks++;
        }

        _grabAt = now;
    }

    private void EndGrab(float now, float cooldown)
    {
        _grabTarget = null;
        _grab = GrabPhase.Approach;
        _grabCooldownUntil = now + cooldown;
        Follower.Clear();
    }

    /// <summary>The spy's grab states, from the request to the release.</summary>
    private bool InGrabStates()
    {
        string s = Pc.GetStateName().ToString();
        return s.StartsWith("s_Grabbing", StringComparison.Ordinal) || s.StartsWith("s_Grab_", StringComparison.Ordinal) ||
            s.StartsWith("s_ReleaseGrabbedPlayer", StringComparison.Ordinal);
    }

    // ---- drop attack -----------------------------------------------------------------------------------------

    private static readonly Name NAME_s_DropAttack_Landing = new("s_DropAttack_Landing");

    /// <summary>
    /// The drop attack (drop-attack.md rules 1 and 3): walk to the top of the drop edge whose landing is under the
    /// merc, stand, walk off toward him (not run, as the follower's drops), steer at him while falling; landing on
    /// him knocks him down.
    /// </summary>
    private void Drop(float now, ref AiPlan plan)
    {
        SBasePawn? m = _dropTarget;
        AiContact? contact = m is not null ? Bot.Memory.Find(m) : null;
        if (m is null || contact?.Pose is not { Alive: true } pose || now - _dropStart > SpyAiK.DropGiveUpSeconds)
        {
            EndDrop(now);
            return;
        }

        if (Pc.IsInState(NAME_s_DropAttack_Landing))
        {
            DropAttacks++;
            EndDrop(now);
            return;
        }

        switch (_drop)
        {
            case DropPhase.Walk:
                // He walked off the landing, or would blast the spy: no drop.
                if (!pose.OnFeet || pose.StickySkinned || now - contact.PoseTime > 1f ||
                    NavFollower.Horizontal(pose.Feet - _dropLand) > SpyAiK.DropLandingReach + 40f)
                {
                    EndDrop(now);
                    return;
                }

                if (NavFollower.Horizontal(Feet - _dropTop) < 28f && MathF.Abs(Feet.Z - _dropTop.Z) < 40f)
                {
                    _drop = DropPhase.Step;
                    _dropAt = now;
                    DropTries++;
                    return;
                }

                if (!MoveTo(_dropTop, now, ref plan, sneak: true, Difficulty.Stealth) && Follower.Failed)
                {
                    EndDrop(now);
                }

                return;

            case DropPhase.Step:
                // Standing (a slow crouched walk off an edge catches the ledge), walking at him.
                plan.Crouched = false;
                plan.Yaw = NavFollower.YawTo(Pawn.Location, contact.Position);
                plan.Tolerance = 2500;
                plan.Keys = default;
                plan.Keys.BT_Up = (byte)(Pawn.bIsCrouched ? 0 : 1);
                plan.Keys.FastSpeed = false;
                if (Pawn.Physics == EPhysics.PHYS_Falling)
                {
                    _drop = DropPhase.Fall;
                    _dropAt = now;
                }
                else if (now - _dropAt > SpyAiK.DropStepSeconds)
                {
                    EndDrop(now);
                }

                return;

            default:
                plan.Crouched = null;
                if (Pawn.Physics == EPhysics.PHYS_Ledge)
                {
                    // Caught the edge: let go.
                    plan.Keys = default;
                    plan.Keys.BT_Down = 1;
                    return;
                }

                if (Pawn.Physics != EPhysics.PHYS_Falling)
                {
                    if (now - _dropAt > 0.3f)
                    {
                        EndDrop(now);
                    }

                    return;
                }

                // Air steering toward his head.
                plan.Yaw = NavFollower.YawTo(Pawn.Location, contact.Position);
                plan.Tolerance = 4000;
                plan.Keys = default;
                plan.Keys.BT_Up = (byte)(NavFollower.Horizontal(contact.Position - Pawn.Location) > 25f ? 1 : 0);
                return;
        }
    }

    private void EndDrop(float now)
    {
        _dropTarget = null;
        _drop = DropPhase.Walk;
        _dropCooldownUntil = now + SpyAiK.DropCooldown;
        Follower.Clear();
    }

    // ---- roll ------------------------------------------------------------------------------------------------

    /// <summary>
    /// The roll key (roll.md: walking, unarmed, moving at 65 uu/s or more, 0.5 s between rolls; a standing run gives
    /// the dive at about 600 uu/s for a second, which the keys do not steer): evading, or running for a terminal
    /// while a merc sees the spy or it was just hurt, a roll is a dodge; running with no merc about, a faster stretch.
    /// Only along a straight, open stretch of the route at least as long as the roll, with the view and the body on it.
    /// </summary>
    private void Roll(float now, ref AiPlan plan)
    {
        if (_rollTicks > 0)
        {
            _rollTicks--;
            plan.Keys.bRoll = 1;
            return;
        }

        if (AtTerminal || Goal is not (GEvade or GHack or GObjective or GIdle) || plan.Crouched == true || !plan.Keys.FastSpeed)
            return;

        bool urgent = Goal == GEvade || _exposure > 0.35f || now - Bot.HurtAt < 3f;
        if (!urgent && MercsAbout(now)) return;

        if (now - _rollAt < (urgent ? SpyAiK.RollDodgeCooldown : SpyAiK.RollRunCooldown) || now - _rollLookAt < 0.5f ||
            Pawn.Physics != EPhysics.PHYS_Walking || Pawn.WeaponLoaded != 0 || (Pawn.bIsCrouched && !urgent) ||
            Bot.Gadgets.Active != SpyGadgetAct.None ||
            plan.Keys.BT_Up == 0 || (plan.Keys.BT_Down | plan.Keys.BT_Left | plan.Keys.BT_Right) != 0 || plan.MoveYaw is not null ||
            plan.Yaw is not int yaw || NavFollower.Horizontal(Pawn.Velocity) < (urgent ? 85f : 160f) ||
            NavFollower.YawError(Pc.Rotation.Yaw & 0xFFFF, yaw) > 1200 || NavFollower.YawError(Pawn.Rotation.Yaw & 0xFFFF, yaw) > 1800)
        {
            return;
        }

        _rollLookAt = now;
        if (!World.FloorAlong(Feet, Pawn.Rotation.Yaw, SpyAiK.RollFloor) || !World.FloorAlong(Feet, yaw, SpyAiK.RollFloor)) return;
        if (StraightAhead() < (urgent ? SpyAiK.RollDodgeClear : SpyAiK.RollRunClear) ||
            Bot.Random.FRand() > (urgent ? 0.65f + 0.35f * Difficulty.Stealth : 0.4f + 0.35f * Difficulty.Stealth))
        {
            return;
        }

        _rollAt = now;
        _rollTicks = 2;
        plan.Keys.bRoll = 1;
        Rolls++;
    }

    /// <summary>
    /// The length of the route ahead that is one straight walk on one level (within about 11 degrees of the
    /// direction to the next waypoint, no drops, crawls or links), with a clear line along it.
    /// </summary>
    private float StraightAhead()
    {
        IReadOnlyList<NavStep> path = Follower.Path;
        int i = Follower.NextIndex;
        if (i >= path.Count || Follower.ActiveLink >= 0)
        {
            return 0f;
        }

        FVector feet = Feet;
        FVector dir = path[i].Point - feet;
        dir.Z = 0f;
        float first = dir.Size();
        if (first < 1f)
        {
            return 0f;
        }

        dir *= 1f / first;
        float best = 0f;
        FVector far = feet;
        for (; i < path.Count; i++)
        {
            NavStep s = path[i];
            if (s.Link >= 0 || s.Kind != NavEdgeKind.Walk)
            {
                break;
            }

            FVector d = s.Point - feet;
            if (MathF.Abs(d.Z) > 40f)
            {
                break;
            }

            d.Z = 0f;
            float l = d.Size();
            if (l > 1f && (d | dir) / l < 0.98f)
            {
                break;
            }

            best = l;
            far = s.Point;
        }

        return best > 0f && Follower.Clear(feet, far, crouched: false) ? best : 0f;
    }

    private void Vision(float now, ref AiPlan plan)
    {
        if (Difficulty.GadgetUse < 0.15f || now - _visionAt < 3f || Goal == GHack && _hack is HackPhase.PressUse or HackPhase.Asked or HackPhase.Hacking)
        {
            return;
        }

        int mode = AiSight.RendMapOf(Pc);
        bool smoke = World.InSmoke(Pawn.Location, 400f);
        float light = World.LightAround(Feet);
        // What the match's rules leave him: thermal also shows a body in the dark, night vision nothing in smoke.
        bool thermal = Pc.GameReplicationInfo is not { bAvlb_SPY_ThermalVision: false };
        bool night = Pc.GameReplicationInfo is not { bAvlb_SPY_NightVision: false };
        int want = smoke && thermal ? SGoggle.REN_ThermalVision
            : light < 0.12f * Traits.Factor(AiTrait.Vision) && !smoke ? night ? SGoggle.REN_NightVision : thermal ? SGoggle.REN_ThermalVision : SGoggle.REN_DynLight
            : SGoggle.REN_DynLight;
        if (want != SGoggle.REN_DynLight && (Traits[AiTrait.Vision] == 0 || WatchedInEmf())) want = SGoggle.REN_DynLight;
        if (want == mode)
        {
            return;
        }

        _visionAt = now;
        if (want == SGoggle.REN_DynLight)
        {
            // The active mode's key turns it off.
            plan.Keys.Press(AiCommand.SwitchHeadset, mode == SGoggle.REN_ThermalVision ? 2 : 1);
        }
        else
        {
            plan.Keys.Press(AiCommand.SwitchHeadset, want == SGoggle.REN_ThermalVision ? 2 : 1);
        }
    }
}

/// <summary>Constants of the spy bots' shock, grab, drop and roll (play choices unless decoded).</summary>
public static class SpyAiK
{
    /// <summary>What the last objective adds to the risk taken, and what the last life takes from it.</summary>
    public const float LastObjectiveNerve = 0.2f;

    public const float LastLifeCare = 0.5f;

    /// <summary>With less than this on the clock the last life is no reason for caution (s).</summary>
    public const float LastRushSeconds = 60f;

    /// <summary>A merc seen to go down is out of action for this long, short of the 7 s he lies.</summary>
    public const float DownSeconds = 5f;

    /// <summary>Mercs within this of an objective decide whether it is open (uu).</summary>
    public const float WindowRange = 1200f;

    /// <summary>What is known of the danger is read again for a route after this long (s).</summary>
    public const float DangerFreshSeconds = 0.5f;

    /// <summary>A merc who faces the spy from this near notices him in the dark (uu).</summary>
    public const float TouchNotice = 350f;

    /// <summary>Half light: a merc nearer than <see cref="SoonNoticed"/> who faces the spy will make him out soon.</summary>
    public const float DimLight = 0.12f;

    public const float SoonNoticed = 1100f;

    /// <summary>A merc about to arrive sooner than this ends a hack that is not nearly done (s).</summary>
    public const float LeaveHackSeconds = 1.6f;

    /// <summary>What a stealthy spy adds to it: what is hacked is kept, and the way out of sight takes time as well (s).</summary>
    public const float LeaveHackEarlier = 1.8f;

    /// <summary>A merc with his back to the spy is given this long to turn round (s).</summary>
    public const float TurnSeconds = 2.5f;

    /// <summary>A merc known of this short a time ago may be on his way to the terminal (s).</summary>
    public const float ComingSeconds = 2.5f;

    /// <summary>The time a merc with the spy in sight needs to shoot him down: a base and a part for full health (s).</summary>
    public const float KillSeconds = 0.8f;

    public const float KillHealthSeconds = 1.8f;

    /// <summary>A merc shoots at a hacker from this near once he has a line (uu), and gets there at this pace (uu/s).</summary>
    public const float ShootRange = 600f;

    public const float MercPace = 380f;

    public const float SeenHackingRange = 2500f;

    /// <summary>How long a spy who left a hack keeps away while a merc is about it, hunted or not (s).</summary>
    public const float AwayHuntedSeconds = 5f;

    public const float AwaySeconds = 8f;

    public const float AwayLeastSeconds = 2f;

    public const float AwayRange = 900f;

    /// <summary>With less health than this he does not wait for the merc by the terminal, nor draw one.</summary>
    public const int AmbushHealth = 50;

    public const float AmbushRange = 450f;

    /// <summary>A terminal almost hacked is worth this much of a detour (uu).</summary>
    public const float ProgressWorth = 1200f;

    /// <summary>What an objective he was chased off seems farther for half a minute (uu).</summary>
    public const float FlushedCost = 3000f;

    /// <summary>A hide spot he stands on is weighed again after this long (s).</summary>
    public const float HideStaySeconds = 2.5f;

    /// <summary>The next look for a place when this one is in a merc's line (s).</summary>
    public const float HideLookSeconds = 0.3f;

    /// <summary>How often a spy looks for a switch that brings a wall down (s), and how much going there is worth.</summary>
    public const float WallLookSeconds = 3f, WallScore = 0.95f;

    /// <summary>How long after the last hit a fully stealthy spy still counts as hunted (s, times the stealth).</summary>
    public const float HuntSeconds = 8f;

    /// <summary>The same after the last look of a merc who had noticed him.</summary>
    public const float HuntSeenSeconds = 4f;

    /// <summary>A spy without any stealth would feel a merc's eyes this much later than his reaction time (s).</summary>
    public const float EyesFeltLate = 1.5f;

    /// <summary>A person playing merc has him in view: this near (uu), and within about seven degrees of the middle of the screen.</summary>
    public const float EyesRange = 2000f, EyesCos = 0.9925f;

    /// <summary>The score of keeping away while hunted, out of the merc's line: above any objective without a window.</summary>
    public const float HuntedEvade = 1f;

    /// <summary>A merc believed this near while hunted: the spot he ran to is left for a farther one (uu).</summary>
    public const float HuntedCloseRange = 1000f;

    /// <summary>What a spot this near to where he stands costs then: it is where the merc looks first.</summary>
    public const float HuntedSamePlace = 300f;

    /// <summary>A merc this near and coming on flushes him out of his spot (uu).</summary>
    public const float HuntedPressRange = 600f;

    /// <summary>A frag is noticed this near, with a line to it (uu): it rings on the floor, wherever he looks.</summary>
    public const float FragNoticeRange = 900f;

    /// <summary>The share of the frags even the least careful spy runs from.</summary>
    public const float FragHeed = 0.35f;

    /// <summary>How long a frag may still roll on at its present speed (s).</summary>
    public const float FragLead = 0.35f;

    /// <summary>Added to the blast radius when judging a floor (uu).</summary>
    public const float FragMargin = 60f;

    /// <summary>Half the width that has to be covered beside a hide spot, so that he need not stand to the inch (uu).</summary>
    public const float CoverWidth = 45f;

    /// <summary>Running for cover and not getting on for this long (s): something is in the way there.</summary>
    public const float HuntedStuckSeconds = 0.7f;

    /// <summary>The walk to cover under fire that weighs as much as a whole step of light (uu).</summary>
    public const float HuntedWalk = 450f;

    public const float HideAbove = 40f;
    [Provenance(ProvenanceKind.Estimated, "AI tuning: how far a spy looks for a hiding place (uu)")]
    public const float HideRange = 900f;

    /// <summary>With a merc after him a spy looks further for a place (uu).</summary>
    public const float HuntedHideRange = 1500f;

    /// <summary>A merc covers this much of the straight way while the spy walks one unit of his.</summary>
    public const float MercFirst = 1.2f;

    /// <summary>The way to a hiding place is followed back over this many nodes at most.</summary>
    public const int WayBackSteps = 60;

    /// <summary>Cost of a way to a hiding place that leads right up to the threat.</summary>
    public const float TowardThreat = 3f;

    /// <summary>Cost of every third node of that way in the threat's view.</summary>
    public const float SeenOnTheWay = 0.12f;

    /// <summary>A merc walking at the spy from this near makes him leave (uu, at full stealth).</summary>
    public const float ComingRange = 800f;

    /// <summary>In the suit: how near a merc on his way to the spy may come (uu), and how far beside him counts as past him (uu).</summary>
    public const float CloakBumpRange = 650f, CloakBumpWidth = 130f;
    [Provenance(ProvenanceKind.Estimated, "AI tuning: what a hiding place no merc can walk to is worth")]
    public const float SafeSpot = 0.9f;
    [Provenance(ProvenanceKind.Estimated, "AI tuning: how long a hunted spy stays behind the first cover")]
    public const float HuntedBreath = 0.4f;
    [Provenance(ProvenanceKind.Estimated, "AI tuning: a hunted spy goes on until the merc is this far off (uu)")]
    public const float HuntedLeaveRange = 1800f;
    [Provenance(ProvenanceKind.Estimated, "AI tuning: a spy with less health than this rests")]
    public const int RestHealth = 65;
    [Provenance(ProvenanceKind.Estimated, "AI tuning: and until he has this much")]
    public const int RestedHealth = 95;
    [Provenance(ProvenanceKind.Estimated, "AI tuning: rest beats an objective nobody has cleared, not a chance")]
    public const float RestScore = 0.95f;
    [Provenance(ProvenanceKind.Estimated, "AI tuning: seconds that must be left on the clock after a rest")]
    public const float RestLeavesSeconds = 60f;

    public const float DeadEndCost = 0.5f;

    public const float WayOutLength = 250f;

    public const float StepAwayRange = 450f;

    /// <summary>A spy hit this short a time ago, or as badly hurt as this, does not stop for a camera.</summary>
    public const float FleeSeconds = 3f;

    public const int BadlyHurt = 35;

    /// <summary>A spy's pace to a terminal, crouched and running mixed (uu/s).</summary>
    public const float SpyPace = 230f;

    /// <summary>The suit: the least charge to put it on for a merc and for a camera (s of its use).</summary>
    public const float CloakMinSeconds = 4f;

    public const float CloakCameraSeconds = 6f;

    /// <summary>A merc within this with a line to the spy is let past in the suit (uu).</summary>
    public const float CloakPassRange = 900f;

    public const float CloakHackRange = 1600f;

    /// <summary>A merc who looks at the spy from nearer than this saw him vanish (uu).</summary>
    public const float CloakSeenRange = 1500f;

    public const float CloakLookSeconds = 0.15f;

    public const float CloakLinger = 0.8f;

    public const float CloakKeySeconds = 0.6f;

    public const float CloakRollSeconds = 6f;

    /// <summary>He stands still in the suit for this long at most, and not again before this long is over.</summary>
    public const float CloakWaitSeconds = 5f;

    public const float CloakAgainSeconds = 20f;

    /// <summary>The most an objective's distance is stretched by a spy's taste.</summary>
    public const float ObjectiveTaste = 0.8f;

    /// <summary>Added to the stretch for the objective of the spy's last life.</summary>
    public const float LastLifeTargetCost = 0.4f;

    /// <summary>The most a step costs extra on ground the spy does not like, as a part of the step.</summary>
    public const float RouteTaste = 0.9f;

    /// <summary>
    /// What a step along the direct way costs extra, in steps, for a spy who goes round: another way is taken up to about
    /// that much longer. The chance of it for the least and the most stealthy, the shortest way it is worth it on, and
    /// the stretches at both ends that stay as they are (uu).
    /// </summary>
    public const float SideRouteCost = 1.6f, SideRouteLeast = 0.5f, SideRouteMost = 0.85f, SideRouteMin = 1800f, SideRouteStart = 400f, SideRouteEnd = 700f;

    /// <summary>Within this of the goal a route is not bent by taste (uu).</summary>
    public const float PlainApproach = 500f;

    /// <summary>Seconds a spy goes on evading a merc that faced it after losing sight of him (it turned to run).</summary>
    public const float EvadeMemorySeconds = 4f;

    /// <summary>With no merc about, the stealthier spies crouch only within this of their objective (uu).</summary>
    public const float SneakApproach = 650f;

    /// <summary>Shot at from farther than this, a spy breaks away instead of standing to draw the shocker (uu).</summary>
    public const float ShockUnderFireRange = 550f;

    [Provenance(ProvenanceKind.Decoded, "spy-shocker.md: SStickyShocker EnergyNeeded 15")]
    public const float ShotEnergy = 15f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a sure shot with the aim error of the presets")]
    public const float ShockRange = 1300f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: how often the gadget-use roll for a shock is made")]
    public const float ShockRollSeconds = 1.5f;

    [Provenance(ProvenanceKind.Decoded, "spy-shocker-owner-notes.md / sticky-shock-effect.md: re-shock after 12.5 s")]
    public const float ReshockSeconds = 12.5f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: draw (up to 1 s), aim, two shots")]
    public const float ShockGiveUpSeconds = 4.5f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float ShockAbortCooldown = 3f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float ShockCooldown = 8f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float ShockMissCooldown = 5f;

    /// <summary>The draw tap: released well inside the 0.5 s hold (spy-shocker.md rule 1).</summary>
    [Provenance(ProvenanceKind.Estimated, "Bot play choice under the decoded 0.5 s hold; the capture's tap was 6 frames")]
    public const float TapSeconds = 0.08f;

    /// <summary>Wait for a draw to start: the evasion's long press (0.55 s) plus the transition (0.3 s).</summary>
    [Provenance(ProvenanceKind.Estimated, "spy-shocker.md rule 15: hold 0.5 s + 18 frames of transition, with a margin")]
    public const float DrawWaitSeconds = 1.1f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the reaction time, at most this, before the first shot")]
    /// <summary>A hide spot or a spot to wander to is at most this far by the graph's costs (the straight-line limits are 900 and 700 uu).</summary>
    public const float HideSpotCost = 2500f;

    public const float MaxAimSettle = 0.4f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float MaxAimSeconds = 1.2f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the shot is a trace, the shock shows at once")]
    public const float HitWaitSeconds = 0.35f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the merc's chest above his Location")]
    public const float AimChestUp = 20f;

    /// <summary>The window after a shock in which the hack scores higher (the merc is frozen, then shaken).</summary>
    [Provenance(ProvenanceKind.Decoded, "spy-shocker-owner-notes.md: freeze 3.5 s, electric 4.5 s")]
    public const float StunHackWindow = 4.5f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: about the run that fits in a merc's freeze (uu)")]
    public const float StunDashRange = 1100f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the key seen released between two holster taps")]
    public const float HolsterRetrySeconds = 1f;

    /// <summary>A merc not seen for this long is a new opportunity when he is met again.</summary>
    public const float ChanceLostSeconds = 8f;

    /// <summary>A merc watched for this long is a new opportunity as well.</summary>
    public const float ChanceSeconds = 15f;

    /// <summary>The chance that an opportunity is taken, times the melee use and the aggression.</summary>
    public const float ChanceUse = 1.25f;

    [Provenance(ProvenanceKind.Decoded, "spy-grab.md rule 5: TimeShockForGrab < now - 5.0 (plus a margin)")]
    public const float GrabAfterShockSeconds = 5.5f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float GrabNoticeRange = 1400f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: Normal and better take an obvious grab in reach without waiting for a melee roll")]
    public const float OpportunisticGrabSkill = 0.3f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a merc seen for sure this long ago still counts for a grab")]
    public const float GrabMemorySeconds = 1.5f;

    [Provenance(ProvenanceKind.Decoded, "spy-grab.md Data: iGrabAreaShift as Reloaded sets it (1200)")]
    public const int GrabAreaShift = OpenScct.Game.Combat.K.GrabAreaShiftReloaded;

    /// <summary>The approach line within about 45 degrees of the merc's shifted facing before the last steps.</summary>
    [Provenance(ProvenanceKind.Estimated, "Bot play choice inside the decoded 0.5 facing test")]
    public const float GrabLineCos = 0.7f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float GrabFinalReach = 230f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: behind the merc, inside fGrabDistance 160 once walked in")]
    public const float GrabBehind = 110f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: inside fGrabDistance 160, outside the two radii")]
    public const float GrabStopDistance = 100f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a short press of Use")]
    public const float UsePressSeconds = 0.1f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float GrabAnswerSeconds = 1f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the walk to his back gains nothing for this long")]
    public const float GrabStallSeconds = 5f;

    /// <summary>A blinded merc this near is walked round and grabbed, with this much of the blindness left.</summary>
    public const float BlindGrabRange = 600f;

    public const float BlindGrabSeconds = 1.5f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float GrabFailCooldown = 6f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float GrabDoneCooldown = 10f;

    /// <summary>Use released this long in the hold before the neck-break press (the press edge).</summary>
    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float GrabHoldWait = 0.5f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: neck-break presses before the knock-out")]
    public const int NeckBreakPresses = 3;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a drop worth taking")]
    public const float DropMinHeight = 120f;

    [Provenance(ProvenanceKind.Estimated, "Under the spy graph's 700 uu drops (docs/AI.md)")]
    public const float DropMaxHeight = 650f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the landing under the merc's feet, within the two radii")]
    public const float DropLandingReach = 70f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float DropGiveUpSeconds = 12f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float DropStepSeconds = 3f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float DropCooldown = 6f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the merc's head under the hanging spy")]
    public const float LetGoReach = 45f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice over the decoded 0.5 s roll cooldown")]
    public const float RollDodgeCooldown = 1.5f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float RollRunCooldown = 4f;

    /// <summary>The straight route a roll needs: the dive clears 350 uu and travels about 600 (roll.md).</summary>
    [Provenance(ProvenanceKind.Estimated, "roll.md: 350 uu clearance, 603 uu/s for about 1 s")]
    public const float RollDodgeClear = 450f;

    [Provenance(ProvenanceKind.Estimated, "roll.md: 350 uu clearance, 603 uu/s for about 1 s")]
    public const float RollRunClear = 650f;

    /// <summary>The floor a roll needs under its line, past where the route turns off: nothing stops the dive at an edge.</summary>
    [Provenance(ProvenanceKind.Estimated, "AI tuning: the dive's length and the slide after it")]
    public const float RollFloor = 850f;
}
