using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

/// <summary>What a bot goes off to do with an object of the map between its real jobs (docs/AI.md, "Errands").</summary>
public enum AiErrand : byte
{
    None,

    /// <summary>Press a switch or hack a computer whose effect helps the team.</summary>
    Device,

    /// <summary>Fill the guns at an ammo crate (mercs).</summary>
    Ammo,

    /// <summary>Heal at a health station.</summary>
    Health,

    /// <summary>Take back an own mine, to place it somewhere else (mercs).</summary>
    LiftMine,
}

/// <summary>Tuning of the errands (choices of the bots, not game values).</summary>
public static class AiErrandK
{
    /// <summary>A bot looks for something to do this often while nothing happens (s, times its tempo).</summary>
    public const float LookSeconds = 9f;

    /// <summary>Need of ammo or health is looked at this often (s).</summary>
    public const float NeedSeconds = 2f;

    /// <summary>A thing the bot could not use is left alone this long (s).</summary>
    public const float FailedSeconds = 60f;

    /// <summary>A thing the bot was called away from is left alone this long (s): no walking to and fro.</summary>
    public const float InterruptedSeconds = 20f;

    /// <summary>Switches one bot goes to press in one life at most.</summary>
    public const int DevicesPerLife = 3;

    /// <summary>The longest walk to a switch, by the graph's cost: a merc's, and a spy's (his is a detour from the objective).</summary>
    public const float MercDeviceCost = 4500f, SpyDeviceCost = 2500f;

    /// <summary>The longest walk to a crate, a health station, or an own mine.</summary>
    public const float CrateCost = 7000f, StationCost = 4500f, MineCost = 2500f;

    /// <summary>A merc fills up below this share of his rounds, and drops the patrol for it below the second.</summary>
    public const float AmmoLow = 0.4f, AmmoUrgent = 0.12f;

    /// <summary>A bot heals at a station below this share of its health, urgently below the second.</summary>
    public const float HealthLow = 0.6f, HealthUrgent = 0.35f;

    /// <summary>No errand to a place with an enemy believed this near it (uu), nor this long after a hit (s).</summary>
    public const float EnemyKeepOut = 900f, AfterHurtSeconds = 8f;

    /// <summary>The chance, times the bot's gadget sense, that a merc moves one mine in a life.</summary>
    public const float LiftChance = 0.35f;

    /// <summary>The same for a mine left at an objective that is already gone, where it guards nothing.</summary>
    public const float LiftStaleChance = 0.8f;

    /// <summary>A mine stays at least this long where it was placed (s).</summary>
    public const float MineRestSeconds = 60f;

    /// <summary>After lifting a mine the walls this near its old place are left out (uu) for this long (s).</summary>
    public const float ReplaceKeepOut = 320f, ReplaceSeconds = 150f;

    /// <summary>The walk, then each step of the press, gives up after this long (s).</summary>
    public const float WalkSeconds = 40f, FaceSeconds = 3.5f, PressSeconds = 1f, MenuSeconds = 4f, UseSeconds = 15f, ResultSeconds = 1.5f;

    /// <summary>The speed (uu/s) a long walk is given time for: a spy sneaks and waits on the way.</summary>
    public const float SlowWalk = 120f;

    /// <summary>An errand the bot has not set out on by then is forgotten (s).</summary>
    public const float UnchosenSeconds = 3f;

    /// <summary>Presses that open nothing before the thing is left alone.</summary>
    public const int Tries = 3;

    /// <summary>Approach places traced at most, cheapest walk first.</summary>
    public const int ApproachChecks = 24;
}

public abstract partial class AiBrain
{
    private enum ErrandPhase : byte { Walk, Face, Press, Menu, Use, Result }

    private readonly Dictionary<SInteractObject, float> _errandFailed = new(ReferenceEqualityComparer.Instance);
    private readonly List<int> _errandNodes = new();
    private SimRandom? _errandRandom;
    private SBasePawn? _errandLife;
    private SInteractObject? _errandEntry;
    private SInterrupteur? _errandSwitch;
    private FVector _errandFloor;
    private ErrandPhase _errandPhase;
    private float _errandPhaseAt;
    private int _errandTries;
    private float _errandWalkSeconds = AiErrandK.WalkSeconds;
    private bool _errandDownHeld;
    private int _errandBefore;
    private float _errandScore;
    private float _errandLookAt;
    private float _errandNeedAt;
    private int _errandDevices;

