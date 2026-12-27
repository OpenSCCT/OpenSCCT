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
            Assert.True(s.Pair(100f, 600f, i, maxStep: 40f), $"scene {i}: no pair of places");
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
