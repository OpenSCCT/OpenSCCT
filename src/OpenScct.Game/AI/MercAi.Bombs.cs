using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

public sealed partial class MercAi
{
    private SBombTargetObjectiveTrigger? _bomb;
    private bool _bombMenuDown;
    private float _bombPressAt;
    private FVector _bombFloor;

    /// <summary><see cref="_bombFloor"/> is a place to shoot the charge from, not the spot it is removed at.</summary>
    private bool _bombStand;

    /// <summary>Where the charge is. A modem hangs on a wall somewhere round its target, and he aims at its front.</summary>
    private FVector At(SBombTargetObjectiveTrigger bomb) =>
        World.ChargeOn(bomb) is Ps2Modem modem ? modem.Location + (modem.Rotation.Vector() * 4f) : bomb.Location;

    /// <summary>The route cost to <see cref="_bombFloor"/>.</summary>
    private float _bombWay;

    /// <summary>
    /// The planted charge nearest to him by the way he walks, with where he goes for it: the spot it is removed at, or
    /// a place he can shoot it from when that is nearer or the spot is out of his reach. One in his line of fire from
    /// where he stands comes first.
    /// </summary>
    private SBombTargetObjectiveTrigger? ArmedBomb()
    {
        if (World.FreeForAll) return null;
        SBombTargetObjectiveTrigger? best = null;
        float distance = float.MaxValue;
        // Planted bombs announce their location to defenders, just as the objective HUD does.
        foreach (SBombTargetObjectiveTrigger bomb in World.Level.AllActors<SBombTargetObjectiveTrigger>())
        {
            if (bomb.bDeleteMe || !bomb.bActive || !bomb.bTriggering || World.ChargeOn(bomb).InteractionObj is not { } entry || !TakenIn(bomb)) continue;
            if (WholeGraphCosts() is not { } costs)
            {
                // The sweep is under way: the charge it already went for stays, a new one is taken up when it ends,
                // unless he can shoot it here and now.
                if (_bomb is { bDeleteMe: false, bActive: true, bTriggering: true }) return _bomb;
                if (!CanShootBomb(bomb)) continue;
                (_bombFloor, _bombStand, _bombWay) = (Feet, true, 0f);
                return bomb;
            }

            bool spot = RemovalSpot(entry, costs, out FVector floor, out float way);
            bool stand = false;
            if (CanShootBomb(bomb))
            {
                if (!spot) (floor, stand) = (Feet, true);
                way = 0f;
            }
            else if (Pawn.MyWeapon is SWeaponDefense { ClipAmmo: var clip, Ammo: var ammo } && (clip > 0 || ammo > 0) &&
                BombStand(bomb, costs, out FVector from, out float walk) && walk + AiK.BombStandGain < way)
            {
                (floor, way, stand) = (from, walk, true);
            }

            if (way >= distance) continue;
            best = bomb;
            distance = way;
            (_bombFloor, _bombStand, _bombWay) = (floor, stand, way);
        }
        return best;
    }

    /// <summary>The seconds a merc takes over the alarm of a new charge, and how far he hits one from, by skill.</summary>
    private static readonly float[] BombTakenIn = [4.5f, 3.5f, 2.5f, 1.8f], BombShotRange = [700f, 1000f, 1400f, 1900f];

    /// <summary>
    /// He has heard the alarm, read which site it is and turned to it. Sooner for one he looks at. What was on the fuse
    /// when it started tells how long ago that was, so nothing is kept.
    /// </summary>
    private bool TakenIn(SBombTargetObjectiveTrigger bomb)
    {
        if (World.ChargeOn(bomb).TimerRate <= 0f || ReferenceEquals(bomb, _bomb)) return true;
        float need = BombTakenIn[(int)Difficulty.Skill] * Bot.Personality.Tempo;
        if ((At(bomb) - Pawn.Location).SizeSquared() < 900f * 900f &&
            AiSight.InView(At(bomb) - AiSight.Eye(Pawn), Pc.Rotation, Pc.FovAngle)) need *= 0.5f;
        return World.ChargeOn(bomb).TimerCounter >= need;
    }

