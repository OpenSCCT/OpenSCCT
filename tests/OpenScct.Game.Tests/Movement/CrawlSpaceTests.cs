using System;
using System.Collections.Generic;
using OpenScct.Content.Collision;
using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.Equipment;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Game.Svm;
using OpenScct.Physics.Collision;
using Xunit;
using static OpenScct.Game.Tests.AI.AiTestKit;

namespace OpenScct.Game.Tests.Movement;

/// <summary>A wall along X with a low opening through it (Y -100 to 100), and a spy who walks north into it.</summary>
public sealed class CrawlSpaceTests
{
    private const float Half = 100f;

    private static PawnRig Scene(PawnTeam team = PawnTeam.Spy, bool actor = true, float height = 80f, float x = 0f, float width = 128f, bool turn = false)
    {
        CollisionDataBuilder level = Floor(1200f);
        level.AddBox(V(-1200f, -Half, 0f), V(-width / 2f, Half, 400f));
        level.AddBox(V(width / 2f, -Half, 0f), V(1200f, Half, 400f));
        level.AddBox(V(-width / 2f, -Half, height), V(width / 2f, Half, 400f));
        PawnRig rig = Rig(level, null, V(x, -260f, 0f), team);
        if (actor)
        {
            Put(rig, V(0f, 0f, 0f), turn ? -16384 : 16384, 2f * Half, width, height);
        }

        return rig;
    }

    private static void Put(PawnRig rig, FVector at, int yaw, float length, float width, float height) =>
        rig.Level.SpawnActor(new CrawlSpace { Length = length, Width = width, Height = height, bNoDelete = false }, at, new FRotator(0, yaw, 0));

    private static PlayerInputFrame Push(int yaw = 16384) => new() { BT_Up = 1, View = new FRotator(0, yaw, 0), FastSpeed = true };

    private static void Run(PawnRig rig, float seconds, PlayerInputFrame input, Action? each = null)
    {
        for (int i = 0; i < seconds * Sim.Hz; i++)
        {
            rig.Step(input);
            each?.Invoke();
        }
    }

    /// <summary>Under a ceiling too low to stand up he throws from the crouch. On hands and knees he does not.</summary>
    [Theory]
    [InlineData(110f, true)]
    [InlineData(80f, false)]
    public void AQuickThrowNeedsNoRoomToStand(float height, bool thrown)
    {
        PawnRig rig = Scene(height: height, actor: height < 100f);
        CombatEquipment.Install(rig.Level);
        Loadouts.UpdateInventory(rig.Pawn, EGameMode.GM_Neutralization);
        Assert.True(rig.SetCrouched(true));
        for (int i = 0; i < 10 * Sim.Hz && MathF.Abs(rig.Pawn.Location.Y) > 20f; i++) rig.Step(Push());
        Run(rig, 3f, new PlayerInputFrame { View = new FRotator(0, 16384, 0) });
        Assert.Equal(!thrown, rig.Pawn.IsCrawling);
        Assert.False(rig.Pawn.CanUnCrouch());
        bool seen = false;
        rig.Controller.eventGadgetQuickChoice(0);
        Run(rig, 3f, new PlayerInputFrame { View = new FRotator(0, 16384, 0) }, () =>
        {
            Assert.True(rig.Pawn.bIsCrouched);
            foreach (SProjSmoke smoke in rig.Level.AllActors<SProjSmoke>()) seen = true;
        });
        Assert.Equal(thrown, seen);
        Assert.False(rig.Controller.bQuickGadgetQuery);
    }

    /// <summary>The crawl's view limits: a steeper view eases into them, and the usual ones come back with the crouch.</summary>
    [Fact]
    public void TheViewStaysLowWhileHeCrawls()
    {
        PawnRig rig = Scene();
        Assert.True(rig.SetCrouched(true));
        Assert.Equal(-9000, Crawling.ViewPitch(rig.Pawn, -8000, -9000, 0.01f));
        rig.Pawn.SetCrawling(true);
        int pitch = -9000, largest = 0;
        for (int i = 0; i < 100; i++)
        {
            int next = Crawling.ViewPitch(rig.Pawn, pitch, pitch, 0.01f);
            largest = Math.Max(largest, Math.Abs(next - pitch));
            pitch = next;
        }

        Assert.Equal(Crawling.ViewPitchMin, pitch);
        Assert.InRange(largest, 1, 200);
        Assert.Equal(Crawling.ViewPitchMax, Crawling.ViewPitch(rig.Pawn, 2900, 4000, 0.01f));
    }

