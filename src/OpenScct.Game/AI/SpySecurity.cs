using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>Plans around the security devices a spy knows, shoots their emitters or locks them with chaff.</summary>
public sealed partial class SpySecurity
{
    private readonly List<SBasicGamePlayObject> _known = new();
    private float _observeAt;
    private float _drawAt = -10f;
    private float _shotAt = -10f;
    private SBasePawn? _pawn;
    private SBasicGamePlayObject? _engaging;
    private float _engageAt;
    private float _engagedAt;
    private readonly Dictionary<SBasicGamePlayObject, float> _avoidUntil = new();
    public bool Engaging => _engaging is not null;

    /// <summary>The devices this spy knows.</summary>
    public IReadOnlyList<SBasicGamePlayObject> Known => _known;

    public bool Handling { get; private set; }

    public void Observe(AiController bot, float now)
    {
        Handling = false;
        CheckChaff(bot, now);
        if (!ReferenceEquals(_pawn, bot.Pawn))
        {
            // Cameras and beams belong to the map and stay known for the match. The mercs' traps do not.
            _known.RemoveAll(d => d is not (SCamera or SLaserTrigger or SVolumetricSensor));
            LearnGuards(bot);
            _avoidUntil.Clear();
            _quick.Clear();
            _plannedAt.Clear();
            _burstBy = -10f;
            _engaging = null;
            _pawn = bot.Pawn;
            _observeAt = 0f;
        }
        if (now < _observeAt || bot.Pawn is not { } pawn) return;
        _observeAt = now + .3f;
        FVector eye = AiSight.Eye(pawn);
        foreach (SBasicGamePlayObject device in bot.World.Level.AllActors<SBasicGamePlayObject>())
        {
            if (device is not (SLaserTrigger or SCamera or SVolumetricSensor) && !MercTrap(device) || device.bDeleteMe || _known.Contains(device)) continue;
            // Run through a motion sensor whose alarm locks nothing. The alarm is over before a merc arrives.
            if (device is SVolumetricSensor && !Guards(bot, device)) continue;
            if (MercTrap(device) && Knows(bot))
            {
                // A spy who is told of it is not surprised. The next route takes it in.
                _known.Add(device);
                continue;
            }

            FVector d = device.Location - eye;
            // A mine or tracker is small and seen from nearer than a camera or an emitter.
            float range = device is SMines ? MineSightRange : 1600f;
            if (d.SizeSquared() > range * range || d.SafeNormal().Dot(bot.Controller.Rotation.Vector()) < .1f ||
                !CanSeeDevice(bot, eye, device)) continue;
            _known.Add(device);
            // A newly seen device can make the present route wrong.
            bot.Brain?.Follower.Clear();
        }
        _known.RemoveAll(d => d.bDeleteMe);
    }

    private static bool CanSeeDevice(AiController bot, FVector origin, SBasicGamePlayObject device)
    {
        // The origin of a flush-mounted emitter can lie inside the wall behind its face.
        FVector delta = device.Location - origin;
        FVector face = device.Location - delta.SafeNormal() * MathF.Min(delta.Size(), Math.Clamp(device.CollisionRadius, 2f, 12f));
        return bot.World.LineOpen(origin, face) ||
            device is SLaserTrigger laser && bot.World.LineOpen(origin, laser.Location + BeamSide(laser) * 0.9f);
    }

    /// <summary>Offset from the emitter's middle to its edge on the beam's side.</summary>
    private static FVector BeamSide(SLaserTrigger laser) =>
        (laser.LaserEndLocation - laser.Location).SafeNormal() * MathF.Min(laser.CollisionRadius, laser.CollisionHeight);

    private static readonly Name NameActive = new("s_Active");
    private static readonly Name NamePatrol = new("s_Patrol");
    private static readonly Name NameLocked = new("s_LockedByChaff");

    /// <summary>Distance from which a mine or tracker is seen (uu).</summary>
    public const float MineSightRange = 900f;

    /// <summary>Route cost of a node crossed by a laser mine's beam. Only taken when there is no other way.</summary>
    public const float LaserMineCost = 4000f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: what a step (uu) through the range of a proximity mine he knows of costs: creeping, and on the run, when he cannot")]
    private const float MineCreepCost = 200f, MineRunCost = 1500f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: what a step (uu) through the view of a camera costs that could not be put out")]
    private const float WatchedCost = 400f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: how soon the spy tries again to shoot out a beam that locks the terminals of its sector")]
    private const float GuardRetrySeconds = 5f;