    /// <summary>The nearest floor the charge can be removed from by hand.</summary>
    private bool RemovalSpot(SInteractObject entry, float[] costs, out FVector floor, out float way)
    {
        floor = default;
        way = float.MaxValue;
        NavGraph graph = Follower.Graph;
        foreach (int node in NodesAround(entry.Location, Math.Max(140f, entry.CollisionRadius + Pawn.CollisionRadius)))
        {
            if (!float.IsFinite(costs[node]) || costs[node] >= way) continue;
            FVector at = graph.Node(node).Floor;
            FVector center = at + new FVector(0, 0, Pawn.CollisionHeight);
            if (NavFollower.Horizontal(center - entry.Location) > entry.CollisionRadius + Pawn.CollisionRadius - 8f ||
                MathF.Abs(center.Z - entry.Location.Z) > entry.CollisionHeight + Pawn.CollisionHeight - 4f ||
                !InteractionReach.From(entry, Pawn, center, Pawn.CollisionRadius, Pawn.CollisionHeight)) continue;
            way = costs[node];
            floor = at;
        }

        return way < float.MaxValue;
    }

    private SBombTargetObjectiveTrigger? _standFor;
    private int _standNode = -1;
    private int _standLooked;
    private readonly List<int> _standNodes = [];

    /// <summary>
    /// The nearest place, by the way he walks, that has a line of fire to the charge. The lines are traced nearest first,
    /// a few a decision; what was found stays until he has been there and cannot shoot after all.
    /// </summary>
    private bool BombStand(SBombTargetObjectiveTrigger bomb, float[] costs, out FVector floor, out float way)
    {
        NavGraph graph = Follower.Graph;
        if (!ReferenceEquals(bomb, _standFor))
        {
            _standFor = bomb;
            _standNode = -1;
            _standLooked = 0;
            _standNodes.Clear();
            // The lookup keeps to 120 uu of height: three of them take in a gallery above and a floor below.
            // Close to it first: on the way there he shoots from the first place that shows it.
            for (int ring = 0; ring < 2; ring++)
            {
                List<int> found = [];
                for (int level = -1; level <= 1; level++)
                {
                    foreach (int node in NodesAround(At(bomb) + new FVector(0f, 0f, (level * 240f) - 60f), ring == 0 ? AiK.BombStandNear : AiK.BombStandRange))
                        if (float.IsFinite(costs[node]) && graph.Node(node).Standing && (graph.Node(node).Floor - At(bomb)).SizeSquared() is > 200f * 200f and var far &&
                            (ring == 0 || far > AiK.BombStandNear * AiK.BombStandNear)) found.Add(node);
                }

                // The graph's floors are a step apart: a sample of them shows every place worth going to.
                int stride = Math.Max(1, found.Count / AiK.BombStandSample), kept = _standNodes.Count;
                for (int i = 0; i < found.Count; i += stride) _standNodes.Add(found[i]);
                _standNodes.Sort(kept, _standNodes.Count - kept, Comparer<int>.Create((a, b) => costs[a] != costs[b] ? costs[a].CompareTo(costs[b]) : a.CompareTo(b)));
            }
        }

        if (_standNode >= 0 && (Feet - graph.Node(_standNode).Floor).SizeSquared() < 40f * 40f) _standNode = -1; // Here, and no shot.
        FVector eye = AiSight.Eye(Pawn) - Feet;
        float reach = BombShotRange[(int)Difficulty.Skill] - 80f;
        for (int traced = 0; _standNode < 0 && traced < AiK.BombStandTraces && _standLooked < _standNodes.Count; traced++)
        {
            World.ChargeWork(AiK.TraceWork);
            int node = _standNodes[_standLooked++];
            if (float.IsFinite(costs[node]) && (graph.Node(node).Floor - At(bomb)).SizeSquared() < reach * reach && HitsBomb(bomb, graph.Node(node).Floor + eye, out _)) _standNode = node;
        }

        floor = _standNode >= 0 ? graph.Node(_standNode).Floor : default;
        way = _standNode >= 0 ? costs[_standNode] : float.MaxValue;
        return way < float.MaxValue;
    }

    /// <summary>A bullet from <paramref name="from"/> hits the charge: the bullet's own trace, at the middle and beside it.</summary>
    private bool HitsBomb(SBombTargetObjectiveTrigger bomb, FVector from, out FVector aim)
    {
        FVector to = At(bomb) - from;
        FVector ahead = to.SafeNormal();
        var side = new FVector(-ahead.Y, ahead.X, 0f);
        for (int i = 0; i < 5; i++)
        {
            bool OnBomb(FCheckResult hit) => hit.Actor is SProjMarqueurSpy && (hit.Location - At(bomb)).SizeSquared() < 60f * 60f; // A spy's marker on it: the first shot takes that off.
            aim = At(bomb) + (i switch
            {
                0 => default,
                1 => new FVector(0f, 0f, AiK.BombHalfSize),
                2 => new FVector(0f, 0f, -AiK.BombHalfSize),
                3 => side * AiK.BombHalfSize,
                _ => side * -AiK.BombHalfSize,
            });
            FVector end = aim + ((aim - from).SafeNormal() * 40f);
            if (!World.Collision.LineCheck(out FCheckResult hit, Pawn, end, from, default, Combat.TraceHitZones.WorldFlags) || !(ReferenceEquals(hit.Actor, World.ChargeOn(bomb)) || OnBomb(hit)))
            {
                // A wall far short of it stops every one of them.
                if (hit.Actor is not null && (hit.Location - At(bomb)).SizeSquared() > 100f * 100f) return false;
                continue;
            }

            return true;
        }

        aim = At(bomb);
        return false;
    }