    /// <summary>What the bot is off to do, or None.</summary>
    public AiErrand Errand { get; private set; }

    /// <summary>Errands that did what they were for, by kind.</summary>
    public int[] ErrandsDone { get; } = new int[(int)AiErrand.LiftMine + 1];

    /// <summary>Errands set out on, by kind.</summary>
    public int[] ErrandsBegun { get; } = new int[(int)AiErrand.LiftMine + 1];

    public string ErrandText => $"{ErrandsDone[1]}/{ErrandsBegun[1]} devices {ErrandsDone[2]}/{ErrandsBegun[2]} ammo {ErrandsDone[3]}/{ErrandsBegun[3]} heals {ErrandsDone[4]}/{ErrandsBegun[4]} lifts";

    /// <summary>The bot stands at the thing and is pressing or using it: no gadget, no dodge, no other choice but danger.</summary>
    public bool ErrandAtWork => Errand != AiErrand.None && _errandPhase is ErrandPhase.Press or ErrandPhase.Menu or ErrandPhase.Use;

    /// <summary>The errands' own random numbers: the other choices of a seeded match keep theirs.</summary>
    private protected SimRandom ErrandRandom => _errandRandom ??= World.Level.World.CreateRandom(1000 + Bot.Index, 81);

    /// <summary>True on the first ask of a new life, whose limits and rolls start afresh.</summary>
    private protected bool NewErrandLife(float now)
    {
        if (ReferenceEquals(_errandLife, Bot.Pawn)) return false;
        _errandLife = Bot.Pawn;
        _errandDevices = 0;
        _errandRolled = false;
        _errandLookAt = now + (AiErrandK.LookSeconds * (0.6f + ErrandRandom.FRand()));
        _errandNeedAt = now + ErrandRandom.FRand();
        return true;
    }

    /// <summary>The errand is chosen: its walk starts now.</summary>
    private protected void SetOutOnErrand(float now) => _errandPhaseAt = now;

    private protected void LookForErrandsNow(float now) => (_errandLookAt, _errandNeedAt) = (now, now);

    private protected void PutOffErrands(float until) => _errandLookAt = MathF.Max(_errandLookAt, until);

    /// <summary>Something better came up on the way.</summary>
    private protected void LeaveErrand(float now)
    {
        if (Errand != AiErrand.None && _errandEntry is { } entry) _errandFailed[entry] = now + AiErrandK.InterruptedSeconds;
        DropErrand();
    }

    private protected void DropErrand()
    {
        if (Errand == AiErrand.None) return;
        World.Devices.Release(Bot);
        Errand = AiErrand.None;
        _errandEntry = null;
        _errandSwitch = null;
    }

    // ---- choosing ------------------------------------------------------------------------------------------------

    /// <summary>The score of the errand under way or of a new one, or 0. Called while nothing else needs the bot.</summary>
    private protected float ErrandChoice(float now)
    {
        if (Errand != AiErrand.None)
        {
            // One that lost to something better for a while is forgotten, with its claim.
            bool waiting = Goal != (Spy ? SpyAi.GErrand : MercAi.GErrand) && now - _errandPhaseAt > AiErrandK.UnchosenSeconds;
            if (!waiting && _errandEntry is { bDeleteMe: false } entry && (ErrandAtWork || !EnemyBelievedNear(entry.Location))) return _errandScore;
            DropErrand();
        }

        if (now >= _errandNeedAt)
        {
            _errandNeedAt = now + AiErrandK.NeedSeconds;
            if (Need(now) is not { } score) { _errandNeedAt = now; return 0f; }
            if (score > 0f) return score;
        }

        // The walks were still being measured when it last looked.
        if (_errandRolled) return Look(now);
        if (now < _errandLookAt) return 0f;
        _errandLookAt = now + (AiErrandK.LookSeconds * Bot.Personality.Tempo * (0.75f + (0.5f * ErrandRandom.FRand())));
        if (ErrandRandom.FRand() > Bot.Utility * Traits.Factor(AiTrait.Curiosity) * (1f - (0.7f * MathF.Max(0f, Traits.Lean(AiTrait.Objective))))) return 0f;
        _errandRolled = true;
        return Look(now);
    }

