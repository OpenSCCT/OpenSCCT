using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Bots;
using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using OpenScct.Server;
using K = OpenScct.Game.GameFlow.K;

namespace OpenScct.Game.Tests.AI;

/// <summary>
/// Which objectives of a map the bots' graphs reach from the spawns. A spy must get to a floor from which the game lets
/// him use the objective. A merc must do so for a bomb site (he disarms it by hand). Of the others he must get within
/// <see cref="GuardReach"/> with an open line. An objective that no mission of the map lists is not in play in any mode.
/// </summary>
internal static class ObjectiveReach
{
    public const float GuardReach = 500f;

    private const float OwnDepth = 48f;

    public const string NoMission = "none";

    public sealed record Row(string Map, bool Spy, string Mode, SObjectiveTrigger Objective, bool Reached)
    {
        public override string ToString() => string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{Map} {(Spy ? "spy" : "merc")} {Mode} {Objective.GetType().Name} ({Objective.Location.X:0},{Objective.Location.Y:0},{Objective.Location.Z:0})");
    }

    public sealed record Side(NavGraph Graph, float[] Costs, int Starts, int LostStarts, SensorDoors Doors);

    /// <summary>The rows of <paramref name="map"/> for both sides, every mode an objective is in (<see cref="NoMission"/> for none).</summary>
    public static List<Row> Of(MapCatalog maps, AiNavCache nav, string map)
    {
        var world = new World(0, ENetMode.NM_DedicatedServer);
        if (!maps.TryLoad(world, map, false, out MapInfo? info, out string? error) || info?.Physics is null)
            throw new InvalidOperationException($"{map} did not load: {error}");
        var modes = Modes(world.Level);
        var rows = new List<Row>();
        foreach (bool spy in new[] { true, false })
        {
            if (From(world.Level, info, nav, spy) is not { } side) continue;
            foreach (SObjectiveTrigger objective in world.Level.AllActors<SObjectiveTrigger>())
            {
                if (objective is SFlagDropZone) continue;
                bool reached = Spots(side.Graph, info.Physics.Collision, objective, spy).Any(n => float.IsFinite(side.Costs[n]));
                foreach (string mode in modes.TryGetValue(objective, out SortedSet<string>? set) ? set : [NoMission])
                    rows.Add(new Row(map, spy, mode, objective, reached));
            }
        }

        return rows;
    }

    /// <summary>The side's graph as a match has it, and the lowest cost to each node from its spawns. Null without spawns.</summary>
    public static Side? From(Level level, MapInfo info, AiNavCache nav, bool spy)
    {
        byte mask = level.Info.GEActivationMask;
        CollisionWorld collision = info.Physics!.Collision;
        var ges = new List<GERecord>();
        for (int i = 0; i < info.Physics.GEs.Count; i++) ges.Add(info.Physics.GEs[i]);
        NavGraph graph = NavOpenings.Add(nav.Get(info, spy, mask), level, collision, ges, mask, spy, []);
        var rides = new List<NavLiftRide>();
        graph = NavLifts.Add(graph, level, collision, spy, rides);
        graph = NavCrawls.Add(graph, level, collision, spy, []);
        var shafts = new HashSet<int>(NavLifts.ShaftEdges(graph, rides.Select(r => r.Lift).Distinct().ToList()));
        var doors = new SensorDoors(graph, level, new DoorEvents(level), collision, spy, m => rides.Exists(r => ReferenceEquals(r.Lift.Cabin, m)));
        doors.Refresh(0f);
        // A way through a door that never opens to the side is no way (SVM_REACH_DOORS=0 counts it for a comparison).
        if (Environment.GetEnvironmentVariable("SVM_REACH_DOORS") != "0") shafts.UnionWith(doors.ShutEdges);
        var costs = new float[graph.NodeCount];
        Array.Fill(costs, float.PositiveInfinity);
        int starts = 0, lost = 0;
        foreach (PlayerStart start in level.AllActors<PlayerStart>())
        {
            if (start.bMercDeathMatchStart || start.TeamNumber != (spy ? 0 : 1)) continue;
            starts++;
            FVector at = start.Location;
            if (collision.LineCheck(out FCheckResult floor, null, at - new FVector(0f, 0f, K.FloorProbeLength), at, K.FloorProbeExtent,
                ETraceFlags.TRACE_ProjTargets)) at.Z = floor.Location.Z + K.SpawnHeightAboveHit;
            int node = graph.NearestNode(at, AiK.StandingHeight, 400f);
            if (node < 0)
            {
                lost++;
                continue;
            }

            if (costs[node] == 0f) continue;
            float[] more = graph.CostsFrom(node, badEdges: shafts);
            for (int n = 0; n < costs.Length; n++) costs[n] = MathF.Min(costs[n], more[n]);
        }

        return starts == 0 ? null : new Side(graph, costs, starts, lost, doors);
    }

    /// <summary>The nodes from which the side can do what it does at the objective.</summary>
    public static IEnumerable<int> Spots(NavGraph graph, CollisionWorld collision, SObjectiveTrigger objective, bool spy)
    {
        SInteractObject? entry = objective switch
        {
            SDisk disk => disk.PickupInteraction,
            SFlag flag => flag.PickupInteraction,
            _ => objective.InteractionObj,
        };
        FVector at = entry?.Location ?? objective.Location;
        bool use = spy || objective is SBombTargetObjectiveTrigger;
        float reach = use ? MathF.Max(entry?.CollisionRadius ?? 0f, 65f) + AiK.PawnRadius : GuardReach;
        float height = entry?.CollisionHeight ?? 0f;
        if (spy && objective is SComputerObjectiveTrigger terminal)
        {
            terminal.GetUseSpot(new SPawnAttaque(), out at, out _);
            at.Z = objective.Location.Z;
            reach = 100f;
        }

        var near = new List<int>();
        var seen = new HashSet<int>();
        foreach (float down in new[] { 0f, 150f })
        {
            graph.NodesNear(at - new FVector(0f, 0f, down), reach, near);
            foreach (int node in near)
            {
                if (!seen.Add(node)) continue;
                NavNode n = graph.Node(node);
                float half = n.Standing ? AiK.StandingHeight : graph.Profile.CrouchHeight;
                FVector body = n.Floor + new FVector(0f, 0f, half);
                if (use && objective is not SComputerObjectiveTrigger && MathF.Abs(body.Z - at.Z) > height + half) continue;
                // The stand of a flag, the case of a bomb site and the desk of a terminal hide their own middle.
                if (!collision.LineCheck(out FCheckResult hit, null, at, body, default, ETraceFlags.TRACE_World) ||
                    (hit.Location - at).Size() < OwnDepth || objective is SComputerObjectiveTrigger && spy) yield return node;
            }
        }
    }

    private static Dictionary<SObjectiveTrigger, SortedSet<string>> Modes(Level level)
    {
        var modes = new Dictionary<SObjectiveTrigger, SortedSet<string>>();
        foreach (SMission mission in level.AllActors<SMission>()) Collect(mission, mission.GameMode.ToString()[3..], 0);
        return modes;

        void Collect(SObjective? objective, string mode, int depth)
        {
            if (objective is null || depth > 8) return;
            if (objective is SMission mission)
                foreach (SObjective? child in mission.Objectives) Collect(child, mode, depth + 1);
            foreach (SObjectiveTrigger? trigger in objective.Triggers)
            {
                if (trigger is null) continue;
                if (!modes.TryGetValue(trigger, out SortedSet<string>? set)) modes[trigger] = set = new SortedSet<string>(StringComparer.Ordinal);
                set.Add(mode);
            }
        }
    }
}