    /// <summary>Seconds until the charge goes off.</summary>
    private float FuseLeft(SBombTargetObjectiveTrigger bomb) =>
        World.ChargeOn(bomb) is { TimerRate: > 0f } charge ? charge.TimerRate - charge.TimerCounter : float.MaxValue;

    /// <summary>What the fuse leaves him over the walk and the shot (or the removal).</summary>
    private float BombSpare(SBombTargetObjectiveTrigger bomb) =>
        FuseLeft(bomb) - (CanShootBomb(bomb) ? AiK.BombShotSeconds : (_bombWay / AiK.RunSpeed) + AiK.BombRemoveSeconds);

    /// <summary>
    /// A spy in sight who comes before the charge, by how much time it leaves. Plenty: one on his feet within 250 uu, or
    /// within <see cref="AiK.BombThreatRange"/> with a clear shot (he guards his bomb; walking past him to it gets the
    /// merc grabbed or shocked), and one on the floor near by, to finish. Less: only one close enough to stop him. None:
    /// straight to the bomb whoever is there. One he can shoot at once goes before a spy who is not on top of him. A spy
    /// who gets out of sight is not run after: the charge is next again.
    /// </summary>
    private bool ImmediateBombThreat()
    {
        if (_bomb is not { } bomb) return false;
        float spare = BombSpare(bomb);
        if (spare < AiK.BombNoSpare) return false;
        bool hurry = spare < AiK.BombShortSpare;
        float range = hurry || CanShootBomb(bomb) ? AiK.BombCloseThreat : AiK.BombThreatRange;
        foreach (AiContact contact in Bot.Memory.Contacts)
        {
            if (!contact.Visible || !contact.Confirmed || contact.Pose is { Alive: false }) continue;
            float d2 = (contact.Position - Pawn.Location).SizeSquared();
            if (contact.Pose is { Downed: true })
            {
                if (!hurry && d2 < AiK.BombCloseThreat * AiK.BombCloseThreat) return true;
                continue;
            }

            if (d2 < 250f * 250f || d2 < range * range && !ShotBlocked(contact.Position)) return true;
        }

        return false;
    }

    /// <summary>
    /// The charge is this merc's to deal with: it has a bullet line to it from where it stands, or no other merc
    /// bot on its feet and free to go is clearly nearer. The others keep to what they were doing, so one bomb does not
    /// empty every other objective. With the fuse nearly out everybody who may still make it goes.
    /// </summary>
    private bool BombIsMine(SBombTargetObjectiveTrigger bomb)
    {
        if (Bot.PlaysAlone(World.Now) || CanShootBomb(bomb)) return true;
        float mine = (At(bomb) - Pawn.Location).Size(), left = FuseLeft(bomb);
        if (left < AiK.BombAllHands && mine < AiK.RunSpeed * left) return true;
        if (World.IsHumanTarget(bomb, 1)) return false;
        foreach (AiController mate in World.Bots)
        {
            if (ReferenceEquals(mate, Bot) || mate.Team != 1 || mate.Brain is MercAi { Goal: GEngage or GFinish } ||
                mate.Pawn is not SPAWNDEFENSE { Health: > 0, bDeleteMe: false, bSleeping: false, bLyingOnGround: false } other) continue;
            if ((At(bomb) - other.Location).Size() + AiK.BombNearerMargin < mine) return false;
        }

        return true;
    }

    private SBombTargetObjectiveTrigger? _bombShotAt;
    private int _bombShots;

    private SBombTargetObjectiveTrigger? _bombAimFor;
    private FVector _bombShotFrom;
    private SBombTargetObjectiveTrigger? _bombLineFor;
    private FVector _bombLineFrom;
    private float _bombLineAt = -1f;
    private bool _bombLine;
    private FVector _bombAim;

