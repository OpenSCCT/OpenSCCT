using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

/// <summary>
/// The original PS2 objectives as the bots see them (docs/PS2-OBJECTIVES.md, "Bots"): the modems on the walls, where one
/// can be put, and what everybody knows of a stolen vial.
/// </summary>
public sealed partial class AiWorld
{
    private readonly List<Ps2Modem> _modems = new();

    private void WatchPs2()
    {
        _modems.Clear();
        bool ps2 = false;
        foreach (SObjectiveTrigger t in _triggers) ps2 |= t.bPS2Objective && !t.bDeleteMe;
        if (!ps2) return;
        foreach (Ps2Modem modem in Level.DynamicActors<Ps2Modem>())
            if (!modem.bDeleteMe) _modems.Add(modem);
        WatchVials();
    }

    /// <summary>The modem on the wall for <paramref name="target"/>, or null.</summary>
    internal Ps2Modem? ModemOn(SBombTargetObjectiveTrigger target)
    {
        foreach (Ps2Modem modem in _modems)
            if (!modem.bDeleteMe && ReferenceEquals(modem.Target, target)) return modem;
        return null;
    }

    /// <summary>What a merc shoots or removes: the modem of a PS2 target, else the bomb site itself.</summary>
    internal SGamePlayObject ChargeOn(SBombTargetObjectiveTrigger bomb) => bomb.bPS2Objective && ModemOn(bomb) is { } modem ? modem : bomb;

    // ---- places for a modem --------------------------------------------------------------------------------------

    /// <summary>Stand on <paramref name="Floor"/>, look at <paramref name="Wall"/>, and the modem goes on there.</summary>
    internal readonly record struct ModemPlace(int Node, FVector Floor, FVector Wall);

    private sealed class ModemSite
    {
        public readonly List<ModemPlace> Places = new();
        public readonly List<int> Nodes = new();
        public int Next;
        public bool Done;
        public float DoneAt;
    }

    private const int ModemPlacesMost = 12, ModemNodesATick = 6;
    private const float ModemPlacesApart = 90f, ModemWallMost = 88f, ModemAgainSeconds = 45f;
    private static readonly int[] ModemPitches = [0, -5500, 5000];

    private readonly Dictionary<SBombTargetObjectiveTrigger, ModemSite> _modemSites = new(ReferenceEqualityComparer.Instance);
    private readonly List<int> _modemNear = new();

    /// <summary>
    /// The places from which a standing spy can put a modem on a wall for <paramref name="target"/>, by the game's own
    /// placement checks. Map knowledge, looked for once, a few floors a tick. Null while that goes on.
    /// </summary>
    internal IReadOnlyList<ModemPlace>? ModemPlaces(SBombTargetObjectiveTrigger target, SBasePawn spy, float[] costs)
    {
        if (!_modemSites.TryGetValue(target, out ModemSite? site)) _modemSites[target] = site = new ModemSite();
        if (site.Done && (site.Places.Count > 0 || Now - site.DoneAt < ModemAgainSeconds)) return site.Places;
        if (site.Done || site.Nodes.Count == 0) BeginModemSite(site, target, costs);
        for (int looked = 0; looked < ModemNodesATick && site.Next < site.Nodes.Count && site.Places.Count < ModemPlacesMost && !BudgetSpent;)
        {
            int node = site.Nodes[site.Next++];
            FVector floor = SpyNav.Node(node).Floor;
            bool near = false;
            foreach (ModemPlace other in site.Places) near |= (other.Floor - floor).SizeSquared() < ModemPlacesApart * ModemPlacesApart;
            if (near) continue;
            looked++;
            if (ModemWall(target, spy, floor, out FVector wall)) site.Places.Add(new ModemPlace(node, floor, wall));
        }

        if (site.Next < site.Nodes.Count && site.Places.Count < ModemPlacesMost) return null;
        site.Done = true;
        site.DoneAt = Now;
        return site.Places;
    }

    private void BeginModemSite(ModemSite site, SBombTargetObjectiveTrigger target, float[] costs)
    {
        site.Done = false;
        site.Next = 0;
        site.Nodes.Clear();
        float reach = target.Ps2TargetRadius + Ps2ModemRules.Reach;
        float eye = AiK.StandingHeight + (AiK.EyeHeightStanding * .5f);
        // The node lookup takes in 120 uu of height each way.
        for (float z = target.Location.Z - target.Ps2TargetHeight - eye; z < target.Location.Z + target.Ps2TargetHeight + Ps2ModemRules.Reach - eye + 120f; z += 200f)
        {
            SpyNav.NodesNear(new FVector(target.Location.X, target.Location.Y, z), reach, _modemNear);
            foreach (int node in _modemNear)
                if (SpyNav.Node(node).Standing && float.IsFinite(costs[node]) && !site.Nodes.Contains(node)) site.Nodes.Add(node);
        }

        FVector center = target.Ps2Computer?.Location ?? target.Location;
        site.Nodes.Sort((a, b) => Far(a).CompareTo(Far(b)) is var c && c != 0 ? c : a.CompareTo(b));
        float Far(int node) => (SpyNav.Node(node).Floor - center).SizeSquared();
    }

