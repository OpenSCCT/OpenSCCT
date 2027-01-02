using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Physics.Collision;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>What a brain wants this tick: view, keys and stance.</summary>
public struct AiPlan
{
    /// <summary>The view yaw and pitch (65536 a turn) to turn to, when set.</summary>
    public int? Yaw;

    public int? Pitch;

    /// <summary>Largest view error (65536 a turn) at which the movement keys still apply.</summary>
    public int Tolerance;

    /// <summary>Yaw to move in when the view looks elsewhere. Becomes camera-relative keys.</summary>
    public int? MoveYaw;

    public AiInput Keys;

    /// <summary>The stance wanted (true crouched), or null to keep it.</summary>
    public bool? Crouched;

    /// <summary>Turns the view from the eye at <paramref name="from"/> to <paramref name="point"/>, at any view error.</summary>
    public void LookAt(FVector from, FVector point)
    {
        FRotator r = (point - from).Rotation();
        Yaw = r.Yaw & 0xFFFF;
        Pitch = r.Pitch;
        Tolerance = 65536;
    }
}

/// <summary>
/// One server-side bot: a normal logged-in player whose input is written here before each world tick. Deterministic,
/// seeded from the match seed and the bot's index.
/// </summary>
public sealed partial class AiController
{
    private readonly List<Pawn> _enemies = new();
    private float _nextSight;
    private int _crouchFrames;
    private float _crouchAt = -10f;
    private float _lastTick = -1f;
    private int _lastHealth;
    private float _stillOnLedgeSince = -1f;
    private FVector _ledgePosition;
    private bool _attemptedLedgeExit;
    private SBasePawn? _pawn;

    public AiController(AiWorld world, SPlayerController controller, AiDifficulty difficulty, int index, AiStyle? style = null)
    {
        World = world ?? throw new ArgumentNullException(nameof(world));
        Controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _difficulty = difficulty ?? throw new ArgumentNullException(nameof(difficulty));
        Index = index;
        Random = world.Level.World.CreateRandom(1000 + index, 77);
        int styleOffset = world.Level.World.CreateRandom(1000, 79).Rand(4);
        _born = AiPersonality.Create(style ?? (AiStyle)((styleOffset + index) % 4), world.Level.World.CreateRandom(1000 + index, 78));
        Personality = difficulty.Traits.Apply(_born);
        _tastes = world.Level.World.CreateRandom(1000 + index, 80);
        TeamPlay = new TeamAi(this);
        Evasion = new SpyEvasion(this);
        Gadgets = new SpyGadgets(this);
        _nextSight = index * 0.017f;
        world.RegisterBot(this);
    }

    public AiWorld World { get; }

    public SPlayerController Controller { get; }

    private AiDifficulty _difficulty;

    /// <summary>The bot's settings, including its own traits.</summary>
    public AiDifficulty Difficulty
    {
        get => _difficulty;
        set
        {
            _difficulty = value ?? throw new ArgumentNullException(nameof(value));
            Personality = value.Traits.Apply(_born);
        }
    }

    /// <summary>Traits the host set for this bot.</summary>
    public AiTraits Traits => _difficulty.Traits;

    /// <summary>A scripted route the bot walks instead of playing (<see cref="RouteAi"/>), or null.</summary>
    public AiRoute? Route { get; init; }

    public int Index { get; }

    public SimRandom Random { get; }

    private readonly SimRandom _tastes;

    /// <summary>What the bot prefers in this life (<see cref="AiTaste"/>). Drawn again with each pawn.</summary>
    public AiTaste Taste { get; private set; }

    /// <summary>The style's leanings, overridden by traits the host set.</summary>
    public AiPersonality Personality { get; private set; }

    private AiPersonality _born;

    /// <summary>Switches to another style, with the traits the bot would have had from the start.</summary>
    public void PlayAs(AiStyle style)
    {
        if (style == _born.Style) return;
        _born = AiPersonality.Create(style, World.Level.World.CreateRandom(1000 + Index, 78));
        Personality = Traits.Apply(_born);
    }