    /// <summary>
    /// A bullet from the rifle reaches the charge from here (any damage defuses it), within the rifle's range. A few
    /// shots that did nothing end it until he stands somewhere else.
    /// </summary>
    internal bool CanShootBomb(SBombTargetObjectiveTrigger bomb)
    {
        if (Pawn.MyWeapon is not SWeaponDefense { ClipAmmo: var clip, Ammo: var ammo } || clip <= 0 && ammo <= 0 ||
            Pawn.Physics != EPhysics.PHYS_Walking) return false;
        if (ReferenceEquals(bomb, _bombShotAt) && _bombShots >= AiK.BombShotTries && (Pawn.Location - _bombShotFrom).SizeSquared() < 200f * 200f) return false;
        FVector from = Pawn.MyWeapon is SWeapon gun ? gun.GetFireStart() : AiSight.Eye(Pawn);
        float d = (At(bomb) - from).Size();
        if (d <= 120f || d >= MathF.Min(EngageRange, BombShotRange[(int)Difficulty.Skill])) return false;
        float now = World.Now;
        if (!ReferenceEquals(bomb, _bombLineFor) || now < _bombLineAt || now - _bombLineAt > 0.25f || (from - _bombLineFrom).SizeSquared() > 8f * 8f)
        {
            _bombLineFor = bomb;
            _bombLineFrom = from;
            _bombLineAt = now;
            _bombLine = HitsBomb(bomb, from, out _bombAim);
        }

        return _bombLine;
    }

    public const int GBombWatch = 10;

    private FVector _bombWatch;
    private SBombTargetObjectiveTrigger? _bombWatched;
    private bool _bombWatching;

    /// <summary>
    /// A charge a mate deals with: this merc, when he is near enough, covers the place from the other side.
    /// </summary>
    private bool WatchesBomb(SBombTargetObjectiveTrigger bomb) =>
        !Bot.PlaysAlone(World.Now) && (At(bomb) - Pawn.Location).Size() < 2600f && !BombIsMine(bomb);

    /// <summary>
    /// The spies come back to guard their charge: he stands off it where he sees it, on the side the mate does not come
    /// from, and watches the ways to it with a glance at the charge.
    /// </summary>
    private void WatchBomb(float now, ref AiPlan plan)
    {
        if (_bomb is not { } bomb) return;
        if (!ReferenceEquals(bomb, _bombWatched))
        {
            _responseApproach = NearestMate(At(bomb));
            if (Vantage(_bombStand ? At(bomb) - new FVector(0f, 0f, 40f) : _bombFloor, cover: true) is not { } post) return;
            _bombWatched = bomb;
            _bombWatch = post;
            _bombWatching = false;
        }

        if (!_bombWatching && (Feet - _bombWatch).Size() > 60f)
        {
            if (MoveTo(_bombWatch, now, ref plan, sneak: false) && !Follower.Arrived) return;
        }

        if (!_bombWatching)
        {
            _bombWatching = true;
            FindWatchLines();
        }

        WatchLines(now, At(bomb), ref plan);
    }

    /// <summary>Counts a shot at the charge that is planted at <paramref name="bomb"/> now.</summary>
    internal void NoteBombShot(SBombTargetObjectiveTrigger bomb)
    {
        if (!ReferenceEquals(bomb, _bombShotAt) || (Pawn.Location - _bombShotFrom).SizeSquared() >= 200f * 200f) _bombShots = 0;
        _bombShotAt = bomb;
        _bombShotFrom = Pawn.Location;
        _bombShots++;
    }

    /// <summary>
    /// Shooting the charge: stand, aim at it, through the scope when it is far and the rifle has one, and fire single
    /// shots once the aim has been on it for the bot's reaction time. After a few shots that did not defuse it the
    /// merc walks to it instead.
    /// </summary>
    private void ShootBomb(SBombTargetObjectiveTrigger bomb, float now, ref AiPlan plan)
    {
        // Once a charge, not until the first shot at it is counted: that kept the aim from ever settling.
        if (!ReferenceEquals(bomb, _bombAimFor)) _smallAimSince = -1f;
        _bombAimFor = bomb;
        Follower.Clear();
        plan.Keys = default;
        plan.MoveYaw = null;
        LookAt(_bombAim, ref plan);
        if (Pawn.MyWeapon is not SWeaponDefense rifle) return;
        if (rifle.ClipAmmo <= 0)
        {
            plan.Keys.bReload = 1;
            return;
        }

        float d = (At(bomb) - AiSight.Eye(Pawn)).Size();
        bool scope = CanSnipe && d > AiK.ScopeEnterRange && now - Bot.HurtAt > 2f && FuseLeft(bomb) > AiK.BombScopeSeconds;
        if (scope) _scopeWantAt = now;
        if (scope && !Scoped) return;

        if (!ShootSmall(_bombAim, now, ref plan)) return;
        NoteBombShot(bomb);
        if (scope) ScopedShots++;
    }

