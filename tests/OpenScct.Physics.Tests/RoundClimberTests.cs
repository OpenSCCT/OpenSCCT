using System;
using OpenScct.Content;
using OpenScct.Physics.Collision;
using OpenScct.Core;
using OpenScct.Core.Engine;
using Xunit;
using static OpenScct.Physics.Tests.Geo;

namespace OpenScct.Physics.Tests;

/// <summary>Pipes of maps laid out for a climber with a round body (<see cref="TraversalDoc.RoundClimber"/>).</summary>
public sealed class RoundClimberTests
{
    private const float Dt = 1f / 30f;

    private static (Scene Scene, TestSBasePawn Pawn, TestController Controller) OnAPipe(
        CollisionDataBuilder level, float z, bool round, params GERecord[] more)
    {
        GERecord pipe = GE(0, GEKind.PIPE, V(0f, 0f, 0f), V(0f, 0f, 400f), V(0f, -10f, 0f));
        Scene s = Scene.Create(level.Build(), ges: [pipe, .. more], roundClimber: round);
        var c = new TestController();
        TestSBasePawn p = s.SpawnSpy(V(0f, -37f, z), EPhysics.PHYS_OnPipe, c, new FRotator(0, 16384, 0));
        p.ZipP1 = p.NewZipP1 = pipe.P0;
        p.ZipP2 = p.NewZipP2 = pipe.P1;
        p.m_geoNormal = V(0f, -1f, 0f);
        return (s, p, c);
    }

    /// <summary>A collar round the pipe, 20 deep, as on the drain pipes of Blackwing.</summary>
    private static CollisionDataBuilder Collar(float front, float sides = 20f)
    {
        CollisionDataBuilder level = Floor();
        level.AddBox(V(-sides, -front, 230f), V(sides, sides, 245f));
        return level;
    }

    [Theory]
    [InlineData(false, 20f, false)]
    [InlineData(true, 20f, true)]
    [InlineData(true, 45f, false)]      // right across his middle on every side: a real obstacle
    [InlineData(true, 45f, true, 20f)]  // on his side only: he goes round the pipe to a free one
    public void ACollarStopsOnlyABodyWithCorners(bool round, float front, bool passes, float? sides = null)
    {
        (Scene s, TestSBasePawn p, _) = OnAPipe(Collar(front, sides ?? front), 120f, round);
        for (int i = 0; i < 400 && p.Location.Z < 280f; i++)
        {
            p.Acceleration = V(0f, 0f, 300f);
            s.Driver.physOnPipe(p, Dt);
        }

        Assert.Equal(passes, p.Location.Z > 250f);
    }

    [Theory]
    [InlineData(true, 8f, 0f, true)]
    [InlineData(true, 16f, 32f, true)]
    [InlineData(true, 16f, -39f, true)]
    [InlineData(true, 16f, 45f, false)]     // more than 40 above
    [InlineData(true, 12f, 0f, false)]      // not one of the original's distances
    [InlineData(false, 8f, 32f, false)]     // Chaos Theory wants both level
    public void ALedgeBesideThePipesTopCanBeReached(bool round, float away, float above, bool reached)
    {
        GERecord ledge = GE(1, GEKind.LG, V(-300f, away, 400f + above), V(300f, away, 400f + above));
        (Scene s, TestSBasePawn p, _) = OnAPipe(Floor(), 309f, round, ledge);
        Assert.Equal(reached, s.Driver.LedgeBesidePipe(p, onRight: true, out GERecord? found, out bool turn));
        Assert.Equal(reached, found is not null);
        Assert.False(turn);
    }

    [Fact]
    public void ALedgeThatEndsAtThePipeIsReachedOnItsOwnSideOnly()
    {
        GERecord ledge = GE(1, GEKind.LG, V(0f, 8f, 420f), V(300f, 8f, 420f));
        (Scene s, TestSBasePawn p, _) = OnAPipe(Floor(), 309f, true, ledge);
        new FRotator(0, 16384, 0).GetAxes(out _, out FVector right, out _);
        bool ledgeIsRight = right.X > 0f;
        Assert.True(s.Driver.LedgeBesidePipe(p, ledgeIsRight, out _, out _));
        Assert.False(s.Driver.LedgeBesidePipe(p, !ledgeIsRight, out _, out _));
    }

    [Fact]
    public void AWallWhereHeWouldHangClosesTheWay()
    {
        CollisionDataBuilder level = Floor();
        level.AddBox(V(-300f, -30f, 200f), V(300f, 0f, 400f));
        level.AddBox(V(-300f, -120f, 200f), V(300f, -90f, 400f));
        GERecord ledge = GE(1, GEKind.LG, V(-300f, 8f, 420f), V(300f, 8f, 420f));
        (Scene s, TestSBasePawn p, _) = OnAPipe(level, 309f, true, ledge);
        Assert.False(s.Driver.LedgeBesidePipe(p, true, out _, out _));
        Assert.False(s.Driver.LedgeBesidePipe(p, false, out _, out _));
    }