    private bool _errandRolled;

    private float Look(float now)
    {
        float? found = LookForDevice(now);
        if (found == 0f) found = LookForMore(now);
        _errandRolled = found is null;
        return found ?? 0f;
    }

    /// <summary>A side's own errands, asked after the devices: 0 with none, null while the walks are being measured.</summary>
    private protected virtual float? LookForMore(float now) => 0f;

    /// <summary>Ammo and health. Null while the sweep of the graph it reads is under way.</summary>
    private float? Need(float now)
    {
        // A merc with every spy down has the time to fill up before he has to.
        float quiet = Spy ? 0f : World.QuietSeconds;
        float spare = (quiet + DowntimeK.SlackSeconds) * DowntimeK.Pace;
        float health = Pawn.Health / (float)Math.Max(1, SHealMateInteraction.DefaultHealth(Pawn));
        if (health < (quiet > 0f ? DowntimeK.HealthTopUp : AiErrandK.HealthLow) && World.Devices.HealthStations.Count > 0)
        {
            _errandCandidates.Clear();
            foreach (SInfirmary station in World.Devices.HealthStations)
                if (!station.bDeleteMe && !station.bHidden && station.InteractionObj is { } entry &&
                    !(station.LastUseTime > 0f && now < station.LastUseTime + station.ReUseTime)) _errandCandidates.Add(entry);
            float? found = health < AiErrandK.HealthLow
                ? Nearest(AiErrand.Health, AiErrandK.StationCost, quiet > 0f ? DowntimeK.NeedScore : health < AiErrandK.HealthUrgent ? 1.3f : 0.9f, now)
                : Nearest(AiErrand.Health, MathF.Min(AiErrandK.StationCost, spare), DowntimeK.TopUpScore, now);
            if (found is not 0f) return found;
        }

        if (!Spy && World.Devices.AmmoCrates.Count > 0 && AmmoShare() is var ammo && ammo < (quiet > 0f ? DowntimeK.AmmoTopUp : AiErrandK.AmmoLow))
        {
            _errandCandidates.Clear();
            foreach (SAmmoStock stock in World.Devices.AmmoCrates)
                if (!stock.bDeleteMe && !stock.bHidden && stock.InteractionObj is { } entry) _errandCandidates.Add(entry);
            return ammo < AiErrandK.AmmoLow
                ? Nearest(AiErrand.Ammo, AiErrandK.CrateCost, quiet > 0f || ammo < AiErrandK.AmmoUrgent ? DowntimeK.NeedScore : 0.9f, now)
                : Nearest(AiErrand.Ammo, MathF.Min(AiErrandK.CrateCost, spare), DowntimeK.TopUpScore, now);
        }

        if (NeedsCharge && World.Devices.AmmoCrates.Count > 0)
        {
            _errandCandidates.Clear();
            foreach (SAmmoStock stock in World.Devices.AmmoCrates)
            {
                if (stock.bDeleteMe || stock.bHidden || stock.InteractionObj is not { } entry) continue;
                (entry as SAmmoStockInteraction)?.OpenForModem(Pawn);
                _errandCandidates.Add(entry);
            }

            return Nearest(AiErrand.Ammo, AiErrandK.CrateCost, 0.9f, now);
        }

        return 0f;
    }

    /// <summary>He has nothing left to plant and something to plant it at.</summary>
    private protected virtual bool NeedsCharge => false;

    private readonly List<SInteractObject> _errandCandidates = new();

    /// <summary>The share of his rounds a merc has left, in the clip and out of it.</summary>
    private float AmmoShare() => Pawn.MyWeapon is SWeaponDefense { bDeleteMe: false, MaxAmmo: > 0 } gun
        ? (gun.Ammo + gun.ClipAmmo) / (float)(gun.MaxAmmo + gun.ClipMaxAmmo) : 1f;

