using OpenScct.Content.Collision;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using OpenScct.Physics.Movement;
using Xunit;

namespace OpenScct.Game.Tests.Objectives;

// spec/objectives/disk-flag.md "OpenSCCT reach test"; interaction-system.md rule 22.
public sealed class InteractionReachTests
{
    // A Story disk facing +X with a shelf front 30 uu before it, as in MUS08's storage room.
    private static (ObjWorld W, SFlag Flag) Shelf()
    {
        var w = new ObjWorld();
        SFlag? flag = null;
        var objective = new SObjective();
        w.Load(x =>
        {
            flag = x.Place(new SFlag { fInteractionRadius = 50f, fInteractionHeight = 30f }, default);
            objective.Triggers.Add(flag);
            x.Place(objective, default);
        });
        objective.Reset();
        var builder = new CollisionDataBuilder();
        builder.AddBox(new FVector(28f, -60f, -10f), new FVector(30f, 60f, 10f));
        w.Level.SetService<ICollisionWorld>(CollisionWorld.Build(builder.Build()));
        return (w, flag!);
    }

    [Fact]
    public void A_story_disk_behind_a_shelf_front_can_be_taken_from_its_open_side_only()
    {
        var (w, flag) = Shelf();
        TestPC front = w.AddPlayer(true, new FVector(67f, 0f, 0f), new FRotator(0, 32768, 0));
        ObjWorld.Touch(front, flag.PickupInteraction!);
        InteractionMenuRules.InteractionInit(front, flag.PickupInteraction!, 0);
        Assert.True(front.IsInState(K.s_FlagAndDropZone_GoTo));
    }

    [Fact]
    public void The_same_disk_from_behind_the_shelf_front_stays_refused()
    {
        var (w, flag) = Shelf();
        // A wall over the disk's back half: the player behind it sees neither the disk nor its stand spot.
        var builder = new CollisionDataBuilder();
        builder.AddBox(new FVector(-30f, -200f, -200f), new FVector(-28f, 200f, 200f));
        w.Level.SetService<ICollisionWorld>(CollisionWorld.Build(builder.Build()));
        TestPC back = w.AddPlayer(true, new FVector(-67f, 0f, 0f));
        ObjWorld.Touch(back, flag.PickupInteraction!);
        InteractionMenuRules.InteractionInit(back, flag.PickupInteraction!, 0);
        Assert.False(back.IsInState(K.s_FlagAndDropZone_GoTo));
    }

    [Theory]
    [InlineData(-5f, true)] // five units into the floor
    [InlineData(-40f, false)] // on the storey below
    public void The_pickup_look_allows_an_entry_just_inside_the_floor(float z, bool reaches)
    {
        var w = new ObjWorld();
        w.Load(_ => { });
        var builder = new CollisionDataBuilder();
        builder.AddBox(new FVector(-500f, -500f, -20f), new FVector(500f, 500f, 0f));
        w.Level.PhysicsDriver = new PhysicsDriver(CollisionWorld.Build(builder.Build()));
        TestPC spy = w.AddPlayer(true, new FVector(0f, 0f, 90f));
        Assert.Equal(reaches, InteractionReach.LineReaches(spy.Pawn!, new FVector(30f, 0f, z), spy.Pawn!.Location));
    }
}