    [Theory]
    [InlineData(80f, 0f, 128f, false)]
    [InlineData(100f, 0f, 128f, true)]
    [InlineData(80f, 60f, 128f, false)]
    [InlineData(80f, -8f, 74f, true)]
    public void ACrouchedSpyCrawlsThroughAndGetsUpToACrouch(float height, float x, float width, bool turn)
    {
        PawnRig rig = Scene(height: height, x: x, width: width, turn: turn);
        Assert.True(rig.SetCrouched(true));
        float fastest = 0f, lowest = 100f;
        bool crawled = false;
        Run(rig, 6f, Push(), () =>
        {
            crawled |= rig.Pawn.IsCrawling;
            if (rig.Pawn.IsCrawling)
            {
                fastest = MathF.Max(fastest, rig.Pawn.Velocity.Size2D());
                lowest = MathF.Min(lowest, rig.Pawn.Feet.Z);
            }
        });
        Assert.True(crawled, $"never crawled, at {rig.Pawn.Location} in {rig.Controller.GetStateName()}");
        Assert.InRange(fastest, Crawling.Speed * 0.9f, Crawling.Speed * 1.05f);
        Assert.InRange(lowest, -1f, 6f);
        Assert.True(rig.Pawn.Location.Y > Half + 35f && !rig.Pawn.IsCrawling && rig.Pawn.bIsCrouched, $"at {rig.Pawn.Location}, half height {rig.Pawn.CollisionHeight}");
        Assert.Equal(rig.Pawn.CrouchHeight, rig.Pawn.CollisionHeight);
        Assert.True(rig.SetCrouched(false));
        Assert.Equal(87.5f, rig.Pawn.CollisionHeight);
        Assert.Equal(rig.Pawn.MeshAboveFeet, rig.Pawn.CollisionHeight + rig.Pawn.PrePivot.Z, 2f);
    }

    [Fact]
    public void NoOtherWayIn()
    {
        foreach ((PawnTeam team, bool actor, bool crouch) in new[] { (PawnTeam.Merc, true, true), (PawnTeam.Spy, false, true), (PawnTeam.Spy, true, false) })
        {
            PawnRig rig = Scene(team, actor);
            if (crouch) rig.SetCrouched(true);
            Run(rig, 3f, Push(), () => Assert.False(rig.Pawn.IsCrawling));
            Assert.True(rig.Pawn.Location.Y < -Half, $"{team} got to {rig.Pawn.Location}");
        }
    }

    [Fact]
    public void HeStaysDownInsideWhateverHePresses()
    {
        PawnRig rig = Scene();
        rig.SetCrouched(true);
        for (int i = 0; i < 600 && rig.Pawn.Location.Y < 0f; i++) rig.Step(Push());
        Assert.True(rig.Pawn.IsCrawling);
        for (int i = 0; i < 120; i++)
        {
            rig.Step(new PlayerInputFrame
            {
                bCrouch = (byte)(i / 10 % 2), Jump = i % 20 == 0, bRoll = (byte)(i / 7 % 2), bUsing = (byte)(i / 9 % 2),
                bFireMode = (byte)(i / 11 % 2), bUseBackToWall = (byte)(i / 13 % 2),
            });
            Assert.True(rig.Pawn.IsCrawling && rig.Pawn.CollisionHeight == Crawling.HalfHeight, $"tick {i}: {rig.Controller.GetStateName()} {rig.Pawn.CollisionHeight}");
        }

        // Back out without turning round.
        rig.Step(default);
        int yaw = rig.Pawn.Rotation.Yaw & 0xFFFF;
        Run(rig, 3f, new PlayerInputFrame { BT_Down = 1, View = new FRotator(0, 16384, 0), FastSpeed = true },
            () => Assert.True(!rig.Pawn.IsCrawling || (rig.Pawn.Rotation.Yaw & 0xFFFF) == yaw));
        Assert.True(!rig.Pawn.IsCrawling && rig.Pawn.Location.Y < -Half, $"at {rig.Pawn.Location}");
    }

