using System.Collections.Generic;
using System.Text;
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

/// <summary>A lift of each kind in a small level: a floor, a gallery 400 uu above it, and a cabin between them.</summary>
public sealed class LiftAiTests
{
    private const float Rise = 400f;

    [Theory]
    [InlineData(true, false, PawnTeam.Merc)]
    [InlineData(true, true, PawnTeam.Merc)]
    [InlineData(false, false, PawnTeam.Merc)]
    [InlineData(false, true, PawnTeam.Merc)]
    [InlineData(true, true, PawnTeam.Spy)]
    [InlineData(false, true, PawnTeam.Spy)]
    public void ABotCallsTheCabinAndRidesUp(bool slift, bool away, PawnTeam team)
    {
        LiftScene scene = LiftScene.Create(slift, away, team);
        string trace = scene.Walk(V(0f, -250f, Rise), 45f);
        Assert.True(scene.Lift.Rides == 1 && NavFollower.Feet(scene.Rig.Pawn).Z > Rise - 20f, trace);
    }

    [Fact]
    public void ALiftThatDoesNotComeIsGivenUp()
    {
        LiftScene scene = LiftScene.Create(slift: false, away: true, PawnTeam.Merc);
        foreach (SInterrupteur button in scene.Buttons) button.TriggerInteraction!.bUsable = false;
        string trace = scene.Walk(V(0f, -250f, Rise), 30f);
        Assert.True(scene.Lift.GivenUp > 0 && !scene.Lift.Busy, trace);
        Assert.NotEmpty(scene.World.BadLinks(scene.Spy));
    }

    [Fact]
    public void NobodyWalksIntoTheShaft()
    {
        LiftScene scene = LiftScene.Create(slift: false, away: true, PawnTeam.Merc);
        Assert.True(scene.Route.SetGoal(scene.Rig.Pawn, V(0f, -250f, 0f)));
        NavLift lift = Assert.Single(scene.World.Lifts(scene.Spy));
        Assert.DoesNotContain(scene.Route.Path, step => lift.InShaft(step.Point));
    }

    /// <summary>A landing door that stands open is no new way: the shaft behind it stays shut.</summary>
    [Fact]
    public void AnOpenLandingDoorIsNoWayThroughTheShaft()
    {
        LiftScene scene = LiftScene.Create(slift: false, away: true, PawnTeam.Merc, door: true);
        Assert.NotEmpty(scene.World.SensorDoors(scene.Spy)!.Of(scene.Door!)!.Faces);
        scene.Door!.KeyNum = scene.Door.PrevKeyNum = 1;
        Assert.True(scene.Door.SetLocation(scene.Door.BasePos + scene.Door.KeyPos[1]));
        scene.Rig.Step(default);
        scene.World.BeginTick();
        FVector goal = V(40f, -250f, 0f);
        Assert.True(scene.Route.SetGoal(scene.Rig.Pawn, goal));
        var plan = new AiPlan();
        scene.Bot.Brain!.Doors.Steer(scene.World.Now, ref plan);
        Assert.True(scene.Route.SetGoal(scene.Rig.Pawn, goal));
        NavLift lift = Assert.Single(scene.World.Lifts(scene.Spy));
        Assert.DoesNotContain(scene.Route.Path, step => lift.InShaft(step.Point));
    }

    private sealed record LiftScene(PawnRig Rig, AiWorld World, AiController Bot, List<SInterrupteur> Buttons, bool Spy)
    {
        public Mover? Door { get; private init; }

        public LiftAi Lift => Bot.Brain!.Lifts;

        public NavFollower Route => Bot.Brain!.Follower;