    public float DecisionPeriod => Difficulty.DecisionPeriod * Personality.Tempo;
    public float ReactionTime => Difficulty.ReactionTime * Personality.Reaction;
    public float Utility => Difficulty.GadgetUse * Personality.Utility;

    /// <summary>Willingness to help: the difficulty's value times the personality's.</summary>
    public float Teamwork => Difficulty.Teamwork * Personality.Teamwork;

    public AiMemory Memory { get; } = new();

    /// <summary>The brain for the current pawn's side. Made when the pawn arrives.</summary>
    public AiBrain? Brain { get; private set; }

    public SBasePawn? Pawn => _pawn;

    /// <summary>The team index (0 spies, 1 mercs), from the PRI.</summary>
    public int Team => Controller.PlayerReplicationInfo?.Team is TeamInfo t ? t.TeamIndex : (Controller.Pawn is SPAWNDEFENSE ? 1 : 0);

    /// <summary>The input written last tick.</summary>
    public AiInput LastInput { get; private set; }

    /// <summary>Ticks the bot had a pawn.</summary>
    public long ThinkTicks { get; private set; }

    /// <summary>Recent decisions and failures (<see cref="AiEventLog"/>).</summary>
    public AiEventLog Events { get; } = new();

    /// <summary>Last time the pawn lost health.</summary>
    public float HurtAt { get; private set; } = -100f;

    /// <summary>When and where a teammate last fired within earshot or went down (mercs).</summary>
    public float MateAlertAt { get; private set; } = -100f;

    public FVector MateAlertPosition { get; private set; }

    /// <summary>When and where the HUD last showed this merc a switch being hacked.</summary>
    public float HudAlertAt { get; private set; } = -100f;

    public FVector HudAlertPosition { get; private set; }

    internal void HudAlert(FVector at)
    {
        HudAlertAt = World.Now;
        HudAlertPosition = at;
    }

    private SimRandom? _aloneRandom;
    private float _aloneUntil = -100f, _aloneDraw;

    /// <summary>True while the bot ignores shared work: always on Easy, never from Normal up.</summary>
    internal bool PlaysAlone(float now)
    {
        if (now >= _aloneUntil || now < _aloneUntil - AiK.AloneSeconds)
        {
            _aloneUntil = now + AiK.AloneSeconds;
            _aloneDraw = (_aloneRandom ??= World.Level.World.CreateRandom(1000 + Index, 82)).FRand();
        }

        return _aloneDraw * (AiK.TeamPlayer - AiK.Loner) >= Difficulty.Teamwork - AiK.Loner;
    }

    private float _mercAlertsAt = -100f;
    private readonly HashSet<SBasePawn> _matesDown = new(ReferenceEqualityComparer.Instance);

    /// <summary>Reads a merc's HUD and radar twice a second for caught spies and downed teammates.</summary>
    private void MercAlerts(SBasePawn pawn, float now)
    {
        if (now - _mercAlertsAt < 0.5f && now >= _mercAlertsAt)
        {
            return;
        }

        _mercAlertsAt = now;
        foreach (SPresDetector detector in World.Level.AllActors<SPresDetector>())
        {
            if (detector.bDeleteMe || !detector.bDetected)
            {
                continue;
            }

            foreach (SBasePawn caught in detector.DetectedPawns)
            {
                if (caught is SPawnAttaque { Health: > 0, bDeleteMe: false })
                {
                    Memory.Report(caught, detector.Location, now, 0.6f, AiContactSource.Alert);
                }
            }
        }

        foreach (SPAWNDEFENSE mate in World.Level.DynamicActors<SPAWNDEFENSE>())
        {
            if (ReferenceEquals(mate, pawn) || mate.bDeleteMe)
            {
                continue;
            }

            bool down = mate.Health <= 0 || mate.bSleeping || mate.bLyingOnGround;
            if (!down)
            {
                _matesDown.Remove(mate);
            }
            else if (_matesDown.Add(mate))
            {
                MateAlertAt = now;
                MateAlertPosition = mate.Location;
            }
        }
    }


