using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.Objectives;

/// <summary>
/// Double Agent's way of hacking, a rule of Alternate Mode (docs/REMOTE-HACKING.md): the spy raises a hacking unit, aims
/// at a terminal or a hackable panel and works on it from a distance while they may walk, crouch and turn. The client only
/// asks to start or stop. Everything else is decided here on the server, once a tick.
/// </summary>
public static class RemoteHacking
{
    /// <summary>The far edge of each zone, from the spy's middle to the target.</summary>
    [Provenance(ProvenanceKind.Decoded, "Double Agent GameReplicationInfo.iDistanceToHack 400, 700, 1200; zone test at 0x10dee750 (squared 3D distance, edge included)")]
    public static ReadOnlySpan<float> Zones => [400f, 700f, 1200f];

    /// <summary>How fast each zone works.</summary>
    [Provenance(ProvenanceKind.Decoded, "Double Agent GameReplicationInfo.fMultForHack 1.0, 0.5, 0.25")]
    public static ReadOnlySpan<float> Speeds => [1f, 0.5f, 0.25f];

    /// <summary>How long the target may be out of sight before the hack stops (s).</summary>
    [Provenance(ProvenanceKind.Decoded, "Double Agent PipoGun.fLatenceTime 1.0, counted from fLastDetection in 0x10defa90")]
    public const float SightGrace = 1f;

    /// <summary>The part of the screen's width and height, about its middle, a target must be in to start.</summary>
    [Provenance(ProvenanceKind.Decoded, "Double Agent PipoGun.fSquareOfDetection 0.5, used by 0x10def170 only until the target is verified")]
    public const float AimSquare = 0.5f;

    /// <summary>The spy's top speed with the unit up (uu/s).</summary>
    [Provenance(ProvenanceKind.Decoded, "Double Agent PawnSpy.MaxSpeedWithWeapon 250")]
    public const float MaxSpeed = 250f;

    /// <summary>How long raising the unit takes before the work starts (s).</summary>
    [Provenance(ProvenanceKind.Decoded, "Double Agent's clips DrawStSpBg2 and DrawCrSpBg2: 19 frames at 30 a second")]
    public const float RaiseSeconds = 19f / 30f;

    /// <summary>How much longer a panel takes from a distance than by hand.</summary>
    [Provenance(ProvenanceKind.Decoded, "Double Agent HackingPanel.hackingDuration 10, hackingDurationDist 20")]
    public const float PanelDistanceFactor = 2f;

    /// <summary>The other heights at which a hidden target is tried again.</summary>
    [Provenance(ProvenanceKind.Decoded, "Double Agent 0x10def3e0: an objective is traced again 60 uu higher and 60 uu lower")]
    private const float SightHeight = 60f;

    /// <summary>How far behind the spy the camera's sight starts.</summary>
    [Provenance(ProvenanceKind.Decoded, "Double Agent ShadowStrikeSettings.ini, ECM_Walking distance n=180")]
    private const float CameraBack = 180f;

    [Provenance(ProvenanceKind.Estimated, "the middle of a terminal or panel: its pivot lies at its foot or in its wall")]
    private const float TargetRise = 20f;

    [Provenance(ProvenanceKind.Estimated, "the server knows the view a moment late: it accepts an aim this many times as wide as the client's")]
    private const float ServerAimSlack = 2.2f;

    [Provenance(ProvenanceKind.Estimated, "a fall or a run this short (a step, a push) does not end the hack")]
    private const float StepGrace = 0.35f;

    /// <summary>The sight test costs traces: it runs this often (s).</summary>
    private const float SightEvery = 0.1f;

    /// <summary>The host turned the rule on.</summary>
    public static bool On(SPlayerController? pc) => pc?.HostRules is { RemoteHacking: true };

    /// <summary>The zone's speed at a distance, 0 out of range.</summary>
    public static float SpeedAt(float distance)
    {
        for (int i = 0; i < Zones.Length; i++)
        {
            if (distance <= Zones[i])
            {
                return Speeds[i];
            }
        }

        return 0f;
    }

    /// <summary>The zone's speed between a spy and a target, 0 out of range.</summary>
    public static float SpeedTo(Pawn spy, Actor target) => SpeedAt((target.Location - spy.Location).Size());