    /// <summary>
    /// The move off a pipe's top ends level with the pipe. Where the box finds no room there the roof may lie higher,
    /// so the round body must not answer for it (Blackwing's cabin: he sank through the roof).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyTheBoxClimbsOffAPipesTop(bool round)
    {
        CollisionDataBuilder level = Floor();
        level.AddBox(V(75f, 85f, 300f), V(120f, 120f, 600f));
        level.AddBox(V(-120f, 85f, 300f), V(-75f, 120f, 600f));
        (Scene s, TestSBasePawn p, _) = OnAPipe(level, 309f, round);
        Assert.False(s.Driver.TestTopPipe(p, 0f, true));
        // The posts only touch the corners of the box: the round body would have passed.
        foreach (float side in new[] { 45f, -45f })
        {
            FVector up = V(side, -37f, 309f + K.Traversal.TopPipeUpCrouched);
            Assert.True(s.Driver.Collision.RoundClear(p, up, up + V(0f, K.Traversal.TopPipeForwardCrouched, 0f), 35f, 50f, K.Flags.Clearance, out _));
        }

        (s, p, _) = OnAPipe(Floor(), 309f, round);
        Assert.True(s.Driver.TestTopPipe(p, 0f, true));
    }

    // ---- pulling up through frames and holes ---------------------------------------------------------------

    private static readonly FRotator FacingY = new(0, 16384, 0);

    /// <summary>A spy who hangs at a ledge 224 high with a sill 400 deep behind it.</summary>
    private static (Scene Scene, TestSBasePawn Pawn) OnALedge(bool round, Action<CollisionDataBuilder> frame)
    {
        CollisionDataBuilder level = Floor();
        level.AddBox(V(-500f, 0f, 0f), V(500f, 400f, 224f));
        frame(level);
        GERecord ledge = GE(0, GEKind.LG, V(-400f, 0f, 224f), V(400f, 0f, 224f));
        Scene s = Scene.Create(level.Build(), ges: [ledge], roundClimber: round);
        TestSBasePawn p = s.SpawnSpy(V(0f, -39f, 107f), EPhysics.PHYS_Ledge, rotation: FacingY);
        p.ZipP1 = ledge.P0;
        p.ZipP2 = ledge.P1;
        return (s, p);
    }

