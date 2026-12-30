using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Equipment;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

public sealed partial class SpyAi
{
    private SObjectiveTrigger? _otherObjective;
    private readonly Dictionary<SObjectiveTrigger, float> _objectiveFailed = new();
    private FVector _objectiveFloor;
    private FVector _objectiveProgress;
    private float _objectiveProgressAt;
    private float _objectiveUseAt = -1f;
    private bool _objectiveMenuDown;
    private float _objectiveSearchAt;
    private float _objectiveRetargetAt;
    private int _objectiveMisses;
    private readonly List<SObjectiveTrigger> _objectiveScanned = new();
    private bool _objectiveStanding;
    private readonly List<int> _lowNodes = new();

    public SObjectiveTrigger? OtherObjectiveTarget => _otherObjective;

    private static SInteractObject? ObjectiveEntry(SObjectiveTrigger objective) => objective switch
    {
        SDisk disk => disk.PickupInteraction,
        SFlag flag => flag.PickupInteraction,
        _ => objective.InteractionObj,
    };

    private bool AvailableObjective(SObjectiveTrigger objective, float now)
    {
        if (objective.bDeleteMe || objective.bLocked ||
            _objectiveFailed.TryGetValue(objective, out float failed) && now - failed <= 25f) return false;
        // An extraction case is triggering while it waits for its disk. Only the carrier can use it,
        // and carrying a disk takes precedence over fetching another device or planting a bomb.
        if (Pawn.CarriedFlag is { } carried)
        {
            // CheckDropZone delivers a PS2 vial. Asking it is not for him.
            if (carried.bPS2Objective) return objective is SFlagDropZone volume && ObjectiveHud.IsPs2DeliveryDestination(volume, Pawn);
            return objective is SFlagDropZone zone && carried.CheckDropZone(zone) && zone.InteractionObj is { bUsable: true };
        }

        if (!objective.bActive || objective.bTriggering) return false;
        return objective switch
        {
            SDisk disk => !disk.bHidden && disk.bPickable && disk.PickupInteraction is { bCanPickup: true },
            SFlag { bPS2Objective: true } vial when AiWorld.VialLies(vial) => true,
            SFlag flag => !flag.bHidden && flag.bPickable && flag.FlagCarrier is null && flag.PickupInteraction is { bCanPickup: true },
            SBombTargetObjectiveTrigger { bPS2Objective: true } target => ModemWanted(target),
            SBombTargetObjectiveTrigger bomb => bomb.InteractionObj is { bUsable: true } &&
                PawnInventory.FindGadgetType(Pawn, new ClassRef("SBase.SGadBomb")) is SGadBomb { Charge: > 0 },
            _ => false,
        };
    }

    private bool FlagUseFloor(SInteractObject entry, out FVector floor)
    {
        SFlag.GetStandSpot(entry, Pawn, out FVector spot, out _);
        FVector top = new(spot.X, spot.Y, entry.Location.Z + Follower.Graph.Profile.StepUp + 2f);
        FVector bottom = new(spot.X, spot.Y, entry.Location.Z - 200f);
        const ETraceFlags flags = ETraceFlags.TRACE_Blocking | ETraceFlags.TRACE_Level | ETraceFlags.TRACE_LevelGeometry |
            ETraceFlags.TRACE_Volumes | ETraceFlags.TRACE_Others;
        floor = default;
        if (!World.Collision.LineCheck(out FCheckResult hit, NavBuilder.CollisionProbe, bottom, top, new FVector(4, 4, 2), flags) ||
            hit.bStartPenetrating || hit.Normal.Z < Follower.Graph.Profile.MinFloorNormalZ) return false;
        floor = new FVector(spot.X, spot.Y, hit.Location.Z - 2f);
        FVector center = floor + new FVector(0, 0, AiK.StandingHeight + 2f);
        // The animation walks to this exact front point. A reachable sample behind the rack is insufficient,
        // and crouching beside a raised pedestal can put the interaction below the top's line of sight.
        return entry.IsOnFrontSide(center) &&
            NavFollower.Horizontal(center - entry.Location) < entry.CollisionRadius + Pawn.CollisionRadius - 4f &&
            MathF.Abs(center.Z - entry.Location.Z) < entry.CollisionHeight + AiK.StandingHeight - 4f &&
            Follower.Clear(floor, floor, crouched: false) &&
            InteractionReach.From(entry, Pawn, center, Pawn.CollisionRadius, AiK.StandingHeight);
    }

