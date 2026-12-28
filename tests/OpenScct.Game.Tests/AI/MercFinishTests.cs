using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>A knocked-out spy is dead before he gets up: the finishing move where the game takes it, bullets elsewhere.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class MercFinishTests
{
    /// <summary>A merc who saw the spy go down kills him in the 7 s he lies there, whatever the distance and the angle.</summary>
    [Theory]
    [InlineData(MapCatalogNames.TestBox)]
    [InlineData("FAC05")]
    [InlineData("BNK11")]
    public void ADownedSpyIsKilledBeforeHeGetsUp(string map)
    {
        var lines = new List<string>();
        int moves = 0, shot = 0, up = 0;
        for (int i = 0; i < 8; i++)
        {
            using BotScene s = BotScene.Start(map: map);
            // Half of them a few steps away, where the finishing move is the quicker way.
            Assert.True(s.Pair(100f, i % 2 == 0 ? 280f : 600f, i, maxStep: 40f), $"scene {i}: no pair of places");
            Assert.True(s.KnockOut(s.Spy));
            SBasePawn spy = s.Spy.Pawn!;
            float down = s.Now;
            bool move = false;
            s.Seen();
            s.Release(s.Merc);
            s.Until(() =>
            {
                move |= s.Merc.Controller.GetStateName() == new Name("s_TerminatePawn");
                return spy.Health <= 0 || !spy.bLyingOnGround;
            }, 12f);
            bool dead = spy.Health <= 0;
            if (!dead) up++;
            else if (move) moves++;
            else shot++;
            lines.Add($"{map} {i}: {(dead ? move ? "finished" : "shot" : "GOT UP")} after {s.Now - down:F1} s");
        }

        lines.Add($"{map}: finishing move {moves}, shot {shot}, got up {up}");
        AiTestKit.SaveReport("merc-finish-" + map, string.Join('\n', lines));
        Assert.True(up == 0, string.Join('\n', lines));
        Assert.True(moves > 0, "the finishing move never went through\n" + string.Join('\n', lines));
    }

    /// <summary>With a clear shot at the body he stands and shoots: no run across the open to it.</summary>
    [Fact]
    public void ADownedSpyInTheOpenIsShotFromWhereTheMercStands()
    {
        int clear = 0;
        for (int i = 0; i < 10; i++)
        {
            using BotScene s = BotScene.Start();
            // Farther off he does not make out a body in the dark (MercAiK.FallSeenRange).
            Assert.True(s.Pair(420f, 650f, i, maxStep: 40f), $"scene {i}: no pair of places");
            Assert.True(s.KnockOut(s.Spy));
            SBasePawn spy = s.Spy.Pawn!;
            FVector stood = s.Merc.Pawn!.Location;
            // Behind a step, or beside a dropped disk, he has to walk. He is killed all the same.
            var gun = (SWeaponDefense)s.Merc.Pawn!.MyWeapon!;
            FVector body = AiObservedPose.Capture(spy).Body;
            bool open = !s.World.Collision.LineCheck(out OpenScct.Physics.Collision.FCheckResult hit, s.Merc.Pawn, body, gun.GetFireStart(), default,
                OpenScct.Game.Combat.TraceHitZones.WorldFlags) || (hit.Location - body).Size() < 20f;
            if (open) clear++;
            float walked = 0f;
            s.Seen();
            s.Release(s.Merc);
            s.Until(() =>
            {
                walked = System.MathF.Max(walked, (s.Merc.Pawn!.Location - stood).Size());
                return spy.Health <= 0 || !spy.bLyingOnGround;
            }, 12f);
            Assert.True(spy.Health <= 0, $"scene {i}: he got up from {(spy.Location - s.Merc.Pawn!.Location).Size():F0} uu, walked {walked:F0}, {s.Merc.Memory.Find(spy)?.BodyVisible} {s.Merc.Memory.Find(spy)?.Pose}, {s.Merc.Status}");
            if (!open) continue;
            Assert.True(walked < 200f, $"scene {i}: walked {walked:F0} uu, {s.Merc.Status}");
            Assert.True(s.MercBrain.GunFinishes > 0, $"scene {i}: {s.Merc.Status}");
        }

        Assert.True(clear >= 5, $"only {clear} clear shots staged");
    }

    /// <summary>A second spy far off who looks elsewhere does not save the one on the floor. One who faces the merc does.</summary>
    [Theory]
    [InlineData(false, MercAi.GFinish)]
    [InlineData(true, MercAi.GEngage)]
    public void AFarSpyWhoLooksAwayDoesNotSaveTheOneOnTheFloor(bool faces, int expected)
    {
        using BotScene s = BotScene.Start(spies: 2);
        Assert.True(s.Pair(420f, 700f, 2, maxStep: 40f));
        Assert.True(s.KnockOut(s.Spy));
        SBasePawn merc = s.Merc.Pawn!, other = s.Spies[1].Pawn!;
        FVector away = (s.Spy.Pawn!.Location - merc.Location).SafeNormal();
        FVector at = merc.Location + (away * 1200f);
        int yaw = NavFollower.YawTo(at, merc.Location) + (faces ? 0 : 32768);
        s.Seen();
        s.Merc.Memory.Observe(other, new AiSighting(true, 1f, 1200f, 1f, true), s.Now, 1f, s.Merc.Difficulty);
        AiContact c = s.Merc.Memory.Find(other)!;
        c.Position = at;
        c.Pose = AiObservedPose.Capture(other) with { Position = at, Rotation = new FRotator(0, yaw & 0xFFFF, 0) };
        var plan = new AiPlan();
        s.Merc.Brain!.Think(s.Now + 1f, ref plan);
        Assert.Equal(expected, s.Merc.Brain.Goal);
    }

    /// <summary>A bullet straight at the point the merc aims at strikes the lying body, whichever way he lies.</summary>
    [Fact]
    public void TheAimAtALyingSpyIsOnHisBody()
    {
        for (int i = 0; i < 8; i++)
        {
            using BotScene s = BotScene.Start();
            Assert.True(s.Pair(100f, 600f, i, maxStep: 40f));
            Assert.True(s.KnockOut(s.Spy));
            var gun = (SWeaponDefense)s.Merc.Pawn!.MyWeapon!;
            FVector eye = gun.AimRay(default).Start;
            FVector aim = AiObservedPose.Capture(s.Spy.Pawn!).Body;
            var hit = OpenScct.Game.Combat.CombatServices.HitZones(gun).TraceBone(gun, eye + (aim - eye).SafeNormal() * 5000f, eye, true);
            Assert.True(ReferenceEquals(hit.Actor, s.Spy.Pawn), $"scene {i}: the aim misses him");
        }
    }

    /// <summary>The finishing move broken off (nobody can take it here): he shoots instead of pressing Use for ever.</summary>
    [Fact]
    public void ARefusedFinishingMoveIsFollowedByBullets()
    {
        using BotScene s = BotScene.Start();
        Assert.True(s.Pair(150f, 220f, 1));
        Assert.True(s.KnockOut(s.Spy));
        SBasePawn spy = s.Spy.Pawn!;
        s.Seen();
        s.Release(s.Merc);
        Name approach = new("s_TerminatePawn_ReposBegin");
        // Every approach is stopped where it starts, as by a body or a prop in the way.
        s.Until(() =>
        {
            if (s.Merc.Controller.GetStateName() == approach && s.Merc.Pawn is { } merc) merc.fPhysReposLinearSpeed = 0f;
            return spy.Health <= 0 || !spy.bLyingOnGround;
        }, 12f);
        Assert.Equal(1, s.MercBrain.Terminates);
        Assert.True(spy.Health <= 0, "the spy got up");
    }
}

/// <summary>Map names usable in attributes.</summary>
internal static class MapCatalogNames
{
    public const string TestBox = OpenScct.Server.MapCatalog.TestBox;
}