        public static LiftScene Create(bool slift, bool away, PawnTeam team, bool door = false)
        {
            CollisionDataBuilder level = Floor();
            level.AddBox(V(-300f, -400f, Rise - 64f), V(300f, -64f, Rise));
            float down = away ? Rise : 0f;
            level.AddBoxHullCollider(ColliderKind.Mover, "Cabin", CollisionDataBuilder.WorldFlags, V(-60f, -56f, -4f), V(60f, 56f, 4f));
            if (door) level.AddBoxHullCollider(ColliderKind.Mover, "Door", CollisionDataBuilder.WorldFlags, V(-60f, 58f, 0f), V(60f, 64f, 200f));
            PawnRig rig = AiTestKit.Rig(level, null, V(-40f, 220f, 0f), team);
            Mover made = slift ? new SLift() : new Mover { InitialState = "TriggerToggle" };
            made.bStatic = made.bNoDelete = false;
            made.Tag = "Lift";
            made.MoveTime = 2f;
            made.KeyNum = made.PrevKeyNum = away ? (byte)1 : (byte)0;
            made.KeyPos[1] = V(0f, 0f, Rise);
            Mover cabin = rig.Level.SpawnActor(made, V(0f, 0f, down), default)!;
            cabin.BasePos = default;
            Mover? leaf = null;
            if (door)
            {
                var shut = new Mover { InitialState = "TriggerToggle", bStatic = false, bNoDelete = false, Tag = "LandingDoor" };
                shut.KeyPos[1] = V(0f, 0f, 250f);
                leaf = rig.Level.SpawnActor(shut, default, default)!;
            }

            // One outside at each floor and two in the cabin.
            SInterrupteur[] buttons =
            [
                Button(rig, V(110f, 90f, 110f), null), Button(rig, V(110f, -90f, Rise + 110f), null),
                Button(rig, V(50f, 0f, down + 110f), cabin), Button(rig, V(-50f, 0f, down + 110f), cabin),
            ];
            if (cabin is SLift sl)
            {
                sl.DoorsAndSwitches.Add(new FDoorsAndSwitchesForOneKey { Doors = [], Switches = [buttons[0], buttons[2]] });
                sl.DoorsAndSwitches.Add(new FDoorsAndSwitchesForOneKey { Doors = [], Switches = [buttons[1], buttons[3]] });
            }

            CollisionWorld collision = rig.Collision!;
            collision.BindLevel(rig.Level, id => id == "Cabin" ? cabin : id == "Door" ? leaf : null);
            rig.Step(default);
            bool spy = team == PawnTeam.Spy;
            FVector min = V(-256f, -380f, -100f), max = V(256f, 320f, Rise + 250f);
            var graphs = new NavGraph[2];
            var rides = new List<NavLiftRide>[] { [], [] };
            for (int side = 0; side < 2; side++)
            {
                NavGraph built = NavBuilder.Build(collision, min, max, side == 0 ? NavProfile.Spy : NavProfile.Merc, null);
                graphs[side] = NavLifts.Add(built, rig.Level, collision, side == 0, rides[side]);
            }

            var world = new AiWorld(rig.Level, collision, graphs[0], graphs[1], null);
            world.SetLifts(true, rides[0]);
            world.SetLifts(false, rides[1]);
            AiWorld.Install(world);
            var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Normal), 0);
            bot.Tick();
            return new LiftScene(rig, world, bot, [.. buttons], spy) { Door = leaf };
        }

        private static SInterrupteur Button(PawnRig rig, FVector at, Mover? cabin)
        {
            SInterrupteur button = rig.Level.SpawnActor(new SInterrupteur
            {
                bStatic = false, bNoDelete = false, Event = "Lift", UsableBy = Usable.U_BOTH, bTriggerOnceOnly = false,
                fInteractionRadius = 40f, fInteractionHeight = 100f,
            }, at, default)!;
            if (cabin is not null) button.SetBase(cabin);
            return button;
        }

        /// <summary>Walks to <paramref name="goal"/> as a brain does: the lift first, then the route.</summary>
        public string Walk(FVector goal, float seconds)
        {
            var trace = new StringBuilder();
            Assert.True(Route.SetGoal(Rig.Pawn, goal), "no plan");
            string last = string.Empty;
            for (int frame = 0; frame < seconds * Sim.Hz && !Route.Arrived && !Route.Failed && Lift.GivenUp == 0; frame++)
            {
                World.BeginTick();
                var plan = new AiPlan();
                if (!Lift.Steer(World.Now, ref plan))
                {
                    NavCommand c = Route.Steer(Rig.Pawn, World.Now, Rig.Controller.Rotation.Yaw & 0xFFFF, sneak: false);
                    plan.Keys = c.Keys;
                    plan.Yaw = c.Yaw;
                }

                if (Lift.Status != last) trace.AppendLine($"{World.Now:F1} {last = Lift.Status} at {Rig.Pawn.Location}");
                Rig.Step(new PlayerInputFrame
                {
                    BT_Up = plan.Keys.BT_Up, BT_Down = plan.Keys.BT_Down, BT_Left = plan.Keys.BT_Left, BT_Right = plan.Keys.BT_Right,
                    bUsing = plan.Keys.bUsing, FastSpeed = plan.Keys.FastSpeed,
                    View = plan.Yaw is { } yaw ? new FRotator(plan.Pitch ?? 0, yaw, 0) : null,
                });
            }

            return trace.Append($"end at {Rig.Pawn.Location} arrived {Route.Arrived} failed {Route.Failed} path {Route.Path.Count}").ToString();
        }
    }
}
