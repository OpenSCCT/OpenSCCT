using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

/// <summary>Tuning of the merc bot's close fighting (choices of the bots, not game values; docs/AI.md).</summary>
public static class MercAiK
{
    /// <summary>The torch stays lit this long after he last had a use for it, and the laser this long.</summary>
    public const float TorchKeepSeconds = 8f, LaserKeepSeconds = 2f;

    /// <summary>Hit by somebody unseen he keeps looking to where it came from this long before he looks round.</summary>
    public const float HurtLookSeconds = 2.5f;

    /// <summary>A hack counts as nearly through from this percent on, up to this much later: each time he notices it a little sooner or later.</summary>
    public const int LateHackFrom = 80, LateHackSpread = 10;

    /// <summary>How often he notices that a hack is nearly through, at the middle of the trait, and what the trait changes.</summary>
    public const float LateHackChance = 0.65f, LateHackTrait = 0.35f;

    /// <summary>Its score (over a fight, a body and a throw), how much nearer such a terminal counts (uu), and a spy this near it is the one to fight (uu).</summary>
    public const float LateHackScore = 2.6f, LateHackNearer = 1500f, LateHackSpyNear = 600f;

    /// <summary>A hack that stopped while he was on his way: the longest walk that is left, the search there, and the watch of the one on the way out.</summary>
    public const float LeftHackWalkSeconds = 20f, LeftHackSearchSeconds = 18f, LeftHackCoverSeconds = 7f;

    /// <summary>A downed spy is finished from this far (path start distance, uu).</summary>
    public const float FinishRange = 1500f;

    /// <summary>A downed spy out of sight is still taken as down this long after he was last seen lying (a charge or spin KO lasts 3 s).</summary>
    public const float FinishMemorySeconds = 7f;

    /// <summary>A spy he had in sight this recently went down in front of him, even where the floor is too dark to make him out.</summary>
    public const float FallSeenSeconds = 2f;

    /// <summary>How far off such a fall is placed.</summary>
    public const float FallSeenRange = 700f;

    /// <summary>One EMF look, and how long it goes on after the last sight of somebody.</summary>
    public const float EmfSweepSeconds = 2.2f, EmfLoseSeconds = 1f;

    /// <summary>A spy confirmed this recently, this near, whose place is in open view without him in it, has vanished.</summary>
    public const float VanishSeconds = 4f, VanishRange = 1800f;

    /// <summary>He walks this close to a body he cannot make out.</summary>
    public const float FinishWalkBlind = 60f;

    /// <summary>The merc walks up to a downed spy until this close (horizontal), then turns to him and presses Use.</summary>
    public const float FinishWalkUntil = 140f;

    /// <summary>The Use press for the finishing move only this far inside the game's 250 uu search (the press acts a tick later).</summary>
    public const float ReachMargin = 25f;

    /// <summary>The finishing press wants the body facing the downed spy at least this much (the game takes over -0.5).</summary>
    public const float TerminateFacingDot = 0.3f;

    /// <summary>A finishing press that has not moved him by this long afterwards was refused.</summary>
    public const float FinishRetrySeconds = 0.6f;

    /// <summary>How long after a first press a refused body is shot instead: longer than any lying time (7 s).</summary>
    public const float FinishRefusedSeconds = 9f;

    /// <summary>
    /// The aim at a lying spy, as a share of his collision height below his centre: the middle of his
    /// trunk as he lies on the floor. At 0.6 the point was in the air just over him, which only a spraying gun hid.
    /// </summary>
    public const float LyingAimDrop = 0.8f;

    /// <summary>A spy this close (horizontal) is at point blank: the rifle may be blocked by his body.</summary>
    public const float PointBlank = 110f;

    /// <summary>A merc whose walk is stopped by a spy's body within this slack (uu, beyond the radii) feels him.</summary>
    public const float TouchSlack = 6f;

    /// <summary>The walk counts as stopped below this speed along the pushed direction (uu/s).</summary>
    public const float BlockedSpeed = 40f;

    /// <summary>After feeling a spy the merc stops and looks at the spot this long.</summary>
    public const float FeltLookSeconds = 2f;

    /// <summary>A second touch this soon, this near the first, tells him that the way is blocked for good.</summary>
    public const float FeltAgainSeconds = 8f, FeltAgainRadius = 120f;

    /// <summary>A spot he gave up is kept away from this long, with posts this far from it preferred.</summary>
    public const float FeltAvoidSeconds = 20f, FeltAvoidRadius = 400f;

    /// <summary>A charge is not started with a team mate this close to its line or to the spy (the charge knocks mates down too).</summary>
    public const float ChargeMateClearance = 120f;

    /// <summary>The height a charge goes over without stopping (the pawn's step up).</summary>
    public const float ChargeStep = 34f;
}

/// <summary>
/// A merc bot. Goals, scored every decision period:
/// <list type="bullet">
/// <item><b>Engage</b>: a spy it has spotted is in sight: after the reaction time it aims (the error shrinks from the
/// difficulty's first-shot spread to its settled spread while it tracks) and fires the rifle in short bursts,
/// holding fire with a teammate in the line, reloading on an empty clip.</item>
/// <item>At close quarters in Engage, the Use key as a player presses it (melee-elbow-charge-berserk.md rule 1),
/// taken by the difficulty's melee use when the controller's rules allow it: the charge with forward held at a spy 140
/// to 550 uu ahead, Use alone within elbow reach (the berserk spin when ready, else the elbow). At point blank, where
/// the spy's body blocks the muzzle, the strike is always taken, else the merc steps back to shoot.</item>
/// <item><b>Finish</b>: a spy it saw go down: walk up, face him and press Use when the game's finishing search would
/// take him (then Use again to kill at once), shooting him low until then.</item>
/// <item><b>Respond</b>: a terminal is being hacked (the HUD's objective radar and messages): run to it.</item>
/// <item><b>Frag</b>: a spy it just lost behind cover, 400 to 1600 uu away: throw a frag grenade at the spot.</item>
/// <item><b>Investigate</b>: a noise, a teammate's callout or a lost spy: go to the place, torch on in the dark,
/// motion tracking on, look round.</item>
/// <item><b>Answer alarm</b>: a beam, a camera or a sensor went off: run to the marked device, search round it, then the
/// terminals the alarm locks.</item>
/// <item><b>Go for vial</b>: a PS2 vial was stolen or lies about: cut the carrier off, or walk over it.</item>
/// <item><b>Guard</b>: the objectives left are shared out among the mercs (MercDefence); each mines its own, then
/// patrols between them, stopping at a post beside each, with the scope along a long sight line now and then.</item>
/// </list>
/// </summary>
public sealed partial class MercAi : AiBrain
{
    public const int GGuard = 0;
    public const int GEngage = 1;
    public const int GRespond = 2;
    public const int GInvestigate = 3;
    public const int GFrag = 4;
    public const int GFinish = 5;
    public const int GDefuse = 6;

    private AiContact? _target;
    private float _trackSince = -1f;
    private float _errorYaw;
    private float _errorPitch;
    private float _errorAt = -10f;
    private float _burstStart = -1f;
    private float _pauseUntil;
    private readonly bool _strafeLeft;
    private SObjectiveTrigger? _post;
    private FVector _postFloor;
    private float _postUntil;
    private float _lookAt;
    private float _hurtFaced = -100f;
    private int _lookYaw;
    private FVector _investigate;
    private AiContact? _investigating;
    private FVector _searchFloor;
    private float _investigateArrived = -1f;
    private AiContact? _fragRolledFor;
    private float _fragRollUntil = -100f;
    private bool _fragRollOk;
    private AiContact? _shape;
    private float _shapeSince;
    private float _respondArrivedAt = -1f;
    private float _fragAt = -100f;
    private int _fragPhase;
    private float _fragPhaseAt;
    private FVector _fragTarget;
    private Pawn? _fragPawn;
    private FRotator _fragAim;
    private SComputerObjectiveTrigger? _fragObjective;
    private FVector _fragObjectivePoint;
    private float _nextObjectiveFrag;
    private SGadFragGrenade? _fragLauncher;
    private int _fragCharge;
    private float _torchAt = -100f;
    private float _torchWantedAt = -100f, _laserWantedAt = -100f;
    private float _visionAt = -100f;
    private SComputerObjectiveTrigger? _alert;
    private SComputerObjectiveTrigger? _respondTo;
    private FVector _respondSpot;
    private FVector _responseApproach;
    private bool _responseCover;
    private bool _respondingAsCover;
    private bool _guardTorch;
    private bool _guardMotion;
    private float _meleeRollAt = -10f;
    private bool _meleeWanted;
    private float _useAt = -10f;
    private bool _wasCharging;
    private SBasePawn? _downed;
    private float _downedSeenAt = -100f;

    /// <summary>The body the finishing press was tried on (and since when), and the one it was refused on (until when).</summary>
    private Pawn? _finishTried, _finishRefused;
    private float _finishAt = -100f, _finishRefusedUntil = -100f;
    private float _feltAt = -100f;
    private FVector _feltSpot;
    private FVector _feltAvoid;
    private float _feltAvoidUntil = -100f;

    private static readonly Name NameCharging = new("s_PlayerCharging");
    private static readonly Name NameReloading = new("s_Reloading");
    private static readonly Name NameFullReloading = new("s_FullReloading");
    private static readonly Name NameElbowShocking = new("s_ElbowShocking");
    private static readonly Name NameReanimation = new("s_Reanimation");
    private static readonly Name NameFireGrenade = new("s_FireGrenade");
    private static readonly Name NameFiring = new("s_Firing");

    /// <summary>The controller states of a charge or a spin, where the move and the view are the state's own.</summary>
    private static readonly Name[] MeleeStates =
    [
        NameCharging, new("s_PlayerCharging_Hit"), new("s_PlayerCharging_HitEnemy"), new("s_PlayerCharging_HitFriend"),
        new("s_PlayerCharging_HitWall"), new("s_PlayerCharging_HitStickyShocked"), new("s_Berserk360"),
    ];