    /// <summary>Set by tests: the bot writes idle input and does not perceive or decide.</summary>
    public bool Held { get; set; }

    /// <summary>Practice stop: release all actions, stand up where possible and keep future pawns idle.</summary>
    public bool Stopped { get; set; }

    /// <summary>Team play (revive, heal, unspy, co-op moves). Asked before the brain.</summary>
    public TeamAi TeamPlay { get; }

    /// <summary>A spy's play around the merc's motion tracker (Evasion.cs). Applied after the brain.</summary>
    public SpyEvasion Evasion { get; }

    /// <summary>A spy's gadgets (SpyGadgets.cs). Applied after the brain.</summary>
    public SpyGadgets Gadgets { get; }

    /// <summary>What a merc's motion tracker shows (AiPerception.cs).</summary>
    public AiMotionSense Motion { get; } = new();
    public MercGasProtection GasProtection { get; } = new();

    private bool _teamHeld;

    /// <summary>A one-line state for diagnostics.</summary>
    public string Status => Brain is null ? "no pawn" : $"{Personality.Style} | " + (TeamPlay.Goal == TeamGoal.None ? Brain.Status : TeamPlay.Status + " | " + Brain.Status);

    /// <summary>Perceives, decides and writes the input. Call before the world steps.</summary>
    public void Tick()
    {
        World.BeginTick();
        float now = World.Now;
        float dt = _lastTick < 0f ? Sim.DeltaTime : SvmMath.Clamp(now - _lastTick, 0f, 0.25f);
        _lastTick = now;

        if (Stopped)
        {
            TeamPlay.CancelOrder(now);
            var idle = AiInput.Idle;
            if (Controller.Pawn is SBasePawn { Health: > 0 } stoppedPawn)
            {
                Stance(stoppedPawn, ref idle, false, now);
                stoppedPawn.Acceleration = default;
                if (stoppedPawn.Physics == EPhysics.PHYS_Walking) stoppedPawn.Velocity = default;
            }
            Apply(idle);
            return;
        }
        if (Held)
        {
            Apply(AiInput.Idle);
            return;
        }

        if (Controller.bDeleteMe || Controller.Pawn is not SBasePawn { bDeleteMe: false } pawn || pawn.Health <= 0)
        {
            if (_pawn is not null)
            {
                Retire();
            }

            Memory.Decay(dt, Difficulty);
            Apply(AiInput.Idle);
            return;
        }

        if (!ReferenceEquals(pawn, _pawn))
        {
            TeamPlay.Reset();
            _pawn = pawn;
            Taste = new AiTaste(_tastes.NextUInt());
            _stillOnLedgeSince = -1f;
            EnsureGoggle(pawn);
            _lastHealth = pawn.Health;
            Memory.Clear();
            if (Route is { } route)
            {
                Brain ??= new RouteAi(this, route);
            }
            else if (Brain is null || (pawn is SPawnAttaque) != (Brain is SpyAi))
            {
                // The side changed: the old brain returns what it borrowed.
                Brain?.Reset();
                Brain = pawn is SPawnAttaque ? new SpyAi(this) : new MercAi(this);
            }
            else
            {
                Brain.Reset();
            }
        }

        if (pawn.Health < _lastHealth)
        {
            HurtAt = now;
        }

        _lastHealth = pawn.Health;
        ThinkTicks++;
        Perceive(pawn, now, dt);
        var plan = new AiPlan { Tolerance = 9000 };
        // While team play helps a mate the brain waits. A bot on a scripted route only walks.
        bool climbing = pawn.Physics is EPhysics.PHYS_OnPipe or EPhysics.PHYS_OnLadder;
        if (Route is null && TeamPlay.Think(now, ref plan))
        {
            _teamHeld = true;
        }
        else
        {
            if (_teamHeld && !climbing)
            {
                _teamHeld = false;
                Brain!.Reset();
            }

            Brain!.Think(now, ref plan);
        }

        if (Route is null && !climbing && pawn is SPawnAttaque && Brain is not SpyAi { Security.Handling: true })
        {
            if (TeamPlay.OrderRequester is null || Gadgets.Active != SpyGadgetAct.None)
                Gadgets.Apply(ref plan, now);
            Evasion.Apply(ref plan, now);
            // Creep through a mine's or tracker's range also under fire when the blast would kill.
            if (Brain is SpyAi spyBrain && plan.Keys.Moving && spyBrain.Security.MustCreep(this, plan, now - HurtAt <= 2f))
            {
                plan.Keys.FastSpeed = false;
                plan.Keys.bRoll = 0;
                plan.Crouched = true;
            }

            // Stand up again after a vent or a sneak, unless a tactical layer asked for a stance.
            if (Brain is SpyAi && plan.Keys.Moving && plan.Keys.FastSpeed && plan.Crouched is null)
                plan.Crouched = false;
        }

        if (Route is null && pawn is SPAWNDEFENSE)
        {
            GasProtection.Apply(this, now, ref plan);
            ScopeKey(now, ref plan, !_teamHeld && Brain is MercAi merc && merc.WantsScope(now));
        }

        RecoverFromIdleHang(pawn, now, ref plan);
        if (pawn.IsCrawling && Brain!.Follower.Crawls(pawn, now, out NavCommand crawl))
        {
            plan = new AiPlan { Tolerance = crawl.Tolerance, Keys = crawl.Keys, Yaw = crawl.Yaw, Crouched = true };
        }

        // A direction key held while the landing clip blends in plays the landing sound. A quiet spy releases them.
        if (Brain is SpyAi { Follower.LandsSoftly: true } && pawn.PawnAnim[0].Frame < 0f &&
            (Controller.IsInState(MovementStateNames.PlayerLanding) || Controller.IsInState(MovementStateNames.PlayerLandingSilent)))
        {
            plan.Keys.BT_Up = plan.Keys.BT_Down = plan.Keys.BT_Left = plan.Keys.BT_Right = 0;
            plan.Keys.bRoll = 0;
        }

        AiInput input = Turn(plan, dt);
        Stance(pawn, ref input, plan.Crouched, now);
        Apply(input);
        GoggleClip(now);
    }

