using System;
using System.Runtime.CompilerServices;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.Objectives;

/// <summary>The server's record of who is using what. A client's call is only a request.</summary>
internal static class InteractionAuthorization
{
    private sealed class Session(SPlayerController player, STriggerInteraction entry)
    {
        public readonly SPlayerController Player = player;
        public readonly Pawn Pawn = player.Pawn!;
        public readonly STriggerInteraction Entry = entry;
        public readonly float Created = player.XLevel.WorldTimeSeconds;
        public bool Started;
        public bool HoldStarted;
        public float EarliestCompletion;
    }

    private static readonly ConditionalWeakTable<SPlayerController, Session> Players = new();
    private static readonly ConditionalWeakTable<SInteractObject, Session> Entries = new();

    public static bool Begin(SPlayerController pc, SInteractObject? entry, int index)
    {
        // All world and mate entries have one Init action. SubStart, Success and Hold are later phases, never menu
        // indices.
        if (index != 0 || entry is null || !CanReach(pc, entry) ||
            (!pc.eventCanInteract() && !pc.IsInState(new Name("s_InteractWithObjectWaitingEvent")))) return false;
        if (entry is SMateInteraction && !ReferenceEquals(entry.Owner, pc)) return false;
        if (entry is SLeaveInteraction or SShareObjectInteraction) return false;

        if (Entries.TryGetValue(entry, out Session? reserved))
        {
            if (IsCurrent(reserved) && (reserved.Started || pc.XLevel.WorldTimeSeconds - reserved.Created < 10f))
                return false;
            Cancel(reserved);
        }
        if (!entry.CanUse(pc)) return false;

        if (entry is STriggerInteraction { bHackable: true } or STriggerInteraction { bMaintain: true })
        {
            if (Players.TryGetValue(pc, out Session? previous)) Cancel(previous);
            var session = new Session(pc, (STriggerInteraction)entry);
            Players.Add(pc, session);
            Entries.Add(entry, session);
        }
        return true;
    }

    public static bool Start(SPlayerController pc, SInteractObject? entry, int index)
    {
        if (index != K.SubStart || !TrySession(pc, entry, out Session session) || session.Started || !IsCurrent(session))
            return false;
        if (!CanStartInState(session)) return false;
        if (entry is not STriggerInteraction { Owner: SInterrupteur sw } || entry.bInUse) return false;
        session.Started = true;
        session.EarliestCompletion = pc.XLevel.WorldTimeSeconds + Math.Max(0, SwitchHackRules.HackSeconds(sw));
        return true;
    }

    public static bool Finish(SPlayerController pc, SInteractObject? entry, int index)
    {
        if (!TrySession(pc, entry, out Session session)) return false;
        if (index == K.SubFailed)
        {
            // The owner may cancel after dying or moving away, but not someone else's session.
            bool dispatch = session.Started && (session.Entry.bHackable || session.HoldStarted);
            Forget(session);
            if (!dispatch && session.Started) session.Entry.GotoState(Name.None);
            return dispatch;
        }
        if (!session.Started || !IsCurrent(session)) return false;
        if (index == K.SubHoldStarted && session.Entry.bMaintain && !session.Entry.bHackable && !session.HoldStarted)
        {
            // A remote hold changes to Use on the client only. On the server it stays in Enter.
            if (!pc.IsInState("s_Maintain_Enter") && !pc.IsInState("s_Maintain_Use")) return false;
            session.HoldStarted = true;
            return true;
        }
        if (index != K.SubSuccess || !HackIsOver(session)) return false;
        Forget(session);
        return true;
    }

    /// <summary>The panel whose hack is over by the server's own clock. Its session ends, so a later answer finds none.</summary>
    public static STriggerInteraction? TakeFinishedHack(SPlayerController pc)
    {
        if (!Players.TryGetValue(pc, out Session? session) || session.Entry.bDeleteMe || !session.Started ||
            !IsCurrent(session) || !HackIsOver(session)) return null;
        Forget(session);
        return session.Entry;
    }

    private static bool HackIsOver(Session session) => session.Entry.bHackable &&
        (session.Player.IsInState("s_Hack_Use") || session.Player.IsInState("s_Hack_Leave")) &&
        session.Player.XLevel.WorldTimeSeconds + 0.001f >= session.EarliestCompletion;

    private static bool TrySession(SPlayerController pc, SInteractObject? entry, out Session session)
    {
        if (Players.TryGetValue(pc, out Session? found) && ReferenceEquals(found.Entry, entry) && !found.Entry.bDeleteMe)
        {
            session = found;
            return true;
        }
        session = null!;
        return false;
    }

    private static bool IsCurrent(Session session) => ReferenceEquals(session.Player.Pawn, session.Pawn) &&
        session.Entry.bUsable && ObjectiveNatives.UsableByAllows(session.Entry.UsableBy, ObjectiveNatives.PawnTypeOf(session.Player)) &&
        (!session.Started || InWorkflow(session)) &&
        CanReach(session.Player, session.Entry);

    private static bool CanStartInState(Session session) => session.Entry.bHackable
        ? session.Player.GetStateName().ToString() is "s_Hack_GoTo" or "s_Hack_Enter" or "s_Hack_Use"
        : session.Player.GetStateName().ToString() is "s_Maintain_GoTo" or "s_Maintain_Enter" or "s_Maintain_Use";

