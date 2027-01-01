using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>Chaff against beams, dropped or fired ahead (docs/AI.md, "Chaff against beams").</summary>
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

    /// <summary>Notes that this spy's chaff is out, where it bursts and by when.</summary>
    internal void ChaffOut(FVector at, float by, SBasicGamePlayObject? device)
    {
        _chaffedFor = device;
        _burst = at;
        _burstBy = by;
    }

    /// <summary>Checks a burst that is over. One that missed its device goes into the bot's record.</summary>
    private void CheckChaff(AiController bot, float now)
    {
        if (_chaffedFor is not { } device || now < _burstBy) return;
        if (Active(device)) bot.Events.Add(now, $"chaff missed {device.GetType().Name}, meant for {(device.Location - _burst).Size():F0} uu off");
        _chaffedFor = null;
    }

    /// <summary>True when the chaff in flight is about to lock <paramref name="device"/>.</summary>
    private bool Doomed(SBasicGamePlayObject device, float now) =>
        now < _burstBy && (device.Location - _burst).SizeSquared() < ChaffReach * ChaffReach;

    /// <summary>Lets the spy walk up to the beam and no farther while the chaff is in flight.</summary>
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

    /// <summary>On the run: drops a chaff for a locking beam or a laser mine ahead, without stopping.</summary>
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

    /// <summary>Emitters this close together guard the same way, and one chaff has to lock them all (uu).</summary>
    private const float SameWay = 100f;

    /// <summary>True when a chaff dropped farther on would lock the device and the beams beside it.</summary>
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

    /// <summary>Tells whether to drop a quick chaff for a device ahead now, go nearer first, or not.</summary>
    private Chaffed QuickChaff(AiController bot, Pawn pawn, SBasicGamePlayObject device, FVector direction, float ahead, bool needed, float now)
    {
        if (device is not (SLaserTrigger or SVolumetricSensor or SMineLaser) || !bot.Gadgets.QuickChaffReady(now, out int charges)) return Chaffed.No;
        float speed = pawn.Velocity.Size();
        // Keep running only when it bursts before the spy gets there. Otherwise stand.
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

    /// <summary>True when the pistol will not do and only chaff can lock the device.</summary>
    private bool NeedsChaff(AiController bot, Pawn pawn, SBasicGamePlayObject device, float now)
    {
        if (device is SMineLaser || pawn is not SPawnAttaque { EnergyLevel: >= SpyAiK.ShotEnergy } ||
            bot.Controller.HostRules is { ShockerDisabled: true } || MercNear(bot)) return true;
        foreach (SBasicGamePlayObject other in _known)
            if (!ReferenceEquals(other, device) && other is SLaserTrigger or SVolumetricSensor && !Doomed(other, now) && Active(other) &&
                (other.Location - device.Location).SizeSquared() < ChaffReach * ChaffReach) return true;
        return !HasShot(bot, AiSight.Eye(pawn), device) && ShotPlace(bot, device) is null;
    }

    /// <summary>With nobody near, fires a chaff at a beam farther along, so that it bursts in time.</summary>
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
                    // Plan for the first one on the way.
                    if (along + d < PlannedMin || _plannedAt.TryGetValue(device, out float at) && now - at < 25f) return false;
                    // Only from where the throw works. Until then walk on and check again.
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