    [Fact]
    public void AShockInsideLeavesHimDownAndHeCrawlsOn()
    {
        PawnRig rig = Scene();
        rig.SetCrouched(true);
        for (int i = 0; i < 600 && rig.Pawn.Location.Y < 0f; i++) rig.Step(Push());
        rig.Controller.ClientStickyShock(2, true);
        Run(rig, 1f, default, () => Assert.True(rig.Pawn.CollisionHeight <= Crawling.HalfHeight, $"{rig.Controller.GetStateName()} {rig.Pawn.CollisionHeight}"));
        Run(rig, 15f, Push());
        Assert.True(rig.Pawn.Location.Y > Half + 35f && !rig.Pawn.IsCrawling, $"at {rig.Pawn.Location} in {rig.Controller.GetStateName()}");
    }

    [Theory]
    [InlineData(SDamageType.SDamage_Charged)]
    [InlineData(SDamageType.SDamage_Explosion)]
    public void ADeathInsideLeavesTheBodyInside(SDamageType type)
    {
        PawnRig rig = Scene();
        rig.SetCrouched(true);
        for (int i = 0; i < 600 && rig.Pawn.Location.Y < 0f; i++) rig.Step(Push());
        rig.Controller.fSpawnProtectionEnd = 0f;
        SGamePlayObject blast = rig.Level.SpawnActor(new SGamePlayObject
        {
            bNoDelete = false, bDamageable = true, HitPoints = 1, bCanDamageActor = true,
            DamageActorRange = 500, DamageActorPoints = 600, DamageActorType = type,
        }, rig.Pawn.Location - V(0f, 60f, 0f), default)!;
        blast.eventTakeDamage(1, null, blast.Location, default, SDamageType.SDTBase);
        Assert.True(rig.Pawn.Health <= 0, $"{rig.Pawn.Health} in {rig.Controller.GetStateName()} {rig.Pawn.Physics} at {rig.Pawn.Location} half height {rig.Pawn.CollisionHeight} blast {blast.bAlreadyDestroyed}");
        float highest = 0f;
        Run(rig, 6f, default, () => highest = MathF.Max(highest, rig.Pawn.Location.Z + rig.Pawn.CollisionHeight));
        Assert.True(highest <= 80.5f && MathF.Abs(rig.Pawn.Location.Y) < Half,
            $"top {highest}, at {rig.Pawn.Location} half height {rig.Pawn.CollisionHeight} in {rig.Controller.GetStateName()} {rig.Pawn.Physics}");
    }

    [Fact]
    public void ABotRoutesAndCrawlsThrough()
    {
        foreach (bool corner in new[] { false, true })
        {
            PawnRig rig;
            FVector goal;
            if (corner)
            {
                // In at the south, a corner in the middle of the block, out at the east.
                CollisionDataBuilder level = Floor(1000f);
                level.AddBox(V(-1000f, -150f, 80f), V(600f, 150f, 400f));
                level.AddBox(V(-1000f, -150f, 0f), V(-60f, 150f, 80f));
                level.AddBox(V(60f, -150f, 0f), V(600f, 0f, 80f));
                level.AddBox(V(-60f, 120f, 0f), V(600f, 150f, 80f));
                level.AddBox(V(570f, -1000f, 0f), V(600f, -150f, 400f));
                rig = Rig(level, null, V(0f, -300f, 0f));
                Put(rig, V(0f, -15f, 0f), 16384, 270f, 120f, 80f);
                Put(rig, V(330f, 60f, 0f), 0, 540f, 120f, 80f);
                goal = V(700f, 60f, 0f);
            }
            else
            {
                rig = Scene();
                goal = V(0f, 300f, 0f);
            }

            FVector min = V(-500f, -500f, -50f), max = V(900f, 500f, 300f);
            NavGraph spy = NavBuilder.Build(rig.Collision!, min, max, NavProfile.Spy, null);
            NavGraph merc = NavBuilder.Build(rig.Collision!, min, max, NavProfile.Merc, null);
            var ways = new List<NavCrawlWay>();
            NavGraph with = NavCrawls.Add(spy, rig.Level, rig.Collision!, spy: true, ways);
            Assert.Equal(2, ways.Count);
            Assert.Same(with, NavCrawls.Add(spy, rig.Level, rig.Collision!, spy: true, []));
            Assert.Same(merc, NavCrawls.Add(merc, rig.Level, rig.Collision!, spy: false, []));
            var world = new AiWorld(rig.Level, rig.Collision!, with, merc, null);
            world.SetCrawls(ways);
            AiWorld.Install(world);
            var follower = new NavFollower(world, spy: true);
            var trace = new List<string>();
            Assert.True(Follow(rig, follower, goal, 25f, trace) && follower.LinksDone == 1, $"corner {corner}\n" + string.Join("\n", trace));
        }
    }

