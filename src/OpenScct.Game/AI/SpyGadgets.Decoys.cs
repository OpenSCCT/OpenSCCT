using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Game.Svm;
using OpenScct.Physics.Collision;
using OpenScct.Provenance;
using EK = OpenScct.Game.Equipment.K;

namespace OpenScct.Game.AI;

/// <summary>
/// The gadgets that mislead, mark or turn round:
/// <list type="bullet">
/// <item><b>Alarm snare</b>: shot onto a wall away from the terminal the spy wants and within a guard's hearing. Its
/// steps and breaths draw him there; near a camera or a beam it also sets off the alarm.</item>
/// <item><b>Spy bullet</b>: at a merc who looks elsewhere, or at the wall by the terminal when a merc is believed
/// there. A marked merc shows on every spy's radar (AiController.ReadMarks).</item>
/// <item><b>Clone</b>: sent off across the view of a merc who has the spy, or past a guard, never the way the spy goes
/// himself. Mercs take it for him.</item>
/// <item><b>Mine hack</b>: a mine beside the way is walked up to, past its beam and at a creep, and turned on the
/// mercs.</item>
/// </list>
/// </summary>
public sealed partial class SpyGadgets
{
    private readonly List<int> _hackNodes = new();
    private readonly Dictionary<SMines, float> _hackSkip = new();
    private float _nextSnare;
    private float _nextBullet;
    private float _nextClone;
    private float _nextHack;
    private bool _decoyDone;
    private int _cloneYaw;
    private Actor? _markedTerminal;
    private SMines? _mine;
    private FVector _hackFloor;
    private bool _hackCrouched;
    private float _hackPressAt;

    public int Snares { get; private set; }

    /// <summary>When this spy last set a snare.</summary>
    public float SnareSetAt { get; private set; } = -100f;

    public int Bullets { get; private set; }

    public int Clones { get; private set; }

    public int MinesHacked { get; private set; }

    private void ResetDecoys()
    {
        _decoyDone = false;
        _markedTerminal = null;
        _mine = null;
        _hackSkip.Clear();
        _nextSnare = _nextBullet = _nextClone = _nextHack = 0f;
    }

    private void CountDecoy()
    {
        _decoyDone = true;
        switch (_act)
        {
            case SpyGadgetAct.Snare:
                Snares++;
                SnareSetAt = _bot.World.Now;
                break;
            case SpyGadgetAct.SpyBullet:
                Bullets++;
                break;
            case SpyGadgetAct.Clone:
                Clones++;
                break;
            case SpyGadgetAct.MineHack:
                MinesHacked++;
                break;
        }
    }

    /// <summary>One look's chance of going for a decoy: every skill does, the practised sooner.</summary>
    private bool DecoyRoll() => Roll(SpyGadgetK.DecoyBaseChance + SpyGadgetK.DecoySkillChance * _bot.Utility);

    // ---- the alarm snare ---------------------------------------------------------------------------------------

    private bool SetSnare(SBasePawn spy, SpyAi brain, Pawn? merc, float dist, bool facing, float now)
    {
        if (now < _nextSnare || brain.DecoyFor is not { } terminal ||
            merc is not null && facing && dist < SpyGadgetK.WatchedRange ||
            Slot(spy, out SGadNoiseEmitter? gun) is not (>= 0 and var slot) || !Ready(gun!, now) || _bot.World.BudgetSpent)
        {
            return false;
        }

        // Close enough to hack already: there is nothing to draw him from any more.
        if ((terminal.Location - spy.Location).Size() < SpyGadgetK.SnareHackRange) return false;
        foreach (SNoiseEmitter live in _bot.World.Snares)
        {
            if (ReferenceEquals(live.Owner, _bot.Controller)) return false;
        }

        AiContact? guard = null;
        foreach (AiContact c in _bot.Memory.Contacts)
        {
            if (c.Pawn is SPAWNDEFENSE && c.Confidence > 0.35f && (c.Position - terminal.Location).Size() < SpyGadgetK.SnareGuardRange &&
                (guard is null || c.Confidence > guard.Confidence)) guard = c;
        }

        if (guard is null) return false;
        _nextSnare = now + 0.5f;
        if (brain.Goal != SpyAi.GDivert && !DecoyRoll() || !SnareWall(spy, brain, terminal.Location, guard.Position, out FVector wall)) return false;
        StartAimed(SpyGadgetAct.Snare, slot, gun!, null, wall, now);
        return true;
    }