    /// <summary>Returns everything shared (claims, a reserved cloud, a route search) at death or on leaving.</summary>
    internal void Retire()
    {
        Brain?.Reset();
        Gadgets.Reset();
        TeamPlay.Reset();
        foreach (AiTeamBoard team in World.Teams) team.Release(this);
        _pawn = null;
    }

    private void RecoverFromIdleHang(SBasePawn pawn, float now, ref AiPlan plan)
    {
        // Combat or team orders can interrupt the follower and leave the pawn on a ledge it grabbed by accident.
        if (pawn.Physics != EPhysics.PHYS_Ledge || !Controller.IsInState(MovementStateNames.OnLedge) ||
            TeamPlay.Goal is TeamGoal.OfferBoost or TeamGoal.ClimbHoist or TeamGoal.ClimbBoost or TeamGoal.OfferHoist)
        {
            _stillOnLedgeSince = -1f;
            return;
        }
        if (_stillOnLedgeSince < 0f || (pawn.Location - _ledgePosition).SizeSquared() > 20f * 20f)
        {
            _stillOnLedgeSince = now;
            _ledgePosition = pawn.Location;
            _attemptedLedgeExit = false;
        }
        if (now - _stillOnLedgeSince < 2.5f) return;

        // Try to climb up once. Let go when the top is blocked or an earlier try failed.
        bool canClimb = !_attemptedLedgeExit && Controller.TestTopLedge(false) != 0;
        _attemptedLedgeExit = true;
        plan = new AiPlan { Tolerance = 65536 };
        if (canClimb || now - _stillOnLedgeSince < 8f && !World.FloorWithin(pawn.Location, AiK.SpyMaxDrop + pawn.CollisionHeight)) plan.Keys.BT_Up = 1;
        else plan.Keys.BT_Down = 1;
    }

