using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>A spy bot freezes a merc with the Shocker and throws grenades at him while he cannot move.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class SpyStunComboTests
{
    private static readonly AiSighting Sure = new(true, 1f, 1f, 1f, true);

    /// <summary>In the dark he stands and shoots instead of running from the merc's eyes.</summary>
    private static void Night(BotScene s) => s.World.Light = new AiLightField([], new Dictionary<int, AiRgb> { [0] = new(0.03f, 0.03f, 0.03f) }, _ => 0);

    [Theory]
    [InlineData("SBase.SGadFlashBang", SpyGadgetAct.Flash)]
    [InlineData("SBase.SGadChaffeGrenade", SpyGadgetAct.Chaff)]
    public void AFrozenMercGetsSmokeAndAnotherGrenade(string second, SpyGadgetAct act)
    {
        string runs = string.Empty;
        for (ulong seed = 1; seed <= 6; seed++)
        {
            using BotScene s = BotScene.Start(seed: seed, difficulty: AiDifficulty.For(AiSkill.Expert) with { MeleeUse = 0f, MercIntel = 0f },
                spyGear: new BotGear(true, "", ["SBase.SGadSmokeGrenade", second]));
            Assert.True(s.Pair(400f, 540f, 3), "no open line on the map");
            Night(s);
            // With an objective in reach he would go in instead.
            foreach (SObjectiveTrigger t in s.World.Level.DynamicActors<SObjectiveTrigger>()) t.bActive = false;
            AiController spy = s.Spy;
            var brain = (SpyAi)spy.Brain!;
            var merc = s.Merc.Pawn!;
            s.Release(spy);
            float hitAt = -1f, lastThrow = -1f;
            int thrown = 0;
            bool smoked = false;
            s.Until(() =>
            {
                // His eyes stay on the merc until the shot has hit.
                if (brain.ShockHits == 0) spy.Memory.Observe(merc, Sure, s.Now, 1f, spy.Difficulty);
                else if (hitAt < 0f) hitAt = s.Now;
                if (spy.Gadgets.Combo.Count > thrown)
                {
                    thrown = spy.Gadgets.Combo.Count;
                    lastThrow = s.Now;
                    Assert.True(merc.bStickyShocking, "thrown after the shock was over");
                }

                smoked |= thrown > 0 && s.World.InSmoke(merc.Location);
                return hitAt >= 0f && s.Now - hitAt > 3.5f;
            }, 10f);
            runs += $"seed {seed}: hit {hitAt:0.0}, last throw {lastThrow:0.0}, {string.Join('+', spy.Gadgets.Combo)}, smoked {smoked}, {spy.Status}\n";
            if (thrown < 2) continue;
            Assert.Equal([SpyGadgetAct.Smoke, act], spy.Gadgets.Combo);
            Assert.True(smoked, "the smoke missed him\n" + runs);
            Assert.Equal(0, spy.Pawn!.WeaponLoaded);
            return;
        }

        Assert.Fail("no combo\n" + runs);
    }

    [Fact]
    public void WithoutGrenadesTheShockIsAllThereIs()
    {
        using BotScene s = BotScene.Start(difficulty: AiDifficulty.For(AiSkill.Expert) with { MeleeUse = 0f, MercIntel = 0f },
            spyGear: new BotGear(true, "", ["SBase.SGadHeartBeatSensor"]));
        Assert.True(s.Pair(400f, 540f, 3), "no open line on the map");
        Night(s);
        var brain = (SpyAi)s.Spy.Brain!;
        s.Release(s.Spy);
        Assert.True(s.Until(() =>
        {
            s.Spy.Memory.Observe(s.Merc.Pawn!, Sure, s.Now, 1f, s.Spy.Difficulty);
            return brain.ShockHits > 0;
        }, 15f), $"no shock: {s.Spy.Status}");
        s.Step(1f);
        Assert.Empty(s.Spy.Gadgets.Combo);
    }
}