    /// <summary>
    /// A wall the launcher reaches from here, within the guard's earshot and well away from the terminal, the spy and
    /// his way in; best beside a camera or a beam, whose alarm the snare then sets off.
    /// </summary>
    private bool SnareWall(SBasePawn spy, SpyAi brain, FVector terminal, FVector guard, out FVector wall)
    {
        wall = default;
        float best = float.MinValue;
        _bot.World.ChargeWork(SpyGadgetK.SnareProbes);
        FVector way = (terminal - spy.Location).SafeNormal();
        for (int i = 0; i < SpyGadgetK.SnareProbes; i++)
        {
            var view = new FRotator((i & 1) == 0 ? 400 : 2200, i * (65536 / SpyGadgetK.SnareProbes), 0);
            FCoords muzzle = CombatNatives.SpyPistolCoords(spy, view);
            if (!GadgetWorld.Line(spy, muzzle.Origin + muzzle.XAxis * SpyGadgetK.SnareReach, muzzle.Origin, SGadStickyCam.StickTraceFlags,
                    out FCheckResult hit) || !GadgetWorld.IsWorldGeometry(hit.Actor)) continue;
            FVector at = hit.Location;
            float toSpy = (at - spy.Location).Size(), toTerminal = (at - terminal).Size(), toGuard = (at - guard).Size();
            if (toSpy < SpyGadgetK.SnareSpyMin || toTerminal < SpyGadgetK.SnareTerminalMin || toGuard > SpyGadgetK.SnareHeard) continue;
            float score = MathF.Min(toTerminal, 1500f) + MathF.Min(toSpy, 1000f) * 0.5f - MathF.Abs(toGuard - 500f) * 0.5f -
                MathF.Max(0f, way | (at - spy.Location).SafeNormal()) * 300f;
            foreach (SBasicGamePlayObject device in brain.Security.Known)
            {
                if (device is SCamera or SLaserTrigger && SpySecurity.Active(device) && (device.Location - at).Size() < SpyGadgetK.SnareAlarmRange)
                {
                    score += 400f;
                    break;
                }
            }

            if (score > best)
            {
                best = score;
                wall = at;
            }
        }

        return best > float.MinValue;
    }

    // ---- the spy bullet ----------------------------------------------------------------------------------------

    private bool MarkMerc(SBasePawn spy, SpyAi brain, Pawn? merc, float dist, bool facing, float now)
    {
        if (now < _nextBullet || brain.Goal is not (SpyAi.GHack or SpyAi.GIdle or SpyAi.GObjective or SpyAi.GHide) ||
            merc is not null && facing && dist < SpyGadgetK.WatchedRange ||
            Slot(spy, out SSpyBulletLauncher? gun) is not (>= 0 and var slot) || !Ready(gun!, now)) return false;

        _nextBullet = now + 0.25f;
        AiContact? best = null;
        float bestD = SpyGadgetK.BulletMax;
        foreach (AiContact c in _bot.Memory.Contacts)
        {
            // Seen now, or a moment ago: he may walk with his eyes on the way.
            if (c.Source != AiContactSource.Seen || now - c.LastConfirmedAt > SpyGadgetK.BulletFreshSeconds ||
                c.Pawn is not SPAWNDEFENSE { bSpyBulletOn: false }) continue;
            float d = (c.Position - spy.Location).Size();
            if (ComesNear(c.Pawn, spy, d)) return false;
            if (d > SpyGadgetK.BulletMin && d < bestD && _bot.World.LineOpen(AiSight.Eye(spy), c.Position))
            {
                bestD = d;
                best = c;
            }
        }

        if (best is not null)
        {
            if (!DecoyRoll()) return false;
            StartAimed(SpyGadgetAct.SpyBullet, slot, gun!, best.Pawn, best.Position, now);
            return true;
        }

        // Nobody in sight, one believed about the terminal: the marker on the wall there shows him.
        if (merc is not null || brain.Wanted is not { } terminal || ReferenceEquals(terminal, _markedTerminal) ||
            !MercKnownWithin(terminal.Location, SpyGadgetK.MarkerMercRange, 0.3f)) return false;
        FVector eye = AiSight.Eye(spy);
        FVector to = terminal.Location - eye;
        float far = to.Size();
        if (far is < SpyGadgetK.MarkerMin or > SpyGadgetK.BulletMax ||
            !GadgetWorld.Line(spy, eye + to * ((far + 100f) / far), eye, SGadStickyCam.StickTraceFlags, out FCheckResult hit) ||
            hit.Actor is Mover || (hit.Location - terminal.Location).Size() > SpyGadgetK.MarkerFit || !DecoyRoll()) return false;
        _markedTerminal = terminal;
        StartAimed(SpyGadgetAct.SpyBullet, slot, gun!, null, hit.Location, now);
        return true;
    }