    private float _scopeKeyAt = -10f;

    /// <summary>Presses the scope key when needed. The controller's own rules still decide.</summary>
    private void ScopeKey(float now, ref AiPlan plan, bool wanted)
    {
        if (Controller.bBinocularVision == wanted || now - _scopeKeyAt < 0.5f)
        {
            return;
        }

        _scopeKeyAt = now;
        plan.Keys.Press(AiCommand.SwitchBinocularVision);
    }

    /// <summary>Magnification of the screen: 1, or the scope's.</summary>
    private float Zoom()
    {
        float fov = Controller.FovAngle;
        float normal = Controller.DefaultFOV;
        return fov > 1f && fov < normal - 1f
            ? SvmMath.Clamp(SvmMath.Tan(normal * (MathF.PI / 360f)) / SvmMath.Tan(fov * (MathF.PI / 360f)), 1f, 8f)
            : 1f;
    }

    private static readonly Name NameGoggleUp = new("GoggleUp");
    private static readonly Name NameGoggleDown = new("GoggleDown");
    private float _goggleWaitSince = -1f;

    /// <summary>Replaces the goggle clips' notifies (AnimEvent_GoggleSwitchDown and Up), which bots lack.</summary>
    private void GoggleClip(float now)
    {
        if (Controller.Goggle is not { } goggle)
        {
            return;
        }

        bool waitDown = goggle.IsInState(NameGoggleUp) && goggle.CurrentMode != SGoggle.REN_DynLight && Controller.RendMap != goggle.CurrentMode;
        bool waitUp = goggle.IsInState(NameGoggleDown) && goggle.CurrentMode == SGoggle.REN_DynLight && Controller.RendMap != SGoggle.REN_DynLight;
        if (!waitDown && !waitUp)
        {
            _goggleWaitSince = -1f;
            return;
        }

        if (_goggleWaitSince < 0f)
        {
            _goggleWaitSince = now;
        }

        if (now - _goggleWaitSince < AiK.GoggleClipSeconds)
        {
            return;
        }

        _goggleWaitSince = -1f;
        if (waitDown)
        {
            goggle.eventDown();
        }
        else
        {
            goggle.eventUp();
        }
    }

    /// <summary>Spawns the bot's goggles (vision-goggles.md rule 1). Without them the goggle keys do nothing.</summary>
    private void EnsureGoggle(SBasePawn pawn)
    {
        if (Controller.Goggle is { } own)
        {
            if (!ReferenceEquals(own.Base, pawn))
            {
                own.SetBase(pawn);
            }

            return;
        }

        if (Controller.XLevel is not { } level)
        {
            return;
        }

        if (level.SpawnActor(new SGoggle(), Controller.Location, Controller.Rotation, Controller) is SGoggle goggle)
        {
            goggle.SPC = Controller;
            goggle.SetBase(pawn);
            Controller.Goggle = goggle;
        }
    }

    private void Apply(AiInput input)
    {
        input.ApplyTo(Controller);
        LastInput = input;
    }

    // ---- perception ------------------------------------------------------------------------------------------