    /// <summary>Beams over the hole whose undersides slope from its middle to its sides, as the rim of a round vent.</summary>
    private static void Slopes(CollisionDataBuilder level)
    {
        for (int i = 0; i < 6; i++)
        {
            float x = 12f + i * 5f, z = 338f - i * 7f;
            level.AddBox(V(x, -2f, z), V(x + 90f, 400f, 420f));
            level.AddBox(V(-x - 90f, -2f, z), V(-x, 400f, 420f));
        }
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 2)]
    public void ARoundedHoleLetsOnlyARoundBodyIn(bool round, int expected)
    {
        (Scene s, TestSBasePawn p) = OnALedge(round, Slopes);
        Assert.Equal(expected, s.Driver.TestTopLedge(p, false));
        Assert.Equal(expected == 2, s.Driver.CrouchPullUp(p, out float lift));
        Assert.Equal(0f, lift);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AShutHoleStaysShut(bool round)
    {
        (Scene s, TestSBasePawn p) = OnALedge(round, level => level.AddBox(V(-500f, 0f, 260f), V(500f, 400f, 600f)));
        Assert.Equal(0, s.Driver.TestTopLedge(p, false));
        Assert.False(s.Driver.CrouchPullUp(p, out _));
    }

    [Theory]
    [InlineData(6f, true)]
    [InlineData(20f, false)]        // no lip of a frame: a step he cannot end on
    public void TheLipOfAFrameIsPassedALittleHigher(float lip, bool passes)
    {
        (Scene s, TestSBasePawn p) = OnALedge(true, level =>
        {
            level.AddBox(V(-500f, 20f, 224f), V(500f, 60f, 224f + lip));
            level.AddBox(V(-500f, 0f, 224f + 140f), V(500f, 400f, 600f));
        });
        Assert.Equal(passes, s.Driver.CrouchPullUp(p, out float lift));
        Assert.Equal(passes, s.Driver.TestTopLedge(p, false) == 2);
        Assert.InRange(lift, 0f, 8f);
        Assert.Equal(passes, lift > 0f);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void AFrameBesideTheWayUpDoesNotStopAWaistClimb(bool round, int expected)
    {
        // A sill 100 high under a hole 150 high. The frame below it sticks out by 5.
        CollisionDataBuilder level = Floor();
        level.AddBox(V(-500f, 0f, 0f), V(500f, 400f, 100f));
        level.AddBox(V(-500f, 0f, 250f), V(500f, 400f, 600f));
        level.AddBox(V(-90f, -5f, 103f), V(90f, 0f, 108f));
        GERecord ledge = GE(0, GEKind.LG, V(-400f, 0f, 100f), V(400f, 0f, 100f));
        Scene s = Scene.Create(level.Build(), ges: [ledge], roundClimber: round);
        var c = new TestController();
        TestSBasePawn p = s.SpawnSpy(V(0f, -37f, 90f), EPhysics.PHYS_Falling, c, FacingY);
        p.m_CurrentArmsZone = V(39f, 0f, 30f);
        p.m_CurrentArmsRadius = 60f;
        s.Driver.CheckArmsZone(p);
        Assert.Equal(expected, c.WaistLedges);
        Assert.False(c.LastWaistCanStand);
    }

    [Theory]
    [InlineData(true, 92f, -470f, 1f, 1)]
    [InlineData(false, 92f, -470f, 1f, 0)]      // Chaos Theory's rule
    [InlineData(true, 92f, -470f, 0f, 0)]       // he does not push forward
    [InlineData(true, 92f, -700f, 1f, 0)]       // a fall, not his own jump
    [InlineData(true, 100f, -470f, 1f, 0)]      // caught on the way up already
    public void ASillOf92IsCaughtOnLanding(bool round, float sill, float speed, float push, int expected)
    {
        CollisionDataBuilder level = Floor();
        level.AddBox(V(-500f, 0f, 0f), V(500f, 400f, sill));
        GERecord ledge = GE(0, GEKind.LG, V(-400f, 0f, sill), V(400f, 0f, sill));
        Scene s = Scene.Create(level.Build(), ges: [ledge], roundClimber: round);
        var c = new TestController();
        TestSBasePawn p = s.SpawnSpy(V(0f, -37f, 92f), EPhysics.PHYS_Falling, c, FacingY);
        p.Velocity = V(0f, 0f, speed);
        p.Acceleration = V(0f, 1000f * push, 0f);
        p.m_CurrentArmsZone = V(39f, 0f, 30f);
        p.m_CurrentArmsRadius = 60f;
        s.Driver.CheckArmsZone(p);
        Assert.Equal(expected, c.WaistLedges);
    }

    /// <summary>A vent 126 high whose mouth has a lip below and a frame from 120 up above.</summary>
    [Theory]
    [InlineData(true, true, 2f, true)]
    [InlineData(true, true, 12f, true)]
    [InlineData(true, true, 24f, false)]    // no room between lip and frame
    [InlineData(false, true, 2f, false)]    // Chaos Theory's step stays whole
    [InlineData(true, false, 2f, false)]    // so does the step of a spy who stands
    public void TheLipOfAVentIsCrawledOver(bool round, bool crouched, float lip, bool passes)
    {
        CollisionDataBuilder level = Floor();
        level.AddBox(V(-300f, -300f, 126f), V(300f, 200f, 200f));
        level.AddBox(V(-300f, 100f, 0f), V(300f, 110f, lip));
        level.AddBox(V(-300f, 100f, 120f), V(300f, 110f, 200f));
        Scene s = Scene.Create(level.Build(), roundClimber: round);
        TestSBasePawn p = s.SpawnSpy(V(0f, -100f, 51.5f), EPhysics.PHYS_Walking, new TestController(), FacingY);
        p.CollisionHeight = 50f;
        p.bIsCrouched = crouched;
        p.GroundSpeed = 150f;
        p.Acceleration = V(0f, 3000f, 0f);
        for (int i = 0; i < 240; i++)
        {
            s.Driver.physWalking(p, Dt * 0.5f, 0);
        }

        Assert.Equal(passes, p.Location.Y > 120f);
    }

    [Fact]
    public void RoomForTheBoxIsAnsweredAsBefore()
    {
        foreach (bool round in new[] { false, true })
        {
            (Scene s, TestSBasePawn p) = OnALedge(round, _ => { });
            Assert.Equal(1, s.Driver.TestTopLedge(p, false));
            Assert.Equal(2, s.Driver.TestTopLedge(p, true));
            Assert.True(s.Driver.CrouchPullUp(p, out float lift));
            Assert.Equal(0f, lift);
        }
    }

    [Fact]
    public void ARoundBodyThatStandsStillIsStoppedByWhatItStandsIn()
    {
        CollisionDataBuilder level = Floor();
        level.AddBox(V(-50f, 30f, 0f), V(50f, 60f, 300f));
        Scene s = Scene.Create(level.Build(), roundClimber: true);
        ICollisionWorld world = s.Driver.Collision;
        Assert.False(world.RoundClear(null, V(0f, 0f, 120f), V(0f, 0f, 120f), 35f, 50f, K.Flags.Clearance, out _));
        Assert.True(world.RoundClear(null, V(0f, -10f, 120f), V(0f, -10f, 120f), 35f, 50f, K.Flags.Clearance, out _));
        // Past the corner of the box: a square body of that size would touch it.
        Assert.True(world.RoundClear(null, V(78f, 2f, 120f), V(78f, 2f, 120f), 35f, 50f, K.Flags.Clearance, out _));
        Assert.False(world.RoundClear(null, V(0f, -100f, 120f), V(0f, 100f, 120f), 35f, 50f, K.Flags.Clearance, out _));
    }
}