    /// <summary>The point of a target that is aimed at.</summary>
    public static FVector PointOf(Actor target) => target.Location + new FVector(0f, 0f, TargetRise);

    /// <summary>A terminal, or a panel that has a hack time, that a spy could hack right now, whatever the distance.</summary>
    public static bool CanHack(Actor? target, SPlayerController pc)
    {
        switch (target)
        {
            case SComputerObjectiveTrigger { bDeleteMe: false, bActive: true, bLocked: false, bHidden: false } terminal:
                return terminal.Objective is not { ObjectiveTaken: true } && terminal.SkinState != SComputerObjectiveTrigger.SKIN_Hacked &&
                    !terminal.IsInState(K.s_RestoreAfterAlarm);
            case SInterrupteur { bDeleteMe: false, iHackingTime: > 0, iAttenteAvantActivation: 0, TriggerInteraction: { bUsable: true, bInUse: false } entry }:
                return ObjectiveNatives.UsableByAllows(entry.UsableBy, ObjectiveNatives.PawnTypeOf(pc)) &&
                    !entry.IsInState(K.s_Hacking) && !entry.IsInState(K.WaitingBeforeActivation) && !entry.IsInState(K.WaitingBeforeDesactivation);
            default:
                return false;
        }
    }

    /// <summary>
    /// Whether the spy can hold the unit up: alive, on their feet or crouched in the ordinary walk, with empty hands.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "Double Agent 0x10dee530 (unit in hand, no gadget in use, Health above 0, not knocked out) and 0x10dee990 (walking pawn states)")]
    [Provenance(ProvenanceKind.Estimated, "Double Agent also allows it under a horizontal pipe. Here the spy must stand on the floor")]
    public static bool CanHoldUnit(SPlayerController pc) =>
        pc.Pawn is SPawnAttaque { Health: > 0, bDeleteMe: false, WeaponLoaded: 0, bWeaponTransit: false, bLyingOnGround: false, bStickyShocking: false,
            IsCrawling: false, bIsRolling: false } && pc.StateNode is SPlayerController.s_PlayerWalkingMario and not SPlayerController.s_PlayerWalkingMario_T_0HTo2H
            and not SPlayerController.s_PlayerWalkingMario_T_2HToOH;

    /// <summary>
    /// Where the spy's camera looks from, worked out the same way on both machines: straight behind the head, pulled in
    /// where a wall is in the way.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "stands in for the game's camera, which the server does not run for a remote player")]
    public static FVector CameraPoint(Pawn spy, FRotator view)
    {
        return PulledIn(spy, Eye(spy), view.Vector() * -CameraBack);
    }

    /// <summary>Where the camera looks from while the unit is up: over the right shoulder.</summary>
    [Provenance(ProvenanceKind.Decoded, "Double Agent ShadowStrikeSettings.ini, ECM_SecondPerson: 27 to the right, 30 back, crouched 10 back and 20 up. The game's camera modes of that name have the same numbers")]
    public static FVector ShoulderPoint(Pawn spy, FRotator view)
    {
        view.GetAxes(out FVector x, out FVector y, out _);
        FVector eye = Eye(spy);
        FVector off = y * 27f + (spy.bIsCrouched ? x * -10f + new FVector(0f, 0f, 20f) : x * -30f);
        return PulledIn(spy, eye, off);
    }

    private static FVector PulledIn(Pawn spy, FVector eye, FVector off) =>
        GadgetWorld.Line(spy, eye + off, eye, GadgetWorld.SightFlags & ~Physics.Collision.ETraceFlags.TRACE_StopAtFirstHit, out var hit)
            ? eye + off * MathF.Max(0f, hit.Time - 0.06f) : eye + off;

    private static FVector Eye(Pawn spy) => spy.Location + new FVector(0f, 0f, spy.BaseEyeHeight);

    /// <summary>
    /// A clear line to the target from the spy's camera, or from their eyes. A spy behind a corner can so hack what only
    /// their camera sees, as in Double Agent.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "Double Agent 0x10def3e0: the line from the pawn to the camera, then from the camera to the target")]
    public static bool Sees(Pawn spy, FRotator view, Actor target)
    {
        FVector at = PointOf(target);
        FVector camera = ShoulderPoint(spy, view), eye = Eye(spy);
        var up = new FVector(0f, 0f, SightHeight);
        return Open(spy, camera, at, target) || Open(spy, eye, at, target) || Open(spy, camera, at + up, target) || Open(spy, camera, at - up, target);
    }

