using System.Collections.Generic;
using OpenScct.Content;
using OpenScct.Content.Collision;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Physics.Collision;
using Xunit;
using static OpenScct.Game.Tests.Movement.MovementTestKit;
using static OpenScct.Game.Tests.Movement.MovesetTestKit;

namespace OpenScct.Game.Tests.Movement;

/// <summary>
/// The fence climb on a synthetic fence (spec/movement/fence.md): a climbable panel 2 thick across y = 100, 300 high,
/// with a FENCE GE along its top; the spy runs into it facing +Y.
/// </summary>
public sealed class FenceTests
{
    private const float FenceTop = 300f;

    private static (CollisionDataBuilder Level, TraversalDoc Ges) FenceLevel(bool climbable = true)
    {
        CollisionDataBuilder b = Floor();
        ushort mat = b.AddMaterial(0, climbable ? CollisionMaterialFlags.Climbable : CollisionMaterialFlags.None);
        b.AddBox(V(-500f, 100f, 0f), V(500f, 102f, FenceTop), mat);
        return (b, Doc(Ge(0, GEKind.FENCE, V(-500f, 100f, FenceTop), V(500f, 100f, FenceTop))));
    }

    private static PawnRig FenceRig(PawnTeam team = PawnTeam.Spy, bool climbable = true)
    {
        (CollisionDataBuilder level, TraversalDoc ges) = FenceLevel(climbable);
        return GeRig(team, level, ges, V(0f, -100f, 0f));
    }

    [Fact]
    public void RunningIntoAClimbableFenceGrabsIt()
    {
        PawnRig rig = FenceRig();
        var seen = new List<Name>();
        Assert.True(StepUntil(rig, Up, MovementStateNames.OnFence, 200, seen), Seen(seen));
        Assert.Contains(MovementStateNames.GrabFence, seen);
        Assert.Equal(EPhysics.PHYS_OnVerticalPlane, rig.Pawn.Physics);
    }

    /// <summary>
    /// Wire on a low wall that sticks out in front of it: the spy hangs with his feet a little below the wall's top. The
    /// wall keeps him from the wire, not from climbing.
    /// </summary>
    [Fact]
    public void AWallUnderTheWireDoesNotStopTheClimb()
    {
        CollisionDataBuilder b = Floor();
        ushort mat = b.AddMaterial(0, CollisionMaterialFlags.Climbable);
        b.AddBox(V(-500f, 92f, 0f), V(500f, 108f, 96f));
        b.AddBox(V(-500f, 100f, 97f), V(500f, 102f, 415f), mat);
        PawnRig rig = GeRig(PawnTeam.Spy, b, Doc(Ge(0, GEKind.FENCE, V(-500f, 100f, 416f), V(500f, 100f, 416f))), V(0f, -100f, 0f));
        // Hanging as the jump leaves him: against the wall's face, 14 uu of the body under its top.
        rig.Place(V(0f, 92f - rig.Pawn.CollisionRadius - 0.5f, 82f + rig.Pawn.CollisionHeight), new FRotator(0, 16384, 0), default, false);
        rig.Pawn.SetPhysics(EPhysics.PHYS_OnVerticalPlane);
        rig.Controller.eventChangeState(MovementStateNames.OnFence);
        float z = rig.Pawn.Location.Z;
        for (int i = 0; i < 60; i++) rig.Step(Up);
        Assert.Equal(EPhysics.PHYS_OnVerticalPlane, rig.Pawn.Physics);
        Assert.True(rig.Pawn.Location.Z > z + 40f, $"climbed {rig.Pawn.Location.Z - z}");
    }

    [Fact]
    public void AFaceWithoutTheClimbableFlagIsNotGrabbed()
    {
        PawnRig rig = FenceRig(climbable: false);
        var seen = new List<Name>();
        Assert.False(StepUntil(rig, Up, MovementStateNames.GrabFence, 120, seen), Seen(seen));
    }

    [Fact]
    public void TheMercCannotClimbFences()
    {
        PawnRig rig = FenceRig(PawnTeam.Merc);
        var seen = new List<Name>();
        Assert.False(StepUntil(rig, Up, MovementStateNames.GrabFence, 120, seen), Seen(seen));
    }

    [Fact]
    public void ForwardClimbsAt120AndSidewaysToo()
    {
        PawnRig rig = FenceRig();
        Assert.True(StepUntil(rig, Up, MovementStateNames.OnFence, 200));
        rig.Hold(Up, 20);
        Assert.Equal(MovementK.FenceClimbSpeed, rig.Pawn.Velocity.Z, 1);
        float x = rig.Pawn.Location.X;
        rig.Hold(new PlayerInputFrame { BT_Right = 1 }, 30);
        Assert.Equal(MovementK.FenceClimbSpeed, rig.Pawn.Velocity.Size(), 1);
        // Facing +Y the right axis is -X.
        Assert.True(x - rig.Pawn.Location.X > 50f, $"moved {x - rig.Pawn.Location.X}");
    }