    /// <summary>The living enemy pawns. The scoreboard shows players that they exist.</summary>
    public List<Pawn> Enemies
    {
        get
        {
            _enemies.Clear();
            bool spy = _pawn is SPawnAttaque;
            foreach (SBasePawn p in World.Level.DynamicActors<SBasePawn>())
            {
                // A merc takes a clone for a spy. A spy knows their own side's clones.
                if (p is Svm.SpyClone ? !spy && !p.bDeleteMe
                    : !p.bDeleteMe && p.Health > 0 && !ReferenceEquals(p, _pawn) && (World.FreeForAll || (p is SPawnAttaque) != spy))
                {
                    _enemies.Add(p);
                }
            }

            return _enemies;
        }
    }

    /// <summary>Position of the third-person camera of a spy looking along <paramref name="view"/>.</summary>
    private FVector SpyCamera(FVector eye, FRotator view)
    {
        FVector at = eye - view.Vector() * AiK.SpyCameraDistance;
        return World.Collision.LineCheck(out FCheckResult hit, null, at, eye, new FVector(8f, 8f, 8f), AiWorld.SightFlags) ? eye + (at - eye) * SvmMath.Max(0f, hit.Time - 0.04f) : at;
    }

    private void Perceive(SBasePawn pawn, float now, float dt)
    {
        FVector eye = AiSight.Eye(pawn);
        // The kill feed told everyone.
        Memory.ForgetDead();
        bool look = now >= _nextSight;
        if (look)
        {
            _nextSight = now + AiK.SightSeconds;
            AiVisionMode mode = AiSight.ModeOf(Controller);
            // Through a sticky cam the spy sees from the cam.
            FVector sightEye = eye;
            FRotator sightView = Controller.Rotation;
            // Otherwise a spy sees from the camera behind them, which shows past corners.
            FVector behind = pawn is SPawnAttaque ? SpyCamera(eye, sightView) : eye;
            if (pawn is SPawnAttaque && Gadgets.CamView(out FVector camEye, out FRotator camView))
            {
                sightEye = behind = camEye;
                sightView = camView;
            }

            // A merc in the camera network sees from that camera. A destroyed one shows nothing.
            bool network = false, blind = false;
            if (Brain is MercAi watcher && watcher.CameraView(out FVector netEye, out FRotator netView, out blind))
            {
                sightEye = netEye;
                sightView = netView;
                network = true;
            }

            // Blinded for a few seconds by a flash-bang or a shot clone.
            if (pawn is SPAWNDEFENSE && now - Controller.FlashedAt < AiK.FlashedSeconds) blind = true;
            float zoom = pawn is SPAWNDEFENSE ? Zoom() : 1f;
            foreach (Pawn enemy in Enemies)
            {
                AiSighting s = blind ? default : AiSight.Look(World, sightEye, sightView, Controller.FovAngle, mode, enemy, Difficulty, zoom);
                if (!s.Visible && pawn is SPawnAttaque && (behind - sightEye).SizeSquared() > 400f)
                {
                    s = AiSight.Look(World, behind, sightView, Controller.FovAngle, mode, enemy, Difficulty, zoom);
                }

                bool bodyVisible = s.Visible && !s.Shimmer;
                if (mode == AiVisionMode.Motion && !network && !blind)
                {
                    AiSighting tracked = Motion.Look(Controller, eye, Controller.Rotation, Controller.FovAngle, enemy);
                    if (tracked.Strength > s.Strength)
                    {
                        s = tracked;
                    }
                }
                AiContact c = Memory.Observe(enemy, s, now, AiK.SightSeconds, Difficulty, bodyVisible);
                if (c.Visible && c.Confirmed)
                {
                    World.Teams[Team & 1].Call(enemy, c.Position, now, this);
                    if (pawn is SPAWNDEFENSE && enemy is SPawnAttaque && bodyVisible && !PlaysAlone(now))
                        World.ObserveApproach(enemy, c.Position, now);
                }
            }

            Memory.EndLook(now);
            if (pawn is SPAWNDEFENSE && !blind && !network) SeeSigns(eye, Controller.Rotation, mode, now);
            ReadMarks(now);
        }

        // A deathmatch has no radar for spies and no teammates.
        bool free = World.FreeForAll;
        if (pawn is SPAWNDEFENSE && !free)
        {
            MercAlerts(pawn, now);
            HearSnares(eye, now);
        }

        // Every noise of the last tick that reaches this pawn and is not from its own side.
        IReadOnlyList<AiNoise> noises = World.Noise.Noises;
        for (int i = 0; i < noises.Count; i++)
        {
            AiNoise noise = noises[i];
            // A teammate's rifle within earshot is an alert.
            if (pawn is SPAWNDEFENSE && !free && noise.Instigator is SPAWNDEFENSE { Health: > 0 } firing && !ReferenceEquals(firing, pawn) &&
                !noise.FromMakeNoise && noise.Radius >= AiK.MateFireRadius && (noise.Location - eye).SizeSquared() < noise.Radius * noise.Radius)
            {
                MateAlertAt = now;
                MateAlertPosition = firing.Location;
            }

            // HearSnares handles the snares.
            if (noise.Source is SNoiseEmitter || noise.Instigator is not { } who || ReferenceEquals(who, pawn) || who.Health <= 0 || !free && (who is SPawnAttaque) == (pawn is SPawnAttaque))
            {
                continue;
            }

            float heard = AiNoiseBoard.Heard(World, in noise, eye, Difficulty);
            if (heard > 0f)
            {
                // Hearing gives a rough position, less exact with distance however loud the noise is.
                float distance = (noise.Location - eye).Size();
                float blur = SvmMath.Max(SvmMath.Min(300f, distance * 0.15f) * (1f - heard), distance * AiK.HearingBlur);
                FVector guess = noise.Location + new FVector(Random.RandRange(-blur, blur), Random.RandRange(-blur, blur), 0f);
                Memory.Report(who, guess, now, SvmMath.Clamp(0.35f + 0.5f * heard, 0f, 0.85f), AiContactSource.Heard);
            }
        }

        // Teammates' callouts count by the teamwork setting.
        if (Difficulty.Teamwork > 0f)
        {
            IReadOnlyList<AiTeamBoard.Callout> calls = World.Teams[Team & 1].Callouts;
            for (int i = 0; i < calls.Count; i++)
            {
                AiTeamBoard.Callout call = calls[i];
                if (!ReferenceEquals(call.From, this) && !AiMemory.IsDead(call.Enemy) && now - call.Time < 2f + 3f * Difficulty.Teamwork &&
                    now - call.Time > SvmMath.Max(AiK.CalloutDelay, 0.6f * (1f - Difficulty.Teamwork)))
                {
                    Memory.Report(call.Enemy, call.Position, call.Time, 0.7f * Difficulty.Teamwork, AiContactSource.Told);
                }
            }
        }

        Memory.Decay(dt, Difficulty);
        Talk(pawn, now);
    }

