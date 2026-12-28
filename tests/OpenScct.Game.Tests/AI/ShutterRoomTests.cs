using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>Schermerhorn's water tank corridor: two grates shut it off, and two buttons inside move them through one alarm.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class ShutterRoomTests(ITestOutputHelper output)
{
    private sealed class LeavingBrain(AiController bot, FVector goal) : AiBrain(bot)
    {
        protected override bool Spy => false;
        public override string Status => Doors.Status;
        protected override int Choose(float now) => 0;
        protected override void Act(float now, ref AiPlan plan) => MoveTo(goal, now, ref plan, sneak: false);
    }

    /// <summary>
    /// Whichever button shut the grates, a merc in the corridor (at its button, or at the far end) opens them again and
    /// walks out, and one outside opens them and walks in.
    /// </summary>
    [Theory]
    [InlineData(0, 4550f, 4800f, 4886f, 3408f)]
    [InlineData(1, 4550f, 4800f, 4886f, 3408f)]
    [InlineData(1, 4550f, 2300f, 4886f, 3408f)]
    [InlineData(0, 4886f, 3408f, 4550f, 4000f)]
    [InlineData(1, 4886f, 3408f, 4550f, 4000f)]
    public void AMercOpensTheShutGratesAndWalksThrough(int shutWith, float fromX, float fromY, float toX, float toY)
    {
        using BotScene scene = BotScene.Start(1, 1, AiDifficulty.For(AiSkill.Normal), 5, "ScheU");
        AiController merc = scene.Merc;
        NavGraph graph = scene.World.MercNav;
        FVector Floor(float x, float y) => graph.Node(graph.NearestNode(new FVector(x, y, -807f), merc.Pawn!.CollisionHeight)).Floor;
        FVector from = Floor(fromX, fromY), goal = Floor(toX, toY);
        var buttons = new List<SInterrupteur>();
        foreach (SInterrupteur s in scene.World.Level.AllActors<SInterrupteur>())
            if (s.Event == new Name("SAlarm1")) buttons.Add(s);
        buttons.Sort((a, b) => a.Location.Y.CompareTo(b.Location.Y));
        var grates = new List<Mover>();
        foreach (Mover m in scene.World.Level.AllActors<Mover>())
            if (m.Tag == new Name("Mover5") || m.Tag == new Name("Mover7")) grates.Add(m);
        Assert.Equal((2, 2), (buttons.Count, grates.Count));
        Assert.All(grates, g => Assert.Equal(0, g.CurrentKey));

        buttons[shutWith].TriggerInteraction!.HandleEventInfo();
        scene.Step(5f);
        Assert.All(grates, g => Assert.Equal(1, g.CurrentKey));

        Assert.True(scene.Put(merc, from, 0));
        scene.Step(0.5f);

        var brain = new LeavingBrain(merc, goal);
        var trace = new StringBuilder($"from {from} to {goal}\n");
        string last = "";
        bool left = false;
        scene.Match.Host.BeforeWorldTick += _ =>
        {
            if (left || merc.Pawn is not { } pawn) return;
            var plan = new AiPlan { Tolerance = 9000 };
            brain.Think(scene.Now, ref plan);
            AiInput input = plan.Keys;
            if (plan.Yaw is { } yaw) input.View = input.Aim = new FRotator(plan.Pitch ?? 0, yaw, 0);
            input.ApplyTo(merc.Controller);
            string state = $"{brain.Status} keys {string.Join(",", grates.Select(g => g.CurrentKey))} opened {brain.Doors.Opened}";
            if (state != last) trace.AppendLine($"{scene.Now:F1} {state} at {pawn.Location}");
            last = state;
        };
        left = scene.Until(() => (merc.Pawn!.Location - goal).Size2D() < 60f, 90f);
        output.WriteLine(trace.ToString());
        Assert.True(left, trace.ToString());
    }
}
