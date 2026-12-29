using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenScct.Content.Collision;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using Xunit;
using static OpenScct.Game.Tests.AI.AiTestKit;

namespace OpenScct.Game.Tests.AI;

/// <summary>Walkers that learn something on the way: danger, a shut door, a running hazard, a wall nobody knew of.</summary>
public sealed class NavRerouteTests
{
    private static readonly FVector Min = V(-500f, -400f, -100f), Max = V(500f, 400f, 400f);

    /// <summary>A shut mover 16 uu thick across the straight way, which the graph does not know.</summary>
    private static CollisionDataBuilder WithMover(float from, float to)
    {
        CollisionDataBuilder level = Floor();
        level.AddBoxHullCollider(ColliderKind.Mover, "Door", CollisionDataBuilder.WorldFlags, V(from, -8f, 0f), V(to, 8f, 256f));
        return level;
    }

    private static Mover Bind(PawnRig rig)
    {
        var made = new Mover { bStatic = false, bNoDelete = false, InitialState = "TriggerToggle", Tag = "Door", MoveTime = 1f };
        made.KeyPos[1] = V(0f, 0f, 320f);
        Mover door = rig.Level.SpawnActor(made, default, default)!;
        rig.Collision!.BindLevel(rig.Level, id => id == "Door" ? door : null);
        return door;
    }

    [Fact]
    public void AWalkerAfterAMovingTargetStillFindsOutThatHeIsStuck()
    {
        PawnRig rig = Rig(WithMover(-500f, 250f), null, V(0f, -200f, 0f), PawnTeam.Merc);
        Bind(rig);
        AiWorld world = World(rig, Min, Max);
        var follower = new NavFollower(world, spy: false);
        for (int i = 0; i < 40 * Sim.Hz && rig.Pawn.Location.Y < 100f; i++)
        {
            // The target paces up and down behind the wall.
            if (i % 60 == 0) Assert.True(follower.SetGoal(rig.Pawn, V(i % 120 == 0 ? -60f : 0f, 250f, 0f)));
            NavCommand c = follower.Steer(rig.Pawn, world.Now, rig.Controller.Rotation.Yaw & 0xFFFF, sneak: false);
            rig.Step(new PlayerInputFrame
            {
                BT_Up = c.Keys.BT_Up, BT_Left = c.Keys.BT_Left, BT_Right = c.Keys.BT_Right, FastSpeed = c.Keys.FastSpeed,
                View = c.Yaw is { } yaw ? new FRotator(0, yaw, 0) : null,
            });
        }

        Assert.True(rig.Pawn.Location.Y > 100f, $"still at {rig.Pawn.Location}");
    }

    [Fact]
    public void ASpyDoesNotPushAtAWallForSeconds()
    {
        PawnRig rig = Rig(WithMover(-150f, 150f), null, V(0f, -200f, 0f));
        Mover door = Bind(rig);
        AiWorld world = World(rig, Min, Max);
        var follower = new NavFollower(world, spy: true);
        Assert.True(follower.SetGoal(rig.Pawn, V(0f, 250f, 0f)));
        // He takes it for open and runs at it.
        door.KeyNum = door.PrevKeyNum = 1;
        rig.Step(default);
        Assert.True(follower.SetGoal(rig.Pawn, V(0f, 250f, 0f)));
        Assert.DoesNotContain(follower.Path, s => MathF.Abs(s.Point.X) > 150f);
        float still = 0f, longest = 0f;
        for (int i = 0; i < 3 * Sim.Hz; i++)
        {
            Drive(rig, follower, world);
            still = rig.Pawn.Velocity.Size() < 20f ? still + (1f / Sim.Hz) : 0f;
            longest = MathF.Max(longest, still);
        }

        Assert.True(longest < 1.2f, $"He stood {longest:F1} s at the wall.");
    }

    [Fact]
    public void ASpyWhoFallsOffHisWayPlansFromTheFloorHeIsOn()
    {
        CollisionDataBuilder level = Floor();
        level.AddBoxHullCollider(ColliderKind.Brush, "Block", CollisionDataBuilder.WorldFlags, V(-300f, -300f, 0f), V(0f, 300f, 200f));
        PawnRig rig = Rig(level, null, V(-150f, -250f, 200f));
        AiWorld world = World(rig, Min, Max);
        var follower = new NavFollower(world, spy: true);
        FVector goal = V(300f, 250f, 0f);
        Assert.True(follower.SetGoal(rig.Pawn, goal));
        Assert.True(follower.Path[1].Point.Z > 150f, "The way does not start on the block.");
        for (int i = 0; i < 6; i++) Drive(rig, follower, world);
        Assert.True(rig.Pawn.SetLocation(V(80f, -250f, rig.Pawn.CollisionHeight + 3f)));
        for (int i = 0; i < 30; i++) Drive(rig, follower, world);
        Assert.True(follower.Path[Math.Min(follower.NextIndex, follower.Path.Count - 1)].Point.Z < 60f, "He still heads for the top of the block.");
    }

