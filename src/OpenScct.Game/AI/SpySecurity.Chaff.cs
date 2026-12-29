using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>
/// Chaff against beams (docs/AI.md, "Chaff against beams"): dropped at the feet when a beam is close, or fired from the
/// gun at one farther along the route, so that it has burst when the spy gets there.
/// </summary>
public sealed partial class SpySecurity
{
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: chaff locks what is within 300 uu of the burst (chaff-grenade.md), less a margin for where it comes down")]
    internal const float ChaffReach = 275f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: seconds from the key press to the burst of a quick chaff: 0.37 s to the throw, then the fall from the hand")]
    private const float QuickBurstSeconds = 0.75f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the spy stops this far (uu) before a beam his chaff has yet to reach")]
    private const float WaitsBefore = 90f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: nearest beam along the route (uu) worth a planned shot: the fuse burns 3 s")]
    private const float PlannedMin = 450f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: farthest beam along the route (uu) worth a planned shot")]
    private const float PlannedMax = 1500f;

    private readonly Dictionary<SBasicGamePlayObject, (bool Use, float Until)> _quick = new();
    private readonly Dictionary<SBasicGamePlayObject, float> _plannedAt = new();
    private float _nextPlan;
    private FVector _burst;
    private float _burstBy = -10f;
    private SBasicGamePlayObject? _chaffedFor;

    private enum Chaffed : byte
    {
        No,
        Thrown,
        Nearer,
    }

    /// <summary>A chaff of this spy left his hand: it bursts at <paramref name="at"/> before <paramref name="by"/>.</summary>
    internal void ChaffOut(FVector at, float by, SBasicGamePlayObject? device)
    {
        _chaffedFor = device;
        _burst = at;
        _burstBy = by;
    }

    /// <summary>The burst is over: one that did not reach its device goes into the bot's record.</summary>
    private void CheckChaff(AiController bot, float now)
    {
        if (_chaffedFor is not { } device || now < _burstBy) return;
        if (Active(device)) bot.Events.Add(now, $"chaff missed {device.GetType().Name}, meant for {(device.Location - _burst).Size():F0} uu off");
        _chaffedFor = null;
    }

    /// <summary>The chaff on its way is about to lock <paramref name="device"/>.</summary>
    private bool Doomed(SBasicGamePlayObject device, float now) =>
        now < _burstBy && (device.Location - _burst).SizeSquared() < ChaffReach * ChaffReach;

    /// <summary>While his chaff is on its way the spy walks up to the beam and no farther.</summary>
    internal void WaitForChaff(AiController bot, float now, ref AiPlan plan)
    {
        if (now >= _burstBy || !plan.Keys.Moving || bot.Pawn is not { } pawn) return;
        FVector direction = new FRotator(0, plan.MoveYaw ?? plan.Yaw ?? bot.Controller.Rotation.Yaw, 0).Vector();
        foreach (SBasicGamePlayObject device in _known)
        {
            if (!Doomed(device, now) || !Active(device)) continue;
            for (float ahead = 0f; ahead <= WaitsBefore; ahead += 30f)
            {
                if (!Reaches(bot, device, pawn.Location + direction * ahead, pawn.CollisionRadius + 12f, pawn.CollisionHeight)) continue;
                plan.Keys = default;
                plan.MoveYaw = null;
                plan.Crouched = null;
                return;
            }
        }
    }

    /// <summary>
    /// On the run from a merc: a chaff dropped in time takes out a beam ahead that would lock the terminals, or a laser
    /// mine. He does not stop for it, so one that is too near already is run through.
    /// </summary>
    internal void ClearTheWay(AiController bot, float now, ref AiPlan plan)
    {
        if (!plan.Keys.Moving || now < _burstBy || bot.Pawn is not { } pawn || !bot.Gadgets.QuickChaffReady(now, out _)) return;
        FVector direction = new FRotator(0, plan.MoveYaw ?? plan.Yaw ?? bot.Controller.Rotation.Yaw, 0).Vector();
        float speed = pawn.Velocity.Size();
        foreach (SBasicGamePlayObject device in _known)
        {
            if (device is not SMineLaser && !(device is SLaserTrigger or SVolumetricSensor && Guards(bot, device))) continue;
            for (float ahead = 0f; ahead <= 420f; ahead += 30f)
            {
                if (!Reaches(bot, device, pawn.Location + direction * ahead, pawn.CollisionRadius + 12f, pawn.CollisionHeight)) continue;
                if (ahead >= speed * QuickBurstSeconds && InReach(pawn, direction, speed * 0.4f, device))
                {
                    bot.Gadgets.DropChaff(device, true, now);
                    return;
                }

                break;
            }
        }
    }

    /// <summary>Emitters this near to each other (uu) guard the same way: one chaff has to lock them all.</summary>
    private const float SameWay = 100f;

    /// <summary>A chaff that falls from his hand <paramref name="along"/> uu farther on locks the device, and the beams beside it.</summary>
    private bool InReach(Pawn pawn, FVector direction, float along, SBasicGamePlayObject device) =>
        LocksAll(NavFollower.Feet(pawn) + (direction * along), device, _known);