    /// <summary>The nearest wall round a spy who stands on <paramref name="floor"/> that takes a modem for the target.</summary>
    private bool ModemWall(SBombTargetObjectiveTrigger target, SBasePawn spy, FVector floor, out FVector wall)
    {
        wall = default;
        FVector at = floor + new FVector(0f, 0f, AiK.StandingHeight + 2f);
        foreach (int pitch in ModemPitches)
        {
            float nearest = ModemWallMost;
            ChargeWork(16 * AiK.TraceWork);
            for (int i = 0; i < 16; i++)
            {
                var view = new FRotator(pitch, i * 4096, 0);
                if (!Ps2ModemRules.Surface(spy, at, AiK.EyeHeightStanding, view, out FCheckResult hit) || !target.Ps2Contains(hit.Location)) continue;
                float away = (hit.Location - Ps2ModemRules.TraceStart(at, AiK.EyeHeightStanding, view)).Size();
                if (away >= nearest || !Ps2ModemRules.ConsoleVisible(spy, target, hit.Location)) continue;
                nearest = away;
                wall = hit.Location;
            }

            if (nearest < ModemWallMost) return true;
        }

        return false;
    }

    // ---- a stolen vial -------------------------------------------------------------------------------------------

    /// <summary>
    /// A vial off its place, by what the messages and the HUD tell both sides: it was taken from <see cref="From"/> at
    /// <see cref="TakenAt"/>, or it lies there. Where its carrier is now is nobody's to know.
    /// </summary>
    internal sealed class VialRun(SFlag flag)
    {
        public SFlag Flag { get; } = flag;
        public FVector From;
        public float TakenAt;
        public bool Carried;
        public bool Lies;

        /// <summary>The merc who stays at the drop zone while the others go for the carrier.</summary>
        public SBasePawn? Holder;
    }

    private readonly List<VialRun> _vials = new();
    private readonly Dictionary<SFlagDropZone, float[]> _zoneWays = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<SFlagDropZone, NavGraph.CostSweep> _zoneSweeps = new(ReferenceEqualityComparer.Instance);

    internal IReadOnlyList<VialRun> Vials => _vials;

    private void WatchVials()
    {
        foreach (SObjectiveTrigger t in _triggers)
        {
            if (t is not SFlag { bPS2Objective: true } flag) continue;
            VialRun? run = _vials.Find(v => ReferenceEquals(v.Flag, flag));
            if (run is null) _vials.Add(run = new VialRun(flag) { From = flag.InitialLocation });
            bool carried = !flag.bDeleteMe && flag.FlagCarrier is SBasePawn { SPawnType: PawnType.SPAWNOFFENSE } && flag.Objective is not { ObjectiveTaken: true };
            if (carried && !run.Carried)
            {
                run.TakenAt = Now;
                run.Holder = null;
            }

            run.Carried = carried;
            run.Lies = !carried && VialLies(flag);
            // At rest the HUD shows it to everybody.
            if (!carried && flag.FlagCarrier is null && flag.Physics != EPhysics.PHYS_Falling) run.From = flag.Location;
        }

        _vials.RemoveAll(v => v.Flag.bDeleteMe);
    }

    /// <summary>Dropped off its place. A merc's touch sends it home and a spy's takes it up.</summary>
    internal static bool VialLies(SFlag flag) => !flag.bDeleteMe && flag.bActive && !flag.bHidden && !flag.bPickable && flag.FlagCarrier is null &&
        flag.Objective is not { ObjectiveTaken: true } && NavFollower.Horizontal(flag.Location - flag.InitialLocation) > 1f;

    /// <summary>A PS2 drop zone that a spy with a vial makes for. It has no lid and no Use entry, so it is never "active".</summary>
    internal static bool AwaitsVial(AiWorld world, SFlagDropZone zone)
    {
        foreach (VialRun run in world._vials)
            if (run.Carried && Array.IndexOf(run.Flag.DropZone, zone) >= 0) return true;
        return false;
    }

    /// <summary>The floor of <paramref name="graph"/> in or beside a drop volume, or -1.</summary>
    internal static int ZoneNode(NavGraph graph, SFlagDropZone zone)
    {
        int node = graph.NearestNode(zone.Location - new FVector(0f, 0f, zone.CollisionHeight), 0f, 120f);
        if (node < 0) node = graph.NearestNode(zone.Location, 0f, 300f);
        return node;
    }

    /// <summary>The merc bots' walks from every floor to a drop zone. Map knowledge, measured over some ticks. Null until then.</summary>
    internal float[]? WayToZone(SFlagDropZone zone)
    {
        if (!_zoneWays.TryGetValue(zone, out float[]? costs))
        {
            _zoneWays[zone] = costs = new float[MercNav.NodeCount];
            var begun = new NavGraph.CostSweep();
            Array.Fill(costs, float.PositiveInfinity);
            int from = ZoneNode(MercNav, zone);
            if (from >= 0)
            {
                MercNav.BeginCosts(begun, from, costs);
                _zoneSweeps[zone] = begun;
            }
        }

        if (!_zoneSweeps.TryGetValue(zone, out NavGraph.CostSweep? sweep)) return costs;
        bool done;
        do done = MercNav.StepCosts(sweep, costs, AiK.PlanChunkNodes);
        while (!done && !BudgetSpent);
        if (!done) return null;
        _zoneSweeps.Remove(zone);
        return costs;
    }
}