    private SObjectiveTrigger? FindOtherObjective(float now)
    {
        SObjectiveTrigger? kept = null;
        if (_otherObjective is { } current && AvailableObjective(current, now))
        {
            // As with a terminal: a merc believed beside it, or one who chased him off, makes the choice open again.
            bool contested = ReferenceEquals(current, _flushedFrom) && now < _flushedUntil || MercBelievedAt(current.Location, 700f);
            if (!contested || _objectiveUseAt >= 0f || now < _objectiveRetargetAt) return current;
            kept = current;
            _objectiveRetargetAt = now + 2f;
        }
        else
        {
            _otherObjective = null;
            if (now < _objectiveSearchAt) return null;
        }

        _objectiveSearchAt = now + 1f;
        var candidates = new List<SObjectiveTrigger>();
        foreach (SObjectiveTrigger candidate in World.Level.AllActors<SObjectiveTrigger>())
            if (AvailableObjective(candidate, now)) candidates.Add(candidate);
        // The same objectives as the scan that found none it could reach: asked again less and less often (2, 4,
        // then every 8 s). A map can hold an objective the spies' graph never reaches, and the scan ran every
        // second of the round for it.
        if (kept is not null && candidates.Count < 2) return kept;
        bool same = candidates.Count == _objectiveScanned.Count;
        for (int i = 0; same && i < candidates.Count; i++) same = ReferenceEquals(candidates[i], _objectiveScanned[i]);
        if (!same)
        {
            _objectiveMisses = 0;
            _objectiveScanned.Clear();
            _objectiveScanned.AddRange(candidates);
        }

        if (candidates.Count == 0) return null;
        _objectiveSearchAt = now + MathF.Min(8f, 1 << Math.Min(_objectiveMisses, 3));
        NavGraph graph = Follower.Graph;
        if (WholeGraphCosts() is not { } costs)
        {
            // The sweep is under way: scanned again on the next look.
            _objectiveSearchAt = _objectiveRetargetAt = now;
            return kept;
        }

        _otherObjective = null;
        FVector keptFloor = _objectiveFloor;
        AiWorld.ModemPlace keptPlace = _modemPlace;
        _ps2Pending = false;
        float best = float.MaxValue;
        foreach (SObjectiveTrigger candidate in candidates)
        {
            if (!AvailableObjective(candidate, now)) continue;
            // The mate's objective costs extra, as a claimed terminal does, so the two spies split.
            float claimed = (World.Teams[0].IsClaimedByOther(candidate, Bot) ? 4000f * (0.3f + Difficulty.Teamwork) : 0f) +
                DangerAbout(candidate.Location, now) + (ReferenceEquals(candidate, _flushedFrom) && now < _flushedUntil ? SpyAiK.FlushedCost : 0f) -
                (ReferenceEquals(candidate, kept) ? 400f : 0f);
            bool standing = candidate is SFlag or SFlagDropZone;
            float appeal = Appeal(candidate);
            if (WithoutEntry(candidate))
            {
                if (!Ps2Spot(candidate, costs, out FVector spot, out float walk, out AiWorld.ModemPlace place) || (walk * appeal) + claimed >= best) continue;
                best = (walk * appeal) + claimed;
                _otherObjective = candidate;
                _objectiveFloor = spot;
                _objectiveStanding = false;
                _modemPlace = place;
                continue;
            }

            if (ObjectiveEntry(candidate) is not { } entry) continue;
            FVector useFloor = default;
            if (standing && !FlagUseFloor(entry, out useFloor)) continue;
            // Use a reachable floor inside the real interaction cylinder. A nearest-node snap can choose
            // the ground beneath a tower disk, or the wrong side of a cabin wall.
            var nodes = new List<int>();
            graph.NodesNear(standing ? useFloor : entry.Location,
                standing ? graph.Profile.Spacing * 5f : Math.Max(100f, entry.CollisionRadius + Pawn.CollisionRadius), nodes);
            if (!standing)
            {
                // A bomb spot hangs at chest height: the floor before it can be out of the first look's reach.
                graph.NodesNear(entry.Location - new FVector(0f, 0f, 150f), Math.Max(100f, entry.CollisionRadius + Pawn.CollisionRadius), _lowNodes);
                foreach (int node in _lowNodes)
                    if (!nodes.Contains(node)) nodes.Add(node);
            }

            foreach (int node in nodes)
            {
                if (!float.IsFinite(costs[node]) || (costs[node] * appeal) + claimed >= best) continue;
                FVector floor = graph.Node(node).Floor;
                if (standing)
                {
                    float cost = (costs[node] * appeal) + claimed + NavFollower.Horizontal(floor - useFloor);
                    if (cost >= best || !Follower.Clear(floor, useFloor, crouched: true)) continue;
                    best = cost;
                    _otherObjective = candidate;
                    _objectiveFloor = useFloor;
                    _objectiveStanding = true;
                    continue;
                }
                FVector center = floor + new FVector(0, 0, AiK.SpyCrouchHeight);
                if (NavFollower.Horizontal(center - entry.Location) > entry.CollisionRadius + Pawn.CollisionRadius - 32f ||
                    MathF.Abs(center.Z - entry.Location.Z) > entry.CollisionHeight + AiK.SpyCrouchHeight - 4f ||
                    entry.bInteractInFront && !WellInFront(entry, center) ||
                    !InteractionReach.From(entry, Pawn, center, Pawn.CollisionRadius, AiK.SpyCrouchHeight)) continue;
                best = (costs[node] * appeal) + claimed;
                _otherObjective = candidate;
                _objectiveFloor = floor;
                _objectiveStanding = false;
            }
        }
        if (_otherObjective is not null && ReferenceEquals(_otherObjective, kept))
        {
            // The same again: the walk goes on where it went.
            _objectiveFloor = keptFloor;
            _modemPlace = keptPlace;
        }
        else if (_otherObjective is not null)
        {
            _objectiveMisses = 0;
            _objectiveProgress = Pawn.Location;
            _objectiveProgressAt = now;
            _objectiveUseAt = -1f;
        }
        else if (_ps2Pending)
        {
            // The walls round a modem target are still being looked at: asked again next tick.
            _objectiveSearchAt = now;
        }
        else
        {
            _objectiveMisses++;
        }

        return _otherObjective;
    }