    private int Rounds() => Pawn.MyWeapon is SWeaponDefense gun ? gun.Ammo + gun.ClipAmmo :
        PawnInventory.FindGadgetType(Pawn, new OpenScct.Core.Uc.ClassRef("SBase.SGadBomb"))?.Charge ?? 0;

    private protected bool ErrandOpen(SInteractObject entry, float now) =>
        !entry.bDeleteMe && entry.bUsable && !entry.bInUse && !(_errandFailed.TryGetValue(entry, out float until) && now < until) &&
        ObjectiveNatives.UsableByAllows(entry.UsableBy, ObjectiveNatives.PawnTypeOf(Pc)) &&
        !World.Devices.ClaimedByMate(entry, Bot, now) && !EnemyBelievedNear(entry.Location);

    private bool EnemyBelievedNear(FVector at)
    {
        foreach (AiContact c in Bot.Memory.Contacts)
            if (c.Confidence > 0.35f && (c.Position - at).SizeSquared() < AiErrandK.EnemyKeepOut * AiErrandK.EnemyKeepOut) return true;
        return false;
    }

    /// <summary>Sets out to the candidate with the shortest walk. 0 with none in reach, null while the walks are being measured.</summary>
    private float? Nearest(AiErrand kind, float maxCost, float score, float now)
    {
        _errandCandidates.RemoveAll(e => !ErrandOpen(e, now));
        if (_errandCandidates.Count == 0) return 0f;
        if (WholeGraphCosts() is not { } costs) return null;
        SInteractObject? best = null;
        FVector bestFloor = default;
        float bestCost = maxCost;
        foreach (SInteractObject entry in _errandCandidates)
        {
            if (!Approach(entry, costs, bestCost, out FVector floor, out float cost)) continue;
            best = entry;
            bestFloor = floor;
            bestCost = cost;
        }

        return best is null ? 0f : Begin(kind, best, null, bestFloor, score, now);
    }

    private protected float Begin(AiErrand kind, SInteractObject entry, SInterrupteur? button, FVector floor, float score, float now, float walk = 0f)
    {
        Errand = kind;
        _errandEntry = entry;
        _errandSwitch = button;
        _errandFloor = floor;
        _errandScore = score;
        _errandTries = 0;
        EnterErrand(ErrandPhase.Walk, now);
        _errandWalkSeconds = MathF.Max(AiErrandK.WalkSeconds, walk / AiErrandK.SlowWalk + 10f);
        World.Devices.Claim(entry, Bot, now + _errandWalkSeconds);
        return score;
    }

    /// <summary>The switch worth most for the walk, or 0. Null while the walks are being measured.</summary>
    private float? LookForDevice(float now)
    {
        if (_errandDevices >= AiErrandK.DevicesPerLife) return 0f;
        AiDevices devices = World.Devices;
        float reach = Spy ? AiErrandK.SpyDeviceCost : AiErrandK.MercDeviceCost;
        SInterrupteur? best = null;
        FVector bestFloor = default;
        float bestValue = 0f;
        foreach (SInterrupteur button in devices.Switches)
        {
            if (!AiDevices.Pressable(button, Pc, now) || button.TriggerInteraction is not { } entry || !ErrandOpen(entry, now) ||
                devices.Resting(button, Spy ? 0 : 1, now) || !WorthPressing(button)) continue;
            if (WholeGraphCosts() is not { } costs) return null;
            float value = Spy ? -devices.Predict(button)!.Value.MercValue : devices.Predict(button)!.Value.MercValue;
            if (!Approach(entry, costs, reach, out FVector floor, out float cost, button)) continue;
            value = MathF.Min(value, 6f) * (1f - (0.7f * cost / reach));
            if (value <= bestValue) continue;
            best = button;
            bestFloor = floor;
            bestValue = value;
        }

        if (best is null) return 0f;
        return Begin(AiErrand.Device, best.TriggerInteraction!, best, bestFloor, 0.95f, now);
    }

    /// <summary>Asked on the walk to a switch: the press still does what the bot goes there for.</summary>
    private protected virtual bool StillWorthPressing(SInterrupteur button) => WorthPressing(button);

