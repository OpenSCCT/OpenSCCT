using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>What the mercs do while every spy is dead (docs/AI.md, "Every spy is down").</summary>
[Collection(AiMatchCollection.Name)]
public sealed class MercDowntimeTests
{
    private static void Kill(BotScene s, AiController spy) => spy.Controller.PawnTakeDamage(1000, s.Merc.Pawn, spy.Pawn!.Location, default, SDamageType.SDTBase);

    [Fact]
    public void TheQuietTimeRunsFromTheLastDeathToTheFirstReturn()
    {
        using BotScene s = BotScene.Start(spies: 2, mercs: 2);
        s.World.Level.Info.Game!.GameReplicationInfo!.TimesRespawn = 10;
        Assert.Equal((2, 2, 0f), (s.World.SpiesUp, s.World.MercsUp, s.World.QuietSeconds));
        Assert.Equal(1f, s.MercBrain.GadgetShare);
        Kill(s, s.Spies[0]);
        s.Step(3f);
        Assert.Equal((1, 0f), (s.World.SpiesUp, s.World.QuietSeconds));
        Assert.Equal(0.5f, s.MercBrain.GadgetShare);
        Kill(s, s.Spies[1]);
        s.Step(0.1f);
        Assert.Equal(0, s.World.SpiesUp);
        Assert.InRange(s.World.QuietSeconds, 13f, 15f);
        float due = s.Now + s.World.QuietSeconds;
        Assert.True(s.Until(() => s.World.SpiesUp > 0, 25f), "nobody came back");
        Assert.InRange(s.Now, due - 2f, due + 2.5f);
        Assert.Equal(0f, s.World.QuietSeconds);
    }

    /// <summary>A little hurt and a little short of rounds: nothing to leave his post for, until every spy is down.</summary>
    [Fact]
    public void AMercFillsUpWhileEverySpyIsDown()
    {
        (int Ammo, int Health) Play(bool down)
        {
            using BotScene s = BotScene.Start(1, 1, AiDifficulty.For(AiSkill.Hard), 5, "Map12");
            s.World.Level.Info.Game!.GameReplicationInfo!.TimesRespawn = 30;
            var gun = (SWeaponDefense)s.Merc.Pawn!.MyWeapon!;
            gun.Ammo = gun.MaxAmmo / 2;
            // His mines are up.
            for (SGadget? g = s.Merc.Pawn.MyGadget; g is not null; g = g.MyGadget)
                if (g is SGadMultiMinesLauncher) g.Charge = 0;
            s.Merc.Pawn.Health = s.Merc.Pawn.Health * 3 / 4;
            if (down)
            {
                Kill(s, s.Spy);
                s.Step(0.1f);
                Assert.True(s.World.QuietSeconds > 30f, $"{s.World.QuietSeconds} s, {s.World.SpiesUp} up, health {s.Spy.Pawn?.Health}, {s.Spy.Controller.GetStateName()}");
            }

            s.Release(s.Merc);
            s.Step(32f);
            int[] begun = s.MercBrain.ErrandsBegun;
            return (begun[(int)AiErrand.Ammo], begun[(int)AiErrand.Health]);
        }

        Assert.Equal((0, 0), Play(down: false));
        (int ammo, int health) = Play(down: true);
        Assert.True(ammo + health > 0, $"ammo {ammo}, health {health}");
    }
}