    /// <summary>In front of the entry by enough that a step short of the spot or past it is still in front.</summary>
    private static bool WellInFront(SInteractObject entry, FVector at)
    {
        FVector to = at - entry.Location, front = entry.Rotation.Vector();
        to.Z = front.Z = 0f;
        return (to | front.SafeNormal()) > 24f;
    }

    private bool InOtherObjectiveState()
    {
        string state = Pc.GetStateName().ToString();
        return state.StartsWith("s_Pickup", StringComparison.Ordinal) || state.StartsWith("s_PlaceBomb", StringComparison.Ordinal) ||
            state is "s_FlagAndDropZone_GoTo" or "s_PutFlagInDropZone";
    }

    private void FailOtherObjective(float now)
    {
        if (_otherObjective is { } objective) _objectiveFailed[objective] = now;
        NoteFailure(Follower.Failed ? "no way" : _objectiveUseAt < 0f ? "stuck" : "no answer");
        _otherObjective = null;
        _objectiveUseAt = -1f;
        Follower.Clear();
    }

    private void OtherObjective(float now, ref AiPlan plan)
    {
        if (InOtherObjectiveState())
        {
            if (!_objectiveInUse) _objectivesUsed++;
            _objectiveInUse = true;
            plan.Keys = default;
            plan.Yaw = null;
            plan.Crouched = null;
            return;
        }
        _objectiveInUse = false;
        SObjectiveTrigger? target = FindOtherObjective(now);
        if (target is null) return;
        SInteractObject? used = WithoutEntry(target) ? null : ObjectiveEntry(target);
        if (used is null && !WithoutEntry(target)) return;
        World.Teams[0].Claim(target, Bot);
        if ((Pawn.Location - _objectiveProgress).SizeSquared() > 120f * 120f)
        {
            _objectiveProgress = Pawn.Location;
            _objectiveProgressAt = now;
        }
        if (now - _objectiveProgressAt > 15f && Follower.ActiveLink < 0)
        {
            FailOtherObjective(now);
            return;
        }
        if (_objectiveUseAt < 0f)
        {
            // Sneaking as on the way to a terminal; a disk carrier who has just been seen or hit runs for the drop.
            bool hunted = Pawn.CarriedFlag is not null && (now - _exposedAt < 8f || now - Bot.HurtAt < 8f);
            if (HoldForDiversion(target, now, ref plan)) return;
            bool sneak = !hunted && ShouldSneak(now, _objectiveFloor);
            SideRoute(_objectiveFloor, hunted || Pawn.CarriedFlag is not null, now);
            if (!MoveTo(_objectiveFloor, now, ref plan, sneak, Caution, WayCost(Caution, hunted ? null : _objectiveFloor)))
            {
                if (Follower.Failed) FailOtherObjective(now);
                return;
            }
            if (!Follower.Arrived) return;
            _objectiveUseAt = now;
        }
        if (used is not { } entry)
        {
            WorkPs2Objective(target, now, ref plan);
            return;
        }

        plan.Keys = default;
        plan.Crouched = _objectiveStanding ? false : null;
        LookAt(entry.Location, ref plan);
        if (Pawn.WeaponLoaded != 0 || Pawn.bWeaponTransit) return; // The shared holster step puts the gun away.
        if (now - _objectiveUseAt > 5f)
        {
            Bot.Events.Add(now, $"{target.GetType().Name} did not answer: listed {Pc.IManager?.HasUsableInteractions()}, can use {entry.CanUse(Pc)}, touched {entry.Touching.Contains(Pawn)}, front {entry.bInteractInFront} {(Pawn.Location - entry.Location) | entry.Rotation.Vector():F0} chosen {(_objectiveFloor - entry.Location) | entry.Rotation.Vector():F0}, at {entry.Location}, usable {entry.bUsable} {entry.UsableBy}, crouched {Pawn.bIsCrouched}");
            FailOtherObjective(now);
            return;
        }
        if (!Pc.IsInState(NAME_s_MenuInteraction))
        {
            // Walking consumes Use on its rising edge. Settle first, then retry a rejected press;
            // holding from the final movement frame can otherwise leave the menu closed forever.
            float elapsed = now - _objectiveUseAt;
            if (elapsed > .4f && Pawn.Velocity.SizeSquared() < 4f)
                plan.Keys.bUsing = (elapsed - .4f) % .6f < .15f ? (byte)1 : (byte)0;
            return;
        }
        plan.Keys.bUsing = 1;
        if (ReferenceEquals(Pc.IManager?.GetCurrentInteraction(), entry))
        {
            plan.Keys.bUsing = 0;
            return;
        }
        _objectiveMenuDown = !_objectiveMenuDown;
        plan.Keys.BT_Down = _objectiveMenuDown ? (byte)1 : (byte)0;
    }
}
