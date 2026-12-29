using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Provenance;
using EK = OpenScct.Game.Equipment.K;

namespace OpenScct.Game.AI;

/// <summary>The gadget a spy bot is using (diagnostics and tests).</summary>
public enum SpyGadgetAct : byte
{
    None,
    Smoke,
    Flash,
    Chaff,
    Heartbeat,
    StickyCam,
    Snare,
    SpyBullet,
    Clone,
    MineHack,
}

/// <summary>
/// A spy bot's gadgets, played after the brain from what the bot knows (its memory, its own screen):
/// <list type="bullet">
/// <item><b>Smoke</b>: quick-launched at the feet when a merc shoots it or faces it close, or to cover the last steps
/// to a terminal with a merc about; thrown at a guard (it pops on him, he coughs, and faints after 6 s inside).</item>
/// <item><b>Flash-bang</b>: at a merc that faces the spy at close to mid range: quick-launched at the feet when
/// holstered (it pops at once and flashes every merc within 2500 uu that faces it with an open line), thrown at him
/// when the Shocker is out.</item>
/// <item><b>Chaff</b>: thrown at a merc guarding the target terminal, or quick-launched at the feet when a merc closes
/// in: within 300 uu of the burst his goggles go back to normal vision and his HUD is jammed for as long as he stays,
/// and his torch fails for 5 s. Against beams, sensors and laser mines: see SpyGadgets.Chaff.cs.</item>
/// <item><b>Heartbeat</b>: on the way to a terminal, or when the bot does not know where the mercs are, the sensor is
/// selected and the Shocker drawn for a short sweep; what the radar shows (every merc within 2200 uu in a 60 degree
/// cone of the view, through walls) goes into the memory.</item>
/// <item><b>Sticky cam</b>: shot onto a wall near a guard so that the gas point (192 uu in front of the cam, which
/// faces the spy after the entry) is where he stands; the bot watches through the cam (its sight then comes from the
/// cam, see <see cref="CamView"/>) and releases the gas when a merc comes within reach, then leaves the view.</item>
/// <item><b>Stun combo</b>: grenades at a merc the Shocker has just frozen, see SpyGadgets.Combo.cs.</item>
/// <item><b>Alarm snare, spy bullet, clone, mine hack</b>: see SpyGadgets.Decoys.cs.</item>
/// </list>
/// Everything goes through the keys: GadgetQuickChoice (holstered), SelectGadget, the fire-mode key to draw and
/// holster, AltFire for an aimed throw or a cam, Use for the gas. The difficulty's GadgetUse sets how readily and how
/// carefully (aim tolerance) the gadgets are used; every skill uses all of them.
/// </summary>
public sealed partial class SpyGadgets
{
    private static readonly SStickyCam s_camDefaults = new();

    private enum Step : byte
    {
        Idle,
        Quick,
        Select,
        Draw,
        Aim,
        Release,
        Scan,
        CamWait,
        CamView,
        CamLeave,
        Holster,
        Hack,
    }

    private readonly AiController _bot;
    private readonly List<(Pawn Pawn, float Until)> _blinded = new();
    private SBasePawn? _pawn;
    private SpyGadgetAct _act;
    private Step _step;
    private float _stepAt;
    private float _actAt;
    private SGadget? _gadget;
    private int _slot;
    private Pawn? _target;
    private FVector _aimPoint;
    private FRotator _aimRot;
    private bool _straight;
    private float _lastUsedBefore;
    private bool _drew;
    private bool _pressed;
    private bool _retried;
    private bool _unsure;
    private int _scanBaseYaw;
    private float _nextCheck;
    private float _nextSmoke;
    private float _nextFlash;
    private float _nextChaff;
    private float _nextScan;
    private SComputerObjectiveTrigger? _supportTerminal;
    private bool _supportThrown;
    private float _nextCam;
    private float _nextGuard;
    private float _gassedAt = -1f;
    private int _camDoses;
    private bool _usingHeld;
    private SComputerObjectiveTrigger? _coveredTerminal;

    public SpyGadgets(AiController bot)
    {
        _bot = bot ?? throw new ArgumentNullException(nameof(bot));
    }

    /// <summary>The gadget in use now.</summary>
    public SpyGadgetAct Active => _act;

    public int Smokes { get; private set; }

    public int Flashes { get; private set; }

    public int Scans { get; private set; }

    public int CamsPlaced { get; private set; }

    public int Gassings { get; private set; }

    /// <summary>True while the bot looks through a sticky cam (its screen is the cam's picture).</summary>
    public bool InCamView => _bot.Pawn is SPawnAttaque { UsedObject: SStickyCam { bDeleteMe: false } } &&
        GadgetStates.InStickyCamView(_bot.Controller);

    /// <summary>
    /// The view the bot's screen shows while it looks through its sticky cam: the cam's place and rotation. False
    /// outside the cam view (the pawn's own eye then).
    /// </summary>
    public bool CamView(out FVector eye, out FRotator view)
    {
        if (InCamView && _bot.Pawn!.UsedObject is SStickyCam cam)
        {
            eye = cam.Location;
            view = cam.Rotation;
            return true;
        }

        eye = default;
        view = default;
        return false;
    }

    /// <summary>The seconds a merc this bot flash-banged stays blind (a moment to slip past, hack or close in), or 0.</summary>
    public float BlindFor(Pawn merc, float now)
    {
        foreach ((Pawn p, float until) in _blinded)
        {
            if (ReferenceEquals(p, merc) && now < until)
            {
                return until - now;
            }
        }

        return 0f;
    }

    public void Reset()
    {
        ClearSupport();
        _act = SpyGadgetAct.None;
        _step = Step.Idle;
        _gadget = null;
        _target = null;
        _comboTarget = null;
        _drew = false;
        _usingHeld = false;
        _gassedAt = -1f;
        _blinded.Clear();
        _coveredTerminal = null;
        ResetDecoys();
    }

    /// <summary>Adjusts the brain's plan for this tick: carries on with a gadget in use, or picks one when due.</summary>
    public void Apply(ref AiPlan plan, float now)
    {
        if (_bot.Pawn is not SPawnAttaque spy || _bot.Brain is not SpyAi brain)
        {
            _act = SpyGadgetAct.None;
            return;
        }

        if (!ReferenceEquals(spy, _pawn))
        {
            _pawn = spy;
            Reset();
            _nextCheck = now + _bot.Personality.ScanDelay * .12f;
            _nextScan = now + _bot.Personality.ScanDelay;
        }

        if (_act != SpyGadgetAct.None)
        {
            Continue(spy, brain, now, ref plan);
            return;
        }

        // The cam was given up (a new goal, a hit) with its picture still on: out of it before anything else.
        if (GadgetStates.InStickyCamView(_bot.Controller))
        {
            _gadget = null;
            _act = SpyGadgetAct.StickyCam;
            Enter(Step.CamLeave, now);
            CamLeave(now, ref plan);
            return;
        }

        if (now < _nextCheck)
        {
            return;
        }

        _nextCheck = now + SpyGadgetK.CheckSeconds * _bot.Personality.Tempo;
        if (CanStart(spy, brain))
        {
            Decide(spy, brain, now, ref plan);
        }
    }

    // ---- choice ------------------------------------------------------------------------------------------------

    private bool CanStart(SBasePawn spy, SpyAi brain) =>
        _bot.Difficulty.GadgetUse >= SpyGadgetK.MinGadgetUse && spy.Physics == EPhysics.PHYS_Walking && spy.Health > 0 &&
        brain.Goal != SpyAi.GShock && !brain.AtTerminal && !brain.InMelee && _bot.TeamPlay.Goal == TeamGoal.None && !spy.bStickyShocking &&
        _bot.Controller.iDontUpdatePadInput == 0 && !GadgetStates.InStickyCamView(_bot.Controller);

    private bool Roll(float chance) => _bot.Random.FRand() < chance;

