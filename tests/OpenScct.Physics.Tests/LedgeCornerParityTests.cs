using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Core.Engine;
using Xunit;
using static OpenScct.Physics.Tests.Geo;

namespace OpenScct.Physics.Tests;

public sealed class LedgeCornerParityTests
{
    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 2)]
    [InlineData(true, true, 3)]
    public void CornerClipMatchesTheWallShapeInEitherDirection(bool left, bool outside, int expectedType)
    {
        // Facing +Y, the pawn's left is +X. An outside corner continues away from the pawn (+Y);
        // an inside corner returns toward it (-Y). Mirror the same shape across X for the right turn.
        float endX = left ? 400f : -400f;
        GERecord current = GE(0, GEKind.LG, V(-400f, 0f, 224f), V(400f, 0f, 224f));
        GERecord other = GE(1, GEKind.LG, V(endX, 0f, 224f), V(endX, outside ? 400f : -400f, 224f));
        Scene scene = Scene.Create(Floor().Build(), ges: [current, other]);
        var controller = new TestController();
        TestSBasePawn pawn = scene.SpawnSpy(V(left ? 330f : -330f, -39f, 107f), EPhysics.PHYS_Ledge,
            controller, new FRotator(0, 16384, 0));
        pawn.ZipP1 = current.P0;
        pawn.ZipP2 = current.P1;
        pawn.m_CurrentArmsZone = pawn.m_LedgeGrabArmsZone;
        pawn.m_CurrentArmsRadius = pawn.m_LedgeGrabArmsRadius;

        for (int i = 0; i < 120 && controller.ChangeLedges == 0; i++)
        {
            pawn.Acceleration = V(left ? 80f : -80f, 0f, 0f);
            scene.Step(1);
        }

        Assert.Equal(1, controller.ChangeLedges);
        Assert.Equal(expectedType, controller.LastChangeLedgeType);
    }

    /// <summary>Ledges that bend or start a little apart, as on the Double Agent maps, lead on for a round climber only.</summary>
    [Theory]
    [InlineData(true, 0f, 0f, true)]
    [InlineData(true, 15f, 0f, true)]
    [InlineData(true, 10f, 200f, true)]
    [InlineData(true, 0f, -200f, true)]
    [InlineData(true, 30f, 0f, false)]      // too far apart
    [InlineData(false, 0f, 200f, false)]
    public void ARoundClimberGoesOnToTheLedgeBehindABend(bool round, float apart, float bend, bool goesOn)
    {
        GERecord current = GE(0, GEKind.LG, V(-400f, 0f, 224f), V(400f, 0f, 224f));
        GERecord other = GE(1, GEKind.LG, V(400f + apart, 0f, 224f), V(800f, bend, 224f));
        Scene scene = Scene.Create(Floor().Build(), ges: [current, other], roundClimber: round);
        TestSBasePawn pawn = scene.SpawnSpy(V(300f, -39f, 107f), EPhysics.PHYS_Ledge, new TestController(), new FRotator(0, 16384, 0));
        pawn.ZipP1 = current.P0;
        pawn.ZipP2 = current.P1;
        pawn.m_CurrentArmsZone = pawn.m_LedgeGrabArmsZone;
        pawn.m_CurrentArmsRadius = pawn.m_LedgeGrabArmsRadius;

        for (int i = 0; i < 400; i++)
        {
            pawn.Rotation.GetAxes(out _, out FVector right, out _);
            pawn.Acceleration = right * (right.X > 0f ? 80f : -80f);
            scene.Step(1);
        }

        Assert.Equal(goesOn, pawn.Location.X > 500f);
        Assert.Equal(EPhysics.PHYS_Ledge, pawn.Physics);
    }

    /// <summary>The way from a pipe can end under something low. A round climber gets out from there again.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ARoundClimberLeavesAPlaceWithoutHeadRoom(bool round, bool leaves)
    {
        GERecord ledge = GE(0, GEKind.LG, V(-400f, 0f, 224f), V(400f, 0f, 224f));
        var map = Floor();
        map.AddBox(V(318f, -100f, 210f), V(400f, 0f, 260f));
        Scene scene = Scene.Create(map.Build(), ges: [ledge], roundClimber: round);
        TestSBasePawn pawn = scene.SpawnSpy(V(300f, -39f, 107f), EPhysics.PHYS_Ledge, new TestController(), new FRotator(0, 16384, 0));
        pawn.ZipP1 = ledge.P0;
        pawn.ZipP2 = ledge.P1;
        pawn.m_CurrentArmsZone = pawn.m_LedgeGrabArmsZone;
        pawn.m_CurrentArmsRadius = pawn.m_LedgeGrabArmsRadius;

        for (int i = 0; i < 60; i++)
        {
            pawn.Acceleration = V(-80f, 0f, 0f);
            scene.Step(1);
        }

        Assert.Equal(leaves, pawn.Location.X < 290f);
    }
}