    private static void Drive(PawnRig rig, NavFollower follower, AiWorld world)
    {
        NavCommand c = follower.Steer(rig.Pawn, world.Now, rig.Controller.Rotation.Yaw & 0xFFFF, sneak: false);
        rig.Step(new PlayerInputFrame
        {
            BT_Up = c.Keys.BT_Up, BT_Left = c.Keys.BT_Left, BT_Right = c.Keys.BT_Right, FastSpeed = c.Keys.FastSpeed,
            View = c.Yaw is { } yaw ? new FRotator(0, yaw, 0) : null,
        });
    }

    [Fact]
    public void AShutDoorCostsMoreThanAShortWayRound()
    {
        PawnRig rig = Rig(WithMover(-150f, 150f), null, V(0f, -200f, 0f), PawnTeam.Merc);
        Mover door = Bind(rig);
        var follower = new NavFollower(World(rig, Min, Max), spy: false);
        Assert.True(follower.SetGoal(rig.Pawn, V(0f, 250f, 0f)));
        Assert.Contains(follower.Path, s => MathF.Abs(s.Point.X) > 150f);
        door.KeyNum = door.PrevKeyNum = 1;
        // Nothing shuts it again: a way once it has been seen open.
        rig.Step(default);
        Assert.True(follower.SetGoal(rig.Pawn, V(0f, 250f, 0f)));
        Assert.DoesNotContain(follower.Path, s => MathF.Abs(s.Point.X) > 150f);
    }

    [Fact]
    public void ARunningHazardIsWalkedRound()
    {
        CollisionDataBuilder level = Floor();
        level.AddBoxHullCollider(ColliderKind.Brush, "Fan", ColliderFlags.CollideActors, V(-150f, -40f, 0f), V(150f, 40f, 200f));
        PawnRig rig = Rig(level, null, V(0f, -200f, 0f), PawnTeam.Merc);
        SDamageVolume fan = rig.Level.SpawnActor(new SDamageVolume { bStatic = false, bNoDelete = false, bActive = false }, default, default)!;
        rig.Collision!.BindLevel(rig.Level, id => id == "Fan" ? fan : null);
        var follower = new NavFollower(World(rig, Min, Max), spy: false);
        Assert.True(follower.SetGoal(rig.Pawn, V(0f, 250f, 0f)));
        Assert.Equal(0f, follower.NewDanger(null));
        Assert.DoesNotContain(follower.Path, s => MathF.Abs(s.Point.X) > 150f);
        fan.bActive = true;
        Assert.True(follower.NewDanger(null) > 500f);
        Assert.True(follower.SetGoal(rig.Pawn, V(0f, 250f, 0f)));
        Assert.Contains(follower.Path, s => MathF.Abs(s.Point.X) > 150f);
    }

    [Fact]
    public void TheOldPathStaysUntilTheNewOneIsFound()
    {
        PawnRig rig = Rig(Floor(), null, V(0f, -200f, 0f), PawnTeam.Merc);
        var follower = new NavFollower(World(rig, Min, Max), spy: false);
        var search = new NavGraph.PathSearch();
        Assert.True(follower.SetGoal(rig.Pawn, V(0f, 250f, 0f)));
        int steps = follower.Path.Count;
        NavGraph graph = follower.Graph;
        float Enemy(int n) => MathF.Abs(graph.Node(n).Floor.X) < 120f && MathF.Abs(graph.Node(n).Floor.Y) < 60f ? 800f : 0f;
        Assert.True(follower.NewDanger(Enemy) > 500f);
        Assert.True(follower.BeginReroute(rig.Pawn, search, Enemy));
        Assert.False(follower.ContinuePlan(rig.Pawn, 5));
        Assert.False(follower.Planning);
        Assert.Equal(steps, follower.Path.Count);
        while (!follower.ContinuePlan(rig.Pawn, 100)) { }
        Assert.Contains(follower.Path, s => MathF.Abs(s.Point.X) > 100f);
        Assert.Equal(0f, follower.NewDanger(Enemy));
    }

    [Fact]
    public void AnotherMatchOnTheSameGraphDoesNotSpendTheBudget()
    {
        PawnRig rig = Rig(Floor(), null, V(0f, -200f, 0f), PawnTeam.Merc);
        AiWorld world = World(rig, Min, Max);
        world.BeginTick();
        void Sweep() { while (NavGraph.ExpandedHere < AiK.TickWorkBudget * 2) world.MercNav.CostsFrom(0); }
        var other = new Thread(Sweep);
        other.Start();
        other.Join();
        Assert.False(world.BudgetSpent);
        long before = NavGraph.ExpandedHere;
        while (NavGraph.ExpandedHere - before < AiK.TickWorkBudget) world.MercNav.CostsFrom(0);
        Assert.True(world.BudgetSpent);
    }

    [Fact]
    public void AWayShutForGoodIsNotOpenedByAWalkerWhoStuckThere()
    {
        PawnRig rig = Rig(Floor(), null, V(0f, -200f, 0f), PawnTeam.Merc);
        AiWorld world = World(rig, Min, Max);
        world.SetOpenings(false, [new NavOpening(-1, 7, [], CanBreak: false)]);
        world.MarkBadEdges(false, [7, 8]);
        for (int i = 0; i < (AiK.BlockedEdgeSeconds + 2f) * Sim.Hz; i++) rig.Step(default);
        Assert.Equal([7], world.BadEdges(false).ToArray());
    }
}