    /// <summary>The press helps the bot's side, and nobody of it stands in what it would switch on.</summary>
    private bool WorthPressing(SInterrupteur button)
    {
        World.ChargeWork(AiK.TraceWork);
        if (World.Devices.Predict(button) is not { } effect || (Spy ? effect.MercValue >= 0f : effect.MercValue <= 0f)) return false;
        if (Spy || effect.Hazards.Count == 0) return !effect.Passing;
        return !World.Devices.TeamInHazard(effect.Hazards, 1) &&
            (!effect.Passing || AiDevices.EnemyBelievedIn(Bot.Memory, effect.Hazards));
    }

    /// <summary>
    /// The cheapest floor to walk to from which the server takes a use of <paramref name="entry"/>
    /// (<see cref="InteractionReach"/>). A computer walks its user to its own spot, so that spot is the place.
    /// </summary>
    private protected bool Approach(SInteractObject entry, float[] costs, float maxCost, out FVector floor, out float cost, SInterrupteur? button = null)
    {
        floor = default;
        cost = maxCost;
        NavGraph graph = Follower.Graph;
        if (button is not null && entry is STriggerInteraction { bHackable: true })
        {
            button.GetUseSpot(Pawn, out FVector spot, out _);
            return FloorUnder(spot, button.Location.Z, costs, maxCost, out floor, out cost);
        }

        float reach = Math.Max(entry.CollisionRadius, entry.ItRadius) + Pawn.CollisionRadius;
        float half = graph.Profile.StandingHeight;
        graph.NodesNear(entry.Location, reach + 200f, _errandNodes);
        _errandNodes.RemoveAll(n => !graph.Node(n).Standing || !(costs[n] < maxCost) ||
            NavFollower.Horizontal(graph.Node(n).Floor - entry.Location) > reach - 12f);
        _errandNodes.Sort((a, b) => ApproachCost(a).CompareTo(ApproachCost(b)) is var c && c != 0 ? c : a.CompareTo(b));
        World.ChargeWork(Math.Min(_errandNodes.Count, AiErrandK.ApproachChecks) * AiK.TraceWork);
        for (int i = 0; i < _errandNodes.Count && i < AiErrandK.ApproachChecks; i++)
        {
            FVector at = graph.Node(_errandNodes[i]).Floor + new FVector(0f, 0f, half);
            if (entry.bInteractInFront && !entry.IsOnFrontSide(at) ||
                !InteractionReach.From(entry, Pawn, at, Pawn.CollisionRadius - 8f, half - 8f)) continue;
            floor = graph.Node(_errandNodes[i]).Floor;
            cost = costs[_errandNodes[i]];
            return true;
        }

        // The graph's samples are a step apart and none may lie in a small reach (a mine's is 90 uu): the floor right
        // in front, when a body fits there.
        FVector front = new FRotator(0, entry.Rotation.Yaw, 0).Vector(), side = new(-front.Y, front.X, 0f);
        foreach ((float ahead, float aside) in FrontSteps)
        {
            FVector spot = entry.Location + front * ahead + side * aside;
            World.ChargeWork(3 * AiK.TraceWork);
            if (!FloorUnder(spot, entry.Location.Z, costs, maxCost, out FVector at, out float walk) || !Follower.Clear(at, at, crouched: false)) continue;
            FVector center = at + new FVector(0f, 0f, half);
            if (!InteractionReach.From(entry, Pawn, center, Pawn.CollisionRadius - 8f, half - 8f)) continue;
            floor = at;
            cost = walk;
            return true;
        }

        return false;

        // Right in front rather than at the edge of the reach, where a step aside loses the entry.
        float ApproachCost(int n) => costs[n] + NavFollower.Horizontal(graph.Node(n).Floor - entry.Location);
    }

    private static readonly (float Ahead, float Aside)[] FrontSteps = [(55f, 0f), (75f, 0f), (60f, 35f), (60f, -35f)];