    /// <summary>He walks up to the spy and is here before the shot is made: no moment to stand and aim.</summary>
    private static bool ComesNear(Pawn merc, SBasePawn spy, float dist) => dist < SpyGadgetK.BulletWalkUpRange && Closing(merc, spy);

    /// <summary>The view that puts the launcher's shot on a point: the drawn gun follows part of the view's pitch.</summary>
    private FRotator ShotView(SBasePawn spy, FVector point)
    {
        float offset = spy.bIsCrouched ? CombatNatives.SpyPistolCrouchedPitchOffset : CombatNatives.SpyPistolStandingPitchOffset;
        FRotator view = (point - AiSight.Eye(spy)).Rotation();
        for (int i = 0; i < 3; i++)
        {
            FRotator ray = (point - ShotOrigin(CombatNatives.SpyPistolCoords(spy, new FRotator(Wrap(view.Pitch), view.Yaw, 0)))).Rotation();
            view = new FRotator(SvmMath.Round((Wrap(ray.Pitch) - offset) / CombatNatives.SpyPistolPitchShare), ray.Yaw, 0);
        }

        return view;
    }

    private FVector ShotOrigin(in FCoords hand) => _act == SpyGadgetAct.SpyBullet
        ? hand.Origin + hand.XAxis * EK.SpyBulletHandForward + hand.YAxis * EK.SpyBulletHandRight + hand.ZAxis * EK.SpyBulletHandUp
        : hand.Origin;

    /// <summary>A straight shot at a wall or a merc: it goes once the gun is on the point.</summary>
    private void AimShot(SBasePawn spy, float now, ref AiPlan plan)
    {
        bool seen = true;
        if (_target is not null)
        {
            if (_bot.Memory.Find(_target) is not { } contact || now - contact.LastConfirmedAt > SpyGadgetK.BulletFreshSeconds)
            {
                Enter(Step.Holster, now);
                return;
            }

            seen = contact.BodyVisible;
            _aimPoint = contact.Position;
            if (_act == SpyGadgetAct.SpyBullet && seen && ComesNear(contact.Pawn, spy, (contact.Position - spy.Location).Size()))
            {
                Enter(Step.Holster, now);
                return;
            }
        }

        FRotator aim = ShotView(spy, _aimPoint);
        plan.Yaw = aim.Yaw & 0xFFFF;
        plan.Pitch = aim.Pitch;
        plan.Tolerance = 65536;
        FRotator view = _bot.Controller.Rotation;
        float far = MathF.Max(1f, (_aimPoint - spy.Location).Size());
        float tolerance = SvmMath.Clamp(SpyGadgetK.ShotMiss / far * (32768f / MathF.PI), SpyGadgetK.ShotAimMin, SpyGadgetK.ShotAimMax);
        bool on = NavFollower.YawError(view.Yaw & 0xFFFF, aim.Yaw & 0xFFFF) <= tolerance &&
            Math.Abs(Wrap(view.Pitch) - Wrap(aim.Pitch)) <= tolerance;
        if (on && seen && now - _stepAt >= SpyGadgetK.CamAimSeconds * CamClumsiness)
        {
            _lastUsedBefore = _gadget!.LastUsed;
            plan.Keys.Press(AiCommand.AltFire);
            plan.Keys.bAltFire = 0;
            Enter(Step.Release, now);
        }
        else if (now - _stepAt > SpyGadgetK.ShotGiveUp)
        {
            Enter(Step.Holster, now);
        }
    }

    // ---- the clone ---------------------------------------------------------------------------------------------

