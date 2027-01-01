using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Physics.Collision;
using Xunit;
using static OpenScct.Physics.Tests.Geo;

namespace OpenScct.Physics.Tests;

/// <summary>
/// The touch pass of MoveActor (docs/PHYSICS.md) found by the stalled-frame bot matches: a spy walking past a terminal's
/// interaction cylinder through the corners of the box round it touched and untouched the interaction on every move
/// (the swept test took the box, the end-of-move overlap test the cylinder), and each pair sent two reliable calls to
/// its client (AddObjetOnClient, RemoveInteractionObjOnClient) until a stalled frame overflowed the connection's
/// reliable buffer and the server dropped the player.
/// </summary>
public sealed class StuckTouchTests
{
    [Fact]
    public void PredictionReplayReconcilesOnlyPresentContactsWithoutRepeatingTriggerEffects()
    {
        Scene s = Scene.Create(Floor().Build());
        TestTrigger trigger = s.Level.SpawnActor(new TestTrigger(), V(300f, 0f, 64f), default)!;
        s.Collision.NotifyCollisionChanged();
        TestPawn p = s.Spawn(new TestPawn(), V(300f, 0f, StandZ() + 1f), EPhysics.PHYS_None);
        s.Driver.EncroachTouches(p);
        Assert.Equal(1, trigger.Touches);
        s.Level.World.IsReplaying = true;
        s.Driver.FarMoveActor(p, V(0f, 0f, p.Location.Z), bNoCheck: true);
        s.Driver.FarMoveActor(p, V(300f, 0f, p.Location.Z), bNoCheck: true);
        s.Level.World.IsReplaying = false;
        s.Driver.EncroachTouches(p);
        Assert.Equal(1, trigger.Touches);
        Assert.Equal(0, trigger.UnTouches);
        Assert.Contains(trigger, p.Touching);
        s.Level.World.IsReplaying = true;
        s.Driver.FarMoveActor(p, V(0f, 0f, p.Location.Z), bNoCheck: true);
        s.Level.World.IsReplaying = false;
        s.Driver.EncroachTouches(p);
        Assert.Equal(1, trigger.UnTouches);
        Assert.DoesNotContain(trigger, p.Touching);
    }

    [Fact]
    public void WalkingPastATriggersCornerTouchesItOnlyWhereTheCylindersMeet()
    {
        Scene s = Scene.Create(Floor().Build());
        TestTrigger trigger = s.Level.SpawnActor(new TestTrigger(), V(300f, 0f, 64f), default)!;
        s.Collision.NotifyCollisionChanged();

        // 89 uu to the side of the trigger's axis: the cylinders (35 + 64 = 99) meet only while |x - 300| < 43.4, the
        // boxes round them over |x - 300| < 99.
        TestPawn p = s.Spawn(new TestPawn(), V(0f, 89f, StandZ() + 1f), EPhysics.PHYS_Falling);
        s.Settle(p);
        Assert.Equal(EPhysics.PHYS_Walking, p.Physics);
        p.Acceleration = V(3000f, 0f, 0f);
        s.Step(90);
        Assert.True(p.Location.X > 500f, $"x {p.Location.X}");
        Assert.Equal(1, trigger.Touches);
        Assert.Equal(1, trigger.UnTouches);
    }

    private sealed class NotedTrigger : Actor
    {
        public List<Actor>? Touched;

        public System.Action<Actor>? OnTouch;

        protected override void Touch(Actor Other)
        {
            Touched?.Add(this);
            OnTouch?.Invoke(Other);
        }
    }

    private static NotedTrigger SpawnTrigger(Scene s, FVector at, float radius, float height, List<Actor> touched) =>
        s.Level.SpawnActor(new NotedTrigger
        {
            bCollideActors = true, CollisionRadius = radius, CollisionHeight = height, Touched = touched,
        }, at, default)!;

    [Fact]
    public void AMoveTouchesWhatTestingEveryCylinderWouldTouchInTheSameOrder()
    {
        Scene s = Scene.Create(Floor().Build());
        var random = new SimRandom(7, 1, 1);
        float Between(float low, float high) => low + ((high - low) * random.FRand());
        FVector Place() => V(Between(-900f, 900f), Between(-900f, 900f), Between(600f, 1200f));
        var touched = new List<Actor>();
        for (int i = 0; i < 60; i++) SpawnTrigger(s, Place(), Between(5f, 150f), Between(5f, 150f), touched);
        TestPawn p = s.Spawn(new TestPawn(), Place(), EPhysics.PHYS_None);
        s.Driver.EncroachTouches(p);

        int begun = 0;
        for (int move = 0; move < 2000; move++)
        {
            touched.Clear();
            var before = new HashSet<Actor>(p.Touching);
            FVector start = p.Location;
            bool jump = move % 5 == 0;
            if (jump) s.Driver.FarMoveActor(p, Place(), bNoCheck: true);
            else s.Driver.MoveActor(p, (Place() - start) * Between(0f, 1f));

            FVector extent = V(p.CollisionRadius, p.CollisionRadius, p.CollisionHeight);
            bool Meets(Actor other) => s.Collision.IsOverlapping(p, other) || (!jump && CollisionMath.CylinderCheck(other.Location,
                other.CollisionRadius, other.CollisionHeight, start, p.Location - start, extent, 1f, out _, out _, out _));
            Assert.Equal(s.Level.Actors.OfType<NotedTrigger>().Where(t => !before.Contains(t) && Meets(t)), touched);
            begun += touched.Count;
        }

        Assert.True(begun > 1000, $"only {begun} touches in 2000 moves");
    }

    [Fact]
    public void ATouchThatMovesTheActorReachesTheTriggersAtItsNewPlace()
    {
        Scene s = Scene.Create(Floor().Build());
        var touched = new List<Actor>();
        NotedTrigger near = SpawnTrigger(s, V(300f, 0f, 800f), 50f, 50f, touched);
        NotedTrigger far = SpawnTrigger(s, V(3000f, 0f, 800f), 50f, 50f, touched);
        near.OnTouch = other => other.Location = far.Location;
        TestPawn p = s.Spawn(new TestPawn(), V(0f, 0f, 800f), EPhysics.PHYS_None);
        s.Driver.MoveActor(p, V(300f, 0f, 0f));
        Assert.Equal([near, far], touched);
    }
}