    /// <summary>The floor below a point near <paramref name="height"/>, and the walk to it.</summary>
    private bool FloorUnder(FVector spot, float height, float[] costs, float maxCost, out FVector floor, out float cost)
    {
        NavGraph graph = Follower.Graph;
        floor = default;
        cost = maxCost;
        FVector top = new(spot.X, spot.Y, height + graph.Profile.StepUp + 2f);
        FVector bottom = new(spot.X, spot.Y, height - 220f);
        const ETraceFlags flags = ETraceFlags.TRACE_Blocking | ETraceFlags.TRACE_Level | ETraceFlags.TRACE_LevelGeometry |
            ETraceFlags.TRACE_Volumes | ETraceFlags.TRACE_Others;
        if (!World.Collision.LineCheck(out FCheckResult hit, NavBuilder.CollisionProbe, bottom, top, new FVector(4f, 4f, 2f), flags) ||
            hit.bStartPenetrating || hit.Normal.Z < graph.Profile.MinFloorNormalZ) return false;
        floor = new FVector(spot.X, spot.Y, hit.Location.Z - 2f);
        int node = graph.NearestNode(floor, 0f, 60f);
        if (node < 0 || NavFollower.Horizontal(graph.Node(node).Floor - floor) > 100f || !(costs[node] < maxCost)) return false;
        cost = costs[node];
        return true;
    }

    // ---- acting --------------------------------------------------------------------------------------------------

    /// <summary>One tick of the errand: the walk, then the Use key and the menu as a player works them.</summary>
    private protected void RunErrand(float now, ref AiPlan plan, bool sneak)
    {
        if (_errandEntry is not { } entry || Errand == AiErrand.None) return;
        float t = now - _errandPhaseAt;
        switch (_errandPhase)
        {
            case ErrandPhase.Walk:
                if (entry.bDeleteMe || !entry.bUsable || t > _errandWalkSeconds ||
                    Errand == AiErrand.Device && _errandSwitch is { } button && !StillWorthPressing(button))
                {
                    // Gone, used by somebody else, or no longer needed.
                    EndErrand(false, now, failed: t > _errandWalkSeconds);
                    return;
                }

                if (!MoveTo(_errandFloor, now, ref plan, sneak, Spy ? Difficulty.Stealth : 0f, DangerPenalty(Difficulty.Stealth)) &&
                    Follower.Failed && t > 3f)
                {
                    EndErrand(false, now, failed: true);
                    return;
                }

                if (Follower.Arrived || NavFollower.Horizontal(_errandFloor - Pawn.Location) < 20f && MathF.Abs(_errandFloor.Z - Feet.Z) < 40f)
                    EnterErrand(ErrandPhase.Face, now);
                return;

            case ErrandPhase.Face:
            {
                plan.Keys = default;
                plan.Crouched = null;
                LookAt(entry.Location, ref plan);
                if (Errand == AiErrand.LiftMine && entry.Location.Z < Feet.Z + 60f) plan.Crouched = Pawn.bIsCrouched;
                bool listed = Listed(entry);
                if (t > AiErrandK.FaceSeconds)
                {
                    EndErrand(false, now, failed: true);
                    return;
                }

                if (!listed && t > 0.6f && NavFollower.Horizontal(entry.Location - Pawn.Location) > Pawn.CollisionRadius + 14f)
                {
                    // Not in its reach, or a spy's body still turned away: a slow step toward it.
                    plan.Keys.BT_Up = 1;
                    plan.Keys.FastSpeed = false;
                }

                // A merc's Use with nothing under it is the elbow: pressed only when the entry is on offer.
                if (listed && t > 0.3f && NavFollower.Horizontal(Pawn.Velocity) < 5f && AimErrorTo(entry.Location) < 9f &&
                    Pc.GetStateName().ToString().StartsWith("s_PlayerWalking", StringComparison.Ordinal))
                {
                    _errandBefore = Errand == AiErrand.Ammo ? Rounds() : Errand == AiErrand.Health ? Pawn.Health : entry.iLastUsedTime;
                    EnterErrand(ErrandPhase.Press, now);
                    plan.Keys.bUsing = 1;
                }

                return;
            }

            case ErrandPhase.Press:
                plan.Keys = default;
                plan.Crouched = null;
                LookAt(entry.Location, ref plan);
                if (Pc.IsInState(NameErrandMenu))
                {
                    EnterErrand(ErrandPhase.Menu, now);
                    _errandDownHeld = false;
                    plan.Keys.bUsing = 1;
                }
                else if (t > AiErrandK.PressSeconds) Again(now);
                else plan.Keys.bUsing = Listed(entry) ? (byte)1 : (byte)0;
                return;

            case ErrandPhase.Menu:
                plan.Keys = default;
                plan.Crouched = null;
                plan.Yaw = null;
                if (!Pc.IsInState(NameErrandMenu))
                {
                    EnterErrand(ErrandPhase.Use, now);
                    return;
                }

                if (t > AiErrandK.MenuSeconds)
                {
                    Again(now);
                    return;
                }

                plan.Keys.bUsing = 1;
                if (ReferenceEquals(Pc.IManager?.GetCurrentInteraction(), entry))
                {
                    plan.Keys.bUsing = 0;
                    EnterErrand(ErrandPhase.Use, now);
                    return;
                }

                _errandDownHeld = !_errandDownHeld;
                plan.Keys.BT_Down = _errandDownHeld ? (byte)1 : (byte)0;
                return;

            case ErrandPhase.Use:
                // The hack, the button and the take states own the pawn: a move would cut them short.
                plan.Keys = default;
                plan.Crouched = null;
                plan.Yaw = null;
                if (t < AiErrandK.UseSeconds && !Pc.GetStateName().ToString().StartsWith("s_PlayerWalking", StringComparison.Ordinal)) return;
                if (t < 0.2f) return;
                EnterErrand(ErrandPhase.Result, now);
                return;

            default:
                plan.Keys = default;
                plan.Crouched = null;
                if (Succeeded(entry)) EndErrand(true, now);
                else if (t > AiErrandK.ResultSeconds) Again(now);
                return;
        }
    }