    private static void Anywhere(PawnRig rig) =>
        rig.Level.SpawnActor(new CrawlSpace { bAnywhere = true, bNoDelete = false }, default, default);

    /// <summary>On a map that lets spies crawl anywhere, an opening nobody marked works at every size the body fits.</summary>
    [Theory]
    [InlineData(80f, 0f, 128f)]
    [InlineData(90f, 0f, 200f)]
    [InlineData(100f, 0f, 128f)]
    [InlineData(79f, 5f, 74f)]
    [InlineData(84f, 70f, 128f)]
    [InlineData(80f, -45f, 74f)]
    public void AnUnmarkedOpeningIsFoundWhereTheMapAllowsIt(float height, float x, float width)
    {
        PawnRig rig = Scene(actor: false, height: height, x: x, width: width);
        Anywhere(rig);
        Assert.True(rig.SetCrouched(true));
        int changes = 0;
        bool was = false;
        Run(rig, 6f, Push(), () =>
        {
            if (rig.Pawn.IsCrawling != was) changes++;
            was = rig.Pawn.IsCrawling;
        });
        Assert.True(rig.Pawn.Location.Y > Half + 35f && !rig.Pawn.IsCrawling && rig.Pawn.bIsCrouched,
            $"at {rig.Pawn.Location}, half height {rig.Pawn.CollisionHeight}");
        Assert.Equal(2, changes);
    }

    /// <summary>A thin wall, a sill to crawl over, and a push that comes in at an angle.</summary>
    [Theory]
    [InlineData(8f, 0f, 80f, 16384)]
    [InlineData(8f, 20f, 100f, 16384)]
    [InlineData(100f, 30f, 112f, 16384)]
    [InlineData(100f, 6f, 90f, 13000)]
    public void AnUnmarkedOpeningMayHaveASillOrAThinWall(float half, float sill, float top, int yaw)
    {
        CollisionDataBuilder level = Floor(1200f);
        level.AddBox(V(-1200f, -half, 0f), V(-70f, half, 400f));
        level.AddBox(V(70f, -half, 0f), V(1200f, half, 400f));
        level.AddBox(V(-70f, -half, top), V(70f, half, 400f));
        level.AddBox(V(-70f, -half, -10f), V(70f, half, sill));
        PawnRig rig = Rig(level, null, V(0f, -half - 60f, 0f));
        Anywhere(rig);
        Assert.True(rig.SetCrouched(true));
        Run(rig, 6f, Push(yaw));
        Assert.True(rig.Pawn.Location.Y > half + 35f && !rig.Pawn.IsCrawling, $"at {rig.Pawn.Location}, half height {rig.Pawn.CollisionHeight}");
    }

    [Theory]
    [InlineData(74f, 128f, true)]
    [InlineData(90f, 60f, true)]
    [InlineData(80f, 128f, false)]
    public void AnUnmarkedOpeningTooSmallOrMetStandingStaysShut(float height, float width, bool crouch)
    {
        PawnRig rig = Scene(actor: false, height: height, width: width);
        Anywhere(rig);
        if (crouch) Assert.True(rig.SetCrouched(true));
        Run(rig, 3f, Push(), () => Assert.False(rig.Pawn.IsCrawling));
        Assert.True(rig.Pawn.Location.Y < -Half);
    }

