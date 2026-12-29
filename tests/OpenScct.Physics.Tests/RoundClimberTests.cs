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
    private static CollisionDataBuilder Collar(float front)
    {
        CollisionDataBuilder level = Floor();
        level.AddBox(V(-20f, -front, 230f), V(20f, 20f, 245f));
        return level;
    }

    [Theory]
    [InlineData(false, 20f, false)]
    [InlineData(true, 20f, true)]
    [InlineData(true, 45f, false)]      // right across his middle: a real obstacle
    public void ACollarStopsOnlyABodyWithCorners(bool round, float front, bool passes)
    {
        (Scene s, TestSBasePawn p, _) = OnAPipe(Collar(front), 120f, round);
        for (int i = 0; i < 60 && p.Location.Z < 280f; i++)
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
}