    private static bool Open(Pawn spy, FVector from, FVector to, Actor target) =>
        !GadgetWorld.Line(spy, to, from, GadgetWorld.SightFlags & ~Physics.Collision.ETraceFlags.TRACE_StopAtFirstHit, out var hit) ||
        ReferenceEquals(hit.Actor, target) || (hit.Location - to).Size() <= InteractionReach.MountDepth;

    /// <summary>
    /// How far off the middle of the screen the target is, 1 at the edge of the part it must be in, or a huge number when
    /// it is behind the view.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "a 90 degree wide 16:9 view; Double Agent asks the drawn screen")]
    public static float AimOff(Pawn spy, FRotator view, Actor target)
    {
        // From behind, or from the eyes of a spy who plays in first person.
        FVector at = PointOf(target);
        return MathF.Min(AimOff(CameraPoint(spy, view), view, at), AimOff(Eye(spy), view, at));
    }

    private static float AimOff(FVector camera, FRotator view, FVector at)
    {
        view.GetAxes(out FVector x, out FVector y, out FVector z);
        FVector to = at - camera;
        float ahead = to | x;
        return ahead < 1f ? float.MaxValue : MathF.Max(MathF.Abs(to | y), MathF.Abs(to | z) * 16f / 9f) / (ahead * AimSquare);
    }

    /// <summary>
    /// What pressing Use would hack: in range, in the middle of the screen and in sight, the best aimed one first. A panel
    /// within arm's reach is left to the hands, which are faster.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "Double Agent's choice among several (0x10deeeb0) is not decoded: the one nearest to the middle of the screen")]
    public static Actor? FindTarget(SPlayerController pc)
    {
        if (!On(pc) || !CanHoldUnit(pc) || pc.Pawn is not { } spy)
        {
            return null;
        }

        Actor? best = null;
        float bestOff = 1f;
        foreach (SBasicGamePlayObject target in pc.XLevel.AllActors<SBasicGamePlayObject>())
        {
            if (target is not (SComputerObjectiveTrigger or SInterrupteur { iHackingTime: > 0 }) || SpeedTo(spy, target) <= 0f)
            {
                continue;
            }

            float off = AimOff(spy, pc.Rotation, target);
            if (off <= bestOff && CanHack(target, pc) && !(target is SInterrupteur { TriggerInteraction: { } entry } && entry.Touching.Contains(spy) && entry.CanUse(pc)) &&
                Sees(spy, pc.Rotation, target))
            {
                best = target;
                bestOff = off;
            }
        }

        return best;
    }

    /// <summary>The server's answer to a spy who asks to hack <paramref name="target"/>. False leaves everything as it was.</summary>
    public static bool Start(SPlayerController pc, Actor? target)
    {
        if (pc.Role != ENetRole.ROLE_Authority || !On(pc) || !CanHoldUnit(pc) || pc.Pawn is not SPawnAttaque spy || !CanHack(target, pc) ||
            SpeedTo(spy, target!) <= 0f || !(AimOff(spy, pc.Rotation, target!) <= ServerAimSlack) ||
            !Sees(spy, pc.Rotation, target!))
        {
            return false;
        }

        if (ReferenceEquals(spy.RemoteHackTarget, target))
        {
            return true;
        }

        Stop(spy, true);
        float now = spy.Level.TimeSeconds;
        spy.RemoteHackTarget = target;
        spy.RemoteHack = new RemoteHackRun { Raised = now + RaiseSeconds, Seen = now, NextSight = now + SightEvery, Steady = now, Health = spy.Health };
        return true;
    }

    /// <summary>Ends a spy's hack on the server. The terminal keeps what was hacked.</summary>
    public static void Stop(SPawnAttaque spy, bool interrupted)
    {
        Actor? target = spy.RemoteHackTarget;
        RemoteHackRun run = spy.RemoteHack;
        spy.RemoteHackTarget = null;
        spy.RemoteHack = default;
        if (!run.Working || target is null || target.bDeleteMe)
        {
            return;
        }

        if (interrupted)
        {
            ObjectiveMessages.Broadcast(spy, K.MsgInterrupted);
        }

        switch (target)
        {
            case SComputerObjectiveTrigger terminal:
                terminal.EndRemoteHack(spy);
                break;
            case SInterrupteur { TriggerInteraction: { } entry } when entry.IsInState(K.s_Hacking) && run.Player is { } pc:
                entry.eventPostInteract(pc, K.SubFailed);
                break;
        }
    }