    private bool SendClone(SBasePawn spy, SpyAi brain, Pawn? merc, float dist, bool facing, bool hurt, float now)
    {
        if (now < _nextClone || Slot(spy, out CloneGadget? gadget) is not (>= 0 and var slot) || !Ready(gadget!, now)) return false;

        // A merc who has the spy, or a guard at the terminal who has not.
        AiContact? watcher = null;
        bool caught = hurt || merc is not null && facing && dist < SpyGadgetK.CloneFacedRange;
        foreach (AiContact c in _bot.Memory.Contacts)
        {
            if (c.Pawn is not SPAWNDEFENSE || c.Confidence <= 0.4f) continue;
            if (caught ? merc is not null && !ReferenceEquals(c.Pawn, merc)
                : brain.Wanted is not { } t || (c.Position - t.Location).Size() > SpyGadgetK.GuardRange ||
                  (t.Location - spy.Location).Size() > SpyGadgetK.CloneDecoyRange) continue;
            if (watcher is null || c.Confidence > watcher.Confidence) watcher = c;
        }

        if (watcher is null) return false;
        _nextClone = now + 0.5f;
        if (!caught && !DecoyRoll() || !CloneWay(spy, watcher.BelievedEye, caught ? null : brain.Wanted?.Location, out _cloneYaw)) return false;
        StartQuick(SpyGadgetAct.Clone, slot, gadget!, watcher.Pawn, now);
        return true;
    }

    /// <summary>
    /// The way the clone runs: far, open and across the watcher's view, neither at him nor where the spy goes
    /// himself.
    /// </summary>
    private bool CloneWay(SBasePawn spy, FVector watcher, FVector? goal, out int yaw)
    {
        yaw = 0;
        float best = float.MinValue;
        FVector from = spy.Location;
        FVector toWatcher = Flat(watcher - from);
        FVector own = goal is { } g ? Flat(g - from) : Flat(spy.Velocity);
        for (int i = 0; i < 16; i++)
        {
            FVector way = new FRotator(0, i * 4096, 0).Vector();
            // On the run his own way is taken, which left the clone running straight at the merc.
            if (MathF.Abs(way | toWatcher) > SpyGadgetK.CloneAcross) continue;
            float open = 0f;
            for (int step = 1; step <= 4 && _bot.World.LineOpen(from, from + way * (step * 250f)); step++) open = step * 250f;
            if (open < SpyGadgetK.CloneRun || !_bot.World.LineOpen(watcher, from + way * SpyGadgetK.CloneRun)) continue;
            float score = open - MathF.Abs(way | toWatcher) * 500f - MathF.Max(0f, way | own) * 500f;
            if (score > best)
            {
                best = score;
                yaw = i * 4096;
            }
        }

        return best > float.MinValue;
    }

    private static FVector Flat(FVector v) => new FVector(v.X, v.Y, 0f).SafeNormal();

    // ---- the mine hack ----------------------------------------------------------------------------------------

    private bool StartMineHack(SBasePawn spy, SpyAi brain, Pawn? merc, float dist, bool facing, float now)
    {
        if (now < _nextHack || brain.Goal is not (SpyAi.GHack or SpyAi.GIdle or SpyAi.GObjective) ||
            merc is not null && (dist < SpyGadgetK.HackMercMin || facing && dist < SpyGadgetK.WatchedRange) ||
            Slot(spy, out MineHackGadget? tool) is not (>= 0 and var slot) || !Ready(tool!, now)) return false;

        _nextHack = now + 0.5f;
        foreach (SBasicGamePlayObject device in brain.Security.Known)
        {
            if (device is not SMines { CanBeHacked: true } mine || (mine.Location - spy.Location).Size() > SpyGadgetK.HackRange ||
                _hackSkip.TryGetValue(mine, out float until) && now < until) continue;
            if (!HackSpot(spy, brain, mine, out _hackFloor, out _hackCrouched)) continue;
            // One try, then the way goes on; a mine that would not be hacked is left for a while.
            _hackSkip[mine] = now + SpyGadgetK.HackAgain;
            _mine = mine;
            Begin(SpyGadgetAct.MineHack, Step.Select, slot, tool!, null, now);
            return true;
        }

        return false;
    }

