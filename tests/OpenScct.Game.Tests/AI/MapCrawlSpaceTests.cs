using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.Movement;
using OpenScct.Game.Svm;
using OpenScct.Physics.Collision;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>Whether a map's crawlspaces lead anywhere. <c>SVM_REACH_MAPS</c> names the maps, as for <see cref="ObjectiveReachTests"/>.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class MapCrawlSpaceTests
{
    private const ETraceFlags Solid = ETraceFlags.TRACE_Blocking | ETraceFlags.TRACE_Level | ETraceFlags.TRACE_LevelGeometry |
        ETraceFlags.TRACE_Volumes | ETraceFlags.TRACE_Others;

    /// <summary>
    /// The crawling body goes from floor to floor both ways: a thin wall can stop one way only. Outside each mouth a
    /// crouched spy has room.
    /// </summary>
    [Fact]
    public void ACrawlingBodyGetsThroughEveryCrawlspace()
    {
        string[] maps = (Environment.GetEnvironmentVariable("SVM_REACH_MAPS") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Where(BotScene.Has).ToArray();
        Assert.SkipWhen(maps.Length == 0, "SVM_REACH_MAPS names no converted maps (SVM_CONTENT says where they are).");
        var shut = new List<string>();
        foreach (string map in maps)
        {
            using BotScene scene = BotScene.Start(1, 1, AiDifficulty.For(AiSkill.Normal), 1, map: map);
            if (scene.World.Level.GetService<CrawlField>() is not { } field) continue;
            NavProfile p = scene.World.SpyNav.Profile;
            for (int i = 0; i < field.Spaces.Count; i++)
            {
                CrawlSpace s = field.Spaces[i];
                if (!Open(scene.World.Collision, p, s))
                    shut.Add(string.Create(CultureInfo.InvariantCulture, $"{map} {i} at {s.Location}"));
            }
        }

        Assert.True(shut.Count == 0, "Nobody gets through: " + string.Join("; ", shut));
    }

    private static bool Open(ICollisionWorld world, NavProfile p, CrawlSpace s)
    {
        // Floors may rise a little: the box starts above the smallest steps.
        const float lift = 8f;
        var body = new FVector(p.Radius, p.Radius, Crawling.HalfHeight - lift * 0.5f - 1f);
        var up = new FVector(0f, 0f, Crawling.HalfHeight + lift * 0.5f + 1f);
        float end = s.Length * 0.5f + 60f;
        if (world.LineCheck(out _, NavBuilder.CollisionProbe, s.At(end) + up, s.At(-end) + up, body, Solid) ||
            world.LineCheck(out _, NavBuilder.CollisionProbe, s.At(-end) + up, s.At(end) + up, body, Solid)) return false;
        var crouched = new FVector(p.Radius, p.Radius, p.CrouchHeight - p.StepUp * 0.25f);
        var middle = new FVector(0f, 0f, p.CrouchHeight + p.StepUp * 0.25f + 2f);
        return !world.PointCheck(out _, NavBuilder.CollisionProbe, s.At(end) + middle, crouched, Solid) &&
            !world.PointCheck(out _, NavBuilder.CollisionProbe, s.At(-end) + middle, crouched, Solid);
    }
}
