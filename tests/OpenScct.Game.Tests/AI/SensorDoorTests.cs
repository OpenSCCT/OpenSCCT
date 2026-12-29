using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Server;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>Which automatic doors open to which side, and from where, on the real maps.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class SensorDoorTests
{
    /// <summary>
    /// Aquarius's five service doors: the mercenaries' sensor is on the door and the spies' is 110 uu out on one side.
    /// So a mercenary opens each from both sides and a spy from one.
    /// </summary>
    [Fact]
    public void AquariusServiceDoorsOpenToSpiesFromOneSideOnly()
    {
        foreach (bool spy in new[] { true, false })
        {
            SensorDoors.Door[] doors = Read("AquaD", spy).Doors.Where(d => d.Mover.Tag.ToString().StartsWith("Porte", StringComparison.Ordinal) && !d.Switched && d.Mover.InitialState == new Name("TriggerControl")).ToArray();
            Assert.Equal(5, doors.Length);
            Assert.All(doors, d => Assert.Equal(2, d.Faces.Count));
            Assert.All(doors, d => Assert.Equal(spy ? 1 : 2, d.Faces.Count(f => f.Opens)));
        }
    }

    /// <summary>Every sensor door of the maps in SVM_REACH_MAPS goes to local/test-results/ai/sensor-doors.txt.</summary>
    [Fact]
    public void ReportsTheSensorDoors()
    {
        string names = Environment.GetEnvironmentVariable("SVM_REACH_MAPS") ?? "";
        Assert.SkipWhen(names.Length == 0, "SVM_REACH_MAPS names the maps.");
        IEnumerable<string> maps = names == "all"
            ? BotScene.Maps.Roots.Where(Directory.Exists).SelectMany(Directory.GetDirectories).Select(d => Path.GetFileName(d)!)
                .Where(m => m is not ("Lobby" or "Entry")).Distinct().Order(StringComparer.Ordinal)
            : names.Split(',');
        var report = new StringBuilder();
        foreach (string map in maps.Where(BotScene.Has))
            foreach (bool spy in new[] { true, false })
                foreach (SensorDoors.Door door in Read(map, spy).Doors)
                    report.AppendLine(string.Create(CultureInfo.InvariantCulture,
                        $"{map} {(spy ? "spy" : "merc")} {door.Mover.Tag} at {door.Mover.Location} switch={door.Switched} faces={string.Join(" ", door.Faces.Select(f => $"({f.Normal.X:0.0},{f.Normal.Y:0.0},{f.Normal.Z:0}):{(f.Opens ? "opens" : f.Button ? "button" : "shut")}:{f.Ways.Count}"))}"));
        AiTestKit.SaveReport("sensor-doors" + Environment.GetEnvironmentVariable("SVM_REACH_NAME"), report.ToString());
    }

    private static SensorDoors Read(string map, bool spy)
    {
        Assert.SkipUnless(BotScene.Has(map), $"{map} content is required.");
        var world = new World(0, ENetMode.NM_DedicatedServer);
        Assert.True(BotScene.Maps.TryLoad(world, map, false, out MapInfo? info, out string? error), error);
        return ObjectiveReach.From(world.Level, info!, BotScene.Nav, spy)!.Doors;
    }
}
