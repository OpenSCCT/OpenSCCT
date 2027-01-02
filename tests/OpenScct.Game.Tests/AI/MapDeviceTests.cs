using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>What the bots make of a map's switches (AiDevices), and their errands in staged rounds on retail maps.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class MapDeviceTests(ITestOutputHelper output)
{
    private static IEnumerable<T> All<T>(BotScene scene) where T : Actor
    {
        foreach (T actor in scene.World.Level.AllActors<T>()) yield return actor;
    }

    [Theory]
    [InlineData("Map12")]
    [InlineData("MIS02")]
    [InlineData("DTK09")]
    [InlineData("AQU03")]
    [InlineData("WAR10")]
    [InlineData("FAC05")]
    [InlineData("BNK11")]
    public void ListsWhatEverySwitchDoes(string map)
    {
        Assert.SkipUnless(AiTestKit.LongRuns, "Set SVM_AI_MATCHES=1 for the survey of the retail maps' switches.");
        using BotScene scene = BotScene.Start(map: map);
        var text = new System.Text.StringBuilder();
        foreach (SInterrupteur s in scene.World.Devices.Switches)
        {
            AiDeviceEffect? e = scene.World.Devices.Predict(s);
            text.AppendLine($"{s} {s.Event} for {s.TriggerInteraction?.UsableBy} usable {s.TriggerInteraction?.bUsable} hack {s.TriggerInteraction?.bHackable} -> {(e is { } v ? $"{v.MercValue:F1} passing {v.Passing}" : "unknown")}");
        }

        output.WriteLine(text.ToString());
        AiTestKit.SaveReport("switches-" + map, text.ToString());
    }

    /// <summary>River Mall: once the vent fans are stopped a merc bot starts them again, and neither side goes on pressing.</summary>
    [Fact]
    public void RiverMallVentFansAreStoppedAndStartedOnce()
    {
        using BotScene scene = BotScene.Start(1, 1, AiDifficulty.For(AiSkill.Expert), 1, "Map12");
        FVector spyStart = scene.Spy.Pawn!.Location;
        float standing = scene.Spy.Pawn.CollisionHeight;
        int spyYaw = scene.Spy.Pawn.Rotation.Yaw;
        SDamageVolume[] fans = All<SDamageVolume>(scene).Where(v => v.bActive).ToArray();
        SInterrupteur stop = scene.World.Devices.Switches.Single(s => s.TriggerInteraction is { UsableBy: Usable.U_SPAWNOFFENSE } &&
            scene.World.Devices.Predict(s) is { Hazards.Count: > 0 });
        SInterrupteur start = scene.World.Devices.Switches.Single(s => !ReferenceEquals(s, stop) && s.Event == stop.Event);
        Assert.False(start.TriggerInteraction!.bUsable);
        Near(scene, scene.Spy, stop, spy: true);
        scene.Release(scene.Spy);
        // Objectives come first, so he may leave the fans alone. Then they are stopped for him.
        if (!scene.Until(() => !stop.TriggerInteraction!.bUsable, 30f))
        {
            stop.TriggerInteraction!.InstigatorTempo = scene.Spy.Controller;
            stop.TriggerInteraction.HandleEventInfo();
        }

        Assert.True(scene.Spy.Brain!.ErrandsBegun[(int)AiErrand.Device] <= 2, scene.Spy.Brain.ErrandText);
        Assert.True(scene.Until(() => !scene.World.Devices.Predict(stop).HasValue || scene.World.Devices.Predict(stop)!.Value.MercValue > 0f, 5f));
        // The spy is back at his start: nobody for the merc to hunt.
        scene.Spy.Held = true;
        NavGraph graph = scene.World.NavFor(spy: true);
        Assert.True(scene.Put(scene.Spy, graph.Node(graph.NearestNode(spyStart, standing)).Floor, spyYaw), "the spy does not go back");
        Assert.True(start.TriggerInteraction!.bUsable);
        Near(scene, scene.Merc, start, spy: false);
        // The spy has gone; the merc has his round to himself, his traps already up.
        foreach (SGadMultiMinesLauncher launcher in All<SGadMultiMinesLauncher>(scene)) launcher.Charge = 0;
        // The spy may have opened a door on his way as well. The merc can put that back with his own switch.
        int undone = scene.World.Devices.Switches.Count(s => s.TriggerInteraction is { UsableBy: Usable.U_SPAWNDEFENSE, bUsable: true });
        int restarts = 0;
        bool stopped = true;
        void Watch()
        {
            bool now = start.TriggerInteraction!.bUsable;
            if (stopped && !now) restarts++;
            stopped = now;
        }

        scene.Release(scene.Merc);
        Assert.True(scene.Until(() =>
        {
            Watch();
            return restarts > 0;
        }, 90f), scene.Merc.Status);
        scene.Step(45f, Watch);
        Assert.Equal(1, restarts);
        Assert.False(stopped);
        Assert.InRange(scene.Merc.Brain!.ErrandsBegun[(int)AiErrand.Device], 1, undone);
        output.WriteLine($"{fans.Length} fans; {scene.Spy.Brain!.ErrandText}; {scene.Merc.Brain.ErrandText}");
    }

    /// <summary>
    /// A mercs' gas release ends by itself: worth a press only with a spy in it. The switch beside it that only moves
    /// a shutter has no known worth.
    /// </summary>
    [Fact]
    public void AReleaseThatEndsByItselfIsKnownAsOne()
    {
        using BotScene scene = BotScene.Start(map: "MIS02");
        AiDevices devices = scene.World.Devices;
        SInterrupteur gas = devices.Switches.Single(s => s.Event == new Name("Gaz01"));
        Assert.True(devices.Predict(gas) is { Passing: true, MercValue: > 0f, Hazards.Count: > 0 });
        Assert.All(devices.Switches.Where(s => s.Event == new Name("open_vent_bunker")), s => Assert.Null(devices.Predict(s)));
    }

    [Fact]
    public void AMercFillsUpAndHealsAtTheStations()
    {
        using BotScene scene = BotScene.Start(1, 1, AiDifficulty.For(AiSkill.Normal), 5, "Map12");
        var gun = (SWeaponDefense)scene.Merc.Pawn!.MyWeapon!;
        gun.Ammo = 5;
        foreach (SGadMultiMinesLauncher launcher in All<SGadMultiMinesLauncher>(scene)) launcher.Charge = 0;
        scene.Release(scene.Merc);
        Assert.True(scene.Until(() => gun.Ammo > gun.MaxAmmo / 2, 60f), $"{gun.Ammo}: {scene.Merc.Status}");
        scene.Merc.Pawn.Health /= 2;
        int hurt = scene.Merc.Pawn.Health;
        Assert.True(scene.Until(() => scene.Merc.Pawn is { } p && p.Health > hurt, 60f), scene.Merc.Status);
        Assert.Equal(1, scene.Merc.Brain!.ErrandsBegun[(int)AiErrand.Ammo]);
        Assert.Equal(1, scene.Merc.Brain.ErrandsBegun[(int)AiErrand.Health]);
    }

    /// <summary>He takes one of his mines down, puts it up somewhere else, and leaves it at that.</summary>
    [Fact]
    public void AMercMovesOneMineOnce()
    {
        using BotScene scene = BotScene.Start(1, 1, AiDifficulty.For(AiSkill.Expert), 5, "Map12");
        scene.Release(scene.Merc);
        MercAi brain = scene.MercBrain;
        bool Placed() => scene.Merc.Pawn is { } p && Gadgets(p).OfType<SGadMultiMinesLauncher>().All(g => g.Charge == 0);
        Assert.True(scene.Until(Placed, 200f), scene.Merc.Status);
        brain.LiftsLeft = 1;
        Assert.True(scene.Until(() => brain.ErrandsDone[(int)AiErrand.LiftMine] > 0, 200f), scene.Merc.Status + " " + brain.ErrandText);
        FVector from = scene.Merc.Pawn!.Location;
        Assert.True(scene.Until(() => brain.MinesMoved > 0, 90f), scene.Merc.Status);
        SMines moved = All<SMines>(scene).Where(m => !m.bDeleteMe).OrderBy(m => m.fSpawnedTime).Last();
        Assert.True((moved.Location - from).Size() > 150f, $"{moved.Location} from {from}");
        scene.Step(60f);
        Assert.True(brain.ErrandsDone[(int)AiErrand.LiftMine] <= 2, brain.ErrandText);
    }

    private static IEnumerable<SGadget> Gadgets(SBasePawn pawn)
    {
        for (SGadget? g = pawn.MyGadget; g is not null; g = g.MyGadget) yield return g;
    }

    /// <summary>Puts the bot on a floor within a short walk of the switch.</summary>
    private static void Near(BotScene scene, AiController bot, SInterrupteur button, bool spy)
    {
        NavGraph graph = scene.World.NavFor(spy);
        button.GetUseSpot(bot.Pawn!, out FVector spot, out _);
        var nodes = new List<int>();
        graph.NodesNear(new FVector(spot.X, spot.Y, button.Location.Z - 80f), 900f, nodes);
        var costs = new float[graph.NodeCount];
        graph.CostsFrom(graph.NearestNode(bot.Pawn!.Location, bot.Pawn.CollisionHeight), costs);
        foreach (int n in nodes.Where(n => graph.Node(n).Standing && float.IsFinite(costs[n]) && (graph.Node(n).Floor - spot).Size() > 250f)
            .OrderBy(n => (graph.Node(n).Floor - spot).SizeSquared()))
            if (scene.Put(bot, graph.Node(n).Floor, 0)) return;
        Assert.Fail($"no floor by the switch: {nodes.Count} near, {nodes.Count(n => float.IsFinite(costs[n]))} joined");
    }
}