    /// <summary>He hangs from a vent with no room for a crouch. Pushing forward takes him in on hands and knees.</summary>
    [Theory]
    [InlineData(80f, true, true)]
    [InlineData(92f, true, true)]
    [InlineData(80f, false, false)]
    [InlineData(70f, true, false)]
    public void HeClimbsFromALedgeIntoALowVent(float room, bool anywhere, bool inside)
    {
        CollisionDataBuilder level = Floor(1200f);
        level.AddBox(V(-300f, 100f, 0f), V(300f, 700f, 250f));
        level.AddBox(V(-300f, 100f, 250f + room), V(300f, 700f, 900f));
        PawnRig rig = Rig(level, Doc(Ge(0, GEKind.LG, V(-300f, 100f, 250f), V(300f, 100f, 250f))), V(0f, 60f, 0f));
        if (anywhere) Anywhere(rig);
        rig.Step(new PlayerInputFrame { Jump = true });
        for (int i = 0; i < 2 * Sim.Hz && rig.Controller.GetStateName() != MovementStateNames.OnLedge; i++) rig.Step(default);
        Assert.Equal(MovementStateNames.OnLedge, rig.Controller.GetStateName());
        Run(rig, 0.3f, default);
        Run(rig, 6f, Push());
        bool isIn = rig.Pawn.Location.Y > 160f && rig.Pawn.Feet.Z > 245f;
        Assert.True(isIn == inside && rig.Pawn.IsCrawling == inside,
            $"at {rig.Pawn.Location} half height {rig.Pawn.CollisionHeight} in {rig.Controller.GetStateName()}");
    }

    /// <summary>
    /// The crouched body walks up a flight of stairs: each step is lower than a normal step up, so none of them is an
    /// opening. The low passage at the top still is.
    /// </summary>
    [Theory]
    [InlineData(16f, 32f)]
    [InlineData(24f, 24f)]
    [InlineData(30f, 40f)]
    public void ACrouchedSpyWalksUpStairsAndCrawlsOnlyInTheLowPassage(float rise, float run)
    {
        const int Steps = 8;
        float top = Steps * rise, landing = Steps * run;
        CollisionDataBuilder level = Floor(1200f);
        for (int i = 0; i < Steps; i++) level.AddBox(V(-200f, i * run, 0f), V(200f, 1200f, (i + 1) * rise));
        level.AddBox(V(-200f, landing + 200f, top + 80f), V(200f, landing + 400f, top + 400f));
        PawnRig rig = Rig(level, null, V(0f, -100f, 0f));
        Anywhere(rig);
        Assert.True(rig.SetCrouched(true));
        int onStairs = 0, inPassage = 0;
        Run(rig, 6f, Push(), () =>
        {
            if (!rig.Pawn.IsCrawling) return;
            if (rig.Pawn.Location.Y < landing + 60f) onStairs++;
            else inPassage++;
        });
        Assert.True(onStairs == 0 && inPassage > 0 && rig.Pawn.Location.Y > landing + 400f && rig.Pawn.Feet.Z > top - 5f,
            $"crawled {onStairs} ticks on the stairs and {inPassage} in the passage, ends at {rig.Pawn.Location}");
    }

    /// <summary>The frame of a wall vent stands a little over the ledge he hangs from. He is lifted over it, not over a real step.</summary>
    [Theory]
    [InlineData(2f, true)]
    [InlineData(4f, true)]
    [InlineData(20f, false)]
    public void TheFrameOfAVentDoesNotKeepHimOut(float lip, bool inside)
    {
        CollisionDataBuilder level = Floor(1200f);
        level.AddBox(V(-300f, 100f, 0f), V(300f, 700f, 250f));
        level.AddBox(V(-300f, 102f, 250f), V(300f, 108f, 250f + lip));
        level.AddBox(V(-300f, 100f, 342f), V(300f, 700f, 900f));
        PawnRig rig = Rig(level, Doc(Ge(0, GEKind.LG, V(-300f, 100f, 250f), V(300f, 100f, 250f))), V(0f, 60f, 0f));
        Anywhere(rig);
        rig.Step(new PlayerInputFrame { Jump = true });
        for (int i = 0; i < 2 * Sim.Hz && rig.Controller.GetStateName() != MovementStateNames.OnLedge; i++) rig.Step(default);
        Assert.Equal(MovementStateNames.OnLedge, rig.Controller.GetStateName());
        Run(rig, 0.3f, default);
        Run(rig, 6f, Push());
        Assert.True((rig.Pawn.Location.Y > 160f && rig.Pawn.Feet.Z > 245f) == inside,
            $"at {rig.Pawn.Location} in {rig.Controller.GetStateName()}");
    }
}