    /// <summary>
    /// A charge into the bomb, which takes the blow and is off (melee-elbow-charge-berserk.md rule 19: any gameplay object
    /// he runs into): when the rifle cannot do it now, or the last seconds leave no time to walk up to it.
    /// </summary>
    private bool ChargeBomb(SBombTargetObjectiveTrigger bomb, float now, ref AiPlan plan)
    {
        // A modem does not stop a merc who runs into it.
        if (bomb.bPS2Objective || Difficulty.MeleeUse <= 0f || Pawn is not SPAWNDEFENSE { bIsCrouched: false } merc || merc.Physics != EPhysics.PHYS_Walking ||
            !Pc.GetStateName().ToString().StartsWith("s_PlayerWalking", StringComparison.Ordinal)) return false;
        FVector to = At(bomb) - merc.Location;
        float d = NavFollower.Horizontal(to);
        bool shoots = merc.MyWeapon is SWeaponDefense { ClipAmmo: > 0 } && CanShootBomb(bomb);
        if (shoots || merc.MyWeapon is SWeaponDefense { ClipAmmo: > 0 } && FuseLeft(bomb) > AiK.BombChargeSeconds ||
            d < merc.CollisionRadius + 20f || d > AiK.BombChargeReach || MathF.Abs(to.Z) > merc.CollisionHeight ||
            !ChargeAllowed(now, merc, Pc.GameReplicationInfo) || !HitsBomb(bomb, AiSight.Eye(merc), out _)) return false;
        LookAt(At(bomb), ref plan);
        if (NavFollower.YawError(Pc.Rotation.Yaw & 0xFFFF, NavFollower.YawTo(merc.Location, At(bomb)) & 0xFFFF) > 900 || now - _useAt < 0.25f) return true;
        Follower.Clear();
        _useAt = now;
        plan.Keys = default;
        plan.Keys.bUsing = 1;
        plan.Keys.BT_Up = 1;
        plan.MoveYaw = null;
        plan.Tolerance = 65536;
        return true;
    }

    private void Defuse(float now, ref AiPlan plan)
    {
        if (_bomb is not { bActive: true, bTriggering: true, bDeleteMe: false } bomb ||
            World.ChargeOn(bomb).InteractionObj is not { } entry) return;
        if (Pc.IsInState(new Name("s_MenuInteraction")))
        {
            if (ReferenceEquals(Pc.IManager?.GetCurrentInteraction(), entry))
            {
                // Release Use on Remove bomb; the normal interaction validates and defuses it.
                plan.Keys.bUsing = 0;
                _bombMenuDown = false;
            }
            else
            {
                plan.Keys.bUsing = 1;
                _bombMenuDown = !_bombMenuDown;
                plan.Keys.BT_Down = (byte)(_bombMenuDown ? 1 : 0);
            }
            return;
        }
        if (!(Pc.IManager?.HasUsableInteractions() ?? false) && ChargeBomb(bomb, now, ref plan)) return;
        if ((_bombStand || (Feet - _bombFloor).Size() > 120f) && CanShootBomb(bomb))
        {
            ShootBomb(bomb, now, ref plan);
            return;
        }
        if (_bombStand)
        {
            MoveTo(_bombFloor, now, ref plan, sneak: false);
            return;
        }
        if ((Feet - _bombFloor).Size() > 35f)
        {
            MoveTo(_bombFloor, now, ref plan, sneak: false);
            return;
        }
        LookAt(At(bomb), ref plan);
        bool listed = false;
        if (Pc.IManager is { } manager)
            foreach (SInteractObject? item in manager.Interactions)
                if (ReferenceEquals(item, entry)) { listed = true; break; }
        if (!listed || !entry.CanUse(Pc))
        {
            // Close the remaining gap at walking speed without abandoning the urgent objective.
            if (AimErrorTo(At(bomb)) < 15f) plan.Keys.BT_Up = 1;
            return;
        }
        if (AimErrorTo(At(bomb)) < 15f && now - _bombPressAt > .3f)
        {
            plan.Keys.bUsing = 1;
            _bombPressAt = now;
        }
    }
}