    public MercAi(AiController bot)
        : base(bot)
    {
        Search = new AiSearch(bot.World, bot, 1);
        Follower.BreaksBoards = true;
        _strafeLeft = bot.Personality.AimYaw < 0;
        _trapNext = bot.World.Now + bot.Personality.ScanDelay * .35f;
    }

    public AiSearch Search { get; }

    protected override bool Spy => false;

    public int Bursts { get; private set; }

    public int FragsThrown { get; private set; }

    /// <summary>Charges started (the Use key pressed with forward held and the charge allowed).</summary>
    public int Charges { get; private set; }

    /// <summary>Use presses at elbow reach (the berserk spin when it is ready, else the elbow).</summary>
    public int CloseStrikes { get; private set; }

    /// <summary>Use presses for the finishing move on a downed spy.</summary>
    public int Terminates { get; private set; }

    /// <summary>Times a spy was felt (the merc's walk stopped against him).</summary>
    public int Touches { get; private set; }

    public override string Status => string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"merc {GoalName(Goal)} post {_post?.TriggerName ?? "-"} sector {_sector.Count} posts {PostsReached} traps {TrapsPlaced} scoped {ScopedShots} bursts {Bursts} charges {Charges} strikes {CloseStrikes} finishes {Terminates} frags {FragsThrown} cut offs {CutOffs} feints {Feints} cameras shot at {CamShots} early reloads {EarlyReloads} search {Search.Inspections}/{Search.Plans} path {Follower.NextIndex}/{Follower.Path.Count}");

    protected override string GoalText(int goal) => GoalName(goal);

    public static string GoalName(int goal) => goal switch
    {
        GEngage => "engage",
        GRespond => "respond",
        GInvestigate => "investigate",
        GFrag => "frag",
        GFinish => "finish",
        GDefuse => "defuse",
        GErrand => "errand",
        GCutOff => "cut off",
        GFeint => "feint",
        GBombWatch => "watch bomb",
        GAlarm => "answer alarm",
        GVial => "go for vial",
        _ => "guard",
    };

    public override void Reset()
    {
        base.Reset();
        _target = null;
        _burstStart = -1f;
        _fragPhase = 0;
        _flarePhase = 0;
        _fragObjective = null;
        _post = null;
        _postUntil = 0f;
        _downed = null;
        _investigating = null;
        _respondTo = null;
        DropLeftHack();
        DropCameraSpot();
        DropVial();
        _bombShotAt = null;
        _standFor = _bombAimFor = _bombLineFor = null;
        _bombWatched = null;
        _call = null;
        _alarmTrail = null;
        _runner = null;
        _feintPhase = 0;
        DropBlindFire();
        DropProbe();
        _aimedAt = null;
        _stickySeen = _stickyLeft = null;
        _quietSince = -1f;
        DropErrand();
        Search.Reset();
        _inSmokeSince = -1f;
        _smokeExitUntil = -100f;
        _watchPickedAt = -100f;
        _trapApproach = false;
        _postReached = false;
        _watchYaw = -1;
        _sectorAt = -100f;
        _lastPost = null;
        _visited.Clear();
    }

    // ---- choice ----------------------------------------------------------------------------------------------

    protected override int Choose(float now)
    {
        _bomb = ArmedBomb();
        // The shots counted at a charge are for that charge: the next one planted there starts afresh.
        if (_bombShotAt is not { bDeleteMe: false, bActive: true, bTriggering: true }) _bombShotAt = null;
        if (_standFor is not { bDeleteMe: false, bActive: true, bTriggering: true }) _standFor = null;
        if (_bombAimFor is not { bDeleteMe: false, bActive: true, bTriggering: true }) _bombAimFor = null;
        // A ticking charge that is his comes before everything else, a spy in front of him included.
        if (_bomb is not null && BombIsMine(_bomb)) return GDefuse;
        if (Goal == GFrag && _fragPhase is > 0 and < 4 && now - _fragPhaseAt < 2.5f)
        {
            return GFrag;
        }

        if (ErrandHolds(now)) return GErrand;

        Span<AiOption> options = stackalloc AiOption[16];
        int n = 0;
        // Mines first: until the sector has its traps, only a spy in sight, a hack or a hit takes the merc off them.
        options[n++] = new AiOption(GGuard, SettingUp(now) ? 1.2f : 0.4f + .2f * (1f - Bot.Personality.Aggression) + .12f * Holding + .15f * Traits.Lean(AiTrait.Holding));
        _target = null;
        _investigating = null;
        AiContact? lost = null;
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            bool smoke = World.SmokeBetween(AiSight.Eye(Pawn), c.Position);
            if (((c.Visible && c.Confirmed && !smoke) ||
                SmokeShot(c, now, out _, Difficulty.UsesGadgets ? 7f : 2.5f)) &&
                (c.Position - Pawn.Location).Size() < EngageRange)
            {
                // The nearest, one on his feet before one on the floor. In Disk Hunt one with more disks counts as nearer.
                if (_target is null || (Standing(c) != Standing(_target) ? Standing(c)
                    : TargetDistance(c) < TargetDistance(_target)))
                {
                    _target = c;
                }
            }
            else if ((c.Confidence > 0.2f || c.Visible && c.Spot > 0f) && (c.Visible || Search.CanSearch(c, now)) &&
                !Shrugged(c, now) && !LeftToMate(c, now) && !TooFarToChase(c, now) &&
                (lost is null || c.Visible && !lost.Visible || c.Visible == lost.Visible && c.Confidence + DiskLean(c) > lost.Confidence + DiskLean(lost)))
            {
                lost = c;
            }
        }

        if (_target is not null)
        {
            options[n++] = new AiOption(GEngage, 2f);
            AlarmFound();
        }

        // A spy it saw go down: finish him (the finishing move, or the rifle) before he gets up. One on his feet in sight
        // can shock, grab or wake him meanwhile: he comes first, by more than the bonus for a goal just taken.
        if (DownedSpy(now) is { } downed)
        {
            _downed = downed;
            options[n++] = new AiOption(GFinish, _target is not { } up || !Standing(up) ? 2.2f : ShootsDownedFirst(downed, up, now) ? 2.4f : 1.4f);
        }

        SComputerObjectiveTrigger? before = _alert;
        _alert = HackAlert();
        FollowRadar(before, now);
        bool hacked = false;
        if (HeedsHack(now) && _alert is not null)
        {
            (bool assigned, _responseCover, _responseApproach) = World.RespondTo(Bot, _alert, now);
            if (assigned)
            {
                options[n++] = new AiOption(GRespond, (_responseCover ? 1.35f : 1.55f) + .3f * Traits.Lean(AiTrait.Objective));
                hacked = true;
            }
        }

        // Nearly through: that terminal goes before the spy in front of him, for those who keep an eye on it.
        if (_alert is { } late && LateHack(late))
        {
            if (!hacked) (_responseCover, _responseApproach) = (false, default);
            options[n++] = new AiOption(GRespond, MercAiK.LateHackScore);
            hacked = true;
        }

        // An alarm of the map, unless he has something surer to do. It takes him off mines and errands.
        if (_target is null && !hacked && _bomb is null && AlarmOption(now) is > 0f and var answer)
        {
            options[n++] = new AiOption(GAlarm, answer);
            DropLeftHack();
        }

        if (_target is null && !hacked && _bomb is null && VialOption(now) is > 0f and var vial) options[n++] = new AiOption(GVial, vial);
        if (_leftHack is not null) options[n++] = new AiOption(GRespond, LeftHackScore(now));

        // A mate is on him: to the way out he is likely to take, instead of the two of them behind him.
        if (_target is null && CutOff(now) is { } runner)
        {
            if (ReferenceEquals(lost, runner)) lost = null;
            options[n++] = new AiOption(GCutOff, 1.05f);
        }

        // Hit from quite another side than the one he looks for: this is somebody else.
        if (_target is null && now - Bot.HurtAt < 3f && lost is { Visible: false } && lost.Time < Bot.HurtAt - 0.3f && !Pc.HitFrom.IsZero() &&
            NavFollower.YawError(Pc.HitFrom.Rotation().Yaw & 0xFFFF, NavFollower.YawTo(Pawn.Location, lost.Position) & 0xFFFF) > 14000)
        {
            lost = null;
        }

        // Hurt by someone it cannot see: turn to where the hit came from.
        if (_target is null && now - Bot.HurtAt < 3f && lost is null)
        {
            if (_hurtFaced != Bot.HurtAt)
            {
                // The push of the hit says where it came from: that way first, whatever he was looking at.
                _hurtFaced = Bot.HurtAt;
                FVector from = new FVector(Pc.HitFrom.X, Pc.HitFrom.Y, 0f).SafeNormal();
                if (from.IsZero()) from = Pawn.Rotation.Vector() * -1f;
                _investigate = Pawn.Location + from * 300f;
                _lookYaw = NavFollower.YawTo(Pawn.Location, _investigate) & 0xFFFF;
                _lookAt = now + MercAiK.HurtLookSeconds;
            }

            _investigateArrived = now;
            options[n++] = new AiOption(GInvestigate, OffThePost(1.3f));
        }

        // A team mate firing or going down within reach, and nothing of its own to go on: have a look there.
        if (_target is null && lost is null && now - Bot.MateAlertAt < 4f)
        {
            float away = (Bot.MateAlertPosition - Pawn.Location).Size();
            if (away is > 300f and < AiK.MercEngageRange)
            {
                if (Goal != GInvestigate || NavFollower.Horizontal(_investigate - Bot.MateAlertPosition) > 300f)
                {
                    _investigate = Bot.MateAlertPosition;
                    _investigateArrived = -1f;
                }

                options[n++] = new AiOption(GInvestigate, 0.9f);
            }
        }

        // A mine of the team went off within earshot, and nothing better to go on: somebody walked into it or shot it.
        if (_target is null && lost is null && MineToLookAt(now) is { } blown)
        {
            if (Goal != GInvestigate || NavFollower.Horizontal(_investigate - blown) > 100f)
            {
                _investigate = blown;
                _investigateArrived = -1f;
            }

            options[n++] = new AiOption(GInvestigate, OffThePost(1.25f));
        }

        if (lost is not null)
        {
            _investigating = lost;
            float score = (lost.Visible ? 0.95f : 0.55f) + 0.6f * lost.Confidence +
                (now - Bot.HurtAt < 3f ? 0.5f : 0f) + (Vanished(lost, now) ? 0.6f : 0f) + .3f * (Bot.Personality.Aggression - 1f) + .2f * Hunting + ChaseLean(lost) + DiskLean(lost);
            options[n++] = new AiOption(GInvestigate, MathF.Max(score, TrackerScore(lost, now)));
            if (Goal != GInvestigate || NavFollower.Horizontal(_investigate - lost.Position) > 200f)
            {
                _investigate = lost.Position;
                _investigateArrived = -1f;
            }
        }

        // One roll per contact per 4 s (rolled at every decision, an Easy merc threw nearly as often as an Expert),
        // and before the arc is traced.
        // A spy gone from open view may be cloaked: the goggles come before a grenade at an empty floor, unless he is
        // somewhere the merc cannot simply go and feel for him.
        AiContact? fragAt = _target ?? (lost is not null && EmfAllowed && Vanished(lost, now) && InReach(lost.Position) ? null : lost);
        if (fragAt is not null && (!ReferenceEquals(fragAt, _fragRolledFor) || now >= _fragRollUntil))
        {
            _fragRolledFor = fragAt;
            _fragRollUntil = now + AiK.FragRollSeconds;
            _fragRollOk = Bot.Random.FRand() < FragChance * (FragsChosen ? 1f : GadgetShare);
        }

        if (fragAt is not null && _fragRollOk && GrenadeOpportunity(fragAt, now, out FVector grenadeTarget))
        {
            // An accepted tactical throw must beat routine investigation (including its keep-goal bonus).
            // Visible, stationary targets at range are also opportunities; rifle fire is not the only combat option.
            options[n++] = new AiOption(GFrag, (_target is not null ? 2.35f : 1.45f) + (FragsChosen ? AiK.FragOnlyBonus : 0f));
            _fragTarget = grenadeTarget;
            _fragObjective = null;
            _fragPawn = fragAt.Pawn;
        }
        else if (_target is null && _alert is { } alarm && Difficulty.UsesGadgets && ObjectiveGrenadeOpportunity(alarm, now, out grenadeTarget))
        {
            options[n++] = new AiOption(GFrag, 1.95f + (Goal != GFrag && ArcWeighedBeforeGoal ? AiK.GoalCommitBonus : 0f));
            _fragTarget = grenadeTarget;
            _fragObjective = alarm;
        }

        if (_bomb is not null && WatchesBomb(_bomb)) options[n++] = new AiOption(GBombWatch, 1.3f);
        else _bombWatched = null;
        if (n == 1 && Feinting(now)) options[n++] = new AiOption(GFeint, 0.85f);
        if (ErrandOption(now, n > 1) is > 0f and var errand) options[n++] = new AiOption(GErrand, errand);

        return Pick(options[..n]);
    }

    /// <summary>A hit or a mine going off takes a guard away even as he starts on his mines (the bonus for a new goal and all).</summary>
    private float OffThePost(float score) => Goal == GGuard ? 1.9f : score;

    /// <summary>A tracker that has just caught a spy is an alarm: mines and errands wait. Not again right after a search there for nothing.</summary>
    private float TrackerScore(AiContact lost, float now) =>
        lost.Source is AiContactSource.Alert or AiContactSource.Sensed && !lost.Visible && now - lost.Time < AlarmK.TrackerFresh &&
        !(now - Search.FinishedAt < AlarmK.TrackerQuiet && (Search.Origin - lost.Position).Size() < 400f)
            ? (Goal is GGuard or GErrand ? 1.9f : 1.3f) + (.2f * Traits.Lean(AiTrait.Objective)) : 0f;

    /// <summary>In sight now and, as far as the merc can tell, on his feet.</summary>
    private static bool Standing(AiContact c) => c.Visible && c.Confirmed && c.Pose is not { Downed: true } and not { Alive: false };

    /// <summary>
    /// The nearest spy the merc saw lying on the ground (a body on the floor, as the screen shows it): in sight now, or
    /// seen lying within <see cref="MercAiK.FinishMemorySeconds"/>.
    /// </summary>
    private SBasePawn? DownedSpy(float now)
    {
        SBasePawn? best = null;
        float bestD = MercAiK.FinishRange;
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (!c.BodyVisible && now - c.LastConfirmedAt < MercAiK.FallSeenSeconds && c.Pose is { Alive: true, Downed: false } &&
                c.Pawn is SBasePawn { bLyingOnGround: true, Health: > 0 } fell and not SPawnAttaque { GlassEffect: not 0 } &&
                (fell.Location - Pawn.Location).Size() < MercAiK.FallSeenRange &&
                AiSight.InView(fell.Location - AiSight.Eye(Pawn), Pc.Rotation, Pc.FovAngle) &&
                World.LineOpen(AiSight.Eye(Pawn), fell.Location) && !World.SmokeBetween(AiSight.Eye(Pawn), fell.Location))
            {
                // He watched him a moment ago and the fall was on his screen: he goes where the shape dropped, with the torch.
                c.Pose = AiObservedPose.Capture(fell);
                c.PoseTime = now;
                c.Position = fell.Location;
                _downedSeenAt = now;
                return fell;
            }

            if (c.BodyVisible && c.Pose is { Alive: true, Downed: true } pose && c.Pawn is SBasePawn spy &&
                (pose.Position - Pawn.Location).Size() < bestD)
            {
                bestD = (pose.Position - Pawn.Location).Size();
                best = spy;
            }
        }

        if (best is not null)
        {
            _downedSeenAt = now;
            return best;
        }

        // A body made out for a moment and lost in the dark stays where it lay.
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (_downed is null && !c.Visible && c.Pose is { Alive: true, Downed: true } && c.Pawn is SBasePawn spy && c.Confidence > 0f &&
                now - c.PoseTime < MercAiK.FallSeenSeconds && (c.Position - Pawn.Location).Size() < MercAiK.FallSeenRange)
            {
                _downedSeenAt = c.PoseTime;
                return spy;
            }
        }

        // Out of sight now: still taken as down for a moment where he fell (a spy seen standing again is not).
        return _downed is { } last && Bot.Memory.Find(last) is { BodyVisible: false, Pose: { Alive: true, Downed: true } } &&
            now - _downedSeenAt < MercAiK.FinishMemorySeconds
            ? last
            : null;
    }

    /// <summary>A terminal being hacked, as the merc HUD's objective radar shows it (the trigger's replicated state).</summary>
    private SComputerObjectiveTrigger? HackAlert()
    {
        if (World.FreeForAll) return null;
        SComputerObjectiveTrigger? best = null;
        float bestD = float.MaxValue;
        foreach (SComputerObjectiveTrigger t in World.Terminals)
        {
            if (t.bTriggering && !World.IsTaken(t))
            {
                // With several alarms each merc takes the one it is nearest to compared with its mates, so two
                // hacks at once split the team instead of drawing both to the same terminal.
                float d = (t.Location - Pawn.Location).Size();
                if (!Bot.PlaysAlone(World.Now))
                {
                    float mate = float.MaxValue;
                    foreach (AiController other in World.Bots)
                    {
                        if (!ReferenceEquals(other, Bot) && other.Team == 1 &&
                            other.Pawn is SPAWNDEFENSE { Health: > 0, bDeleteMe: false, bSleeping: false, bLyingOnGround: false } p)
                        {
                            mate = MathF.Min(mate, (t.Location - p.Location).Size());
                        }
                    }

                    if (mate < float.MaxValue) d -= mate;
                }

                // A person of the team is on his way to that one.
                if (World.IsHumanTarget(t, 1)) d += 3000f;
                if (t.GetHackPercent() >= MercAiK.LateHackFrom) d -= MercAiK.LateHackNearer;
                if (d < bestD)
                {
                    bestD = d;
                    best = t;
                }
            }
        }

        return best;
    }

    protected override void LeaveGoal(int from, int to, float now)
    {
        if (from == GEngage)
        {
            _burstStart = -1f;
            _trackSince = -1f;
        }

        if (from == GFrag)
        {
            _fragPhase = 0;
        }

        if (from == GFinish)
        {
            _burstStart = -1f;
            _downed = null;
        }

        if (from == GGuard)
        {
            World.Teams[1].Release(Bot);
            _post = null;
            _postUntil = 0f;
            _postReached = false;
            _watchYaw = -1;
            DropCameraSpot();
        }

        if (from == GFeint) _feintPhase = 0;
        if (from == GErrand) LeaveErrand(now);
        if (to == GErrand) SetOutOnErrand(now);
        if (from == GAlarm) World.Teams[1].ReleaseSearch(Bot);
        if (from == GRespond) DropLeftHack();
        if (from == GVial) EndVialSearch();
        if (from == GInvestigate)
        {
            World.Teams[1].ReleaseSearch(Bot);
            Search.GiveUp(now);
        }

        Follower.Clear();
    }

    // ---- acting ----------------------------------------------------------------------------------------------

    protected override void Act(float now, ref AiPlan plan)
    {
        HearMines(now);
        if (WatchCameras(now, ref plan)) return;
        AdvanceObjectiveArcs(now);
        plan.Crouched = false;

        // A charge or a spin steers and turns the pawn itself (rules 16 and 26): no keys, the view left as it is.
        Name state = Pc.GetStateName();
        bool charging = state == NameCharging;
        if (charging && !_wasCharging)
        {
            Charges++;
        }

        _wasCharging = charging;
        if (Array.IndexOf(MeleeStates, state) >= 0)
        {
            plan.Pitch = Pc.Rotation.Pitch;
            return;
        }

        // The finishing move holds the merc (knockout-and-terminate.md rules 38 to 40): no keys, except a fresh Use
        // press while holding the spy, which kills him at once (else the 10 s timer does).
        string stateName = state.ToString();
        if (stateName.StartsWith("s_TerminatePawn", StringComparison.Ordinal))
        {
            plan.Pitch = Pc.Rotation.Pitch;
            if (stateName == "s_TerminatePawn_Maintain" && now - _useAt > 0.25f)
            {
                _useAt = now;
                plan.Keys.bUsing = 1;
            }

            return;
        }

        if (stateName.StartsWith("s_PutMineOnWall", StringComparison.Ordinal))
        {
            // The placement clip holds the merc; the stance it was started in is kept until it ends (a crouch key
            // pressed now would only flip the latch for afterwards).
            plan.Crouched = null;
            return;
        }

        if (Goal != GGuard) _trapApproach = false;

        Feel(now);
        NoteFrags(now);
        if (Pawn.Physics == EPhysics.PHYS_Walking && FleeBlast(now, ref plan)) return;
        if (LeaveSmoke(now, ref plan))
        {
            Reload(ref plan);
            Lights(now, ref plan);
            return;
        }

        NoteSeen(now);
        if (BlindFire(now, ref plan) || Probe(now, ref plan))
        {
            Reload(ref plan);
            Lights(now, ref plan);
            return;
        }

        if (ThroughCover(now, ref plan))
        {
            Reload(ref plan);
            Lights(now, ref plan);
            return;
        }

        if (Flare(now, ref plan))
        {
            KeepOffBlast(ref plan);
            return;
        }

        if (ShootStickyCam(now, ref plan))
        {
            Lights(now, ref plan);
            return;
        }

        switch (Goal)
        {
            case GEngage:
                Engage(now, ref plan);
                break;
            case GDefuse:
                Defuse(now, ref plan);
                break;
            case GRespond:
                Respond(now, ref plan);
                break;
            case GInvestigate:
                Investigate(now, ref plan);
                break;
            case GFrag:
                Frag(now, ref plan);
                break;
            case GFinish:
                Finish(now, ref plan);
                break;
            case GCutOff:
                HeadOff(now, ref plan);
                break;
            case GFeint:
                Feint(now, ref plan);
                break;
            case GBombWatch:
                WatchBomb(now, ref plan);
                break;
            case GAlarm:
                AnswerAlarm(now, ref plan);
                break;
            case GVial:
                HuntVial(now, ref plan);
                break;
            case GErrand:
                RunErrand(now, ref plan, sneak: false);
                break;
            default:
                Guard(now, ref plan);
                break;
        }

        KeepOffBlast(ref plan);
        if (!OpeningWay && Goal is not (GEngage or GFinish or GFrag or GDefuse) && now - _feltAt < MercAiK.FeltLookSeconds)
        {
            // Something stopped the walk: stand and look at it (down at the feet for a crouched spy).
            plan.Keys.BT_Up = 0;
            plan.Keys.BT_Down = 0;
            plan.Keys.BT_Left = 0;
            plan.Keys.BT_Right = 0;
            plan.MoveYaw = null;
            LookAt(_feltSpot, ref plan);
        }
        else if (!OpeningWay && Goal is not (GEngage or GFinish or GFrag or GDefuse) && now - Bot.SignAt < SignK.LookSeconds)
        {
            // Dust from the ceiling: his eyes go there and stay on it while he walks on.
            LookAt(Bot.SignPosition, ref plan);
        }

        Reload(ref plan);
        TacticalReload(now, ref plan);
        Lights(now, ref plan);
    }

    /// <summary>
    /// A terminal is being hacked: run to a spot 200 to 600 uu from its use spot with a clear line to it, and watch the
    /// spot (where the hacker stands) on the way and there, torch on in the dark.
    /// </summary>
    private void Respond(float now, ref AiPlan plan)
    {
        if (Answered is not { } terminal || !UseSpot(terminal, out FVector spot, out _))
        {
            return;
        }

        if (_leftHackSearchAt >= 0f && FollowsLeftHack)
        {
            SearchLeftHack(spot, now, ref plan);
            return;
        }

        if (!ReferenceEquals(terminal, _respondTo) || _responseCover != _respondingAsCover)
        {
            // The vantage is chosen when the sweep it reads has ended (a few ticks).
            if (Vantage(spot, _responseCover) is not { } vantage)
            {
                return;
            }

            _respondTo = terminal;
            _respondingAsCover = _responseCover;
            _respondSpot = vantage;
            _respondArrivedAt = -1f;
            Follower.Clear();
        }

        FVector watch = spot + new FVector(0f, 0f, 40f);
        if (FollowsLeftHack && (_respondArrivedAt >= 0f || Follower.Failed))
        {
            SearchLeftHack(spot, now, ref plan);
            return;
        }

        // The alarm still on a couple of seconds after the first merc reached his vantage, and no spy in sight (he
        // hacks in the dark): onto the use spot, where bumping into him finds him.
        if (!_responseCover && _respondArrivedAt >= 0f && now - _respondArrivedAt > AiK.RespondCloseSeconds)
        {
            MoveTo(spot, now, ref plan, sneak: false);
            if (OpeningWay) return;
            LookAtPlace(watch, ref plan);
            return;
        }

        MoveTo(_respondSpot, now, ref plan, sneak: false);
        if (_respondArrivedAt < 0f && (Follower.Arrived || (Feet - _respondSpot).Size() < 80f)) _respondArrivedAt = now;
        if (OpeningWay) return;
        if (World.LineOpen(AiSight.Eye(Pawn), watch))
        {
            LookAtPlace(watch, ref plan);
        }
    }

    /// <summary>The nearest node 200 to 600 uu from <paramref name="spot"/> that sees it, or the spot itself.</summary>
    private FVector? Vantage(FVector spot, bool cover)
    {
        if (WholeGraphCosts() is not { } costs)
        {
            return null;
        }

        FVector best = cover ? Feet : spot;
        FVector approach = _responseApproach - spot;
        FVector entry = new FVector(approach.X, approach.Y, 0).SafeNormal();
        NavGraph graph = Follower.Graph;
        float bestScore = float.MaxValue;
        List<int> nodes = NodesAround(spot, 600f);
        int stride = Math.Max(1, nodes.Count / 64);
        for (int i = 0; i < nodes.Count; i += stride)
        {
            int node = nodes[i];
            FVector f = graph.Node(node).Floor;
            FVector away = f - spot;
            float d = away.Size();
            float angle = new FVector(away.X, away.Y, 0).SafeNormal() | entry;
            if (d < (cover ? 300f : 200f) || !(costs[node] <= 5600f) || !graph.Node(node).Standing ||
                (cover && angle > .25f) ||
                !World.LineOpen(f + new FVector(0f, 0f, 120f), spot + new FVector(0f, 0f, 40f)))
            {
                continue;
            }

            float score = costs[node] + MathF.Abs(d - (cover ? 520f : 350f));
            if (cover) score += angle * 180f - World.Patrol.Interest(f) * 130f;
            if (score < bestScore)
            {
                bestScore = score;
                best = f;
            }
        }

        return best;
    }

    private void Engage(float now, ref AiPlan plan)
    {
        AiContact? c = _target;
        if (c is null) return;
        if (World.SmokeBetween(AiSight.Eye(Pawn), c.Position))
        {
            WatchSmoke(c, now, ref plan);
            return;
        }
        if (!c.Visible || c.BodyVisible && c.Pose is { Alive: false })
        {
            return;
        }

        if (c.BodyVisible && c.Pose is { Downed: true } && c.Pawn is SBasePawn down)
        {
            // He went down in front of the merc (an elbow, a charge, a spin): finish him.
            _downed = down;
            _downedSeenAt = now;
            Finish(now, ref plan);
            return;
        }

        if (_trackSince < 0f)
        {
            _trackSince = now;
        }

        KeepsAim(c, now);
        FVector aimPoint = c.Position - new FVector(0f, 0f, c.Pose is { Downed: true } p ? p.CollisionHeight * MercAiK.LyingAimDrop : Bot.Personality.AimHeight);
        // Seen is not shootable: glass and grates show a spy and stop the bullet, and a shoulder past a crate shows him
        // with the rest behind it. The chest is tried first, then what else is in the open; with all of it covered, or
        // with bursts that keep missing him, the merc walks to a spot with a clear shot.
        bool open = OpenAim(c, aimPoint, out aimPoint, out bool covered);
        if (open && Fruitless(c, covered, now))
        {
            _repositionUntil = now + AiK.RepositionSeconds;
            _clearSpotFound = false;
            _clearSpotAt = -10f;
        }

        if (now < _repositionUntil && _clearSpotFound && (Feet - _clearSpot).Size() <= ClearSpotReached) _repositionUntil = -1f;
        if (!open || now < _repositionUntil)
        {
            Reposition(c, now, ref plan);
            return;
        }

        // Lead by skill alone (it used to shrink with the reaction time, so Expert led less than Normal).
        aimPoint += c.Velocity * (AiK.LeadSeconds * Difficulty.LeadFactor);

        // A spy far off is taken through the scope: no spread, no falloff, one shot at a time.
        bool scope = ScopeWanted(c, now);
        bool scoped = Scoped;
        float spread = Spread(now, scope && scoped ? AiK.ScopeSpreadFactor : 1f);
        Aim(aimPoint, ref plan);
        if (scope)
        {
            // Standing still while the scope comes up and through every shot.
            _scopeWantAt = now;
            _burstStart = -1f;
            if (scoped && c.BodyVisible && c.VisibleSince >= 0f && now - c.VisibleSince >= Bot.ReactionTime)
            {
                ScopedShot(now, c, aimPoint, spread, ref plan);
            }

            return;
        }

        // Movement. Too far for this merc's spread to hit a body: walk in while firing. A spy coming in close: back
        // away from the grab. Otherwise Normal and better side-step between bursts at range (Normal more slowly).
        float range = (c.Position - Pawn.Location).Size();
        float miss = range * SvmMath.Sin(MathF.Min(spread, 45f) * (MathF.PI / 180f));
        if (miss > AiK.EngageMissWidth && range > AiK.EngageCloseMin)
        {
            plan.Keys.BT_Up = 1;
        }
        else if (Presses(c, range, ref plan))
        {
            // His nature decides the distance.
        }
        else if (range < (LastLife ? LastLifeBackOff : AiK.EngageBackOff) * (1f + (.4f * Traits.Lean(AiTrait.Caution))) && range > MercAiK.PointBlank && c.BodyVisible && (c.Velocity | (Pawn.Location - c.Position)) > 0f)
        {
            plan.Keys.BT_Down = 1;
        }
        else if (Difficulty.Skill >= AiSkill.Normal && range > 600f)
        {
            Strafe(now, ref plan);
        }

        // A mate in the line: to where it is clear, rather than to stand and wait for him to move.
        if (ClearLane(aimPoint, now, ref plan))
        {
            _burstStart = -1f;
            return;
        }

        // At point blank the spy's body can block the muzzle (CheckIfCanFire, merc-rifle.md rule 3): the rifle does not
        // fire, as a player sees; the elbow or the spin then, else a step back to shoot.
        bool pointBlank = NavFollower.Horizontal(c.Position - Pawn.Location) < MercAiK.PointBlank;
        bool muzzleBlocked = pointBlank && !Pc.CheckIfCanFire();
        bool reacted = c.VisibleSince >= 0f && now - c.VisibleSince >= Bot.ReactionTime;
        if (reacted && c.BodyVisible && c.Pawn is SBasePawn near && Taser(now, near, range, ref plan))
        {
            _burstStart = -1f;
            return;
        }

        if (reacted && (c.BodyVisible || c.Shimmers) && c.Pawn is SBasePawn spy && Melee(now, spy, muzzleBlocked, ref plan))
        {
            _burstStart = -1f;
            return;
        }

        if (muzzleBlocked)
        {
            plan.Keys.BT_Down = 1;
            plan.Keys.BT_Up = 0;
            _burstStart = -1f;
            return;
        }

        if (!reacted)
        {
            _burstStart = -1f;
            return;
        }

        // No strike to be had at arm's length: a step back while firing, instead of aiming down at the spy's head.
        if (pointBlank)
        {
            plan.Keys.BT_Down = 1;
            plan.Keys.BT_Up = 0;
        }

        Shoot(now, aimPoint, spread, ref plan, reaches: true);
    }

    /// <summary>The aim error: a fresh draw every 0.25 s, from the first-shot spread to the settled one while tracking.</summary>
    private float Spread(float now, float multiplier = 1f)
    {
        float tracked = _trackSince < 0f ? 0f : now - _trackSince;
        float spread = SvmMath.Lerp(Difficulty.AimErrorDegrees, Difficulty.AimSettledDegrees,
            SvmMath.Clamp(tracked / SvmMath.Max(0.05f, Difficulty.AimSettleSeconds), 0f, 1f));
        // Side-stepping costs aim: what he holds on to has to be brought back at every change of direction.
        if (_strafeSide != 0 && now < _strafeUntil && Goal == GEngage) spread *= StrafeSpread;
        if (now - Bot.HurtAt < ComposureSeconds) spread *= UnderFireSpread;
        if (Goal == GEngage && _target is { Shimmers: true }) spread *= ProbeK.ShimmerSpread;
        if (multiplier > 1f) spread = MathF.Max(8f, spread * multiplier);
        else if (multiplier < 1f) spread *= multiplier;
        if (now - _errorAt > 0.25f * Bot.Personality.Tempo)
        {
            _errorAt = now;
            _errorYaw = (Bot.Random.FRand() + Bot.Random.FRand() - 1f) * spread;
            _errorPitch = (Bot.Random.FRand() + Bot.Random.FRand() - 1f) * spread * 0.6f;
        }

        return spread;
    }

    /// <summary>The view on <paramref name="point"/> with the current aim error.</summary>
    private void Aim(FVector point, ref AiPlan plan)
    {
        FRotator aim = (point - AiSight.Eye(Pawn)).Rotation();
        const float unitsPerDegree = 65536f / 360f;
        if (plan.Keys.BT_Up != 0 && plan.Yaw is { } moving && plan.MoveYaw is null)
        {
            // A walk already planned goes on in its own direction (camera-relative keys).
            plan.MoveYaw = moving;
        }

        // The bot's own aiming habit (a constant offset) shrinks through the scope as its spread does.
        int habit = Bot.Personality.AimYaw / 8;
        if (Scoped) habit = (int)(habit * AiK.ScopeSpreadFactor);
        plan.Yaw = (aim.Yaw + (int)(_errorYaw * unitsPerDegree) + habit) & 0xFFFF;
        plan.Pitch = aim.Pitch + (int)(_errorPitch * unitsPerDegree);
        plan.Tolerance = 65536;
    }

    /// <summary>Short bursts at <paramref name="target"/> while the view is on it, not through a team mate, with a loaded clip.</summary>
    private void Shoot(float now, FVector target, float spread, ref AiPlan plan, bool reaches = false)
    {
        float error = AimErrorTo(target);
        bool onTarget = error < spread + 3f;
        // No burst into cover: the remembered spot of a blind shot through smoke can lie behind a wall or glass too.
        if (!onTarget || TeammateInTheWay(target) || Pawn.MyWeapon is not SWeaponDefense w || w.ClipAmmo <= 0 || !reaches && ShotBlocked(target))
        {
            _burstStart = -1f;
            return;
        }

        if (now < _pauseUntil)
        {
            return;
        }

        if (_burstStart < 0f)
        {
            _burstStart = now;
            Bursts++;
            plan.Keys.Press(AiCommand.Fire);
            plan.Keys.bFire = 1;
            return;
        }

        if (now - _burstStart < AiK.BurstSeconds * Bot.Personality.Burst * FightBurst)
        {
            plan.Keys.bFire = 1;
            return;
        }

        _burstStart = -1f;
        _pauseUntil = now + AiK.BurstPause * Bot.Personality.Tempo * FightPause * (Difficulty.Skill >= AiSkill.Hard ? 0.7f : 1.2f);
    }

    /// <summary>
    /// A spy lies on the ground: walk up to him, turn to him and press Use when the game's finishing search would
    /// take him (FindPawnToReanimateOrTerminate, knockout-and-terminate.md rule 36); shoot him (low) while he is in
    /// sight and the press is not there yet.
    /// </summary>
    private void Finish(float now, ref AiPlan plan)
    {
        if (_downed is not { } spy || Bot.Memory.Find(spy) is not { Pose: { Alive: true, Downed: true } pose } c)
        {
            return;
        }

        bool seen = c.BodyVisible;
        FVector at = pose.Position;
        bool known = seen || now - _downedSeenAt < MercAiK.FinishMemorySeconds;
        if (!known)
        {
            return;
        }

        if (_finishTried is not null && ReferenceEquals(_finishTried, spy) && now - _finishAt > MercAiK.FinishRetrySeconds &&
            now < _finishRefusedUntil)
        {
            // He is back on his feet with the spy still down: the move was refused or broken off. Bullets then, rather
            // than standing over him with the hand on Use.
            _finishTried = null;
            _finishRefused = spy;
        }
        else if (now >= _finishRefusedUntil)
        {
            _finishRefused = null;
        }

        if (!ReferenceEquals(_finishRefused, spy) && TerminateReady(pose))
        {
            // No stick on the press: Use with forward is the charge.
            LookAt(pose.Body, ref plan);
            plan.Keys = default;
            plan.MoveYaw = null;
            if (now - _useAt > 0.25f)
            {
                if (!ReferenceEquals(_finishTried, spy))
                {
                    _finishTried = spy;
                    _finishAt = now;
                    _finishRefusedUntil = now + MercAiK.FinishRefusedSeconds;
                }

                _useAt = now;
                Terminates++;
                plan.Keys.bUsing = 1;
            }

            return;
        }

        FVector feet = pose.Feet;
        FVector away = new FVector(Pawn.Location.X - at.X, Pawn.Location.Y - at.Y, 0f).SafeNormal();
        // With a clear shot he stands and shoots. The run over there is for a body he cannot hit from here, or one a step away.
        if (seen && FinishesByGun(pose))
        {
            GunFinishes++;
            Follower.Clear();
        }
        else if (NavFollower.Horizontal(at - Pawn.Location) > (seen ? MercAiK.FinishWalkUntil : MercAiK.FinishWalkBlind))
        {
            int node = Follower.Graph.NearestNode(feet + (away * 100f) + new FVector(0f, 0f, 60f), 0f, 300f);
            if (node < 0 || !MoveTo(Follower.Graph.Node(node).Floor, now, ref plan, sneak: false))
            {
                plan.Yaw = NavFollower.YawTo(Pawn.Location, at);
                plan.Tolerance = 3000;
                plan.Keys.BT_Up = World.LineOpen(Pawn.Location, at) ? (byte)1 : (byte)0;
            }

            if (OpeningWay) return;
        }

        // Keep the camera on the fallen body while approaching it, including when the last sight was a moment ago.
        // Looking at the cylinder centre/horizon made the prone body fall outside the view at close range.
        LookAt(pose.Body, ref plan);
        if (!seen)
        {
            return;
        }

        if (_trackSince < 0f)
        {
            _trackSince = now;
        }

        float spread = Spread(now);
        Aim(pose.Body, ref plan);
        if (NavFollower.Horizontal(at - Pawn.Location) < MercAiK.PointBlank && !Pc.CheckIfCanFire())
        {
            // The body under the muzzle (the finishing search refused here: a step, a wall): a step back to shoot.
            plan.Keys.BT_Down = 1;
            plan.Keys.BT_Up = 0;
            plan.MoveYaw = null;
            return;
        }

        // Something small beside the body (a dropped disk) stops the bullets and the finishing move: round it.
        if (NavFollower.Horizontal(at - Pawn.Location) < MercAiK.FinishWalkUntil + 60f && ShotBlocked(pose.Body)) StepRound(now, ref plan);
        Shoot(now, pose.Body, spread, ref plan);
    }

    /// <summary>
    /// The finishing search's own test for <paramref name="spy"/> (FindPawnToReanimateOrTerminate, rule 36), with a
    /// margin: in a walking state that acts on the Use press, no menu entry to open first, the spy alive and
    /// finishable, within 250 uu and in front of the body, the feet within 10 uu in height and the clearance box free
    /// from the merc to the spot 110 uu behind the spy.
    /// </summary>
    private bool TerminateReady(AiObservedPose spy)
    {
        // Use on a sleeping rival in a deathmatch would revive him: he is shot.
        if (World.FreeForAll || Pawn is not SPAWNDEFENSE me || !spy.Finishable || !spy.Alive || me.Physics != EPhysics.PHYS_Walking ||
            !Pc.GetStateName().ToString().StartsWith("s_PlayerWalking", StringComparison.Ordinal) ||
            (Pc.IManager?.HasUsableInteractions() ?? false) || me.bStickyShocking)
        {
            return false;
        }

        FVector to = spy.Position - me.Location;
        if (to.Size() >= K.ReviveRange - MercAiK.ReachMargin || (to.SafeNormal() | me.Rotation.Vector().SafeNormal()) <= MercAiK.TerminateFacingDot)
        {
            return false;
        }

        FVector feet = spy.Feet;
        if (MathF.Abs(me.Location.Z - me.CollisionHeight - feet.Z) >= K.TerminateHeightTolerance)
        {
            return false;
        }

        if (TraceHitZones.CollisionOf(Pc) is not { } world)
        {
            return true;
        }

        FVector spot = feet - spy.Rotation.Vector() * K.TerminateStandOffset;
        FVector from = me.Location - new FVector(0f, 0f, me.CollisionHeight - K.TerminateClearanceRaise);
        return !world.LineCheck(out _, me, spot + new FVector(0f, 0f, K.TerminateClearanceRaise), from, K.TerminateClearanceExtent,
            ETraceFlags.TRACE_AllColliding);
    }

    /// <summary>
    /// The merc's walk stopped against a spy's body (a player sees his walk blocked by something): the spot is noted
    /// as a sure contact and the merc stops and looks there. A spy who keeps still beside a merc that stands still
    /// gives no cue.
    /// </summary>
    private void Feel(float now)
    {
        if (Pawn.Physics != EPhysics.PHYS_Walking)
        {
            return;
        }

        FVector push = new(Pawn.Acceleration.X, Pawn.Acceleration.Y, 0f);
        if (push.SizeSquared() < 1f)
        {
            return;
        }

        push = push.SafeNormal();
        if ((Pawn.Velocity | push) > MercAiK.BlockedSpeed)
        {
            return;
        }

        foreach (Pawn p in Bot.Enemies)
        {
            // A lying body does not block (collision (1, 0, 0)).
            if (p is not SBasePawn { bLyingOnGround: false } spy)
            {
                continue;
            }

            FVector to = spy.Location - Pawn.Location;
            float flat = NavFollower.Horizontal(to);
            if (flat > Pawn.CollisionRadius + spy.CollisionRadius + MercAiK.TouchSlack ||
                MathF.Abs(to.Z) > Pawn.CollisionHeight + spy.CollisionHeight ||
                (new FVector(to.X, to.Y, 0f).SafeNormal() | push) < 0.5f)
            {
                continue;
            }

            // Given up a moment ago: no new stop, he is on his way elsewhere.
            if (now < _feltAvoidUntil && NavFollower.Horizontal(spy.Location - _feltAvoid) < MercAiK.FeltAgainRadius)
            {
                return;
            }

            if (now - _feltAt > MercAiK.FeltLookSeconds)
            {
                Touches++;
                if (now - _feltAt < MercAiK.FeltAgainSeconds && NavFollower.Horizontal(spy.Location - _feltSpot) < MercAiK.FeltAgainRadius)
                {
                    GiveUpFeltSpot(spy, now);
                    return;
                }
            }

            _feltAt = now;
            _feltSpot = spy.Location;
            if (Bot.Memory.Find(spy) is not { Visible: true, Confirmed: true }) Suspect(Bot.Memory.For(spy), spy.Location, now, felt: true);
            Bot.Memory.Report(spy, spy.Location, now, 0.9f, AiContactSource.Heard);
            return;
        }
    }

    /// <summary>
    /// He felt something, looked for it, saw nobody and walks into it again: he takes the way for blocked and goes
    /// elsewhere. Without this a merc whose post was where a cloaked spy sat pushed against him for half a minute.
    /// </summary>
    private void GiveUpFeltSpot(Pawn spy, float now)
    {
        if (Bot.Memory.Find(spy) is not { Visible: false } contact)
        {
            return;
        }

        _feltAvoid = spy.Location;
        _feltAvoidUntil = now + MercAiK.FeltAvoidSeconds;
        contact.Confidence = MathF.Min(contact.Confidence, 0.15f);
        if (_trapApproach) GiveUpWall(now);
        Search.SkipGoal();
        _postUntil = MathF.Min(_postUntil, now - 0.01f);
        Follower.Shun(_feltAvoid, _feltAvoidUntil);
        Follower.Clear();
    }

    /// <summary>
    /// The Use key at close quarters (melee-elbow-charge-berserk.md rule 1), pressed only when the controller would
    /// take it: a charge (forward held) needs the spy 140 to 550 uu ahead in the view and the charge cone, a clear
    /// line, the charge and spin cooldowns and no reload; Use alone needs the spy within elbow reach in front, out of
    /// his wake protection, and no team mate near (the spin and the elbow hit team mates too). Each chance is taken by
    /// the difficulty's melee use, looked at once a second; the better mercs never charge or strike a spy holding
    /// his shocker on them (rule 19: the merc would shock himself). True when Use is pressed this tick.
    /// </summary>
    private bool Melee(float now, SBasePawn spy, bool forced, ref AiPlan plan)
    {
        if (Difficulty.MeleeUse <= 0f || Pawn is not SPAWNDEFENSE merc || merc.bIsCrouched || merc.Physics != EPhysics.PHYS_Walking ||
            !Pc.GetStateName().ToString().StartsWith("s_PlayerWalking", StringComparison.Ordinal) ||
            (Pc.IManager?.HasUsableInteractions() ?? false) || (spy.bStickyShocking && Difficulty.Skill >= AiSkill.Hard) ||
            // The charge and the elbow go over a spy on the floor.
            spy.bLyingOnGround)
        {
            return false;
        }

        FVector to = spy.Location - merc.Location;
        float dist = to.Size();
        GameReplicationInfo? gri = Pc.GameReplicationInfo;
        // A charge into the open is no risk for a last life.
        bool charge = !LastLife && Traits.Lean(AiTrait.Caution) < NoChargeCaution && dist > AiK.MercChargeMin && dist < AiK.MercChargeReach && ChargeAllowed(now, merc, gri) &&
            AimErrorTo(spy.Location) < AiK.MercChargeAimDegrees && World.LineOpen(merc.Location, spy.Location) &&
            World.LineOpen(AiSight.Eye(merc), spy.Location) && !MateNearLine(merc.Location, spy.Location, MercAiK.ChargeMateClearance) &&
            ChargeRoom(merc, spy);
        bool strike = !charge && dist < AiK.MercElbowReach && (to.SafeNormal() | merc.Rotation.Vector()) > K.ElbowMercCone + 0.1f &&
            !spy.bStickyShocking && now - spy.iLastWakeTime > K.ElbowWakeProtection && StrikeAllowed(now, merc, spy, gri) && !MateNear(merc);
        if (!charge && !strike)
        {
            return false;
        }

        if (now >= _meleeRollAt)
        {
            _meleeRollAt = now + AiK.MeleeRollSeconds;
            _meleeWanted = Bot.Random.FRand() < Difficulty.MeleeUse * FightMelee;
        }

        // Use needs a fresh press (the edge of BT_UseJusteAppuye): released for a moment between two. A strike whose
        // rifle is blocked by the spy's body is not left to the roll (a player has nothing else at that range).
        if (!(_meleeWanted || (forced && strike)) || now - _useAt < 0.25f)
        {
            return false;
        }

        _useAt = now;
        plan.Keys = default;
        plan.Keys.bUsing = 1;
        plan.Tolerance = 65536;
        plan.MoveYaw = null;
        if (charge)
        {
            // The charge needs the stick pushed past fPadXMaxLu * fChargeSeuilPad (250): the forward key gives 6000.
            plan.Keys.BT_Up = 1;
        }
        else
        {
            CloseStrikes++;
        }

        return true;
    }

    /// <summary>
    /// Room for the charging merc's body up to the spy's: he sees over a crate or past its corner and still runs into it.
    /// The sight line does not show props at all.
    /// </summary>
    private bool ChargeRoom(SPAWNDEFENSE merc, SBasePawn spy) => ChargeRoom(merc, spy.Location, spy.CollisionRadius);

    private bool ChargeRoom(SPAWNDEFENSE merc, FVector place, float radius)
    {
        World.ChargeWork(AiK.SweptTraceWork);
        FVector to = place - merc.Location;
        float run = NavFollower.Horizontal(to) - merc.CollisionRadius - radius;
        if (run <= 0f) return true;
        // Raised over what he steps up, at his full width: brushing a corner turns the charge past the spy.
        float raise = MercAiK.ChargeStep * 0.5f;
        var extent = new FVector(merc.CollisionRadius, merc.CollisionRadius, merc.CollisionHeight - raise);
        FVector from = merc.Location + new FVector(0f, 0f, raise + 1f);
        FVector end = from + new FVector(to.X, to.Y, 0f).SafeNormal() * run;
        return !World.Collision.LineCheck(out _, merc, end, from, extent,
            ETraceFlags.TRACE_World | ETraceFlags.TRACE_Others | ETraceFlags.TRACE_Blocking);
    }

    /// <summary>The charge test of the Use edge (rule 1) as the controller makes it; the target lock is the view's line up.</summary>
    private bool ChargeAllowed(float now, SPAWNDEFENSE merc, GameReplicationInfo? gri)
    {
        float since = now - Pc.fLastChargingTime;
        return (gri is null || gri.bAvlb_MERC_Charge) && Pc.CanChargeAfterBerserk &&
            !(merc.MyWeapon?.IsInState(NameReloading) ?? false) &&
            (since > Pc.iSecondBetweenTwoChargesWithoutEnnemy || since > Pc.iSecondBetweenTwoChargesWithEnnemy);
    }

    /// <summary>
    /// The elbow's own hit test (melee-elbow-charge-berserk.md rule 5): a body-wide box to the spy. A wall or a crate
    /// beside him stops it with the spy in plain sight, and the merc struck the air over him again and again.
    /// </summary>
    private bool ElbowReaches(SPAWNDEFENSE merc, SBasePawn spy) =>
        !World.Collision.LineCheck(out FCheckResult hit, merc, spy.Location, merc.Location, Combat.K.ElbowBox, ETraceFlags.TRACE_AllColliding) ||
        ReferenceEquals(hit.Actor, spy);

    /// <summary>The spin's weapon test, else the elbow's (rules 1 and 4): either answers the Use key without a whiff.</summary>
    private bool StrikeAllowed(float now, SPAWNDEFENSE merc, SBasePawn spy, GameReplicationInfo? gri)
    {
        if (merc.MyWeapon is not { } rifle)
        {
            return false;
        }

        return SpinReady(now, merc, rifle, gri) || ElbowReady(rifle, gri) && ElbowReaches(merc, spy);
    }

    private bool SpinReady(float now, SPAWNDEFENSE merc, SWeapon rifle, GameReplicationInfo? gri) =>
        (gri is null || gri.bAvlb_MERC_Berserk) && now - Pc.fLastBerserkTime > Pc.fSecondBetweenTwoBerserks &&
            now - Pc.fLastChargingTime > Pc.fSecondBetweenChargeAndBerserk && !rifle.IsInState(NameReloading) &&
            !rifle.IsInState(NameFullReloading) && !rifle.IsInState(NameElbowShocking) && !rifle.IsInState(NameReanimation) &&
            !rifle.IsInState(NameFireGrenade);

    private bool ElbowReady(SWeapon rifle, GameReplicationInfo? gri) =>
        (gri is null || gri.bAvlb_MERC_Elbow) && !rifle.IsInState(NameReloading) && !rifle.IsInState(NameFiring);

    /// <summary>A living team mate within <paramref name="clearance"/> of the segment, or of its end (the charge's path and its victim).</summary>
    private bool MateNearLine(FVector from, FVector to, float clearance)
    {
        if (World.FreeForAll) return false;
        FVector d = to - from;
        float len2 = d.SizeSquared();
        foreach (SPAWNDEFENSE mate in World.Level.DynamicActors<SPAWNDEFENSE>())
        {
            if (ReferenceEquals(mate, Pawn) || mate.bDeleteMe || mate.Health <= 0)
            {
                continue;
            }

            float t = len2 > 0f ? SvmMath.Clamp(((mate.Location - from) | d) / len2, 0f, 1f) : 0f;
            if ((from + d * t - mate.Location).SizeSquared() < clearance * clearance)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A living team mate within the spin's clearance.</summary>
    private bool MateNear(SPAWNDEFENSE merc)
    {
        if (World.FreeForAll) return false;
        foreach (SPAWNDEFENSE mate in World.Level.DynamicActors<SPAWNDEFENSE>())
        {
            if (!ReferenceEquals(mate, merc) && mate.Health > 0 && (mate.Location - merc.Location).Size() < AiK.MercSpinClearance)
            {
                return true;
            }
        }

        return false;
    }

    private bool TeammateInTheWay(FVector target) => MateInLine(AiSight.Eye(Pawn), target);

    private bool MateInLine(FVector eye, FVector target)
    {
        if (World.FreeForAll) return false;
        FVector d = target - eye;
        float len2 = d.SizeSquared();
        if (len2 <= 0f)
        {
            return false;
        }

        foreach (SPAWNDEFENSE mate in World.Level.DynamicActors<SPAWNDEFENSE>())
        {
            if (ReferenceEquals(mate, Pawn) || mate.bDeleteMe || mate.Health <= 0)
            {
                continue;
            }

            float t = ((mate.Location - eye) | d) / len2;
            if (t > 0f && t < 1f && (eye + d * t - mate.Location).SizeSquared() < AiK.FriendlyClearance * AiK.FriendlyClearance)
            {
                return true;
            }
        }

        return false;
    }

    private void Reload(ref AiPlan plan)
    {
        if (Goal != GEngage && Pawn.MyWeapon is SWeaponDefense { ClipAmmo: <= 0, Ammo: > 0 })
        {
            plan.Keys.bReload = 1;
        }
    }

    private void Investigate(float now, ref AiPlan plan)
    {
        if (_investigating is { } hidden && BehindSmoke(hidden))
        {
            WatchSmoke(hidden, now, ref plan);
            return;
        }

        if (_investigating is { Visible: true } shape)
        {
            // Inspect a shape before committing to an attack. Walking through it while waiting to identify it
            // let close spies pass behind the camera and made the merc miss its melee opportunity.
            if (!ReferenceEquals(shape, _shape))
            {
                _shape = shape;
                _shapeSince = now;
            }

            // Still not made out after a moment (a spy sitting in dim light held a merc staring for good): walk
            // up to it, the eyes on it, until it is close enough to tell.
            if (now - _shapeSince > AiK.ShapeStareSeconds && (shape.Position - Pawn.Location).Size() > 250f &&
                Follower.Graph.NearestNode(shape.Position, 0f, 300f) is >= 0 and var shapeNode)
            {
                MoveTo(Follower.Graph.Node(shapeNode).Floor, now, ref plan, sneak: false);
            }

            if (shape.Shimmers && now - _shapeSince > ProbeK.StareSeconds)
            {
                _shrugAt = shape.Position;
                _shrugUntil = now + ProbeK.ShrugSeconds;
                shape.Confidence = MathF.Min(shape.Confidence, 0.15f);
            }

            LookAt(shape.Position, ref plan);
            return;
        }

        _shape = null;

        if (_investigating is { } contact)
        {
            SearchRound(Search, contact, now, ref plan);
            return;
        }

        int node = Follower.Graph.NearestNode(_investigate + new FVector(0f, 0f, 60f), 0f, 300f);
        if (node < 0)
        {
            LookRound(now, ref plan, _investigate);
            return;
        }

        FVector floor = Follower.Graph.Node(node).Floor;
        if (_investigateArrived < 0f)
        {
            MoveTo(floor, now, ref plan, sneak: false);
            if (OpeningWay) return;
            if (Follower.Arrived || Follower.Failed || (Feet - floor).Size() < 80f)
            {
                _investigateArrived = now;
            }

            // Look where the noise was while closing in, once there is a line to it.
            if (World.LineOpen(AiSight.Eye(Pawn), _investigate + new FVector(0f, 0f, 40f)) && (Pawn.Location - _investigate).Size() < 900f)
            {
                LookAtPlace(_investigate, ref plan);
            }

            return;
        }

        LookRound(now, ref plan, _investigate);
    }

    /// <summary>One tick of a search round <paramref name="contact"/>; false when there is nothing left to look at.</summary>
    private bool SearchRound(AiSearch search, AiContact contact, float now, ref AiPlan plan)
    {
        if (!search.Next(contact, Pawn, Pc, Difficulty, now, out FVector searchFloor))
        {
            Follower.Clear();
            return !search.Finished;
        }

        if ((_searchFloor - searchFloor).SizeSquared() > 40f * 40f || !Follower.HasGoal)
        {
            _searchFloor = searchFloor;
            _investigateArrived = -1f;
        }

        FVector point = searchFloor + new FVector(0f, 0f, AiK.SpyCrouchHeight);
        if (_investigateArrived < 0f)
        {
            if (!MoveTo(searchFloor, now, ref plan, sneak: false))
            {
                search.SkipGoal();
                return true;
            }

            // Door handling owns the view as well as Use; watching the search spot prevents facing its button.
            if (OpeningWay) return true;

            if (Follower.Arrived || (Feet - searchFloor).Size() < 80f)
            {
                _investigateArrived = now;
            }
        }

        LookAtPlace(point, ref plan);
        if (_investigateArrived >= 0f && now - _investigateArrived > 1f)
        {
            LookRound(now, ref plan, point);
            if (now - _investigateArrived > 2f)
            {
                search.SkipGoal();
            }
        }

        return true;
    }

    /// <summary>Looks round a point of interest: a new direction every 1.5 to 3 s, biased toward <paramref name="focus"/>.</summary>
    private void LookRound(float now, ref AiPlan plan, FVector focus)
    {
        if (now >= _lookAt)
        {
            _lookAt = now + (1.5f + Bot.Random.FRand() * 1.5f) * Bot.Personality.Tempo;
            int toward = NavFollower.YawTo(Pawn.Location, focus) + Bot.Personality.AimYaw;
            int spreadUnits = (int)(Bot.Random.RandRange(-1f, 1f) * 20000f);
            _lookYaw = Bot.Random.FRand() < 0.5f ? (toward + 32768 + spreadUnits) & 0xFFFF : (toward + spreadUnits / 2) & 0xFFFF;
        }

        plan.Yaw = _lookYaw;
        plan.Pitch = 0;
        plan.Tolerance = 65536;
    }

    private void Frag(float now, ref AiPlan plan)
    {
        FRotator aim = _fragAim;
        if (_fragPhase < 2)
        {
            bool safe = _fragObjective is { } objective
                ? objective.bTriggering && !World.IsTaken(objective) &&
                  SolveFragAim(_fragTarget, _fragLauncher?.ProjectileDefaults, out aim, out _, out _, out _)
                // The spy died while the launcher was coming up: keep the grenade.
                : _fragPawn is not null && !AiMemory.IsDead(_fragPawn) && GrenadeAim(_fragTarget, out aim) && GrenadeBlastClear(_fragTarget);
            if (!safe)
            {
                _fragPhase = 4;
                _fragAt = now - 8f;
                return;
            }

            _fragAim = aim;
        }

        // Once AltFire is accepted, release and observe the actual use even if a teammate or door moves.
        // Retargeting/aborting now cannot recall the grenade and must not bypass its count or cooldown.
        plan.Yaw = aim.Yaw;
        plan.Pitch = aim.Pitch;
        plan.Tolerance = 65536;
        switch (_fragPhase)
        {
            case 0:
                int slot = GadgetSlot<SGadFragGrenade>(out _fragLauncher);
                if (slot < 0)
                {
                    return;
                }

                if (_fragObjective is { } alarm && !World.Teams[1].ReserveObjectiveFrag(alarm, Bot, now))
                {
                    _fragPhase = 4;
                    _fragAt = now - 8f;
                    return;
                }

                if (!ReferenceEquals(Pawn.SelectedGadget, _fragLauncher))
                {
                    plan.Keys.Press(AiCommand.SelectGadget, slot);
                }

                _fragCharge = _fragLauncher!.Charge;
                _fragPhase = 1;
                _fragPhaseAt = now;
                return;
            case 1:
                if (!ReferenceEquals(Pawn.SelectedGadget, _fragLauncher) || !GrenadeWeaponReady() ||
                    now - _fragPhaseAt < 0.3f || NavFollower.YawError(Pc.Rotation.Yaw & 0xffff, aim.Yaw & 0xffff) > (_fragObjective is null ? 1000 : 125) ||
                    NavFollower.YawError(Pc.Rotation.Pitch & 0xffff, aim.Pitch & 0xffff) > (_fragObjective is null ? 1000 : 125) ||
                    NavFollower.Horizontal(Pawn.Velocity) > 5f)
                {
                    if (now - _fragPhaseAt > 2f)
                    {
                        _fragPhase = 4;
                        _fragAt = now - 8f;
                    }

                    return;
                }

                if (_fragObjective is not null && !TryObjectiveArc(_fragTarget, _fragObjectivePoint, out _))
                {
                    _fragPhase = 4;
                    _fragAt = now - 8f;
                    return;
                }

                plan.Keys.Press(AiCommand.AltFire);
                plan.Keys.bAltFire = 1;
                _fragPhase = 2;
                _fragPhaseAt = now;
                return;
            case 2:
                // Release within 0.25 s: a full-strength throw.
                if (now - _fragPhaseAt < 0.1f)
                {
                    plan.Keys.bAltFire = 1;
                    return;
                }

                _fragPhase = 3;
                _fragPhaseAt = now;
                return;
            default:
                if (_fragPhase == 3 && _fragLauncher is { } thrown && thrown.Charge < _fragCharge)
                {
                    FragsThrown++;
                    _fragAt = now;
                    _fragPhase = 4;
                    return;
                }

                if (_fragPhase == 3 && now - _fragPhaseAt > 1.8f)
                {
                    _fragPhase = 4;
                    _fragAt = now - 8f;
                }

                return;
        }
    }

    /// <summary>The torch in the dark and motion tracking while searching, by the difficulty's gadget use.</summary>
    private void Lights(float now, ref AiPlan plan)
    {
        // The scope state ignores the torch and laser keys.
        if (!Difficulty.UsesGadgets || Pc.bBinocularVision)
        {
            return;
        }

        bool smokeShot = _target is { } target &&
            SmokeShot(target, now, out _, 7f);
        if (Pawn is SPAWNDEFENSE { TorcheLaser: { } laser } && now - _torchAt > .5f)
        {
            bool wantLaser = (smokeShot || ProbesWithLaser(now)) && LaserAllowed;
            if (wantLaser) _laserWantedAt = now;
            if (wantLaser ? !laser.bInUse : laser.bInUse && now - _laserWantedAt > MercAiK.LaserKeepSeconds)
            {
                plan.Keys.Press(AiCommand.GadLaserSwitch);
                _torchAt = now;
                return;
            }
        }
        int mode = AiSight.RendMapOf(Pc);
        // A sweep in EMF ends whatever he does next: he sees no uncloaked spy in it.
        if (mode == SGoggle.REN_EMFVision && EmfSweep(now, mode, ref plan)) return;
        if (smokeShot || _trapApproach) return;
        if (Refill(now, ref plan)) return;

        bool searching = Goal is GInvestigate or GRespond or GFinish or GAlarm;
        if (EmfSweep(now, mode, ref plan)) return;
        // A fight is no place for motion tracking, except for a spy whose body only the tracker shows, out of the torch's reach.
        bool fighting = Goal == GEngage;
        bool byTracker = fighting && _target is { BodyVisible: false } only && (only.Position - Pawn.Location).Size() > AiK.TorchReach;
        if ((now - _visionAt > 4f || (fighting || Goal == GFinish) && now - _visionAt > 0.75f) && !byTracker)
        {
            // Motion tracking for a noise (something moved there) and on some dark posts; the torch (normal view)
            // for a terminal alert, since a hacker stands still and motion tracking does not show it.
            // On the way to a noise only: once there (or with a shape in view) the search is by torch, since motion
            // tracking halves what the eye makes out and shows nothing of a spy who sits still.
            bool onTheWay = Goal == GInvestigate && _investigateArrived < 0f && _investigating is not { Visible: true } ||
                Goal == GAlarm && _alarmStage == AlarmStage.Run;
            // With the torch forbidden it is all he has in the dark.
            bool wantMotion = MotionAllowed && LikesVision && !fighting && (onTheWay || (Goal == GGuard && _guardMotion) || !TorchAllowed && searching &&
                _investigating is not { Visible: true }) &&
                World.LightAround(Feet) < 0.2f * Traits.Factor(AiTrait.Vision);
            if (wantMotion != (mode == SGoggle.REN_MotionTrackingVision) && plan.Keys.Command2 == AiCommand.None)
            {
                plan.Keys.Press(AiCommand.SwitchHeadset, 1);
                _visionAt = now;
                return;
            }
        }

        if (mode != SGoggle.REN_DynLight || now - _torchAt < 3f || Pawn is not SPAWNDEFENSE merc || merc.Torche is not { } torch)
        {
            return;
        }

        // On below 0.15, off only above 0.35, so the torch does not flicker at the edge of a light.
        // Dark where the merc stands or where it is looking (within the torch's reach): a merc in a lit corridor
        // lights the dark room it searches.
        float light = World.LightAround(Feet);
        FVector focus = Goal == GInvestigate ? (_investigating is not null ? _searchFloor : _investigate)
            : Goal == GRespond && Answered is { } terminal ? _leftHackSearchAt >= 0f && !_respondingAsCover ? _searchFloor : terminal.Location
            : Goal == GAlarm ? _alarmStage == AlarmStage.Search ? _searchFloor : _alarmFloor
            : Goal == GFinish && _downed is not null && Bot.Memory.Find(_downed) is { } body ? body.Position : Feet;
        if ((focus - Feet).SizeSquared() is > 1f and < AiK.TorchReach * AiK.TorchReach)
        {
            light = MathF.Min(light, World.LightAround(focus));
        }

        bool dark = light < (torch.bInUse ? 0.35f : 0.15f);
        bool wantTorch = TorchAllowed && dark && (searching || Goal == GEngage || _guardTorch);
        if (wantTorch) _torchWantedAt = now;
        // Kept lit for a while after its last use: switching it again and again gives him away.
        if (wantTorch ? !torch.bInUse : torch.bInUse && now - _torchWantedAt > MercAiK.TorchKeepSeconds)
        {
            plan.Keys.Press(AiCommand.GadTorcheSwitch);
            _torchAt = now;
        }
    }

    /// <summary>The place a spy was at a moment ago is in open view, and he is not to be seen there.</summary>
    private bool Vanished(AiContact c, float now)
    {
        FVector eye = AiSight.Eye(Pawn);
        return !c.Visible && now - c.LastConfirmedAt < MercAiK.VanishSeconds && (c.Position - eye).Size() < MercAiK.VanishRange &&
            AiSight.InView(c.Position - eye, Pc.Rotation, Pc.FovAngle) && World.LineOpen(eye, c.Position) && !World.SmokeBetween(eye, c.Position);
    }

    private bool EmfAllowed => !World.FreeForAll && Difficulty.UsesGadgets && Pc.GameReplicationInfo is not { bAvlb_MERC_EMFVision: false };

    private float _emfUntil = -100f, _emfNext;

    /// <summary>EMF sweeps begun (diagnostics).</summary>
    public int EmfSweeps { get; private set; }

    /// <summary>
    /// A short look through EMF, the one way to see a camo suit: where a spy in plain view was gone from one moment to
    /// the next, at a place behind something it sees through (<see cref="EmfWouldShow"/>), and now and then at the end
    /// of a search that shows nothing. EMF shows no spy whose electronics are
    /// off, so the look is short and the normal view comes back. True while it has the goggles.
    /// </summary>
    private bool EmfSweep(float now, int mode, ref AiPlan plan)
    {
        if (mode == SGoggle.REN_EMFVision)
        {
            bool shows = false;
            foreach (AiContact c in Bot.Memory.Contacts) shows |= c.Visible;
            if (shows) _emfUntil = MathF.Max(_emfUntil, now + MercAiK.EmfLoseSeconds);
            if (now >= _emfUntil && now - _visionAt > 0.6f && plan.Keys.Command2 == AiCommand.None)
            {
                plan.Keys.Press(AiCommand.SwitchHeadset, 2);
                _visionAt = now;
            }

            return true;
        }

        if (now < _emfNext || !LikesVision || Goal != GInvestigate || !EmfAllowed || plan.Keys.Command2 != AiCommand.None ||
            _investigating is not { } lost || lost.Visible && !lost.Shimmers)
        {
            return false;
        }

        _emfAtSpot = false;
        if (!lost.Shimmers && !Vanished(lost, now) && _investigateArrived < 0f && !EmfWouldShow(lost, now)) return false;
        plan.Keys.Press(AiCommand.SwitchHeadset, 2);
        _visionAt = now;
        _emfUntil = now + MercAiK.EmfSweepSeconds * (1f + (.5f * Traits.Lean(AiTrait.Vision)));
        _emfNext = _emfUntil + Bot.Random.RandRange(5f, 10f) / Traits.Factor(AiTrait.Vision);
        EmfSweeps++;
        return true;
    }
}
