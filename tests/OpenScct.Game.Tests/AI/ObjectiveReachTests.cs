using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using OpenScct.Core;
using OpenScct.Game.AI;
using OpenScct.Game.Movement;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>
/// The permanent check of the bots' graphs on real maps (skipped without them). Every map, side and mode with the
/// objectives out of reach goes to local/test-results/ai/objective-reach.txt. SVM_REACH_MAPS names the maps to look at,
/// or "all" for every converted map (some minutes).
/// </summary>
public sealed class ObjectiveReachTests
{
    /// <summary>Maps whose spies could not leave their spawn, and one of each other family.</summary>
    private static readonly string[] Usual = ["DTK09", "OrphS", "ShadD", "SancD", "TermD", "BNK11", "WAR10", "GAR01", "TSP21"];

    [Fact]
    public void NoSideIsSealedInItsSpawn()
    {
        string[] maps = Environment.GetEnvironmentVariable("SVM_REACH_MAPS") switch
        {
            null or "" => Usual,
            "all" => BotScene.Maps.Roots.Where(Directory.Exists).SelectMany(Directory.GetDirectories).Select(d => Path.GetFileName(d)!)
                .Where(m => m is not ("Lobby" or "Entry")).Distinct().Order(StringComparer.Ordinal).ToArray(),
            string names => names.Split(','),
        };
        maps = maps.Where(BotScene.Has).ToArray();
        Assert.SkipWhen(maps.Length == 0, "No converted maps (SVM_CONTENT names them).");
        var report = new StringBuilder();
        var sealedIn = new List<string>();
        // Every map stands alone: they are read side by side and reported in order.
        var rows = new System.Collections.Concurrent.ConcurrentDictionary<string, List<ObjectiveReach.Row>>();
        System.Threading.Tasks.Parallel.ForEach(maps, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 3, 1, 10) },
            map => rows[map] = ObjectiveReach.Of(BotScene.Maps, BotScene.Nav, map));
        foreach (string map in maps)
        {
            foreach (var group in rows[map].GroupBy(r => (r.Spy, r.Mode)))
            {
                ObjectiveReach.Row[] missed = group.Where(r => !r.Reached).ToArray();
                string line = string.Create(CultureInfo.InvariantCulture,
                    $"{map} {(group.Key.Spy ? "spy" : "merc")} {group.Key.Mode} {group.Count() - missed.Length}/{group.Count()}");
                report.AppendLine(line);
                foreach (ObjectiveReach.Row row in missed) report.Append("    ").AppendLine(row.ToString());
                // An objective in no mission is not in play. Some maps keep a pair of them outside the walls.
                // The spies' room of the mercenaries' training map opens to mercenaries only.
                if (missed.Length == group.Count() && group.Key.Mode != ObjectiveReach.NoMission && !(map == "TME32" && group.Key.Spy)) sealedIn.Add(line);
            }
        }

        AiTestKit.SaveReport("objective-reach" + Environment.GetEnvironmentVariable("SVM_REACH_NAME"), report.ToString());
        Assert.True(sealedIn.Count == 0, string.Join("\n", sealedIn));
    }

    [Theory]
    [InlineData("DTK09")]
    [InlineData("OrphS")]
    [InlineData("ShadD")]
    public void SpiesLeaveASpawnThatOnlyAClimbLeadsOutOf(string map)
    {
        using BotScene scene = BotScene.Start(spies: 1, mercs: 1, map: map);
        FVector home = scene.Spy.Controller.SBPawn!.Location;
        scene.Spy.Held = false;
        float farthest = 0f;
        for (int i = 0; i < 70 * Sim.Hz && farthest < 2000f; i++)
        {
            scene.Match.Step();
            if (scene.Spy.Controller.SBPawn is { } pawn) farthest = MathF.Max(farthest, (pawn.Location - home).Size());
        }

        Assert.True(farthest >= 2000f, $"The spy got {farthest:F0} uu from the spawn in 70 s.");
    }
}
