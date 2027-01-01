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

    /// <summary>Turning back at any moment of the way round a bend used to push his hands off the end, and he fell.</summary>
    [Theory]
    [InlineData(200f)]
    [InlineData(-200f)]
    [InlineData(400f)]
    public void ARoundClimberKeepsHisHoldWhenHeTurnsBackInABend(float bend)
    {
        for (int delay = 0; delay < 30; delay++)
        {
            GERecord current = GE(0, GEKind.LG, V(-400f, 0f, 224f), V(400f, 0f, 224f));
            GERecord other = GE(1, GEKind.LG, V(400f, 0f, 224f), V(800f, bend, 224f));
            TestSBasePawn pawn = Hang(current, other, out Scene scene);
            int left = delay;
            for (int i = 0; i < 300 && left >= 0; i++)
            {
                Shimmy(pawn, 80f);
                scene.Step(1);
                if (pawn.ZipP1 != current.P0 || pawn.ZipP2 != current.P1) left--;
            }

            Assert.True(left < 0, "he never came to the next ledge");
            for (int i = 0; i < 60; i++)
            {
                Shimmy(pawn, -80f);
                scene.Step(1);
                Assert.True(pawn.Physics == EPhysics.PHYS_Ledge, $"fell {i} ticks after turning back at {delay}");
            }
        }
    }

    /// <summary>A ledge too short for both end distances used to push him to and fro on every tick.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASpyHangsStillOnAShortLedge(bool round)
    {
        GERecord shortOne = GE(0, GEKind.LG, V(-32f, 0f, 224f), V(32f, 0f, 224f));
        Scene scene = Scene.Create(Floor().Build(), ges: [shortOne], roundClimber: round);
        TestSBasePawn pawn = Hang(scene, shortOne, 10f);
        scene.Step(30);
        FVector rest = pawn.Location;
        for (int i = 0; i < 20; i++)
        {
            scene.Step(1);
            Assert.True((pawn.Location - rest).Size() < 0.1f, $"{rest} then {pawn.Location}");
        }

        Assert.Equal(EPhysics.PHYS_Ledge, pawn.Physics);
        Assert.InRange(pawn.Location.X, -1f, 1f);
    }

    /// <summary>A corner can end past the end of a short ledge (CpusS, beside GE277). He is drawn onto it.</summary>
    [Fact]
    public void ASpyPastTheEndOfAShortLedgeIsDrawnOntoIt()
    {
        GERecord shortOne = GE(0, GEKind.LG, V(0f, 0f, 224f), V(32f, 0f, 224f)), beside = GE(1, GEKind.LG, V(20f, 0f, 224f), V(400f, 0f, 224f));
        Scene scene = Scene.Create(Floor().Build(), ges: [shortOne, beside]);
        TestSBasePawn pawn = Hang(scene, shortOne, 42f);
        scene.Step(30);
        Assert.Equal(EPhysics.PHYS_Ledge, pawn.Physics);
        Assert.InRange(pawn.Location.X, 15f, 17f);
    }

    /// <summary>Two ledges that run on are held as one. The server takes that line from the owner, and no other.</summary>
    [Fact]
    public void TheServerKnowsTheLineOfTwoLedgesThatRunOn()
    {
        GERecord current = GE(0, GEKind.LG, V(-400f, 0f, 224f), V(400f, 0f, 224f));
        GERecord other = GE(1, GEKind.LG, V(410f, 12.3f, 224f), V(800.4f, 12.3f, 224f));
        TestSBasePawn owner = Hang(current, other, out Scene scene);
        for (int i = 0; i < 300 && owner.ZipP1 == current.P0 && owner.ZipP2 == current.P1; i++)
        {
            Shimmy(owner, 80f);
            scene.Step(1);
        }

        FVector p1 = Rounded(owner.ZipP1), p2 = Rounded(owner.ZipP2);
        TestSBasePawn server = Hang(current, other, out Scene there);
        Assert.True(there.Driver.HeldOrLengthenedLedge(server, ref p1, ref p2, 1.8f));
        Assert.Equal(owner.ZipP1, p1);
        Assert.Equal(owner.ZipP2, p2);

        FVector far = p2 + V(40f, 0f, 0f), high = p1 + V(0f, 0f, 30f);
        Assert.False(there.Driver.HeldOrLengthenedLedge(server, ref p1, ref far, 1.8f));
        Assert.False(there.Driver.HeldOrLengthenedLedge(server, ref high, ref p2, 1.8f));

        static FVector Rounded(FVector v) => V(System.MathF.Round(v.X), System.MathF.Round(v.Y), System.MathF.Round(v.Z));
    }

    private static TestSBasePawn Hang(GERecord held, GERecord other, out Scene scene)
    {
        scene = Scene.Create(Floor().Build(), ges: [held, other], roundClimber: true);
        return Hang(scene, held, 300f);
    }

    private static TestSBasePawn Hang(Scene scene, GERecord held, float x)
    {
        TestSBasePawn pawn = scene.SpawnSpy(V(x, -39f, 107f), EPhysics.PHYS_Ledge, new TestController(), new FRotator(0, 16384, 0));
        pawn.ZipP1 = held.P0;
        pawn.ZipP2 = held.P1;
        pawn.m_CurrentArmsZone = pawn.m_LedgeGrabArmsZone;
        pawn.m_CurrentArmsRadius = pawn.m_LedgeGrabArmsRadius;
        return pawn;
    }

    private static void Shimmy(TestSBasePawn pawn, float speed)
    {
        pawn.Rotation.GetAxes(out _, out FVector right, out _);
        pawn.Acceleration = right * (right.X > 0f ? speed : -speed);
    }

    /// <summary>He can hang under something low. He gets out from there again, and no further in.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASpyLeavesAPlaceWithoutHeadRoom(bool round)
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

        for (int i = 0; i < 30; i++)
        {
            pawn.Acceleration = V(80f, 0f, 0f);
            scene.Step(1);
        }

        Assert.InRange(pawn.Location.X, 299f, 301f);
        for (int i = 0; i < 60; i++)
        {
            pawn.Acceleration = V(-80f, 0f, 0f);
            scene.Step(1);
        }

        Assert.True(pawn.Location.X < 290f);
    }

    /// <summary>
    /// Ledges in line are held as one, which is no ledge of the map. Its far end used to lead nowhere, and a spy at rest
    /// at the end could not go on. The server takes each line.
    /// </summary>
    [Fact]
    public void ASpyGoesOnFromLedgesThatWereJoined()
    {
        GERecord[] ledges =
        [
            GE(0, GEKind.LG, V(0f, 0f, 224f), V(300f, 0f, 224f)),
            GE(1, GEKind.LG, V(301.5f, 0f, 224f), V(360f, 0f, 224f)),
            GE(2, GEKind.LG, V(700f, 0f, 224f), V(360f, 0f, 224f)),
            GE(3, GEKind.LG, V(700f, 0f, 224f), V(700f, -400f, 224f)),
        ];
        Scene scene = Scene.Create(Floor().Build(), ges: ledges);
        TestSBasePawn pawn = Hang(scene, ledges[0], 264f);
        TestSBasePawn server = Hang(Scene.Create(Floor().Build(), ges: ledges), ledges[0], 264f);
        var controller = (TestController)pawn.Controller!;
        int joined = 0;
        for (int i = 0; i < 600 && controller.ChangeLedges == 0; i++)
        {
            (FVector, FVector) line = (pawn.ZipP1, pawn.ZipP2);
            Shimmy(pawn, 80f);
            scene.Step(1);
            Assert.Equal(0, controller.NoGEs);
            if (line == (pawn.ZipP1, pawn.ZipP2)) continue;
            joined++;
            FVector p1 = pawn.ZipP1, p2 = pawn.ZipP2;
            Assert.True(server.XLevel.PhysicsDriver is OpenScct.Physics.Movement.PhysicsDriver driver && driver.HeldOrLengthenedLedge(server, ref p1, ref p2, 1.8f));
            (server.ZipP1, server.ZipP2) = (p1, p2);
        }

        Assert.Equal(2, joined);
        Assert.Equal(1, controller.ChangeLedges);
        FVector start = V(0f, 0f, 224f), corner = V(700f, 0f, 224f), beyond = V(900f, 0f, 224f);
        Assert.True(((OpenScct.Physics.Movement.PhysicsDriver)server.XLevel.PhysicsDriver!).HeldOrLengthenedLedge(server, ref start, ref corner, 1.8f));
        Assert.False(((OpenScct.Physics.Movement.PhysicsDriver)server.XLevel.PhysicsDriver!).HeldOrLengthenedLedge(server, ref start, ref beyond, 1.8f));
    }

    /// <summary>The hands can rest in the small gap between two joined ledges.</summary>
    [Fact]
    public void ASpyKeepsHisHoldInTheGapOfAJoint()
    {
        GERecord left = GE(0, GEKind.LG, V(-300f, 0f, 224f), V(0f, 0f, 224f)), right = GE(1, GEKind.LG, V(1.8f, 0f, 224f), V(300f, 0f, 224f));
        Scene scene = Scene.Create(Floor().Build(), ges: [left, right]);
        TestSBasePawn pawn = Hang(scene, left, 0.9f);
        pawn.ZipP2 = right.P1;
        scene.Step(30);
        Assert.Equal(0, ((TestController)pawn.Controller!).NoGEs);
        Assert.InRange(pawn.Location.X, 0.8f, 1f);
    }

    /// <summary>A floor right under his feet is no reason to let go, when rounding alone takes him into it.</summary>
    [Theory]
    [InlineData(0.003f, false)]
    [InlineData(20f, true)]
    public void ASpyLetsGoOnlyWhenHisPlaceIsBlocked(float above, bool letsGo)
    {
        GERecord ledge = GE(0, GEKind.LG, V(-400f, 0f, 224f), V(400f, 0f, 224f));
        var map = Floor();
        map.AddBox(V(-400f, -100f, 0f), V(400f, 0f, 19.5f + above));
        Scene scene = Scene.Create(map.Build(), ges: [ledge]);
        TestSBasePawn pawn = Hang(scene, ledge, 0f);
        pawn.Location = V(0f, -39f, 107f + above);
        scene.Step(1);
        Assert.Equal(letsGo, ((TestController)pawn.Controller!).NoGEs > 0);
    }

    /// <summary>A pipe is in reach up to 46 aside and 16 in front of the arms.</summary>
    [Theory]
    [InlineData(40f, 0f, true)]
    [InlineData(50f, 0f, false)]
    [InlineData(0f, 20f, false)]
    public void ASpyGoesFromALedgeToThePipeBesideHim(float aside, float ahead, bool takesIt)
    {
        GERecord ledge = GE(0, GEKind.LG, V(-400f, 0f, 224f), V(400f, 0f, 224f));
        GERecord pipe = GE(1, GEKind.PIPE, V(aside, ahead - 2f, 0f), V(aside, ahead - 2f, 400f), V(aside, -10f, 0f));
        Scene scene = Scene.Create(Floor().Build(), ges: [ledge, pipe]);
        TestSBasePawn pawn = Hang(scene, ledge, 0f);
        pawn.Acceleration = V(0.5f, 0f, 0f);
        scene.Step(1);
        Assert.Equal(takesIt ? 1 : 0, ((TestController)pawn.Controller!).TopPipes);
    }
}