    /// <summary>True for a trap that mercs place against spies.</summary>
    public static bool MercTrap(SBasicGamePlayObject device) => device switch
    {
        SMineLaser laser => laser.bMineDefenseur,
        SMineProx or SMinePoison or SPresDetector => true,
        _ => false,
    };

    /// <summary>True for a trap that reacts to speed. A spy who creeps passes it.</summary>
    public static bool SpeedTrap(SBasicGamePlayObject device) => device is SMineProx or SPresDetector;

    public static bool Active(SBasicGamePlayObject device) => !device.bDeleteMe && device switch
    {
        SLaserTrigger laser => laser.IsInState(NameActive) && !laser.bIsBroken,
        SCamera camera => camera.IsInState(NamePatrol),
        SVolumetricSensor sensor => sensor.IsInState(NameActive),
        SPresDetector detector => !detector.bExploding && !detector.bChaffed,
        // A hacked mine only goes off for mercs.
        SMines mine => !mine.bExploding && !mine.IsHacked && !mine.IsInState(NameLocked),
        _ => false,
    };

    /// <summary>True when a body touches a beam or is inside a camera's rectangular view.</summary>
    public static bool Covers(SBasicGamePlayObject device, FVector center, float radius, float height)
    {
        if (!Active(device)) return false;
        if (device is SLaserTrigger laser)
        {
            FVector a = laser.Location;
            FVector delta = laser.LaserEndLocation - a;
            float length = delta.SizeSquared();
            float t = length > 0f ? Math.Clamp((center - a).Dot(delta) / length, 0f, 1f) : 0f;
            FVector separation = center - (a + delta * t);
            return separation.X * separation.X + separation.Y * separation.Y <= radius * radius && MathF.Abs(separation.Z) <= height;
        }
        if (device is SMineLaser or SMinePoison)
        {
            FVector a = device.Location;
            FVector delta = (device is SMinePoison poison ? poison.LaserEndLocation : ((SMineLaser)device).vMurTouche) - a;
            float length = delta.SizeSquared();
            float t = length > 0f ? Math.Clamp((center - a).Dot(delta) / length, 0f, 1f) : 0f;
            FVector separation = center - (a + delta * t);
            return separation.X * separation.X + separation.Y * separation.Y <= radius * radius && MathF.Abs(separation.Z) <= height;
        }
        if (device is SMineProx prox)
        {
            FVector at = prox.refloc.IsZero() ? prox.Location : prox.refloc;
            return (center - at).SizeSquared() < (prox.MyRange + radius) * (prox.MyRange + radius);
        }
        if (device is SPresDetector detector)
        {
            return (center - detector.Location).SizeSquared() < (detector.fDetectionRadius + radius) * (detector.fDetectionRadius + radius);
        }
        if (device is SCamera camera)
        {
            FVector d = center - camera.Location;
            if (d.Size() >= camera.VisibilityMaxDistance) return false;
            FRotator aim = d.Rotation();
            float cone = camera.VisibilityConeAngle * SCamera.UnitsPerDegree;
            return Math.Abs(FRotator.NormalizeAxis(aim.Yaw - camera.Rotation.Yaw)) < cone &&
                Math.Abs(FRotator.NormalizeAxis(aim.Pitch - camera.Rotation.Pitch)) < cone;
        }
        return false;
    }

    public float Penalty(AiController bot, FVector floor)
    {
        float cost = 0f;
        foreach (SBasicGamePlayObject device in _known)
        {
            FVector center = floor + new FVector(0, 0, AiK.SpyCrouchHeight);
            if (Reaches(bot, device, center, AiK.PawnRadius + 40f, AiK.SpyCrouchHeight) &&
                (device is SLaserTrigger or SVolumetricSensor or SMineLaser or SMinePoison || Sees(bot, device, center)))
            {
                if (_avoidUntil.TryGetValue(device, out float until) && bot.World.Now < until)
                {
                    // It raises an alarm but does not block the way. After a failed disable a detour is much preferred,
                    // and a spy inside the camera's view still has a way out.
                    cost += device is SLaserTrigger or SVolumetricSensor ? LaserMineCost : WatchedCost;
                }
                // A laser or poison mine kills, so find another way unless there is none. Creeping past a proximity
                // mine or a detector (MustCreep) costs time.
                cost += device is SMineLaser or SMinePoison ? LaserMineCost : SpeedTrap(device) ? TrapCost(bot, device) : 150f;
            }
        }
        return cost;
    }