    private static readonly Name NameErrandMenu = new("s_MenuInteraction");

    /// <summary>The entry is in the player's Use menu list and takes a use from here.</summary>
    private bool Listed(SInteractObject entry) =>
        Pc.IManager is { } manager && Array.IndexOf(manager.Interactions, entry) >= 0 && entry.CanUse(Pc);

    private bool Succeeded(SInteractObject entry) => Errand switch
    {
        AiErrand.Ammo => Rounds() > _errandBefore,
        AiErrand.Health => Pawn.Health > _errandBefore,
        AiErrand.LiftMine => entry.bDeleteMe || entry.Owner is null or { bDeleteMe: true },
        _ => !entry.bUsable || _errandSwitch is { } button && !WorthPressing(button),
    };

    private void Again(float now)
    {
        if (++_errandTries >= AiErrandK.Tries) EndErrand(false, now, failed: true);
        else EnterErrand(ErrandPhase.Face, now);
    }

    private void EnterErrand(ErrandPhase phase, float now)
    {
        // Counted once the bot stands at the thing: a walk called off by a fight is no errand.
        if (phase == ErrandPhase.Face && _errandPhase == ErrandPhase.Walk)
        {
            ErrandsBegun[(int)Errand]++;
            if (Errand == AiErrand.Device) _errandDevices++;
        }

        _errandPhase = phase;
        _errandPhaseAt = now;
    }

    private void EndErrand(bool done, float now, bool failed = false)
    {
        Bot.Events.Add(now, $"errand {Errand} {(done ? "done" : failed ? "failed" : "dropped")} at {_errandEntry?.Owner ?? _errandEntry} ({_errandPhase})");
        if (failed && _errandEntry is { } entry) _errandFailed[entry] = now + AiErrandK.FailedSeconds;
        if (done)
        {
            ErrandsDone[(int)Errand]++;
            if (_errandSwitch is { } button) World.Devices.Used(button, Spy ? 0 : 1, now);
            OnErrandDone(Errand, now);
        }

        DropErrand();
        Follower.Clear();
        _errandNeedAt = now + AiErrandK.NeedSeconds;
    }

    private protected virtual void OnErrandDone(AiErrand errand, float now)
    {
    }
}