    private void Decide(SBasePawn spy, SpyAi brain, float now, ref AiPlan plan)
    {
        float use = _bot.Utility;
        bool holstered = spy.WeaponLoaded == 0;
        bool hurt = now - _bot.HurtAt < 1.5f;
        Pawn? merc = NearestSeen(spy, out float dist, out bool facing);
        // Unseen in the dark a burst at his feet would only tell the merc where to look.
        bool noticed = merc is not null ? brain.NoticedBy(merc, dist, facing, now) : hurt;

        // A merc who has the spy, or is about to, at close to mid range: flash him.
        if (merc is not null && noticed && facing && dist > SpyGadgetK.FlashMin && dist < SpyGadgetK.FlashMax && BlindFor(merc, now) <= 0f &&
            now >= _nextFlash && Roll(use * (hurt ? 0.9f : 0.6f)) && Slot(spy, out SGadFlashBang? flash) is >= 0 and var fs &&
            Ready(flash!, now))
        {
            if (holstered && QuickReady(now) && _bot.World.LineOpen(spy.Location, merc.Location))
            {
                StartQuick(SpyGadgetAct.Flash, fs, flash!, merc, now);
                return;
            }

            if (!holstered)
            {
                StartAimed(SpyGadgetAct.Flash, fs, flash!, merc, merc.Location, now);
                return;
            }
        }

        // Shot at, or a merc facing it close: smoke at the feet to break the line.
        if ((hurt || (noticed && facing && dist < SpyGadgetK.SmokeDefendRange)) && holstered && QuickReady(now) &&
            now >= _nextSmoke && !_bot.World.InSmoke(spy.Location) && Roll(use * 0.7f) &&
            Slot(spy, out SGadSmokeGrenade? smoke) is >= 0 and var ss && Ready(smoke!, now))
        {
            StartQuick(SpyGadgetAct.Smoke, ss, smoke!, merc, now);
            return;
        }

        // A merc closing in: chaff at the feet jams him when he comes within 300 uu.
        if (merc is not null && dist < SpyGadgetK.ChaffCloseRange && holstered && QuickReady(now) && now >= _nextChaff &&
            Closing(merc, spy) && Roll(use * 0.5f) && Slot(spy, out SGadChaffeGrenade? chaff) is >= 0 and var cs && Ready(chaff!, now))
        {
            StartQuick(SpyGadgetAct.Chaff, cs, chaff!, merc, now);
            return;
        }

        if (SendClone(spy, brain, merc, dist, noticed && facing, hurt, now)) return;

        // Everything below takes a second or more on the spot with both hands: not with a merc after him.
        if (brain.Hunted || noticed && facing) return;
        if (!hurt && StartMineHack(spy, brain, merc, dist, facing, now)) return;
        if (!hurt && (SetSnare(spy, brain, merc, dist, facing, now) || MarkMerc(spy, brain, merc, dist, facing, now))) return;

        // A merc standing or strolling with his eyes elsewhere: the sleep cam, whatever the spy was on its way to.
        if (!hurt && brain.Goal is SpyAi.GHack or SpyAi.GIdle or SpyAi.GObjective or SpyAi.GHide && SleepCam(spy, now)) return;

        if (!hurt && (merc is null || !facing || dist > 650f) && TryPairedSmoke(spy, brain, now)) return;

        if (brain.Goal is SpyAi.GHack or SpyAi.GIdle && merc is null || brain.Goal == SpyAi.GHack && merc is not null && !facing)
        {
            if (GuardPlay(spy, brain, now))
            {
                return;
            }
        }

        // The last steps to a terminal with a merc about: a smoke at the feet covers the hack.
        if (brain.Goal == SpyAi.GHack && brain.Target is { } t && !ReferenceEquals(t, _coveredTerminal) &&
            (t.Location - spy.Location).Size() < SpyGadgetK.CoverHackRange && holstered && QuickReady(now) && now >= _nextSmoke &&
            !_bot.World.InSmoke(spy.Location) && MercKnownWithin(spy.Location, SpyGadgetK.CoverHackMercRange, 0.4f) &&
            Roll(use * 0.5f) && Slot(spy, out SGadSmokeGrenade? cover) is >= 0 and var cv && Ready(cover!, now))
        {
            _coveredTerminal = t;
            StartQuick(SpyGadgetAct.Smoke, cv, cover!, null, now);
            return;
        }

        // The heartbeat on the way to a terminal, or when the bot does not know where the mercs are.
        if (merc is null && now >= _nextScan && brain.Goal is SpyAi.GHack or SpyAi.GIdle &&
            Slot(spy, out SGadHeartBeatSensor? hb) is >= 0 and var hs)
        {
            bool unsure = !MercKnownWithin(spy.Location, float.MaxValue, 0.3f);
            float toTarget = brain.Target is { } tt ? (tt.Location - spy.Location).Size() : float.MaxValue;
            if (unsure || toTarget is > SpyGadgetK.ScanMinRange and < SpyGadgetK.ScanMaxRange)
            {
                if (Roll(_bot.Difficulty.GadgetUse * _bot.Personality.HeartbeatLikelihood))
                    StartScan(hs, hb!, brain, unsure, now);
                else
                    _nextScan = now + _bot.Random.RandRange(1f, 2.5f) * _bot.Personality.Tempo;
            }
        }
    }

    private bool TryPairedSmoke(SBasePawn spy, SpyAi brain, float now)
    {
        if (now < _nextSmoke ||
            Slot(spy, out SGadSmokeGrenade? smoke) is not (>= 0 and var slot) || !Ready(smoke!, now)) return false;

        var world = _bot.World;
        foreach (AiController mate in world.Bots)
        {
            if (ReferenceEquals(mate, _bot) || mate.Team != 0 || mate.Held || mate.Stopped || mate.Route is not null ||
                mate.Pawn is not SPawnAttaque { Health: > 0, bLyingOnGround: false } hacker ||
                mate.Brain is not SpyAi { ApproachingHack: true, Target: { } terminal } ||
                (hacker.Location - terminal.Location).SizeSquared() > 650f * 650f ||
                ReferenceEquals(brain.Target, terminal) && (spy.Location - terminal.Location).SizeSquared() < 170f * 170f ||
                !brain.HackUseSpot(terminal, out FVector floor)) continue;

            AiContact? threat = null;
            foreach (AiContact c in _bot.Memory.Contacts)
            {
                if (c.Pawn is SPAWNDEFENSE && c.Confidence >= .5f && now - c.Time < 4f &&
                    (c.Position - terminal.Location).SizeSquared() < 950f * 950f &&
                    (threat is null || c.Confidence > threat.Confidence)) threat = c;
            }
            if (threat is null) continue;

            // Screen the line from the guard's last credible position to the hacker's approach.
            FVector delta = threat.Position - floor;
            FVector along = new FVector(delta.X, delta.Y, 0).SafeNormal();
            FVector screen = floor + along * 135f + new FVector(0, 0, 40f);
            FVector eye = AiSight.Eye(spy);
            float distance = (screen - eye).Size();
            if (distance is < 250f or > 1000f || MathF.Abs(screen.Z - eye.Z) > 200f ||
                world.InSmoke(screen, 40f) || !world.LineOpen(eye, screen) ||
                !world.Teams[0].ReserveSmoke(terminal, mate, _bot, screen, now)) continue;

            _supportTerminal = terminal;
            _supportThrown = false;
            StartAimed(SpyGadgetAct.Smoke, slot, smoke!, null, screen, now);
            return true;
        }

        return false;
    }

    private Pawn? _sleepRolledFor;
    private float _sleepLookAt = -100f;
    private float _sleepRollUntil = -100f;
    private bool _sleepRollOk;
    private float _gasInReachAt = -1f;