    /// <summary>True near a proximity mine or presence detector, which only notice a fast spy.</summary>
    public bool MustCreep(AiController bot, in AiPlan plan, bool underFire = false)
    {
        if (bot.Pawn is not { } pawn) return false;
        int yaw = plan.MoveYaw ?? plan.Yaw ?? bot.Controller.Rotation.Yaw;
        FVector ahead = pawn.Location + new FRotator(0, yaw, 0).Vector() * 90f;
        foreach (SBasicGamePlayObject device in _known)
        {
            if (!SpeedTrap(device) || !Active(device)) continue;
            // Under fire, run through a mine the spy would survive. Creeping in a merc's sight is worse.
            if (underFire && !(Knows(bot) && device is SMineProx mine && Kills(mine, pawn))) continue;
            if ((Covers(device, pawn.Location, pawn.CollisionRadius, pawn.CollisionHeight) ||
                 Covers(device, ahead, pawn.CollisionRadius, pawn.CollisionHeight)) &&
                Sees(bot, device, pawn.Location)) return true;
        }
        return false;
    }

    private static bool Knows(AiController bot) => bot.Brain is SpyAi { KnowsMercs: true };

    /// <summary>
    /// True when the trap has a line to a body at <paramref name="center"/>. A mine looks from its face, because the point
    /// where it is stuck on may lie in the wall. A visible head is enough.
    /// </summary>
    private static bool Sees(AiController bot, SBasicGamePlayObject device, FVector center)
    {
        if (!Knows(bot) || device is not SMineProx mine) return bot.World.LineOpen(device.Location, center);
        FVector from = mine.refloc.IsZero() ? mine.Location + (mine.Rotation.Vector() * 5f) : mine.refloc;
        return bot.World.LineOpen(from, center) || bot.World.LineOpen(from, center + new FVector(0f, 0f, AiK.StandingHeight));
    }

    /// <summary>Extra cost (uu) of a step through the range of a proximity mine or tracker. A spy on the run cannot creep.</summary>
    private static float TrapCost(AiController bot, SBasicGamePlayObject device) =>
        !Knows(bot) || device is not SMineProx ? 60f : ((SpyAi)bot.Brain!).Hunted ? MineRunCost : MineCreepCost;

    /// <summary>True when the mine's blast would kill this pawn.</summary>
    private static bool Kills(SMineProx mine, Pawn pawn) =>
        mine.MyDamage * (1f - ((pawn.Location - mine.Location).Size() / mine.MyDamageRange)) >= pawn.Health;

    /// <summary>True when a laser or poison mine's beam crosses the place where the terminal is used.</summary>
    public bool Mined(FVector floor, FVector terminal)
    {
        foreach (SBasicGamePlayObject device in _known)
        {
            if (device is not (SMineLaser or SMinePoison)) continue;
            FVector at = floor + new FVector(0f, 0f, AiK.StandingHeight);
            if (Covers(device, at, AiK.PawnRadius + 30f, AiK.StandingHeight) ||
                Covers(device, at + ((terminal - at) * .5f), AiK.PawnRadius + 10f, AiK.StandingHeight)) return true;
        }

        return false;
    }

    /// <summary>Stops dealing with the present device.</summary>
    public void Disengage() => _engaging = null;

    /// <summary>True when a merc is believed where they could shoot a spy who stops to aim.</summary>
    private static bool MercNear(AiController bot)
    {
        FVector eye = AiSight.Eye(bot.Pawn!);
        foreach (AiContact c in bot.Memory.Contacts)
        {
            if (c.Confidence <= 0.35f || (c.Position - bot.Pawn!.Location).SizeSquared() >= 1400f * 1400f) continue;
            if (bot.Brain is SpyAi spy && spy.DisabledFor(c.Pawn, bot.World.Now) > 2f) continue;
            if (c.Visible || bot.World.LineOpen(c.BelievedEye, eye)) return true;
        }

        return false;
    }