    // ---- view and stance -------------------------------------------------------------------------------------

    /// <summary>The tolerance of a plain walk along the route (<see cref="NavCommand.Tolerance"/>).</summary>
    private const int WalkTolerance = 9000;

    private AiInput Turn(AiPlan plan, float dt)
    {
        AiInput input = plan.Keys;
        // In a cam view the mouse turns the cam. Without input it stays.
        var cam = SteeredCam(Controller);
        FRotator view = cam is not null ? new FRotator(cam.iPitch, cam.iYaw, 0) : Controller.Rotation;
        // Scoped aim is slow (merc-scope.md rule 6), for bots as well.
        float turnRate = Controller.bBinocularVision && _pawn is SPAWNDEFENSE
            ? SvmMath.Min(Difficulty.TurnRateDegrees, AiK.ScopeTurnDegrees)
            : Difficulty.TurnRateDegrees;
        int maxStep = Math.Max(1, (int)(turnRate * (65536f / 360f) * SvmMath.Max(dt, Sim.DeltaTime)));
        int yaw = view.Yaw & 0xFFFF;
        int pitch = view.Pitch;
        if (plan.Yaw is { } wantYaw)
        {
            int d = ((wantYaw - yaw + 32768) & 0xFFFF) - 32768;
            yaw = (yaw + Math.Clamp(d, -maxStep, maxStep)) & 0xFFFF;
        }

        if (plan.Pitch is { } wantPitch)
        {
            int cur = ((pitch + 32768) & 0xFFFF) - 32768;
            int want = ((wantPitch + 32768) & 0xFFFF) - 32768;
            pitch = cur + Math.Clamp(want - cur, -maxStep, maxStep);
        }
        else if (cam is null)
        {
            // Level the view back out while walking.
            int cur = ((pitch + 32768) & 0xFFFF) - 32768;
            pitch = cur + Math.Clamp(-cur, -maxStep / 2, maxStep / 2);
        }

        // Write the pitch signed, as a player's view has it. ApplyWeaponJump clamps it to +-13000, so an unsigned 65172
        // (2 degrees down) would jump to 71 degrees up with every shot.
        var newView = new FRotator(pitch, yaw, 0);
        input.View = newView;
        input.Aim = newView;
        // A spy with a long turn to make starts moving at once with the keys that point the way.
        int? off = plan.Yaw is { } way && plan.Tolerance == WalkTolerance && _pawn is SPawnAttaque { Physics: EPhysics.PHYS_Walking, IsCrawling: false } &&
            NavFollower.YawError(yaw, way) > WalkTolerance ? way : null;
        if ((plan.MoveYaw ?? off) is { } move && input.BT_Up != 0)
        {
            // Eight-way keys for the move direction measured from the view.
            int rel = ((move - yaw + 32768) & 0xFFFF) - 32768;
            input.BT_Up = (byte)(Math.Abs(rel) < 12288 ? 1 : 0);
            input.BT_Down = (byte)(Math.Abs(rel) > 20480 ? 1 : 0);
            input.BT_Right = (byte)(rel > 4096 && rel < 28672 ? 1 : 0);
            input.BT_Left = (byte)(rel < -4096 && rel > -28672 ? 1 : 0);
            return input;
        }
        if (plan.Yaw is { } target && NavFollower.YawError(yaw, target) > plan.Tolerance)
        {
            // Turn before moving: the keys are relative to the view.
            input.BT_Up = 0;
            input.BT_Down = 0;
            input.BT_Left = 0;
            input.BT_Right = 0;
        }

        return input;
    }