    /// <summary>
    /// The sleep cam as players use it: whenever a merc the spy sees (or saw a moment ago) stands or strolls within
    /// the cam's range and is not looking at the spy, a sticky cam goes on a wall whose gas point reaches him, and the
    /// gas is let off at once. One roll per merc per <see cref="SpyGadgetK.SleepRollSeconds"/>, likelier with skill.
    /// </summary>
    private bool SleepCam(SBasePawn spy, float now)
    {
        if (now < _nextCam || Slot(spy, out SGadStickyCam? cam) is not (>= 0 and var slot) || !HasCharge(cam!) || !Ready(cam!, now))
        {
            return false;
        }

        AiContact? best = null;
        float bestD = float.MaxValue;
        foreach (AiContact c in _bot.Memory.Contacts)
        {
            // merc that way, and a cam on the spot gasses him when he is, or walks, within reach. One it has seen
            // must be on his feet, without a mask and not running.
            if (c.Pawn is not SPAWNDEFENSE m || c.Pose is { OnFeet: false } ||
                !(c.Visible && c.Confirmed || c.Confidence > 0.5f && now - c.Time < SpyGadgetK.SleepFreshSeconds) ||
                c.BodyVisible && (m.bGasMask || c.Velocity.Size() > SpyGadgetK.SleepMaxSpeed))
            {
                continue;
            }

            FVector to = spy.Location - c.Position;
            float d = to.Size();
            if (d < SpyGadgetK.SleepMin || d > SpyGadgetK.SleepMax)
            {
                continue;
            }

            // Looking this way from close: he shoots before the cam is on the wall.
            bool faces = c.Visible && d > 1f && (to | m.Rotation.Vector()) / d > 0.75f;
            if (faces && d < SpyGadgetK.SleepFacedMin)
            {
                continue;
            }

            if (d < bestD)
            {
                bestD = d;
                best = c;
            }
        }

        if (best is null)
        {
            return false;
        }

        if (!ReferenceEquals(best.Pawn, _sleepRolledFor) || now >= _sleepRollUntil)
        {
            _sleepRolledFor = best.Pawn;
            _sleepRollUntil = now + SpyGadgetK.SleepRollSeconds;
            _sleepRollOk = Roll(SpyGadgetK.SleepBaseChance + SpyGadgetK.SleepSkillChance * _bot.Utility);
        }

        // A wall for it is looked for once a second while the roll stands (33 traces a look). A merc only believed
        // there is given a wider fit: the cam is watched until he walks into the gas.
        if (!_sleepRollOk || now < _sleepLookAt)
        {
            return false;
        }

        _sleepLookAt = now + 1f;
        bool seen = best.Visible && best.Confirmed;
        if (!FindCamSpot(spy, cam!, CamTarget(best), out FRotator aim, seen ? SpyGadgetK.CamFit : SpyGadgetK.CamFitBelieved))
        {
            return false;
        }

        // One try per roll: a cam that finds no wall, or misses, is not shot again at once.
        _sleepRollOk = false;
        StartCam(slot, cam!, best.Pawn, aim, now);
        return true;
    }

    private void ClearSupport()
    {
        if (!_supportThrown && _supportTerminal is { } terminal) _bot.World.Teams[0].CancelSmoke(terminal, _bot);
        _supportTerminal = null;
        _supportThrown = false;
    }

    /// <summary>
    /// A merc guarding the target terminal (a believed position near it): a sticky cam with gas where he stands, a
    /// chaff grenade at his feet, or a smoke grenade at him.
    /// </summary>
    private bool GuardPlay(SBasePawn spy, SpyAi brain, float now)
    {
        if (now < _nextGuard || brain.Target is not { } terminal)
        {
            return false;
        }

        AiContact? guard = null;
        foreach (AiContact c in _bot.Memory.Contacts)
        {
            if (c.Pawn is SPAWNDEFENSE && c.Confidence > 0.5f && (c.Position - terminal.Location).Size() < SpyGadgetK.GuardRange &&
                (guard is null || c.Confidence > guard.Confidence))
            {
                guard = c;
            }
        }

        if (guard is null)
        {
            return false;
        }

        FVector at = guard.Position;
        float d = (at - spy.Location).Size();
        if (d < SpyGadgetK.GuardMin || d > SpyGadgetK.GuardMax)
        {
            return false;
        }

        _nextGuard = now + SpyGadgetK.GuardPause;
        float use = _bot.Utility;
        bool moving = guard.BodyVisible && guard.Velocity.Size() > 120f;

        // A cam whose gas point lands on the guard's spot.
        if (!moving && now >= _nextCam && Roll(use * 0.6f) && Slot(spy, out SGadStickyCam? cam) is >= 0 and var camSlot &&
            HasCharge(cam!) && Ready(cam!, now) && FindCamSpot(spy, cam!, CamTarget(guard), out FRotator camAim))
        {
            StartCam(camSlot, cam!, guard.Pawn, camAim, now);
            return true;
        }

        bool line = _bot.World.LineOpen(AiSight.Eye(spy), at);
        if (!line)
        {
            return false;
        }

        if (now >= _nextChaff && Roll(use * 0.5f) && Slot(spy, out SGadChaffeGrenade? chaff) is >= 0 and var chaffSlot && Ready(chaff!, now))
        {
            // At his feet, a little short (it bounces on).
            FVector feet = at - new FVector(0f, 0f, guard.Pose?.CollisionHeight ?? AiK.StandingHeight) + (spy.Location - at).SafeNormal() * 60f;
            StartAimed(SpyGadgetAct.Chaff, chaffSlot, chaff!, guard.Pawn, feet, now);
            return true;
        }

        if (guard.Visible && !((SBasePawn)guard.Pawn).bGasMask && now >= _nextSmoke && d < SpyGadgetK.SmokeAtGuardMax &&
            Roll(use * 0.5f) && Slot(spy, out SGadSmokeGrenade? smoke) is >= 0 and var smokeSlot && Ready(smoke!, now))
        {
            StartAimed(SpyGadgetAct.Smoke, smokeSlot, smoke!, guard.Pawn, at, now);
            return true;
        }

        return false;
    }

    /// <summary>The nearest merc the bot sees now (confirmed), and whether it faces the spy.</summary>
    private Pawn? NearestSeen(SBasePawn spy, out float distance, out bool facing)
    {
        Pawn? best = null;
        distance = float.MaxValue;
        facing = false;
        foreach (AiContact c in _bot.Memory.Contacts)
        {
            if (!c.Visible || !c.Confirmed || c.Pawn is not SPAWNDEFENSE)
            {
                continue;
            }

            FVector to = spy.Location - c.Pawn.Location;
            float d = to.Size();
            if (d < distance)
            {
                best = c.Pawn;
                distance = d;
                facing = d < 1f || (to | c.Pawn.Rotation.Vector()) / d > SpyGadgetK.FacingCos;
            }
        }

        return best;
    }

    private static bool Closing(Pawn merc, SBasePawn spy)
    {
        FVector to = (spy.Location - merc.Location).SafeNormal();
        return (merc.Velocity | to) > SpyGadgetK.ClosingSpeed;
    }

