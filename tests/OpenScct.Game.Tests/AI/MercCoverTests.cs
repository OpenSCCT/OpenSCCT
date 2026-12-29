using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>
/// A spy crouched against a crate: the bullet stops on the crate a hand's breadth from him. The merc has to walk to a
/// spot his bullets reach the spy from, instead of firing into the crate.
/// </summary>
[Collection(AiMatchCollection.Name)]
public sealed class MercCoverTests
{
    [Theory]
    [InlineData("BankP", new[] { 36, 53, 65, 97, 5, 22 })]
    [InlineData("FAC05", new[] { 0, 1, 2, 3, 4, 5, 6, 7 })]
    public void AMercMovesWhenCoverStopsHisBullets(string map, int[] picks)
    {
        var lines = new List<string>();
        int missed = 0, wasted = 0;
        foreach (int i in picks)
        {
            using BotScene s = BotScene.Start(map: map, difficulty: AiDifficulty.For(AiSkill.Expert), seed: 100);
            if (!BehindCover(s, i)) continue;
            SBasePawn spy = s.Spy.Pawn!, merc = s.Merc.Pawn!;
            FVector from = merc.Location;
            float start = s.Now;
            int health = spy.Health, blocked = 0;
            bool hit = false;
            s.Seen();
            s.Release(s.Merc);
            s.Until(() =>
            {
                // A lit spy: seen whenever a side of him shows.
                if (Shows(s, merc.Location, spy)) s.Seen();
                if (merc.Controller is PlayerController { bFire: not 0 } && CoverStops(s, merc.Location, spy)) blocked++;
                return hit = spy.Health < health;
            }, 12f);
            if (!hit) missed++;
            if (blocked > 1.6f * Sim.Hz) wasted++;
            lines.Add($"{map} {i}: {(hit ? "hit" : "NEVER HIT")} after {s.Now - start:F1} s, walked {(merc.Location - from).Size():F0}, " +
                      $"ticks firing into cover {blocked}, held {s.MercBrain.HeldShots}, bursts {s.MercBrain.Bursts}");
        }

        Assert.SkipWhen(lines.Count == 0, $"{map} has no cover to stage the scene behind.");
        AiTestKit.SaveReport("merc-cover-" + map, string.Join('\n', lines));
        Assert.True(missed == 0 && wasted == 0, string.Join('\n', lines));
    }

    private static FVector EyeAt(BotScene s, FVector at) => at + new FVector(0f, 0f, s.Merc.Pawn!.EyeHeight);

    /// <summary>True when a side of the spy sticks out of his cover: what the merc sees him by.</summary>
    private static bool Shows(BotScene s, FVector at, SBasePawn spy)
    {
        FVector across = new FRotator(0, spy.Rotation.Yaw + 16384, 0).Vector() * (spy.CollisionRadius * 0.7f);
        return s.World.LineOpen(EyeAt(s, at), spy.Location + across) || s.World.LineOpen(EyeAt(s, at), spy.Location - across);
    }

    /// <summary>True when the world stops the bullets to the spy's chest and to his head before they reach him. Cover that
    /// bullets break is not counted: shooting through it is right.</summary>
    private static bool CoverStops(BotScene s, FVector at, SBasePawn spy) =>
        Stops(s, at, spy, spy.Location) && Stops(s, at, spy, spy.Location + new FVector(0f, 0f, spy.CollisionHeight * 0.7f));

    private static bool Stops(BotScene s, FVector at, SBasePawn spy, FVector aim) =>
        s.World.Collision.LineCheck(out FCheckResult hit, s.Merc.Pawn, aim, EyeAt(s, at), default, OpenScct.Game.Combat.TraceHitZones.WorldFlags) &&
        hit.Actor is not SBasicGamePlayObject { bDamageable: true } &&
        NavFollower.Horizontal(hit.Location - spy.Location) > spy.CollisionRadius + 4f;

    /// <summary>The merc and the spy at places where the spy's side shows and cover close to him stops the bullets to his chest and head.</summary>
    private static bool BehindCover(BotScene s, int pick)
    {
        NavGraph graph = s.World.MercNav;
        SimRandom random = s.World.Level.World.CreateRandom(9000 + pick, 5);
        SBasePawn first = s.Merc.Pawn!;
        var costs = new float[graph.NodeCount];
        // Not behind a wall that only a map event opens.
        var shut = new HashSet<int>(s.World.BadEdges(spy: false));
        shut.UnionWith(s.World.BoardedEdges(spy: false));
        graph.CostsFrom(graph.NearestNode(first.Location, first.CollisionHeight), costs, badLinks: s.World.BadLinks(spy: false), badEdges: shut);
        var around = new List<int>();
        var chest = new FVector(0f, 0f, 52f);
        var eye = new FVector(0f, 0f, graph.Profile.StandingHeight + first.EyeHeight);
        for (int tries = 0; tries < 200000; tries++)
        {
            int a = random.Rand(graph.NodeCount);
            if (!float.IsFinite(costs[a]) || !graph.Node(a).Standing) continue;
            FVector spyFloor = graph.Node(a).Floor;
            around.Clear();
            graph.NodesNear(spyFloor, 500f, around);
            if (around.Count == 0) continue;
            int b = around[random.Rand(around.Count)];
            FVector mercFloor = graph.Node(b).Floor;
            if (!float.IsFinite(costs[b]) || !graph.Node(b).Standing || (mercFloor - spyFloor).Size() < 200f ||
                System.MathF.Abs(mercFloor.Z - spyFloor.Z) > 40f ||
                !s.World.Collision.LineCheck(out FCheckResult hit, first, spyFloor + chest, mercFloor + eye, default, OpenScct.Game.Combat.TraceHitZones.WorldFlags)) continue;
            float gap = NavFollower.Horizontal(hit.Location - spyFloor);
            if (gap is < 40f or > 58f || (hit.Location - spyFloor - chest).Size() > 58f) continue;
            int yaw = NavFollower.YawTo(mercFloor, spyFloor);
            if (!s.Put(s.Merc, mercFloor, yaw) || !s.Put(s.Spy, spyFloor, yaw + 16384)) continue;
            s.Step(0.7f);
            if (BotScene.Walking(s.Merc) && BotScene.Walking(s.Spy) && CoverStops(s, s.Merc.Pawn!.Location, s.Spy.Pawn!) &&
                Shows(s, s.Merc.Pawn!.Location, s.Spy.Pawn!)) return true;
        }

        return false;
    }
}