    private static bool InWorkflow(Session session) => CanStartInState(session) ||
        session.Player.IsInState(session.Entry.bHackable ? "s_Hack_Leave" : "s_Maintain_Leave");

    private static bool CanReach(SPlayerController pc, SInteractObject entry)
    {
        if (!ObjectiveNatives.IsAlive(pc) || pc.Pawn is SBasePawn { bLyingOnGround: true } or SBasePawn { bStickyShocking: true } ||
            entry.bDeleteMe || entry.Owner is { bDeleteMe: true } ||
            !ReferenceEquals(entry.XLevel, pc.XLevel) || !ReferenceEquals(pc.Pawn!.Controller, pc)) return false;
        // A mate entry's CanUse does its own server search: team, distance, facing and sight.
        if (entry is SMateInteraction) return ReferenceEquals(entry.Owner, pc);
        Pawn pawn = pc.Pawn!;
        return InteractionReach.From(entry, pawn, pawn.Location, pawn.CollisionRadius, pawn.CollisionHeight);
    }

    private static void Forget(Session session)
    {
        Players.Remove(session.Player);
        Entries.Remove(session.Entry);
    }

    private static void Cancel(Session session)
    {
        Forget(session);
        if (!session.Entry.bDeleteMe && session.Started)
        {
            if (session.Entry.bHackable || session.HoldStarted) session.Entry.eventPostInteract(session.Player, K.SubFailed);
            else session.Entry.GotoState(Name.None);
        }
    }
}

/// <summary>
/// The server's reach test of a use: the two cylinders overlap and the line to the entry is clear. Tools also use it to
/// find floors a pawn could stand on.
/// </summary>
public static class InteractionReach
{
    /// <summary>
    /// How far short of the entry the line may stop. Wall-mounted entries have their pivot up to about 15 uu inside the
    /// wall.
    /// </summary>
    public const float MountDepth = 16f;

    /// <summary>
    /// The pickup's own last line to the entry (interaction-system.md rule 22). Allows <see cref="MountDepth"/>,
    /// because some maps place disks a few units into the floor.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "OpenSCCT tolerance: ZiopD, SancD and SancE place Disk Hunt disks up to a few units in the floor")]
    internal static bool LineReaches(Actor from, FVector target, FVector start) =>
        MovementNatives.Trace(from, out FVector blocked, out _, target, start, true) is null || (blocked - target).Size() <= MountDepth;

    // The entries whose use runs s_FlagAndDropZone_GoTo (disk-flag.md rules 9 and 27).
    private static bool WalksToStandSpot(SInteractObject entry) =>
        entry is SPickupInteraction { Owner: SFlag { bPS2Objective: false } } ||
        entry is SFlagDropZoneInteraction { Owner: not SFlagDropZone { bPS2Objective: true } };

    /// <summary>
    /// True when a pawn of this size could use <paramref name="entry"/> from <paramref name="pawnLocation"/>.
    /// <paramref name="pawnHeight"/> is the half height. <paramref name="pawn"/> is null when a tool asks.
    /// </summary>
    public static bool From(SInteractObject entry, Actor? pawn, FVector pawnLocation, float pawnRadius, float pawnHeight)
    {
        ArgumentNullException.ThrowIfNull(entry);
        FVector delta = entry.Location - pawnLocation;
        float radius = Math.Max(entry.CollisionRadius, entry.ItRadius) + pawnRadius;
        float height = Math.Max(entry.CollisionHeight, entry.ItHeight) + pawnHeight;
        if (!(delta.X * delta.X + delta.Y * delta.Y <= radius * radius) || !(Math.Abs(delta.Z) <= height)) return false;
        if (GadgetWorld.Collision(entry) is not { } world) return true;
        // The nearest hit counts: a BSP surface behind an attached panel must not hide the panel.
        var flags = GadgetWorld.SightFlags & ~OpenScct.Physics.Collision.ETraceFlags.TRACE_StopAtFirstHit;
        // A station's pivot may sit inside its wall. Check the exposed front instead.
        FVector sightTarget = entry.Location;
        if (entry is SInfirmaryInteraction or SAmmoStockInteraction)
            sightTarget += entry.Rotation.Vector() * K.StationSightFrontOffset;
        if (!world.LineCheck(out var hit, pawn, sightTarget, pawnLocation, FVector.Zero, flags) || !hit.bHit) return true;
        if (ReferenceEquals(hit.Actor, entry) || ReferenceEquals(hit.Actor, entry.Owner) || (hit.Location - entry.Location).Size() <= MountDepth) return true;
        if (!WalksToStandSpot(entry)) return false;
        // The Story disk and its cases sit inside racks and niches, where their centre can be hidden from every side. A
        // clear line to the stand spot is enough.
        FVector spot = entry.Location + (entry.Rotation.Vector() * K.FlagStandOff);
        spot.Z = pawnLocation.Z;
        return !world.LineCheck(out var toSpot, pawn, spot, pawnLocation, FVector.Zero, flags) || !toSpot.bHit;
    }
}