    private bool MercKnownWithin(FVector at, float range, float confidence)
    {
        foreach (AiContact c in _bot.Memory.Contacts)
        {
            if (c.Pawn is SPAWNDEFENSE && c.Confidence > confidence && (c.Position - at).Size() < range)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The quick launch is allowed: no fire-mode press pending and 2 s since the last one.</summary>
    private bool QuickReady(float now) =>
        _bot.Controller.fDateFireMode == 0f && now > _bot.Controller.fDateLaunchedLastQuickGadget + EK.QuickLaunchCooldown + 0.1f;

    private static bool HasCharge(SGadget g) => g.Charge > 0 || g.Charge == EK.UnlimitedCharge;

    private static bool Ready(SGadget g, float now) => HasCharge(g) && now - g.LastUsed >= g.RefireRate;

    /// <summary>
    /// The slot (0 to 3, as the gadget keys count) of the first gadget of type <typeparamref name="T"/>, or -1; only
    /// the team's slots count (STeamInfo.iNBGadgets).
    /// </summary>
    private int Slot<T>(SBasePawn pawn, out T? gadget) where T : SGadget
    {
        int slot = 0;
        int slots = PawnInventory.TeamSlots(pawn);
        for (SGadget? g = pawn.MyGadget; g is not null && slot < slots; g = g.MyGadget)
        {
            if (!PawnInventory.IsSelectable(g))
            {
                continue;
            }

            if (g is T t && !g.bDeleteMe)
            {
                gadget = t;
                return slot;
            }

            slot++;
        }

        gadget = null;
        return -1;
    }

    // ---- starting -------------------------------------------------------------------------------------------------

    private void Begin(SpyGadgetAct act, Step step, int slot, SGadget gadget, Pawn? target, float now)
    {
        _act = act;
        _step = step;
        _stepAt = now;
        _actAt = now;
        _slot = slot;
        _gadget = gadget;
        _target = target;
        _drew = false;
        _pressed = false;
        _retried = false;
        _device = null;
        _onTheRun = false;
        _lastUsedBefore = gadget.LastUsed;
    }

    private void StartQuick(SpyGadgetAct act, int slot, SGadget gadget, Pawn? target, float now) =>
        Begin(act, Step.Quick, slot, gadget, target, now);

    private void StartAimed(SpyGadgetAct act, int slot, SGadget gadget, Pawn? target, FVector point, float now)
    {
        Begin(act, Step.Select, slot, gadget, target, now);
        _aimPoint = point;
        _straight = false;
    }

    private void StartScan(int slot, SGadHeartBeatSensor sensor, SpyAi brain, bool unsure, float now)
    {
        Begin(SpyGadgetAct.Heartbeat, Step.Select, slot, sensor, null, now);
        _unsure = unsure;
        FVector eye = AiSight.Eye(_bot.Pawn!);
        _scanBaseYaw = brain.Target is { } t && !unsure ? (t.Location - eye).Rotation().Yaw & 0xFFFF : _bot.Controller.Rotation.Yaw & 0xFFFF;
    }

    private void StartCam(int slot, SGadStickyCam cam, Pawn guard, FRotator aim, float now)
    {
        Begin(SpyGadgetAct.StickyCam, Step.Select, slot, cam, guard, now);
        _aimRot = aim;
        _straight = true;
        _gassedAt = -1f;
        _gasInReachAt = -1f;
        _camDoses = -1;
    }

    /// <summary>How unpractised the bot is with the cam: 1 with no gadget skill, 0 at full skill.</summary>
    private float CamClumsiness => SvmMath.Clamp(1f - _bot.Utility, 0f, 1f);

    // ---- carrying on ----------------------------------------------------------------------------------------------

    private void Continue(SBasePawn spy, SpyAi brain, float now, ref AiPlan plan)
    {
        if (spy.Health > 0 && _step == Step.CamLeave)
        {
            Scrub(ref plan);
            CamLeave(now, ref plan);
            return;
        }

        if (spy.Health <= 0 || _gadget is null || _gadget.bDeleteMe)
        {
            Finish(now, 1f);
            return;
        }

        bool inCam = GadgetStates.InStickyCamView(_bot.Controller);

        // The shocker, a melee move or a hack takes over (not while the cam view is on: it is left first).
        // A combo begins in the shock itself and goes on from it.
        if (!inCam && _step is not Step.CamLeave and not Step.Holster &&
            (brain.Goal == SpyAi.GShock && _comboTarget is null || brain.AtTerminal || brain.InMelee))
        {
            Finish(now, 1f);
            return;
        }

        // Hit, or a merc after him (not the one he has just frozen), in the middle of a sensor sweep, a cam or an aimed throw: dropped, he runs. The brain
        // holsters the gun on the way.
        if (_step is Step.Select or Step.Draw or Step.Aim or Step.Scan or Step.CamWait or Step.Hack &&
            (brain.HitSince(_actAt, now) || brain.Hunted && _act != SpyGadgetAct.Flash && _comboTarget is null))
        {
            Finish(now, 3f);
            return;
        }

        if (now - _actAt > Timeout() && _step != Step.CamLeave)
        {
            if (inCam)
            {
                Enter(Step.CamLeave, now);
            }
            else if (_step != Step.Holster && _drew)
            {
                Enter(Step.Holster, now);
            }
            else
            {
                Finish(now, 3f);
                return;
            }
        }

        Scrub(ref plan);
        switch (_step)
        {
            case Step.Quick:
                Quick(spy, now, ref plan);
                break;
            case Step.Select:
                Select(spy, now, ref plan);
                break;
            case Step.Draw:
                Draw(spy, now, ref plan);
                break;
            case Step.Aim:
                Aim(spy, now, ref plan);
                break;
            case Step.Release:
                Release(spy, brain, now, ref plan);
                break;
            case Step.Scan:
                Scan(spy, now, ref plan);
                break;
            case Step.CamWait:
                CamWait(spy, now, ref plan);
                break;
            case Step.CamView:
                CamWatch(spy, now, ref plan);
                break;
            case Step.CamLeave:
                CamLeave(now, ref plan);
                break;
            case Step.Holster:
                Holster(spy, now, ref plan);
                break;
            case Step.Hack:
                HackMine(spy, now, ref plan);
                break;
        }
    }

    private float Timeout() => _act switch
    {
        SpyGadgetAct.StickyCam => SpyGadgetK.CamSetupSeconds + SpyGadgetK.CamWatchSeconds,
        SpyGadgetAct.Heartbeat => SpyGadgetK.ScanSeconds + 4f,
        SpyGadgetAct.MineHack => SpyGadgetK.HackSeconds,
        _ => 5f,
    };

    private void Enter(Step step, float now)
    {
        _step = step;
        _stepAt = now;
        _pressed = false;
        _retried = false;
    }

    /// <summary>The gadget is done: a pause before the same kind again (longer after a failure).</summary>
    private void Finish(float now, float pause)
    {
        switch (_act)
        {
            case SpyGadgetAct.Smoke:
                _nextSmoke = now + pause;
                break;
            case SpyGadgetAct.Flash:
                _nextFlash = now + pause;
                break;
            case SpyGadgetAct.Chaff:
                _nextChaff = now + pause;
                break;
            case SpyGadgetAct.Heartbeat:
                _nextScan = now + pause * _bot.Personality.Tempo / _bot.Personality.Curiosity * _bot.Random.RandRange(.8f, 1.2f);
                break;
            case SpyGadgetAct.StickyCam:
                _nextCam = now + pause;
                break;
            case SpyGadgetAct.Snare:
                _nextSnare = now + MathF.Max(pause, _decoyDone ? SpyGadgetK.SnarePause : 6f);
                break;
            case SpyGadgetAct.SpyBullet:
                _nextBullet = now + MathF.Max(pause, 4f);
                break;
            case SpyGadgetAct.Clone:
                _nextClone = now + pause;
                break;
            case SpyGadgetAct.MineHack:
                _nextHack = now + MathF.Max(pause, 1f);
                break;
        }

        _decoyDone = false;

        // A route followed while standing still for a while is planned afresh.
        if (now - _actAt > 1f)
        {
            _bot.Brain?.Follower.Clear();
        }

        ClearSupport();
        _act = SpyGadgetAct.None;
        _step = Step.Idle;
        _gadget = null;
        _target = null;
        _comboTarget = null;
        _drew = false;
        _usingHeld = false;
    }

    /// <summary>The brain's gadget keys are dropped while a gadget is in use (this class owns them then).</summary>
    private static void Scrub(ref AiPlan plan)
    {
        plan.Keys.bFireMode = 0;
        plan.Keys.bAltFire = 0;
        plan.Keys.bFire = 0;
        if (IsGadgetCommand(plan.Keys.Command2))
        {
            plan.Keys.Command2 = AiCommand.None;
        }

        if (IsGadgetCommand(plan.Keys.Command1))
        {
            plan.Keys.Command1 = plan.Keys.Command2;
            plan.Keys.Arg1 = plan.Keys.Arg2;
            plan.Keys.Command2 = AiCommand.None;
        }
    }

    private static bool IsGadgetCommand(AiCommand c) =>
        c is AiCommand.Fire or AiCommand.AltFire or AiCommand.GadgetQuickChoice or AiCommand.SelectGadget;

    private static void StandStill(ref AiPlan plan)
    {
        plan.Keys.BT_Up = 0;
        plan.Keys.BT_Down = 0;
        plan.Keys.BT_Left = 0;
        plan.Keys.BT_Right = 0;
        plan.MoveYaw = null;
        plan.Crouched = null;
    }

    /// <summary>The quick launch (GadgetQuickChoice, holstered): stand still until the grenade leaves the hand.</summary>
    private void Quick(SBasePawn spy, float now, ref AiPlan plan)
    {
        // The launch needs no stand: on the run the grenade drops behind him, between him and the merc.
        bool run = _onTheRun || _act != SpyGadgetAct.Clone && _bot.Brain is SpyAi { Hunted: true, Goal: SpyAi.GEvade } && plan.Keys.Moving;
        if (!run) StandStill(ref plan);
        if (_act == SpyGadgetAct.Clone)
        {
            // It runs the way the spy looks.
            plan.Yaw = _cloneYaw;
            plan.Pitch = 0;
            plan.Tolerance = 65536;
            if (!_pressed && NavFollower.YawError(_bot.Controller.Rotation.Yaw & 0xFFFF, _cloneYaw) > SpyGadgetK.CloneAim &&
                now - _stepAt < SpyGadgetK.CloneTurnSeconds) return;
            if (!_pressed) _stepAt = now;
        }
        else if (!run && _target is not null && _bot.Memory.Find(_target) is { } contact)
        {
            LookAt(contact.Position, ref plan);
        }

        if (!_pressed)
        {
            plan.Keys.Press(AiCommand.GadgetQuickChoice, _slot);
            _pressed = true;
            return;
        }

        if (Thrown())
        {
            Count();
            Finish(now, Pause());
            return;
        }

        if (now - _stepAt > SpyGadgetK.QuickWaitSeconds || spy.WeaponLoaded != 0)
        {
            Finish(now, 2f);
        }
    }

    /// <summary>SelectGadget on the slot until it is the selected one.</summary>
    private void Select(SBasePawn spy, float now, ref AiPlan plan)
    {
        if (ComboWaits(now, ref plan)) return;
        if (ReferenceEquals(spy.SelectedGadget, _gadget))
        {
            if (_act == SpyGadgetAct.MineHack)
            {
                Enter(Step.Hack, now);
                return;
            }

            Enter(Step.Draw, now);
            Draw(spy, now, ref plan);
            return;
        }

        if (now - _stepAt > 0.8f)
        {
            Finish(now, 3f);
            return;
        }

        // One press, and once more if the first was refused.
        if (!_pressed || now - _stepAt > 0.4f && _gadget is not null && !_retried)
        {
            _retried = _pressed;
            _pressed = true;
            plan.Keys.Press(AiCommand.SelectGadget, _slot);
        }
    }

    /// <summary>The Shocker out: the fire-mode key held past half a second (no laser), then wait for the draw.</summary>
    [Provenance(ProvenanceKind.Decoded, "spy-shocker.md rule 1: a 0.5 s hold draws without the laser")]
    private void Draw(SBasePawn spy, float now, ref AiPlan plan)
    {
        if (spy.WeaponLoaded != 0 && !spy.bWeaponTransit)
        {
            Enter(_act == SpyGadgetAct.Heartbeat ? Step.Scan : Step.Aim, now);
            return;
        }

        if (spy.WeaponLoaded == 0 && now - _stepAt < EvasionK.HoldDrawSeconds)
        {
            plan.Keys.bFireMode = 1;
            _drew = true;
        }

        if (_act != SpyGadgetAct.Heartbeat)
        {
            StandStill(ref plan);
        }

        if (now - _stepAt > 2f)
        {
            Enter(Step.Holster, now);
        }
    }

    /// <summary>Turns to the aim and lets fly once it is close enough (a careless bot fires sooner).</summary>
    private void Aim(SBasePawn spy, float now, ref AiPlan plan)
    {
        StandStill(ref plan);
        if (!ReferenceEquals(spy.SelectedGadget, _gadget))
        {
            Enter(Step.Holster, now);
            return;
        }

        if (_act is SpyGadgetAct.Snare or SpyGadgetAct.SpyBullet)
        {
            AimShot(spy, now, ref plan);
            return;
        }

        if (_straight && !_pressed)
        {
            // Drawing and stopping took time. Replan from the current stance and the target's latest contact.
            _pressed = true;
            if (_gadget is not SGadStickyCam cam || _target is null || _bot.Memory.Find(_target) is not { } contact ||
                !FindCamSpot(spy, cam, CamTarget(contact), out _aimRot, contact.BodyVisible ? SpyGadgetK.CamFit : SpyGadgetK.CamFitBelieved))
            {
                Enter(Step.Holster, now);
                return;
            }
        }

        if (_device is not null && !_pressed)
        {
            // The stance has changed since the shot was planned.
            _pressed = true;
            if (!SpySecurity.Active(_device) || !AimChaff(spy, _device, _aimPoint, out _aimRot, out _landing))
            {
                Enter(Step.Holster, now);
                return;
            }
        }

        FRotator aim = _straight || _device is not null ? _aimRot : ThrowAim(spy);
        plan.Yaw = aim.Yaw & 0xFFFF;
        plan.Pitch = aim.Pitch;
        plan.Tolerance = 65536;
        FRotator view = _bot.Controller.Rotation;
        int yawErr = NavFollower.YawError(view.Yaw & 0xFFFF, aim.Yaw & 0xFFFF);
        int pitchErr = Math.Abs(Wrap(view.Pitch) - Wrap(aim.Pitch));
        float tolerance = (_straight ? SpyGadgetK.CamAimDegrees : SpyGadgetK.ThrowAimDegrees + (1f - _bot.Difficulty.GadgetUse) * 3f) * (65536f / 360f);
        // Lining a cam up takes a beginner most of a second; a practised player shoots as the sight arrives.
        if (_straight && now - _stepAt < SpyGadgetK.CamAimSeconds * CamClumsiness)
        {
            return;
        }

        // A quick cam only takes the shot once the launcher is on aim.
        if (_straight && (yawErr > tolerance || pitchErr > tolerance))
        {
            if (now - _stepAt > 1.5f) Enter(Step.Holster, now);
            return;
        }

        if (_straight && _gadget is SGadStickyCam launcher &&
            (_target is null || _bot.Memory.Find(_target) is not { } target ||
             spy.MyWeapon is not { } weapon || !TryCamFit(spy, launcher, CombatServices.Ports(launcher).BoneCoords(weapon, SWeaponDefense.FxBone),
                 CamTarget(target), out float fit) || target.BodyVisible && fit >= EK.StickyGasRadiusSquared))
        {
            Enter(Step.Holster, now);
            return;
        }

        if (yawErr <= tolerance && pitchErr <= tolerance || now - _stepAt > 1.5f)
        {
            _lastUsedBefore = _gadget!.LastUsed;
            plan.Keys.Press(AiCommand.AltFire);
            plan.Keys.bAltFire = _straight ? (byte)0 : (byte)1;
            Enter(Step.Release, now);
        }
    }

    /// <summary>The key let go (a tap under 0.25 s throws at full strength); a cam goes on the press.</summary>
    private void Release(SBasePawn spy, SpyAi brain, float now, ref AiPlan plan)
    {
        StandStill(ref plan);
        plan.Yaw = null;
        plan.Pitch = _bot.Controller.Rotation.Pitch;
        if (Thrown())
        {
            Count();
            if (_supportTerminal is not null) _supportThrown = true;
            if (_comboTarget is { } stunned)
            {
                ComboThrown(spy, brain, stunned, now);
                return;
            }

            if (_act == SpyGadgetAct.StickyCam)
            {
                Enter(Step.CamWait, now);
                return;
            }

            Enter(Step.Holster, now);
            return;
        }

        if (now - _stepAt > 0.6f)
        {
            if (_act == SpyGadgetAct.StickyCam)
            {
                _nextCam = now + 15f;
            }

            Enter(Step.Holster, now);
        }
    }

    /// <summary>The heartbeat sweep: the view turns over the cone while the walk goes on; the radar feeds memory.</summary>
    private void Scan(SBasePawn spy, float now, ref AiPlan plan)
    {
        float t = now - _stepAt;
        float length = _unsure ? SpyGadgetK.ScanSeconds * 1.5f : SpyGadgetK.ScanSeconds;
        if (t > length || !ReferenceEquals(spy.SelectedGadget, _gadget) || spy.WeaponLoaded == 0)
        {
            Scans++;
            Enter(Step.Holster, now);
            return;
        }

        int sweep = _unsure ? (int)(65536f * t / length) : (int)((t / length * 2f - 1f) * SpyGadgetK.ScanHalfSweep);
        if (plan.Keys.BT_Up != 0 && plan.Yaw is { } moving && plan.MoveYaw is null)
        {
            plan.MoveYaw = moving;
        }

        plan.Yaw = (_scanBaseYaw + sweep) & 0xFFFF;
        plan.Pitch = 0;
        plan.Tolerance = 65536;
        Sense(spy, now);
    }

    /// <summary>
    /// What the sensor's radar shows: every merc within its range in the cone of the view (no wall or team test,
    /// spec/equipment/heartbeat-sensor.md rule 2), as a position on the radar.
    /// </summary>
    private void Sense(SBasePawn spy, float now)
    {
        if (_gadget is not SGadHeartBeatSensor sensor)
        {
            return;
        }

        FVector view = _bot.Controller.Rotation.Vector();
        float range2 = sensor.fDetectionDistance * sensor.fDetectionDistance;
        foreach (Pawn p in _bot.Enemies)
        {
            if (p is not SPAWNDEFENSE)
            {
                continue;
            }

            FVector d = p.Location - spy.Location;
            if (d.SizeSquared() >= range2 || (view | d.SafeNormal()) <= sensor.fDemiAngle)
            {
                continue;
            }

            // The radar's scale blurs a little with distance.
            float blur = d.Size() * SpyGadgetK.RadarBlur;
            FVector at = p.Location + new FVector(_bot.Random.RandRange(-blur, blur), _bot.Random.RandRange(-blur, blur), 0f);
            _bot.Memory.Report(p, at, now, SpyGadgetK.SensorConfidence, AiContactSource.Sensed);
        }
    }

    /// <summary>
    /// The cam fired: wait for the cam view. The smooth entry ends in the camera code of the player's machine when the
    /// view reaches the cam (within 80 uu at 2000 uu/s); a server bot draws no camera, so the arrival comes after that
    /// flight time.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "PlayerCalcView.SmoothToStickyView (camera.md rule 4.4): 2000 uu/s, arrival within 80 uu")]
    private void CamWait(SBasePawn spy, float now, ref AiPlan plan)
    {
        StandStill(ref plan);
        plan.Yaw = null;
        SPlayerController pc = _bot.Controller;
        if (pc.IsInState(GadgetStates.s_UseObject_StickyCam))
        {
            Enter(Step.CamView, now);
            return;
        }

        if (pc.IsInState(GadgetStates.s_UseObject_StickyCam_SmoothToPosition) && spy.UsedObject is SStickyCam cam)
        {
            float flight = SvmMath.Max(0.1f, ((cam.Location - AiSight.Eye(spy)).Size() - 80f) / 2000f);
            if (now - _stepAt > flight)
            {
                pc.eventChangeState(GadgetStates.s_UseObject_StickyCam, Name.None, true);
            }

            return;
        }

        if (now - _stepAt > 1.5f)
        {
            // No cam (it did not stick, or the server did not enter the view).
            _nextCam = now + 15f;
            Enter(Step.Holster, now);
        }
    }

    /// <summary>
    /// Watching through the cam: the gas when a merc comes within reach of the gas point (192 uu in front of the cam,
    /// 128 uu round it; the cloud keeps catching for 6 s), then out of the view.
    /// </summary>
    private void CamWatch(SBasePawn spy, float now, ref AiPlan plan)
    {
        plan.Keys = default;
        plan.Yaw = null;
        plan.Pitch = null;
        plan.MoveYaw = null;
        plan.Crouched = null;
        if (!InCamView || spy.UsedObject is not SStickyCam cam)
        {
            Finish(now, 6f);
            return;
        }

        if (_camDoses >= 0 && cam.Smoke_NbDoses < _camDoses)
        {
            _gassedAt = now;
            Gassings++;
        }
        _camDoses = cam.Smoke_NbDoses;

        FVector gas = cam.Location + cam.Rotation.Vector() * EK.StickyGasAhead;
        bool recentTarget = false;
        bool exposed = now - _bot.HurtAt < 0.75f;
        foreach (AiContact c in _bot.Memory.Contacts)
        {
            if (c.Pawn is not SPAWNDEFENSE || c.Confidence <= 0.4f || now - c.Time > 1f ||
                c.Pose is { OnFeet: false }) continue;
            recentTarget |= (c.Position - gas).SizeSquared() < SpyGadgetK.CamStayRange * SpyGadgetK.CamStayRange;
            FVector toSpy = AiSight.Eye(spy) - c.Position;
            bool facingBody = c.Pose is { } pose && (pose.Rotation.Vector() | toSpy.SafeNormal()) > SpyGadgetK.FacingCos;
            if ((facingBody || !ReferenceEquals(c.Pawn, _target) && toSpy.SizeSquared() < SpyGadgetK.CamLeaveRange * SpyGadgetK.CamLeaveRange)
                && _bot.World.LineOpen(c.Position, AiSight.Eye(spy)))
                exposed = true;
        }

        float watch = recentTarget ? SpyGadgetK.CamWatchSeconds : SpyGadgetK.CamIdleSeconds;
        if (exposed || _gassedAt >= 0f || cam.Smoke_NbDoses <= 0 || now - _stepAt >= watch)
        {
            Enter(Step.CamLeave, now);
            plan.Keys.Press(AiCommand.AltFire);
            return;
        }
        bool inReach = false;
        float bestFit = EK.StickyGasRadiusSquared;
        FRotator? gasAim = null;
        foreach (AiContact c in _bot.Memory.Contacts)
        {
            if (c.Pawn is not SPAWNDEFENSE m)
            {
                continue;
            }

            bool fresh = c.Visible && c.Confirmed || c.Confidence > 0.6f && now - c.Time < 0.5f;
            bool remembered = ReferenceEquals(c.Pawn, _target) && c.Confidence > 0.4f && now - c.Time < SpyGadgetK.SleepFreshSeconds;
            if (!(fresh || remembered) || cam.Smoke_NbDoses <= 0 || now < cam.NextUseTime || c.Pose is { OnFeet: false } || c.BodyVisible && m.bGasMask)
            {
                continue;
            }

            FVector at = CamTarget(c);
            if (!_bot.World.LineOpen(cam.Location, at)) continue;

            if (fresh && (at - gas).SizeSquared() < EK.StickyGasRadiusSquared && !_usingHeld)
            {
                // The thumb is on the gas after the bot's reaction time, a little longer for the unpractised.
                inReach = true;
                if (_gasInReachAt < 0f)
                {
                    _gasInReachAt = now;
                }

                if (now - _gasInReachAt < _bot.ReactionTime * (0.5f + CamClumsiness))
                {
                    break;
                }

                plan.Keys.bUsing = 1;
                break;
            }

            FRotator aim = CamTurnTo(cam.Location, at, cam.PitchConstraint, cam.YawConstraint);
            FVector aimedGas = cam.Location + aim.Vector() * EK.StickyGasAhead;
            float fit = (at - aimedGas).SizeSquared();
            if (fit < bestFit)
            {
                bestFit = fit;
                gasAim = aim;
            }
        }

        if (!inReach)
        {
            _gasInReachAt = -1f;
        }

        if (!inReach && gasAim is { } turn)
        {
            plan.Yaw = turn.Yaw;
            plan.Pitch = turn.Pitch;
        }

        _usingHeld = plan.Keys.bUsing != 0;

    }

    /// <summary>Alt-fire leaves the view; the leave state then holsters the pistol itself.</summary>
    private void CamLeave(float now, ref AiPlan plan)
    {
        plan.Keys = default;
        plan.Yaw = null;
        plan.Pitch = null;
        plan.MoveYaw = null;
        plan.Crouched = null;
        if (!GadgetStates.InStickyCamView(_bot.Controller))
        {
            _drew = false;
            Finish(now, _gassedAt >= 0f ? 20f : 10f);
            return;
        }

        if (((int)((now - _stepAt) / 0.4f) & 1) == 1 || now - _stepAt > 3f)
        {
            plan.Keys.Press(AiCommand.AltFire);
        }
    }

    /// <summary>Holsters a Shocker this class drew (one tap of the fire-mode key), then done.</summary>
    private void Holster(SBasePawn spy, float now, ref AiPlan plan)
    {
        plan.Yaw = null;
        if (!_drew || spy.WeaponLoaded == 0)
        {
            Finish(now, Pause());
            return;
        }

        if (!_pressed && !spy.bWeaponTransit)
        {
            plan.Keys.bFireMode = 1;
            _pressed = true;
            return;
        }

        if (now - _stepAt > 1f)
        {
            Finish(now, Pause());
        }
    }

    private float Pause() => _act switch
    {
        SpyGadgetAct.Heartbeat => SpyGadgetK.ScanEvery + (1f - _bot.Difficulty.GadgetUse) * SpyGadgetK.ScanEvery,
        SpyGadgetAct.StickyCam => 20f,
        _ => 4f + (1f - _bot.Difficulty.GadgetUse) * 6f,
    };

    private bool Thrown() => _gadget is not null && SvmMath.Abs(_gadget.LastUsed - _lastUsedBefore) > 0.0001f;

    private void Count()
    {
        switch (_act)
        {
            case SpyGadgetAct.Smoke:
                Smokes++;
                break;
            case SpyGadgetAct.Chaff:
                CountChaff();
                break;
            case SpyGadgetAct.Flash:
                Flashes++;
                if (_target is not null)
                {
                    _blinded.RemoveAll(b => ReferenceEquals(b.Pawn, _target) || _bot.World.Now >= b.Until);
                    float until = _bot.World.Now + SpyGadgetK.BlindSeconds;
                    _blinded.Add((_target, until));
                    _bot.World.Teams[0].Plays.NoteDown(_target, _bot, _bot.World.Now, until);
                }

                break;
            case SpyGadgetAct.StickyCam:
                CamsPlaced++;
                break;
            default:
                CountDecoy();
                break;
        }
    }

    // ---- aiming ---------------------------------------------------------------------------------------------------

    private void LookAt(FVector point, ref AiPlan plan)
    {
        FRotator r = (point - AiSight.Eye(_bot.Pawn!)).Rotation();
        plan.Yaw = r.Yaw & 0xFFFF;
        plan.Pitch = r.Pitch;
        plan.Tolerance = 65536;
    }

    private static int Wrap(int angle) => ((angle + 32768) & 0xFFFF) - 32768;

    /// <summary>
    /// The aim of a full-strength throw at the target point (the target pawn followed while seen, led by its speed):
    /// the low arc for the throw's speed under the grenade's gravity, plus the difficulty's aim spread.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "grenade-throw.md rules 2 to 4a: a tap throws at v = 1, Force = (v + 1)^2 x 900 / 2, launch Force + 210, falling at 750 uu/s^2")]
    private FRotator ThrowAim(SBasePawn spy)
    {
        FVector eye = AiSight.Eye(spy);
        FVector point = _aimPoint;
        if (_target is not null && _bot.Memory.Find(_target) is { Visible: true } contact)
        {
            // Smoke and flash go at the body (they pop on touch); chaff at the feet, as planned.
            point = _act == SpyGadgetAct.Chaff ? _aimPoint : contact.Position;
            float t0 = (point - eye).Size() / SpyGadgetK.ThrowSpeed;
            point += contact.Velocity * (t0 * _bot.Difficulty.LeadFactor);
        }

        FVector to = point - eye;
        float x = SvmMath.Sqrt(to.X * to.X + to.Y * to.Y);
        float y = to.Z;
        float s = SpyGadgetK.ThrowSpeed;
        float g = SpyGadgetK.GrenadeGravity;
        float disc = s * s * s * s - g * (g * x * x + 2f * y * s * s);
        float angle = disc < 0f || x < 1f ? MathF.PI / 4f : SvmMath.Atan((s * s - SvmMath.Sqrt(disc)) / (g * x));
        int yaw = to.Rotation().Yaw & 0xFFFF;
        int pitch = (int)(angle * (32768f / MathF.PI));
        if (_supportTerminal is not null) return new FRotator(pitch, yaw, 0);
        float spread = _bot.Difficulty.AimSettledDegrees * (65536f / 360f);
        return new FRotator(pitch + (int)(_bot.Random.RandRange(-spread, spread) * 0.5f), yaw + (int)_bot.Random.RandRange(-spread, spread), 0);
    }

    private static FVector CamTarget(AiContact contact) =>
        contact.Position + (contact.BodyVisible ? contact.Velocity * SpyGadgetK.GasLead : FVector.Zero);

    private static FRotator CamTurnTo(FVector mount, FVector target, FVector pitch, FVector yaw)
    {
        FRotator view = (target - mount).Rotation();
        return new FRotator(SPlayerController.ClampRotation((int)pitch.X, view.Pitch, (int)pitch.Y, (int)pitch.Z),
            SPlayerController.ClampRotation((int)yaw.X, view.Yaw, (int)yaw.Y, (int)yaw.Z), 0);
    }

    private bool TryCamFit(SBasePawn spy, SGadStickyCam launcher, FCoords muzzle, FVector target, out float fit)
    {
        fit = float.MaxValue;
        if (!launcher.TryFindPlacement(spy, muzzle, out FVector mount, out FRotator facing, out _) ||
            (mount - spy.Location).SizeSquared() < SpyGadgetK.SleepMin * SpyGadgetK.SleepMin || !_bot.World.LineOpen(mount, target))
        {
            return false;
        }

        FVector pitchLimits = s_camDefaults.PitchConstraint;
        pitchLimits.X = facing.Pitch;
        FVector yawLimits = s_camDefaults.YawConstraint;
        yawLimits.X = facing.Yaw;
        FRotator gasAim = CamTurnTo(mount, target, pitchLimits, yawLimits);
        FVector gas = mount + gasAim.Vector() * EK.StickyGasAhead;
        fit = (gas - target).SizeSquared();
        return true;
    }

    /// <summary>Searches launch angles using the same muzzle and replicated mount as a real shot.</summary>
    private bool FindCamSpot(SBasePawn spy, SGadStickyCam launcher, FVector spot, out FRotator aim, float fitWithin = SpyGadgetK.CamFit)
    {
        aim = default;
        FVector eye = AiSight.Eye(spy);
        FVector to = spot - eye;
        if (to.SizeSquared() < 1f)
        {
            return false;
        }

        FRotator baseRot = to.Rotation();
        float pitchOffset = spy.bIsCrouched ? CombatNatives.SpyPistolCrouchedPitchOffset : CombatNatives.SpyPistolStandingPitchOffset;
        float best = fitWithin * fitWithin;
        bool found = false;
        for (int p = -1; p <= 1; p++)
        {
            for (int y = -5; y <= 5; y++)
            {
                int pitch = SvmMath.Round((Wrap(baseRot.Pitch) + p * SpyGadgetK.CamProbeStep - pitchOffset) / CombatNatives.SpyPistolPitchShare);
                var r = new FRotator(pitch, baseRot.Yaw + y * SpyGadgetK.CamProbeStep, 0);
                FCoords muzzle = CombatNatives.SpyPistolCoords(spy, r);
                if (TryCamFit(spy, launcher, muzzle, spot, out float fit) && fit < best)
                {
                    best = fit;
                    aim = r;
                    found = true;
                }
            }
        }

        return found;
    }
}

/// <summary>Constants of the spy bots' gadget play (play choices unless marked decoded).</summary>
public static class SpyGadgetK
{
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: how often a free bot looks for a gadget to use")]
    public const float CheckSeconds = 0.25f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: below this (none of the presets) no gadgets at all")]
    public const float MinGadgetUse = 0.1f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: cosine from a merc's view within which he faces the spy (about 40 degrees)")]
    public const float FacingCos = 0.75f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: flash range (the flash itself reaches 2500 uu, flash-bang.md)")]
    public const float FlashMin = 200f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float FlashMax = 1800f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a facing merc this close makes a smoke at the feet worth it")]
    public const float SmokeDefendRange = 1100f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: chaff jams within 300 uu (chaff-grenade.md), so only a merc about to reach the spy")]
    public const float ChaffCloseRange = 550f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: speed (uu/s) toward the spy that counts as closing in")]
    public const float ClosingSpeed = 80f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a smoke covers the hack within this distance of the terminal")]
    public const float CoverHackRange = 450f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float CoverHackMercRange = 1600f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a believed merc this close to the target terminal guards it")]
    public const float GuardRange = 800f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float GuardMin = 300f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float GuardMax = 1500f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: seconds between two tries at a guard")]
    public const float GuardPause = 6f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float SmokeAtGuardMax = 1200f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: waits for the quick throw's notify (0.37 s into the clip) and the stand-up")]
    public const float QuickWaitSeconds = 1.5f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: aim error (degrees) at which a throw goes, plus up to 3 for careless bots")]
    public const float ThrowAimDegrees = 1.5f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float CamAimDegrees = 0.6f;

    /// <summary>Launch speed of a tapped throw: (1 + 1)^2 x 900 / 2 + 210.</summary>
    [Provenance(ProvenanceKind.Decoded, "grenade-throw.md rules 2 to 4: v = 1 under the 0.25 s tap window, Force = (v + 1)^2 x ProjectileSpeed / 2, Velocity = D (Force + 210)")]
    public const float ThrowSpeed = 2010f;

    [Provenance(ProvenanceKind.Decoded, "grenade-throw.md rule 4a: a grenade's vertical speed falls by 750 uu/s per second")]
    public const float GrenadeGravity = 750f;

    [Provenance(ProvenanceKind.Decoded, "chaff-grenade.md: the fuse of an aimed chaff, 3 s")]
    public const float ChaffFuse = 3f;

    [Provenance(ProvenanceKind.Decoded, "chaff-grenade.md: SProjChaffe.WallReboundFactor 0.2")]
    public const float ChaffRebound = 0.2f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: about how long a flashed merc is blind (the after-image fades from 1 to 0 over 8 s)")]
    public const float BlindSeconds = 4f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: length of a heartbeat sweep (half again when sweeping all round)")]
    public const float ScanSeconds = 1.6f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: 60 degrees each side of the terminal")]
    public const int ScanHalfSweep = 10923;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: seconds between scans at GadgetUse 1 (twice that at 0)")]
    public const float ScanEvery = 8f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float ScanMinRange = 400f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float ScanMaxRange = 3500f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a mark on the radar is good to a few percent of its distance")]
    public const float RadarBlur = 0.03f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a radar mark is surer than a noise, less than a sighting")]
    public const float SensorConfidence = 0.8f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: chance that grenades follow a shock that hit, plus ComboSkillChance times the gadget skill")]
    public const float ComboBaseChance = 0.25f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: see ComboBaseChance")]
    public const float ComboSkillChance = 0.55f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: most grenades thrown at one frozen merc")]
    public const int ComboGrenades = 2;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: no combo smoke on a merc this near the objective, the cloud would lie on the spy's own way")]
    public const float ComboSmokeClear = 900f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: share of the reaction time before each grenade of a combo (he meant to throw it)")]
    public const float ComboReaction = 0.5f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: how far the cam's gas point may land from the guard's spot (the gas reaches 128 uu)")]
    public const float CamFit = 90f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the gas point may be this far from a merc who is only believed there (uu)")]
    public const float CamFitBelieved = 180f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: about 6 degrees between the lines tried for a cam")]
    public const int CamProbeStep = 1100;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: seconds to select, draw, aim and enter the cam")]
    public const float CamSetupSeconds = 6f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: maximum time to line up a recently observed gas target")]
    public const float CamWatchSeconds = 1.6f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a merc believed this close to the spy's body ends the watch")]
    public const float CamLeaveRange = 600f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the sleep cam is tried on a merc between these distances (uu)")]
    public const float SleepMin = 200f;

    public const float SleepMax = 2600f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a merc heard or sensed within this many seconds is a sleep cam target")]
    public const float SleepFreshSeconds = 3f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: not at a merc who faces the spy from nearer than this (uu)")]
    public const float SleepFacedMin = 1100f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a merc walking faster than this is not a sleep cam target (uu/s)")]
    public const float SleepMaxSpeed = 140f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: one sleep cam roll per merc per this many seconds")]
    public const float SleepRollSeconds = 5f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: chance of a sleep cam roll, plus SleepSkillChance times the bot's gadget skill")]
    public const float SleepBaseChance = 0.35f;

    public const float SleepSkillChance = 0.6f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: seconds an unskilled bot takes to line a cam up (none at full skill)")]
    public const float CamAimSeconds = 0.9f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: seconds to abandon an empty cam view")]
    public const float CamIdleSeconds = 0.55f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a merc believed within this of the gas point is waited for (uu)")]
    public const float CamStayRange = 500f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: seconds of a seen merc's speed taken into account")]
    public const float GasLead = 0.3f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: chance per look of using a snare, a spy bullet or a clone as a decoy when it would help, plus DecoySkillChance times the gadget skill")]
    public const float DecoyBaseChance = 0.25f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: see DecoyBaseChance")]
    public const float DecoySkillChance = 0.6f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a merc facing the spy from nearer than this leaves no time to line something up")]
    public const float WatchedRange = 1500f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: seconds before the next snare")]
    public const float SnarePause = 30f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: this near the terminal the spy just hacks")]
    public const float SnareHackRange = 350f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a merc believed this near the terminal is worth drawing off")]
    public const float SnareGuardRange = 1500f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: directions tried for a snare wall")]
    public const int SnareProbes = 24;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: farthest wall for a snare (the launcher reaches 10000)")]
    public const float SnareReach = 4000f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the noise is not made beside the spy")]
    public const float SnareSpyMin = 400f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the noise is not made beside the terminal")]
    public const float SnareTerminalMin = 550f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the snare is loud within 1000 uu")]
    public const float SnareHeard = 1200f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: within the snare's 200 uu reach for false alarms")]
    public const float SnareAlarmRange = 180f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: nearest merc shot with a spy bullet")]
    public const float BulletMin = 300f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: farthest shot with a spy bullet")]
    public const float BulletMax = 2600f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a merc seen this long ago is still aimed for; the shot goes once he is in sight")]
    public const float BulletFreshSeconds = 2f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a merc who walks up from nearer than this is with the spy before the aimed shot is done")]
    public const float BulletWalkUpRange = 1200f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: from nearer the spy sees for himself")]
    public const float MarkerMin = 600f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a merc believed this near the terminal is worth a marker")]
    public const float MarkerMercRange = 1200f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the marker reaches 500 uu")]
    public const float MarkerFit = 300f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: uu the straight shot may be off the point when it goes")]
    public const float ShotMiss = 12f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: tightest aim asked of a straight shot (65536 a turn)")]
    public const float ShotAimMin = 50f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: loosest aim of a straight shot (65536 a turn)")]
    public const float ShotAimMax = 350f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: seconds to line a straight shot up")]
    public const float ShotGiveUp = 2f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a merc facing the spy from nearer than this has him")]
    public const float CloneFacedRange = 1800f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a clone is sent past a guard from this near the terminal")]
    public const float CloneDecoyRange = 1800f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: open floor a clone needs")]
    public const float CloneRun = 500f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: about 25 degrees off the line to the merc at least")]
    public const float CloneAcross = 0.9f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the clone goes within about 8 degrees of the way picked")]
    public const int CloneAim = 1500;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: longest turn before the clone goes anyway")]
    public const float CloneTurnSeconds = 0.8f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a mine this near the way is hacked")]
    public const float HackRange = 600f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the tool reaches 120 uu")]
    public const float HackReach = 108f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: near enough to the spot picked")]
    public const float HackStand = 14f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the tool takes 0.92")]
    public const float HackAimCos = 0.97f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: no hack with a merc nearer than this in sight")]
    public const float HackMercMin = 700f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: longest time for the walk up and the three seconds")]
    public const float HackSeconds = 14f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: seconds before the same mine is tried again")]
    public const float HackAgain = 25f;
}