    [Fact]
    public void ClimbingToTheTopCrossesToTheFarSide()
    {
        PawnRig rig = FenceRig();
        Assert.True(StepUntil(rig, Up, MovementStateNames.OnFence, 200));
        var seen = new List<Name>();
        Assert.True(StepUntil(rig, Up, MovementStateNames.OnTopFence, 400, seen), Seen(seen));
        Assert.True(StepUntil(rig, NoInput, MovementStateNames.OnFence, 400, seen), Seen(seen));
        // Turned round on the far side of the fence.
        Assert.True(rig.Pawn.Location.Y > 102f, $"y {rig.Pawn.Location.Y}");
        Assert.Equal((16384 + 32768) & 65535, rig.Pawn.Rotation.Yaw & 65535);
    }

    [Fact]
    public void CrouchLetsGoAndClimbingDownLands()
    {
        PawnRig rig = FenceRig();
        Assert.True(StepUntil(rig, Up, MovementStateNames.OnFence, 200));
        rig.Hold(Up, 40);
        var seen = new List<Name>();
        Assert.True(StepUntil(rig, Crouch, MovementStateNames.s_PlayerWalkingSt0H, 300, seen, NoInput), Seen(seen));
        Assert.Contains(MovementStateNames.s_PlayerJump, seen);
    }

    /// <summary>
    /// Double Agent's fences have a ledge along the top and no FENCE edge. The spy goes over by the ledge where there is
    /// room, stays on the wire where something stands behind it, and the original's maps keep their own rule.
    /// </summary>
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void ALedgeAlongTheTopLeadsOver(bool round, bool wall, bool over)
    {
        CollisionDataBuilder b = Floor();
        ushort mat = b.AddMaterial(0, CollisionMaterialFlags.Climbable);
        b.AddBox(V(-500f, 100f, 0f), V(500f, 102f, 400f), mat);
        if (wall) b.AddBox(V(-500f, 110f, 0f), V(500f, 300f, 900f));
        else b.AddBox(V(-500f, 102f, 0f), V(500f, 500f, 300f));
        TraversalDoc ges = Climber(round, Ge(0, GEKind.LG, V(-500f, 100f, 400f), V(500f, 100f, 400f)),
            Ge(1, GEKind.LG, V(500f, 102f, 400f), V(-500f, 102f, 400f)));
        PawnRig rig = GeRig(PawnTeam.Spy, b, ges, V(0f, -100f, 0f));
        var seen = new List<Name>();
        Assert.True(StepUntil(rig, Up, MovementStateNames.OnFence, 200, seen), Seen(seen));
        for (int i = 0; i < 900 && rig.Pawn.Location.Y < 140f; i++)
        {
            rig.Step(Up);
            if (seen.Count == 0 || seen[^1] != rig.Controller.GetStateName()) seen.Add(rig.Controller.GetStateName());
        }

        Assert.True(rig.Pawn.Location.Y > 102f == over, $"{Seen(seen)} at {rig.Pawn.Location}");
        Assert.Equal(over, seen.Contains(MovementStateNames.OnLedge));
        if (!over) Assert.Equal(MovementStateNames.OnFence, rig.Controller.GetStateName());
    }

    /// <summary>A FENCE edge on a fence 10 deep: the round climber reaches far enough over. The original's distance is kept elsewhere.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ADeeperFenceIsCrossedOnMapsForARoundClimber(bool round, bool over)
    {
        CollisionDataBuilder b = Floor();
        ushort mat = b.AddMaterial(0, CollisionMaterialFlags.Climbable);
        b.AddBox(V(-500f, 100f, 0f), V(500f, 111f, FenceTop), mat);
        PawnRig rig = GeRig(PawnTeam.Spy, b, Climber(round, Ge(0, GEKind.FENCE, V(-500f, 105f, FenceTop), V(500f, 105f, FenceTop))),
            V(0f, -100f, 0f));
        var seen = new List<Name>();
        Assert.True(StepUntil(rig, Up, MovementStateNames.OnFence, 200, seen), Seen(seen));
        Assert.True(StepUntil(rig, Up, MovementStateNames.OnTopFence, 400, seen) == over, Seen(seen));
        if (!over) return;
        Assert.True(StepUntil(rig, NoInput, MovementStateNames.OnFence, 400, seen), Seen(seen));
        Assert.True(rig.Pawn.Location.Y > 111f, $"y {rig.Pawn.Location.Y}");
    }

    private static TraversalDoc Climber(bool round, params GERecord[] ges) => new("1.0", "test", ges) { RoundClimber = round };
}