    /// <summary>How far before the coverage to stop (uu). Farther for a beam from the ceiling.</summary>
    private static float StopsBefore(SBasicGamePlayObject device, Pawn pawn) => device is SLaserTrigger
        ? Math.Clamp(MathF.Abs(device.Location.Z - pawn.Location.Z) * 1.2f, 180f, 400f) : 180f;

    /// <summary>Adds the locking devices that are there in every match, which good players know.</summary>
    private void LearnGuards(AiController bot)
    {
        if (bot.Difficulty.Stealth < EvasionK.MinStealth) return;
        foreach (SBasicGamePlayObject device in bot.World.Level.AllActors<SBasicGamePlayObject>())
            if (device is SLaserTrigger { bHidden: false, SpawnPerCent: >= 100 } or SVolumetricSensor && !_known.Contains(device) && Guards(bot, device))
                _known.Add(device);
    }

    private readonly Dictionary<SVolumetricSensor, List<(FVector Min, FVector Max)>> _rooms = new();

    /// <summary><see cref="Covers"/>, and for a motion sensor the rooms it watches.</summary>
    private bool Reaches(AiController bot, SBasicGamePlayObject device, FVector center, float radius, float height)
    {
        if (device is not SVolumetricSensor sensor) return Covers(device, center, radius, height);
        if (!Active(sensor)) return false;
        if (!_rooms.TryGetValue(sensor, out List<(FVector Min, FVector Max)>? rooms))
        {
            _rooms[sensor] = rooms = new();
            if (bot.World.Collision is CollisionWorld world)
            {
                var colliders = new List<int>();
                foreach (Volume? volume in sensor.Volumes)
                    if (volume is not null) world.GetActorColliders(volume, colliders);
                foreach (int c in colliders) rooms.Add((world.GetCollider(c).Min, world.GetCollider(c).Max));
            }
        }

        foreach ((FVector min, FVector max) in rooms)
            if (center.X > min.X - radius && center.X < max.X + radius && center.Y > min.Y - radius && center.Y < max.Y + radius &&
                center.Z > min.Z - height && center.Z < max.Z + height) return true;
        return false;
    }

    private FVector? _place;

    /// <summary>Where a shot must go to hit the device: its middle, or an emitter's visible part.</summary>
    private static bool AimPoint(AiController bot, FVector origin, SBasicGamePlayObject device, out FVector point)
    {
        point = device.Location;
        if (bot.Pawn!.MyWeapon is not SWeaponAttaque pistol) return CanSeeDevice(bot, origin, device);
        FVector beam = device is SLaserTrigger laser ? BeamSide(laser) : default;
        for (float share = 0f; share <= 1f; share += 0.45f)
        {
            FVector at = device.Location + beam * share;
            BoneTraceResult hit = CombatServices.HitZones(pistol).TraceBone(pistol, at + (at - origin).SafeNormal() * 30f, origin, true);
            if (!hit.bHit || !ReferenceEquals(hit.Actor, device))
            {
                if (beam.IsZero()) return false;
                continue;
            }

            point = at;
            return true;
        }

        return false;
    }

    private static bool CanHit(AiController bot, FVector origin, SBasicGamePlayObject device) => AimPoint(bot, origin, device, out _);

    /// <summary>True when the emitter can be hit within the pistol's pitch limits.</summary>
    private static bool HasShot(AiController bot, FVector eye, SBasicGamePlayObject device)
    {
        FVector to = device.Location - eye;
        return MathF.Abs(to.Z) < 1.2f * MathF.Sqrt(to.X * to.X + to.Y * to.Y) && CanHit(bot, eye, device);
    }

    /// <summary>The nearest place outside all coverage from which the emitter can be hit.</summary>
    private FVector? ShotPlace(AiController bot, SBasicGamePlayObject device)
    {
        if (bot.Pawn is not { } pawn || bot.Brain?.Follower is not { } follower) return null;
        FVector feet = NavFollower.Feet(pawn), eye = AiSight.Eye(pawn);
        for (float far = 40f; far <= 240f; far += 40f)
            for (int side = 0; side < 16; side++)
            {
                FVector step = new FRotator(0, side * 4096, 0).Vector() * far;
                if (!HasShot(bot, eye + step, device) || Watched(bot, pawn, pawn.Location + step) ||
                    Watched(bot, pawn, pawn.Location + step * 0.5f) || !follower.Clear(feet, feet + step, pawn.bIsCrouched)) continue;
                return feet + step;
            }

        return null;
    }