    /// <summary>One server tick of a spy's hack.</summary>
    public static void Tick(SPawnAttaque spy, float dt)
    {
        if (spy.RemoteHackTarget is not { } target)
        {
            return;
        }

        float now = spy.Level.TimeSeconds;
        RemoteHackRun run = spy.RemoteHack;
        float speed = SpeedTo(spy, target);
        // A hit ends the hack at a computer in the game too (terminal-hack.md rule 27).
        if (spy.Controller is not SPlayerController pc || !On(pc) || !CanHoldUnit(pc) || speed <= 0f || WasHit(spy, run))
        {
            Stop(spy, true);
            return;
        }

        if (target.bDeleteMe || (!run.Working || target is SComputerObjectiveTrigger ? !CanHack(target, pc) :
            target is SInterrupteur { TriggerInteraction: { } hacked } && !hacked.IsInState(K.s_Hacking)))
        {
            Stop(spy, false);
            return;
        }

        if (now >= run.NextSight)
        {
            run.NextSight = now + SightEvery;
            if (Sees(spy, pc.Rotation, target))
            {
                run.Seen = now;
            }
        }

        if (spy.Physics == EPhysics.PHYS_Walking && spy.Velocity.Size2D() <= MaxSpeed * 1.15f)
        {
            run.Steady = now;
        }

        if (now - run.Seen > SightGrace || now - run.Steady > StepGrace)
        {
            spy.RemoteHack = run;
            Stop(spy, true);
            return;
        }

        if (!run.Working)
        {
            if (now >= run.Raised)
            {
                run.Working = true;
                run.Player = pc;
                spy.RemoteHack = run;
                Begin(spy, pc, target);
            }

            spy.RemoteHack = spy.RemoteHackTarget is null ? default : run;
            return;
        }

        run.Done += dt * speed;
        spy.RemoteHack = run;
        if (target is SComputerObjectiveTrigger terminal)
        {
            terminal.AdvanceRemoteHack(spy, dt * speed * terminal.RemoteRate);
        }
        else if (target is SInterrupteur { TriggerInteraction: { } entry } panel)
        {
            float left = PanelSeconds(panel) - run.Done;
            if (left > 0f)
            {
                entry.MinTriggerTime = ObjectiveNatives.PreciseElapsedTime(spy.Level) + left / speed;
                return;
            }

            spy.RemoteHackTarget = null;
            spy.RemoteHack = default;
            entry.eventPostInteract(pc, K.SubSuccess);
        }
    }

    [Provenance(ProvenanceKind.Estimated, "Chaos Theory's rule. Double Agent's SpyWalkHacking state has no damage handler of its own, and none was found elsewhere")]
    private static bool WasHit(SPawnAttaque spy, in RemoteHackRun run) => spy.Health < run.Health;

    /// <summary>A panel's seconds from the nearest zone.</summary>
    public static float PanelSeconds(SInterrupteur panel) => SwitchHackRules.HackSeconds(panel) * PanelDistanceFactor;

    private static void Begin(SPawnAttaque spy, SPlayerController pc, Actor target)
    {
        if (target is SComputerObjectiveTrigger terminal)
        {
            terminal.BeginRemoteHack(spy);
        }
        else if (target is SInterrupteur { TriggerInteraction: { } entry })
        {
            entry.InstigatorTempo = pc;
            entry.Interact(pc, K.SubStart);
        }
    }
}

/// <summary>The server's notes on one spy's running hack. Not replicated.</summary>
public struct RemoteHackRun
{
    /// <summary>When the unit is up and the work starts.</summary>
    public float Raised;

    /// <summary>When the target was last in sight, and when the spy last walked no faster than the unit allows.</summary>
    public float Seen, Steady;

    public float NextSight;

    /// <summary>The spy's health when the unit went up.</summary>
    public int Health;

    /// <summary>The unit is up and works on the target.</summary>
    public bool Working;

    /// <summary>Seconds of work so far, at the nearest zone's speed.</summary>
    public float Done;

    public SPlayerController? Player;
}
