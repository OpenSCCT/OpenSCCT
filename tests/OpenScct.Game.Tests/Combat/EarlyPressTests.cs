using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Game.Tests.Movement;
using Xunit;
using static OpenScct.Game.Tests.Movement.MovementTestKit;

namespace OpenScct.Game.Tests.Combat;

/// <summary>Presses made slightly early: they act once when they can, and never later than their window.</summary>
public sealed class EarlyPressTests
{
    private static readonly PlayerInputFrame Use = new() { bUsing = 1 };

    private static (PawnRig Rig, RigMate Merc) Behind(float gap, int mercYaw = 0)
    {
        PawnRig rig = Rig(PawnTeam.Spy, yaw: 0);
        CombatEquipment.Install(rig.Level);
        RigMate merc = rig.AddMate(PawnTeam.Merc, new FVector(gap, 0f, 0f), mercYaw);
        rig.Hold(default, 360);
        return (rig, merc);
    }

    private static void StandAt(PawnRig rig, RigMate merc, float gap)
    {
        FVector at = rig.Pawn.Location + new FVector(gap, 0f, 0f);
        at.Z = merc.Pawn.Location.Z;
        MovementNatives.FarMoveActor(merc.Pawn, at);
    }

    [Theory]
    [InlineData(5, true)]
    [InlineData(15, false)]
    public void AGrabPressedJustOutOfReachIsKeptForAMoment(int ticks, bool grabs)
    {
        (PawnRig rig, RigMate merc) = Behind(200f);

        rig.Step(Use);
        rig.Hold(default, ticks);
        Assert.Null(rig.Pawn.m_AttackTarget);
        StandAt(rig, merc, 100f);
        rig.Hold(default, 3);

        Assert.Same(grabs ? merc.Pawn : null, rig.Pawn.m_AttackTarget);
    }

    [Fact]
    public void AKeptGrabPressNeverBecomesAnElbow()
    {
        (PawnRig rig, RigMate merc) = Behind(200f, 32768);

        rig.Step(Use);
        StandAt(rig, merc, 100f);
        rig.Hold(default, 12);

        Assert.Null(rig.Pawn.m_AttackTarget);
        Assert.Equal(0f, rig.Controller.fLastElbowAttackTime);
        Assert.Equal(MovementStateNames.s_PlayerWalkingSt0H, rig.Controller.GetStateName());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFinishPressedDuringTheCatchActsOnceWhenTheSpyHolds(bool fire)
    {
        (PawnRig rig, RigMate merc) = Behind(100f);
        // Use stays down from the press that began the grab: that is no second press.
        rig.Step(Use);
        for (int i = 0; i < 300 && !rig.Controller.IsInState("s_GrabbingPlayer_RealBegin"); i++) rig.Step(Use);
        rig.Step(default);
        if (fire)
        {
            rig.Controller.eventFire(0f);
        }
        else
        {
            rig.Step(Use);
        }

        Assert.Equal(new Name("s_GrabbingPlayer_RealBegin"), rig.Controller.GetStateName());
        for (int i = 0; i < 300 && merc.Controller.IsInState("s_GrabbedByPlayer"); i++) rig.Step(default);
        rig.Hold(default, 120);

        Assert.Equal(fire ? 49 : 0, merc.Pawn.Health);
    }

    [Fact]
    public void AUseKeyHeldFromTheGrabDoesNotBreakTheNeck()
    {
        (PawnRig rig, RigMate merc) = Behind(100f);
        for (int i = 0; i < 300 && !rig.Controller.IsInState("s_GrabbingPlayer"); i++) rig.Step(Use);
        rig.Hold(Use, 60);

        Assert.Equal(new Name("s_GrabbingPlayer"), rig.Controller.GetStateName());
        Assert.Equal(100, merc.Pawn.Health);
    }

    [Theory]
    [InlineData("GrabLedge", true)]
    [InlineData("s_GrabPipe", true)]
    [InlineData("s_GrabPipe", false)]
    public void ADropPressedDuringTheCatchClipActsWhenItEnds(string clip, bool press)
    {
        PawnRig rig = Rig(PawnTeam.Spy);
        SPlayerController pc = rig.Controller;
        pc.GotoState(new Name(clip));
        // The stance he came with is no press.
        pc.bCrouchWithRoll = true;
        pc.eventPlayerMove(Sim.DeltaTime);
        pc.bCrouchWithRoll = press;
        pc.eventPlayerMove(Sim.DeltaTime);
        pc.eventPlayerMove(Sim.DeltaTime);
        Assert.Equal(new Name(clip), pc.GetStateName());

        pc.StateNode.AnimEnd(pc, 0);
        pc.eventPlayerMove(Sim.DeltaTime);

        Assert.Equal(press, pc.IsInState(MovementStateNames.s_PlayerJump));
    }

    [Fact]
    public void APressFromACatchThatFailedIsForgotten()
    {
        PawnRig rig = Rig(PawnTeam.Spy);
        SPlayerController pc = rig.Controller;
        pc.GotoState(MovementStateNames.GrabLedge);
        pc.eventPlayerMove(Sim.DeltaTime);
        pc.bCrouchWithRoll = true;
        pc.eventPlayerMove(Sim.DeltaTime);

        pc.GotoState(MovementStateNames.s_PlayerWalkingSt0H);
        rig.Hold(default, 10);
        pc.GotoState(MovementStateNames.OnLedge);
        pc.eventPlayerMove(Sim.DeltaTime);

        Assert.Equal(MovementStateNames.OnLedge, pc.GetStateName());
    }
}