    internal static bool LocksAll(FVector burst, SBasicGamePlayObject device, IReadOnlyList<SBasicGamePlayObject> known)
    {
        if ((burst - device.Location).SizeSquared() >= ChaffReach * ChaffReach) return false;
        foreach (SBasicGamePlayObject other in known)
            if (other is SLaserTrigger && !ReferenceEquals(other, device) && (other.Location - device.Location).SizeSquared() < SameWay * SameWay &&
                Active(other) && (burst - other.Location).SizeSquared() >= ChaffReach * ChaffReach) return false;
        return true;
    }

    /// <summary>
    /// The quick chaff for a device whose coverage begins <paramref name="ahead"/> uu on: dropped now, or a little nearer
    /// to it, or not the thing to use. With <paramref name="needed"/> there is no other way left.
    /// </summary>
    private Chaffed QuickChaff(AiController bot, Pawn pawn, SBasicGamePlayObject device, FVector direction, float ahead, bool needed, float now)
    {
        if (device is not (SLaserTrigger or SVolumetricSensor or SMineLaser) || !bot.Gadgets.QuickChaffReady(now, out int charges)) return Chaffed.No;
        float speed = pawn.Velocity.Size();
        // He runs on while it leaves his hand only when it bursts before he gets there. Otherwise he stands.
        bool runs = ahead >= speed * QuickBurstSeconds;
        bool here = InReach(pawn, direction, runs ? speed * 0.4f : 0f, device);
        if (!here && (ahead <= 60f || !InReach(pawn, direction, ahead - 60f, device))) return Chaffed.No;
        if (!needed)
        {
            if (!_quick.TryGetValue(device, out (bool Use, float Until) choice) || now >= choice.Until)
            {
                bool use = NeedsChaff(bot, pawn, device, now) || charges != 1 && bot.Random.FRand() < bot.Utility * 0.6f;
                _quick[device] = choice = (use, now + 4f);
            }

            if (!choice.Use) return Chaffed.No;
        }

        if (!here) return Chaffed.Nearer;
        bot.Gadgets.DropChaff(device, runs, now);
        return Chaffed.Thrown;
    }

    /// <summary>
    /// The pistol is the wrong tool: a merc could see the spy stand and aim, it has no energy or no line to the emitter,
    /// one chaff does for several devices, or it is a laser mine.
    /// </summary>
    private bool NeedsChaff(AiController bot, Pawn pawn, SBasicGamePlayObject device, float now)
    {
        if (device is SMineLaser || pawn is not SPawnAttaque { EnergyLevel: >= SpyAiK.ShotEnergy } ||
            bot.Controller.HostRules is { ShockerDisabled: true } || MercNear(bot)) return true;
        foreach (SBasicGamePlayObject other in _known)
            if (!ReferenceEquals(other, device) && other is SLaserTrigger or SVolumetricSensor && !Doomed(other, now) && Active(other) &&
                (other.Location - device.Location).SizeSquared() < ChaffReach * ChaffReach) return true;
        return !HasShot(bot, AiSight.Eye(pawn), device) && ShotPlace(bot, device) is null;
    }

    /// <summary>
    /// A beam farther along the route: with nobody about, a chaff fired at it from here has burst when the spy arrives.
    /// The surer choice where the emitter is out of a quick chaff's reach.
    /// </summary>
    private bool PlanChaff(AiController bot, SPawnAttaque pawn, float now, in AiPlan plan)
    {
        if (now < _nextPlan || now < _burstBy || !plan.Keys.Moving || bot.Brain?.Follower is not { } follower) return false;
        _nextPlan = now + 0.4f;
        if (!bot.Gadgets.AimedChaffReady(now) || MercNear(bot)) return false;
        FVector from = NavFollower.Feet(pawn);
        float along = 0f;
        for (int i = follower.NextIndex; i < follower.Path.Count && along < PlannedMax; i++)
        {
            NavStep step = follower.Path[i];
            FVector leg = step.Point - from;
            float length = leg.Size();
            for (float d = 0f; d < length && along + d < PlannedMax; d += 40f)
            {
                FVector center = from + leg * (d / length) + new FVector(0f, 0f, AiK.SpyCrouchHeight);
                foreach (SBasicGamePlayObject device in _known)
                {
                    if (device is not (SLaserTrigger or SVolumetricSensor or SMineLaser) ||
                        !Reaches(bot, device, center, AiK.PawnRadius + 12f, AiK.SpyCrouchHeight)) continue;
                    // The first one on the way is the one to plan for.
                    if (along + d < PlannedMin || _plannedAt.TryGetValue(device, out float at) && now - at < 25f) return false;
                    // Only from where he can throw there. Until then he walks on and looks again.
                    if (!bot.Gadgets.AimChaff(pawn, device, center, out _, out _)) return false;
                    _plannedAt[device] = now;
                    bool quickReaches = (from + leg * (MathF.Max(0f, d - 60f) / length) - device.Location).SizeSquared() < ChaffReach * ChaffReach;
                    if (bot.Random.FRand() >= bot.Utility * (quickReaches ? 0.4f : 0.9f)) return false;
                    bot.Gadgets.FireChaff(device, center, now);
                    return true;
                }
            }

            along += length;
            from = step.Point;
        }

        return false;
    }
}