    private bool Watched(AiController bot, Pawn pawn, FVector center)
    {
        foreach (SBasicGamePlayObject device in _known)
            if (Reaches(bot, device, center, pawn.CollisionRadius + 12f, pawn.CollisionHeight)) return true;
        return false;
    }

    private readonly Dictionary<SBasicGamePlayObject, bool> _guards = new();

    /// <summary>True when the device's alarm locks an objective. Fixed per map.</summary>
    private bool Guards(AiController bot, SBasicGamePlayObject device)
    {
        if (_guards.TryGetValue(device, out bool guards)) return guards;
        if (!device.Event.IsNone)
            foreach (SAlarm alarm in bot.World.Level.AllActors<SAlarm>())
                guards |= alarm.Tag == device.Event && alarm.ObjectiveTriggersToLock.Count > 0;
        return _guards[device] = guards;
    }

    public bool Steer(AiController bot, float now, ref AiPlan plan)
    {
        if (bot.Pawn is not SPawnAttaque { Health: > 0, bSleeping: false, bLyingOnGround: false, bStickyShocking: false } pawn ||
            pawn.Physics != EPhysics.PHYS_Walking || pawn.HandItem is not null) return false;
        int yaw = plan.MoveYaw ?? plan.Yaw ?? bot.Controller.Rotation.Yaw;
        FVector direction = new FRotator(0, yaw, 0).Vector();
        // Keep the target while turning and drawing, even when the new heading no longer crosses its coverage.
        SBasicGamePlayObject? threat = _engaging is { } current && Active(current) &&
            !(current is SCamera && pawn.DesiredGlassEffect == SCamera.CloakedGlass) ? current : null;
        foreach (SBasicGamePlayObject device in _known)
        {
            if (threat is not null) break;
            // Mines are avoided or crept past, not shot. Only a laser mine across the way is worth a chaff.
            if (device is SMines and not SMineLaser || Doomed(device, now)) continue;
            bool avoided = device is SMineLaser || _avoidUntil.TryGetValue(device, out float until) && now < until;
            int steps = plan.Keys.Moving ? (int)(StopsBefore(device, pawn) / 30f) : 0;
            // The emitter is not visible from here. Walk on without running, because it may come into view before the
            // coverage begins.
            bool blind = steps > 2 && !CanSeeDevice(bot, AiSight.Eye(pawn), device);
            for (int step = 0; step <= steps; step++)
            {
                FVector center = pawn.Location + direction * (step * 30f);
                if (!Reaches(bot, device, center, pawn.CollisionRadius + 12f, pawn.CollisionHeight) ||
                    device is SCamera && (pawn.DesiredGlassEffect == SCamera.CloakedGlass || !bot.World.LineOpen(device.Location, center))) continue;
                Chaffed chaffed = QuickChaff(bot, pawn, device, direction, step * 30f, avoided, now);
                if (chaffed == Chaffed.Thrown) return true;
                if (avoided || chaffed == Chaffed.Nearer) break;
                if (blind && step > 2)
                {
                    if (Guards(bot, device)) plan.Keys.FastSpeed = false;
                    break;
                }

                threat = device;
                break;
            }
            if (threat is not null) break;
        }
        if (threat is null)
        {
            _engaging = null;
            WaitForChaff(bot, now, ref plan);
            return PlanChaff(bot, pawn, now, plan);
        }
        FVector eye = AiSight.Eye(pawn);
        if (!ReferenceEquals(_engaging, threat))
        {
            if (threat is SCamera && bot.Brain is SpyAi brain && brain.CloakPastCamera(now, ref plan)) return false;
            _engaging = threat;
            _engageAt = _engagedAt = now;
            _place = null;
            if (!HasShot(bot, eye, threat)) _place = ShotPlace(bot, threat);
        }
        // Stop before the coverage, then draw, aim and fire through the same input checks as a player.
        Handling = true;
        plan.Keys = default;
        plan.MoveYaw = null;
        plan.Crouched = null;
        if (_place is { } place)
        {
            // The emitter cannot be hit from here. Step aside first, within a time limit.
            FVector way = place - NavFollower.Feet(pawn);
            way.Z = 0f;
            if (way.Size() > 14f && now - _engagedAt < 2.5f)
            {
                plan.Yaw = (threat.Location - eye).Rotation().Yaw;
                plan.MoveYaw = way.Rotation().Yaw & 0xFFFF;
                plan.Keys.BT_Up = 1;
                _engageAt = now;
                return true;
            }

            _place = null;
        }

        FVector origin = pawn.MyWeapon?.GetFireStart() ?? eye;
        FRotator shotRotation = bot.Controller.Rotation;
        if (pawn.MyWeapon is SWeaponAttaque pistol)
        {
            FCoords muzzle = CombatServices.Ports(pistol).BoneCoords(pistol, SWeaponDefense.FxBone);
            shotRotation = muzzle.XAxis.Rotation();
            origin = SWeaponAttaque.GetAxesAndLocation(muzzle.Origin, shotRotation, out _, out _, out _);
        }
        bool reachable = AimPoint(bot, pawn.WeaponLoaded == 2 ? origin : eye, threat, out FVector aimPoint);
        FRotator ray = (aimPoint - origin).Rotation();
        // The pistol follows only part of the view's pitch. Correct the actual ray error instead of assuming that the
        // muzzle points along the view.
        FRotator aim = new(bot.Controller.Rotation.Pitch + FRotator.NormalizeAxis(ray.Pitch - shotRotation.Pitch),
            bot.Controller.Rotation.Yaw + FRotator.NormalizeAxis(ray.Yaw - shotRotation.Yaw), 0);
        plan.Yaw = aim.Yaw;
        plan.Pitch = aim.Pitch;
        SPlayerController pc = bot.Controller;
        FVector toEmitter = aimPoint - origin;
        if (pc.HostRules is { ShockerDisabled: true } || !reachable || now - _engageAt > 4f || now - _engagedAt > 8f ||
            pawn.WeaponLoaded != 2 && MercNear(bot))
        {
            // No usable shot, repeated misses, or a merc near before the pistol is out. Avoid this coverage for a while
            // and let navigation find another route or objective.
            string why = pc.HostRules is { ShockerDisabled: true } ? "no shocker" : !reachable ? "no line to it" :
                now - _engagedAt > 8f || now - _engageAt > 4f ? "took too long" : "a merc could see him";
            bot.Events.Add(now, $"{threat.GetType().Name} given up: {why}");
            _avoidUntil[threat] = now + (Guards(bot, threat) ? GuardRetrySeconds : 15f);
            _engaging = null;
            bot.Brain?.Follower.Clear();
            return true;
        }
        // Wait outside the coverage for energy with free hands. Draw when there is enough for a shot.
        if (pawn.EnergyLevel < SpyAiK.ShotEnergy)
        {
            _engageAt = MathF.Max(_engageAt, now - 1f);
            return true;
        }
        if (pawn.WeaponLoaded == 0 && !pawn.bWeaponTransit && now - _drawAt > 1f)
        {
            _drawAt = now;
            plan.Keys.bFireMode = 1;
        }
        // Compare the muzzle ray with the emitter's hit area, so a close target does not need sub-degree precision.
        float along = toEmitter.Dot(shotRotation.Vector());
        float hitRadius = Math.Clamp(MathF.Min(threat.CollisionRadius, threat.CollisionHeight) * (aimPoint == threat.Location ? 0.65f : 0.1f), 1f, 10f);
        bool onTarget = along > 0 && (toEmitter - shotRotation.Vector() * along).SizeSquared() <= hitRadius * hitRadius;
        string state = pc.GetStateName().ToString();
        if (pawn.WeaponLoaded == 2 && !pawn.bWeaponTransit && !state.Contains("0HTo2H", StringComparison.Ordinal) &&
            !state.Contains("2HTo0H", StringComparison.Ordinal) && pawn.EnergyLevel >= SpyAiK.ShotEnergy &&
            now - _shotAt > 1f && onTarget)
        {
            _shotAt = now;
            plan.Keys.bFire = 1;
            plan.Keys.Press(AiCommand.Fire);
        }
        return true;
    }
}