    /// <summary>The nearest floor within the tool's reach of the mine, clear of every beam, with a straight walk to it.</summary>
    private bool HackSpot(SBasePawn spy, SpyAi brain, SMines mine, out FVector floor, out bool crouched)
    {
        floor = default;
        crouched = true;
        FVector feet = NavFollower.Feet(spy);
        NavGraph graph = _bot.World.SpyNav;
        graph.NodesNear(mine.Location, SpyGadgetK.HackReach, _hackNodes);
        FVector face = mine.Location + mine.Rotation.Vector() * 6f;
        float best = float.MaxValue;
        foreach (int node in _hackNodes)
        {
            FVector at = graph.Node(node).Floor;
            float walk = (at - feet).Size();
            if (walk >= best) continue;
            bool low = (at + new FVector(0f, 0f, AiK.SpyCrouchHeight) - mine.Location).Size() < SpyGadgetK.HackReach;
            if (!low && (!graph.Node(node).Standing ||
                    (at + new FVector(0f, 0f, AiK.StandingHeight) - mine.Location).Size() >= SpyGadgetK.HackReach)) continue;
            float eye = low ? AiK.SpyCrouchHeight + AiK.EyeHeightCrouched : AiK.StandingHeight + AiK.EyeHeightStanding;
            if (!_bot.World.LineOpen(at + new FVector(0f, 0f, eye), face) || !brain.Follower.Clear(feet, at, true) ||
                CrossesBeam(brain, feet, at)) continue;
            best = walk;
            floor = at;
            crouched = low;
        }

        return best < float.MaxValue;
    }

    private static bool CrossesBeam(SpyAi brain, FVector from, FVector to)
    {
        int steps = 1 + (int)((to - from).Size() / 20f);
        foreach (SBasicGamePlayObject device in brain.Security.Known)
        {
            if (device is not (SMineLaser or SMinePoison or SLaserTrigger)) continue;
            for (int i = 0; i <= steps; i++)
            {
                FVector center = from + (to - from) * (i / (float)steps) + new FVector(0f, 0f, AiK.StandingHeight);
                if (SpySecurity.Covers(device, center, AiK.PawnRadius + 8f, AiK.StandingHeight)) return true;
            }
        }

        return false;
    }

    /// <summary>Creeps up to the mine, looks at it and holds Use Gadget until it is turned.</summary>
    private void HackMine(SBasePawn spy, float now, ref AiPlan plan)
    {
        StandStill(ref plan);
        plan.Keys = default;
        if (Thrown())
        {
            Count();
            Finish(now, 1f);
            return;
        }

        Pawn? merc = NearestSeen(spy, out float dist, out bool facing);
        if (_mine is not { CanBeHacked: true } mine || now - _bot.HurtAt < 1f || !ReferenceEquals(spy.SelectedGadget, _gadget) ||
            merc is not null && (dist < SpyGadgetK.HackMercMin || facing && dist < SpyGadgetK.WatchedRange))
        {
            Finish(now, 3f);
            return;
        }

        LookAt(mine.Location, ref plan);
        FVector to = _hackFloor - NavFollower.Feet(spy);
        if (!_pressed && NavFollower.Horizontal(to) > SpyGadgetK.HackStand)
        {
            plan.Crouched = true;
            plan.MoveYaw = to.Rotation().Yaw & 0xFFFF;
            plan.Keys.BT_Up = 1;
            return;
        }

        plan.Crouched = _hackCrouched;
        FVector aim = (mine.Location - AiSight.Eye(spy)).SafeNormal();
        if (!_pressed)
        {
            if ((aim | _bot.Controller.Rotation.Vector()) < SpyGadgetK.HackAimCos || spy.bIsCrouched != _hackCrouched ||
                now - _hackPressAt < 0.3f) return;
            plan.Keys.Press(AiCommand.AltFire);
            plan.Keys.bAltFire = 1;
            _pressed = true;
            _hackPressAt = now;
            return;
        }

        // The key stays down for the three seconds; let go and pressed again when the hack did not take.
        if (now - _hackPressAt > 0.4f && _gadget is MineHackGadget { HeldHackPercent: 0 })
        {
            _pressed = false;
            _hackPressAt = now;
            return;
        }

        plan.Keys.bAltFire = 1;
    }
}
