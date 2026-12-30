using System.Collections.Generic;
using System.Linq;
using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>Two spy bots do the whole co-op climb at a real ledge of a retail map: boost, hang, climb over, pull up.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class CoopLedgeTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("WAR10")]
    [InlineData("FAC05")]
    [InlineData("AQU03")]
    [InlineData("BNK11")]
    [InlineData("MUS08")]
    public void TwoBotsGetUpACoopLedgeTogether(string map, ulong seed = 12)
    {
        using BotScene scene = BotScene.Start(2, 1, AiDifficulty.For(AiSkill.Hard), seed, map);
        AiController booster = scene.Spies[0], climber = scene.Spies[1];
        NavGraph graph = scene.World.NavFor(spy: true);
        var driver = MovementNatives.Driver(booster.Pawn!)!;
        int ledges = 0, tried = 0;
        var report = new System.Text.StringBuilder();
        for (int i = 0; i < driver.GEs.Count; i++)
        {
            GERecord ge = driver.GEs[i];
            if (ge.Kind != GEKind.LG || System.MathF.Abs((ge.P1 - ge.P0).Z) >= 15f || (ge.P1 - ge.P0).Size() < 120f) continue;
            FVector ledge = (ge.P0 + ge.P1) * 0.5f, under = ledge - new FVector(0f, 0f, 510f);
            int node = graph.NearestNode(under + new FVector(0f, 0f, 10f), 24f);
            if (node < 0 || !graph.Node(node).Standing || NavFollower.Horizontal(graph.Node(node).Floor - under) > 130f) continue;
            FVector floor = graph.Node(node).Floor;
            var near = new List<int>();
            graph.NodesNear(floor, 320f, near);
            int other = near.Where(n => graph.Node(n).Standing && NavFollower.Horizontal(graph.Node(n).Floor - floor) > 170f &&
                System.MathF.Abs(graph.Node(n).Floor.Z - floor.Z) < 10f).DefaultIfEmpty(-1).First();
            if (other < 0 || !scene.Put(climber, graph.Node(other).Floor, 0) || !scene.Put(booster, floor, 0)) continue;
            scene.Step(0.3f);
            if (!booster.Pawn!.CheckIfCanStartSHL(out _, out _)) continue;
            ledges++;
            if (tried >= 8) continue;
            tried++;
            scene.Release(booster, climber);
            if (!booster.TeamPlay.TryOrder(climber.Pawn!, AiOrder.Boost, ledge, scene.Now)) { Hold(); continue; }
            var story = new List<string>();
            string last = "";
            float top = ledge.Z;
            bool Up(AiController b) => b.Pawn is { Physics: EPhysics.PHYS_Walking } p && p.Location.Z > top;
            bool both = scene.Until(() =>
            {
                string s = $"{booster.TeamPlay.Goal} {booster.Controller.GetStateName()} | {climber.TeamPlay.Goal} {climber.Controller.GetStateName()}";
                if (s != last) story.Add($"{scene.Now:F1} {s}");
                last = s;
                return Up(booster) && Up(climber);
            }, 60f);
            output.WriteLine($"{map} ledge {ledge}: {both}");
            report.AppendLine($"ledge {ledge}: {both}").AppendLine(string.Join("\n", story));
            AiTestKit.SaveReport("coop-" + map, report.ToString());
            // Up by themselves (a pipe, another ledge) is no proof: the next ledge.
            if (both && story.Exists(s => s.Contains("OfferHoist s_Hoist_P_WaitForHoist")) && story.Exists(s => s.Contains("ClimbHoist s_Hoist_S_Jump"))) return;
            Hold();
        }

        Assert.SkipWhen(ledges == 0, "no co-op ledge found on this map");
        Assert.Fail($"{ledges} ledges, {tried} tried, none climbed by both");

        void Hold()
        {
            booster.TeamPlay.CancelOrder(scene.Now);
            booster.Held = climber.Held = true;
            scene.Step(3f);
        }
    }

    /// <summary>One spy asks for a boost at a ledge it knows, the other hears it, comes and boosts it. With no person there nothing is written.</summary>
    [Theory]
    [InlineData("WAR10")]
    [InlineData("FAC05")]
    [InlineData("AQU03")]
    [InlineData("MUS08")]
    public void ABotThatAsksForABoostGetsOneFromTheOther(string map)
    {
        using BotScene scene = BotScene.Start(2, 1, AiDifficulty.For(AiSkill.Expert), 12, map);
        AiController climber = scene.Spies[0], mate = scene.Spies[1];
        NavGraph graph = scene.World.SpyNav;
        int written = 0, asked = 0, tried = 0, up = 0;
        scene.World.Said += (_, _) => written++;
        var report = new System.Text.StringBuilder();
        var places = scene.World.BoostPlaces(climber.Pawn!);
        for (int i = 0; i < places.Count && tried < 6 && up < 2; i += System.Math.Max(1, places.Count / 12))
        {
            AiWorld.BoostPlace place = places[i];
            FVector floor = graph.Node(place.Floor).Floor;
            var near = new List<int>();
            graph.NodesNear(floor, 600f, near);
            int[] spots = [.. near.Where(n => graph.Node(n).Standing && NavFollower.Horizontal(graph.Node(n).Floor - floor) > 250f &&
                System.MathF.Abs(graph.Node(n).Floor.Z - floor.Z) < 10f)];
            if (spots.Length < 2 || !scene.Put(climber, graph.Node(spots[0]).Floor, 0) || !scene.Put(mate, graph.Node(spots[^1]).Floor, 0)) continue;
            scene.Step(0.3f);
            tried++;
            scene.Release(climber, mate);
            climber.TeamPlay.BeginAsk(place, null, scene.Now);
            asked += scene.Until(() => climber.TeamPlay.BoostWantedAt is not null || climber.TeamPlay.Goal != TeamGoal.AskBoost, 12f) &&
                climber.TeamPlay.BoostWantedAt is not null ? 1 : 0;
            string last = "";
            bool boosted = scene.Until(() =>
            {
                string s = $"  {climber.TeamPlay.Goal} {climber.Controller.GetStateName()} | {mate.TeamPlay.Goal} {mate.Controller.GetStateName()}";
                if (s != last) report.AppendLine($"  {scene.Now:F1}{s} {climber.Pawn?.Location} {mate.Pawn?.Location}");
                last = s;
                return climber.Controller.IsInState(MovementStateNames.s_ShortLadder_S_Jump);
            }, 25f);
            up += boosted ? 1 : 0;
            report.AppendLine($"{places.Count} {place.Ledge}: asked {asked}, boosted {boosted}, {climber.TeamPlay.Status} | {mate.TeamPlay.Status}");
            climber.Held = mate.Held = true;
            scene.Step(3f);
            climber.TeamPlay.Reset();
            mate.TeamPlay.Reset();
        }

        output.WriteLine(report.ToString());
        AiTestKit.SaveReport("ask-boost-" + map, report.ToString());
        Assert.Equal(0, written);
        Assert.SkipWhen(tried == 0, "no such ledge with room round it");
        Assert.True(up > 0, report.ToString());
    }
}