    /// <summary>The sticky cam or network camera this controller's mouse turns, or null.</summary>
    internal static SOrientableObject? SteeredCam(SPlayerController controller) =>
        OpenScct.Game.Equipment.GadgetStates.InStickyCamViewState(controller) && controller.SBPawn is { UsedObject: SOrientableObject cam } pawn &&
        (cam is not SCamNetwork shared || ReferenceEquals(shared.aUsedByPawn, pawn)) ? cam : null;

    private void Stance(SBasePawn pawn, ref AiInput input, bool? crouched, float now)
    {
        if (_crouchFrames > 0)
        {
            input.bCrouch = 1;
            _crouchFrames--;
            return;
        }

        // The crouch key flips a latch (ComputeCrouchOrRoll) that the walking state later turns into the stance
        // (ProcessCrouch). Compare the latch and not the stance, or a second press flips it back.
        if (crouched is not { } want ||
            pawn.Physics != EPhysics.PHYS_Walking && !(want && pawn.Physics == EPhysics.PHYS_Falling && Brain is SpyAi { Follower.LandsSoftly: true }) ||
            Controller.bCrouchWithRoll == want || now - _crouchAt < 0.6f)
        {
            return;
        }

        // The key toggles. Hold it for three ticks.
        _crouchAt = now;
        _crouchFrames = 2;
        input.bCrouch = 1;
    }
}
