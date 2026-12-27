using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>Merc bots and their own side's frags.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class MercBlastTests
{
    /// <summary>A live frag, his own or a mate's, lies 150 to 350 uu from him: he is out of its reach when it goes off.</summary>
    [Theory]
    [InlineData("TestBox", true)]
    [InlineData("TestBox", false)]
    [InlineData("FAC05", false)]
    [InlineData("BNK11", true)]
    public void AMercRunsFromAFragBesideHim(string map, bool own)
    {
        var lines = new List<string>();
        for (int i = 0; i < 6; i++)
        {
            using BotScene s = BotScene.Start(mercs: 2, map: map);
            Assert.True(s.Pair(700f, 1400f, i));
            SBasePawn merc = s.Merc.Pawn!, mate = s.Mercs[1].Pawn!;
            FVector beside = merc.Location + new FVector(0f, 0f, -60f);
            SBasePawn thrower = own ? merc : mate;
            var frag = s.World.Level.SpawnActor(new SProjFrag(), Beside(s, merc, i, beside), default, thrower, thrower)!;
            frag.Velocity = default;
            float start = s.Now, near = (frag.Location - merc.Location).Size();
            int health = merc.Health;
            s.Release(s.Merc);
            // What the frag itself does to him (it may set off a barrel beside him as well).
            int damage = 0;
            float away = 0f;
            s.Until(() =>
            {
                if (frag.bDeleteMe) return true;
                away = (frag.Location - merc.Location).Size();
                damage = Reaches(s, frag, merc) ? frag.DamageAt(away) : 0;
                return false;
            }, 4f);
            s.Step(0.2f);
            lines.Add($"{map} own {own} {i}: frag at {near:F0} uu, off after {s.Now - start:F1} s at {away:F0} uu, damage {damage}, health {health} -> {merc.Health}");
        }

        AiTestKit.SaveReport($"merc-frag-{map}-{own}", string.Join('\n', lines));
        int hurt = lines.Count(l => !l.Contains("damage 0,"));
        Assert.True(hurt == 0, string.Join('\n', lines));
    }

    private static bool Reaches(BotScene s, SProjFrag frag, SBasePawn pawn)
    {
        float h = 0.9f * pawn.CollisionHeight;
        return new[] { 0f, h, -h }.Any(z => s.World.LineOpen(frag.Location, pawn.Location + new FVector(0f, 0f, z)));
    }

    /// <summary>
    /// He does not throw at a place where a mate stands, walks to, or (a bot) has planned to be when the frag goes off.
    /// </summary>
    [Fact]
    public void AMateOnHisWayToThePlaceForbidsTheThrow()
    {
        using BotScene s = BotScene.Start(mercs: 2);
        Assert.True(s.Pair(1000f, 2000f, 2));
        SBasePawn merc = s.Merc.Pawn!, spy = s.Spy.Pawn!, mate = s.Mercs[1].Pawn!;
        FVector target = spy.Location, side = (merc.Location - target).SafeNormal();
        s.Mercs[1].Brain!.Follower.Clear();
        mate.SetLocation(target - (side * 5000f));
        mate.Velocity = default;
        Assert.True(s.MercBrain.GrenadeBlastClear(target));
        mate.SetLocation(target + (side * 300f));
        Assert.False(s.MercBrain.GrenadeBlastClear(target));
        mate.SetLocation(target + (side * 850f));
        Assert.True(s.MercBrain.GrenadeBlastClear(target));
        mate.Velocity = side * -AiK.RunSpeed;
        Assert.False(s.MercBrain.GrenadeBlastClear(target));
        mate.Velocity = side * AiK.RunSpeed;
        Assert.True(s.MercBrain.GrenadeBlastClear(target));
    }

    private static FVector Beside(BotScene s, SBasePawn merc, int pick, FVector fallback)
    {
        for (int n = 0; n < 16; n++)
        {
            FVector ray = new FRotator(0, (pick * 9000) + (n * 4096), 0).Vector();
            FVector at = merc.Location + (ray * (180f + (pick * 25f)));
            if (s.World.LineOpen(merc.Location, at)) return at - new FVector(0f, 0f, 60f);
        }

        return fallback;
    }
}
