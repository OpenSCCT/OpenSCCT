using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Bots;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.TestBots;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>
/// Bots ride the lifts of the real maps: every other way off the landing is shut, the bot is told to walk to a floor
/// beyond the other landing, and has to get there. Skipped without converted maps (SVM_CONTENT).
/// </summary>
[Collection(AiMatchCollection.Name)]
public sealed class LiftRideTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("CLU04", true)]
    [InlineData("CLU04", false)]
    [InlineData("DTK09", false)]
    [InlineData("KrauE", true)]
    [InlineData("KrauE", false)]
    [InlineData("PanaD", true)]
    [InlineData("PanaD", false)]
    [InlineData("WAR10", true)]
    [InlineData("WAR10", false)]
    [InlineData("BNK11", false, "coffre_3")]
    [InlineData("FactP", true)]
    [InlineData("FactP", false)]
    [InlineData("GAR01", true)]
    [InlineData("GAR01", false)]
    [InlineData("MIS02", true)]
    [InlineData("MIS02", false)]
    // The mercs' lifts of Bank and Orphanage stand behind doors that an event of the round opens.
    [InlineData("ORP06", false, "portes_etage01,portes_etage02")]
    [InlineData("ShadD", true)]
    [InlineData("ShadD", false)]
    [InlineData("ShadP", false)]
    [InlineData("SkysD", false)]
    public void ABotRidesEveryLift(string map, bool spy, string events = "")
    {
        var stops = new List<AiRouteStop>();
        using RouteScene scene = RouteScene.Start(map, spy, stops);
        AiWorld world = scene.World;
        Assert.NotEmpty(world.Lifts(spy));
        scene.Send(events.Split(',', StringSplitOptions.RemoveEmptyEntries));
        var rideList = new List<NavLiftRide>();
        foreach (NavLift lift in world.Lifts(spy))
        {
            // There, back with the cabin waiting, and there again with the cabin away.
            NavLiftRide[] rides = world.LiftLinks(spy).Select(l => world.RideOf(spy, l)!).Where(r => ReferenceEquals(r.Lift, lift)).ToArray();
            NavLiftRide there = rides[0], back = rides.First(r => r.From == there.To && r.To == there.From);
            rideList.AddRange([there, back, back]);
        }

        foreach (NavLiftRide ride in rideList) stops.Add(new AiRouteStop($"stop{stops.Count}", scene.Goal(ride, spy), null));
        var lines = new List<string>();
        bool all = true;
        for (int i = 0; i < rideList.Count && all; i++)
        {
            all = scene.Ride(rideList[i], spy, i, out string text);
            lines.Add($"{map} {(spy ? "spy" : "merc")} {rideList[i].Lift.Cabin.StaticMesh} {rideList[i].From}>{rideList[i].To}: {text}");
        }

        output.WriteLine(string.Join('\n', lines));
        Assert.True(all, string.Join('\n', lines));
    }

    [Theory]
    [InlineData("CLU04", true)]
    [InlineData("DTK09", false)]
    [InlineData("ShadD", false)]
    public void TwoMatesShareARide(string map, bool spy)
    {
        var stops = new List<AiRouteStop>();
        using RouteScene scene = RouteScene.Start(map, spy, stops, mate: true);
        NavLiftRide ride = scene.World.RideOf(spy, scene.World.LiftLinks(spy).Min())!;
        stops.Add(new AiRouteStop("stop", scene.Goal(ride, spy), null));
        Assert.True(scene.RideTogether(ride, spy, out string text), text);
        output.WriteLine(text);
    }

    [Fact]
    public void ALiftBehindADoorNobodyOpensIsLeftAloneUntilTheDoorMoves()
    {
        var stops = new List<AiRouteStop>();
        using RouteScene scene = RouteScene.Start("ORP06", false, stops);
        NavLiftRide ride = scene.World.RideOf(false, scene.World.LiftLinks(false).Min())!;
        stops.Add(new AiRouteStop("stop", scene.Goal(ride, false), null));
        Assert.False(scene.Ride(ride, false, 0, out _));
        scene.Wait(AiK.BadLinkSeconds + 5f);
        Assert.Contains(ride.Link, scene.World.BadLinks(false));
        scene.Send(["portes_etage01", "portes_etage02"]);
        Assert.DoesNotContain(ride.Link, scene.World.BadLinks(false));
    }

    private sealed class RouteScene(AiBotMatch match, AiController bot, List<string> reports) : IDisposable
    {
        public AiWorld World => match.Bots.World!;

        public static RouteScene Start(string map, bool spy, List<AiRouteStop> stops, bool mate = false)
        {
            Assert.SkipUnless(BotScene.Has(map), $"The map {map} is not in this checkout (SVM_CONTENT names converted maps).");
            var reports = new List<string>();
            AiDifficulty skill = AiDifficulty.For(AiSkill.Hard);
            var match = new AiBotMatch(new AiBotMatchSettings
            {
                Map = map, Seed = 9, Classes = NetClasses.Create(), Maps = BotScene.Maps, Nav = BotScene.Nav,
                Bots = [new ServerBotSpec("Rider", spy ? 0 : 1, skill) { Route = new AiRoute(stops, reports.Add) },
                    new ServerBotSpec("Other", spy == mate ? 0 : 1, skill) { Route = mate ? new AiRoute(stops, _ => { }) : null }],
            });
            match.Bots.LoginAll();
            foreach (AiController b in match.Bots.Bots) b.Held = true;
            while (match.Frame < 40 * Sim.Hz && !match.Bots.Bots.All(BotScene.Walking)) match.Step();
            return new RouteScene(match, match.Bots.Bots[0], reports);
        }

        public void Wait(float seconds)
        {
            for (int k = 0; k < seconds * Sim.Hz; k++) match.Step();
        }

        /// <summary>Both bots start by the landing and want to the other floor. True when they stood in the cabin at once and both got there.</summary>
        public bool RideTogether(NavLiftRide ride, bool spy, out string text)
        {
            NavGraph graph = World.NavFor(spy);
            NavLink link = graph.Links[ride.Link];
            int to = Beyond(graph, link.To, ride.Lift);
            ShutOtherWays(graph, link.From, to, spy);
            AiController[] pair = match.Bots.Bots.Take(2).ToArray();
            int[] from = [Beyond(graph, link.From, ride.Lift), link.From];
            for (int i = 0; i < 2; i++)
            {
                SBasePawn pawn = pair[i].Controller.SBPawn!;
                pawn.SetLocation(graph.Node(from[i]).Floor + new FVector(0f, 0f, pawn.CollisionHeight + 2f));
                pawn.Velocity = default;
            }

            foreach (AiController b in pair) b.Held = false;
            bool together = false;
            float start = World.Now;
            // One of them stands on the goal, so the other gets no nearer than its side.
            FVector goal = graph.Node(to).Floor;
            bool There(AiController b) => b.Pawn is { } p && (p.Location - goal).Size() < 220f && b.Brain!.Lifts.Rides == 1;
            while (World.Now - start < 60f && !pair.All(There))
            {
                match.Step();
                together |= pair.All(b => ReferenceEquals(b.Pawn?.Base, ride.Lift.Cabin));
            }

            text = $"{World.Now - start:F1} s, together {together}, " + string.Join(" ; ", pair.Select(b =>
                $"{(b.Brain as RouteAi)?.Reached} at {b.Pawn?.Location} {b.Brain?.Lifts.Status} {string.Join(", ", b.Events.Since(0).TakeLast(3))}"));
            return together && pair.All(There);
        }

        /// <summary>The map's own events that open the movers of these tags.</summary>
        public void Send(string[] tags)
        {
            var movers = new List<Mover>();
            foreach (Mover mover in World.Level.AllActors<Mover>()) movers.Add(mover);
            foreach (Mover mover in movers)
                if (tags.Contains(mover.Tag.ToString())) mover.eventTrigger(mover, null);
            for (int k = 0; k < 6 * Sim.Hz && tags.Length > 0; k++) match.Step();
        }

        public FVector Goal(NavLiftRide ride, bool spy)
        {
            NavGraph graph = World.NavFor(spy);
            return graph.Node(Beyond(graph, graph.Links[ride.Link].To, ride.Lift)).Floor;
        }

        public bool Ride(NavLiftRide ride, bool spy, int index, out string text)
        {
            NavGraph graph = World.NavFor(spy);
            NavLink link = graph.Links[ride.Link];
            int from = Beyond(graph, link.From, ride.Lift), to = Beyond(graph, link.To, ride.Lift);
            bool walks = ShutOtherWays(graph, link.From, to, spy);
            SBasePawn pawn = bot.Controller.SBPawn!;
            pawn.SetLocation(graph.Node(from).Floor + new FVector(0f, 0f, pawn.CollisionHeight + 2f));
            pawn.Velocity = default;
            int before = bot.Brain?.Lifts.Rides ?? 0;
            float start = World.Now;
            bot.Held = false;
            string trail = string.Empty, last = string.Empty;
            while (World.Now - start < 55f)
            {
                match.Step();
                string status = bot.Brain?.Lifts.Status ?? "-";
                if (status != last) trail += $" {World.Now - start:F1} {last = status}";
                if (bot.Brain is RouteAi walker && walker.Reached > index || reports.Exists(r => r.StartsWith("stuck", StringComparison.Ordinal))) break;
            }

            bool there = (pawn.Location - graph.Node(to).Floor).Size() < 150f && (walks || bot.Brain!.Lifts.Rides > before);
            text = $"{(!there ? "FAILED" : walks ? "walked" : "rode")} in {World.Now - start:F1} s, expected {NavLifts.Seconds(ride.Lift, ride.From, ride.To):F1},{trail}" +
                (there ? string.Empty : $" | at {pawn.Location} of {graph.Node(to).Floor} {string.Join(" ; ", reports.TakeLast(2))} ; {string.Join(" ; ", bot.Events.Since(0).TakeLast(4))}");
            bot.Held = true;
            return there;
        }

        /// <summary>A floor a few steps from the landing.</summary>
        private static int Beyond(NavGraph graph, int landing, NavLift lift)
        {
            float[] costs = graph.CostsFrom(landing, 260f);
            var back = new List<NavStep>();
            int best = landing;
            for (int n = 0; n < costs.Length; n++)
                if (float.IsFinite(costs[n]) && graph.Node(n).Standing && !lift.InShaft(graph.Node(n).Floor) && costs[n] > costs[best] && MathF.Abs(graph.Node(n).Floor.Z - graph.Node(landing).Floor.Z) < 30f &&
                    graph.FindPath(n, landing, back, maxCost: 300f)) best = n;
            return best;
        }

        /// <summary>Shuts the edges out of the place round the landing. True when the goal lies in it: a short drop leads there too.</summary>
        private bool ShutOtherWays(NavGraph graph, int landing, int goal, bool spy)
        {
            var links = new HashSet<int>(World.LiftLinks(spy));
            float[] costs = graph.CostsFrom(landing, 900f, links);
            var edges = new List<int>();
            for (int n = 0; n < costs.Length; n++)
            {
                if (!float.IsFinite(costs[n])) continue;
                int e = graph.FirstEdge(n);
                foreach ((int next, NavEdgeKind kind, float _, int link) in graph.EdgesOf(n))
                {
                    if (kind != NavEdgeKind.Lift && !float.IsFinite(costs[next])) edges.Add(e);
                    e++;
                }
            }

            World.MarkBadEdges(spy, edges);
            return float.IsFinite(costs[goal]);
        }

        public void Dispose() => match.Dispose();
    }
}
