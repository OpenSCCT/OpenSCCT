using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>What a merc bot may know of a spy in his camo suit, or of one who sits in the dark.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class MercCloakTests
{
    private static void Cloak(BotScene s)
    {
        var spy = (SPawnAttaque)s.Spy.Pawn!;
        s.Step(0.2f);
        SpyCloak.SetActive(spy, true);
        Assert.Equal(byte.MaxValue, spy.DesiredGlassEffect);
        s.Until(() => AiSight.IsCloaked(spy), 6f);
        Assert.True(AiSight.IsCloaked(spy));
    }

    private static void KeepCharged(BotScene s) => ((SPawnAttaque)s.Spy.Pawn!).EnergyLevel = 100f;

    /// <summary>In full light, in front of him, near or far: nothing but EMF shows the suit.</summary>
    [Theory]
    [InlineData(80f, 160f)]
    [InlineData(200f, 500f)]
    [InlineData(500f, 1200f)]
    public void OnlyEmfShowsACloakedSpy(float near, float far)
    {
        using BotScene s = BotScene.Start();
        Assert.True(s.Pair(near, far, 2));
        SBasePawn merc = s.Merc.Pawn!, spy = s.Spy.Pawn!;
        FVector eye = AiSight.Eye(merc);
        FRotator view = (spy.Location - eye).Rotation();
        AiSighting Look(AiVisionMode mode) => AiSight.Look(s.World, eye, view, 90f, mode, spy, s.Merc.Difficulty);
        Assert.True(Look(AiVisionMode.Normal).Visible);
        Cloak(s);
        Assert.False(Look(AiVisionMode.Normal).Visible);
        Assert.False(Look(AiVisionMode.Motion).Visible);
        Assert.True(Look(AiVisionMode.Emf).Visible);
    }

    /// <summary>Two mercs, a spy who cloaks in front of them, no EMF: neither gets a sight or a call of him afterwards.</summary>
    [Fact]
    public void NobodyKeepsTrackOfASpyWhoCloaks()
    {
        using BotScene s = BotScene.Start(mercs: 2, rules: g => g.bAvlb_MERC_EMFVision = false);
        Assert.True(s.Pair(500f, 900f, 3));
        Cloak(s);
        s.Seen();
        SBasePawn spy = s.Spy.Pawn!;
        float hidden = s.Now;
        s.Release(s.Mercs.ToArray());
        s.Step(8f, () =>
        {
            KeepCharged(s);
            foreach (AiController merc in s.Mercs)
            {
                AiContact? c = merc.Memory.Find(spy);
                Assert.False(c is { Visible: true }, "a cloaked spy was seen");
                Assert.False(c is { Source: AiContactSource.Seen } && c.Time > hidden + 0.01f, "his place was refreshed by sight");
                Assert.False(AiSight.ModeOf(merc.Controller) == AiVisionMode.Emf, "EMF is forbidden here");
            }
        });
        // No rifle fire either. (A grenade at the place he vanished from is fair.)
        Assert.All(s.Mercs, m => Assert.Equal(0, ((MercAi)m.Brain!).Bursts));
    }

    /// <summary>
    /// A spy cloaks in the middle of a fight. The merc fires on at the place, and along the way the spy was going: close
    /// with the best aim, loosely with the worst. The spy is moved away at once: nothing comes from where he is.
    /// </summary>
    [Fact]
    public void AMercFiresAtThePlaceASpyVanishedFrom()
    {
        (float Error, float Seconds, int Shots, float Lead) Play(AiSkill skill)
        {
            float error = 0f, seconds = 0f, lead = 0f;
            int shots = 0, aims = 0;
            // Every round has its own chances: one seed for all of them is one throw of the dice.
            for (int i = 0; i < 12; i++)
            {
                using BotScene s = BotScene.Start(seed: (ulong)(9 + i), difficulty: AiDifficulty.For(skill), rules: g => g.bAvlb_MERC_EMFVision = false);
                Assert.True(s.Pair(500f, 900f, 3 + i));
                SBasePawn merc = s.Merc.Pawn!, spy = s.Spy.Pawn!;
                spy.Health = 100000;
                s.Release(s.Merc);
                if (!s.Until(() => s.Merc.Controller.bFire != 0 && s.Merc.Memory.Find(spy) is { Visible: true }, 8f)) continue;
                AiContact c = s.Merc.Memory.Find(spy)!;
                // As if he had seen him run across.
                FVector side = new FVector(0f, 0f, 1f) ^ (spy.Location - merc.Location).SafeNormal();
                SpyCloak.SetActive((SPawnAttaque)spy, true);
                FVector place = c.Position;
                spy.SetLocation(spy.Location + new FVector(0f, 0f, 4000f));
                spy.Physics = EPhysics.PHYS_None;
                c.Velocity = side * 200f;
                float start = s.Now, last = start;
                s.Step(4f, () =>
                {
                    KeepCharged(s);
                    if (s.MercBrain.BlindPoint is not { } at) return;
                    lead = System.MathF.Max(lead, (at - place) | side);
                    Assert.True((at - place).Size() < 260f, $"he knows more than he saw: {at - place}, spy {spy.Location - place}, {s.Now - start:F2} s, seen {c.Visible} {c.Source}");
                    if (merc.Controller is not SPlayerController { bFire: not 0 } pc) return;
                    last = s.Now;
                    FVector aim = pc.Rotation.Vector(), want = (at - AiSight.Eye(merc)).SafeNormal();
                    error += System.MathF.Acos(SvmMath.Clamp(aim | want, -1f, 1f)) * 57.3f;
                    aims++;
                });
                shots += s.MercBrain.VanishRuns;
                seconds += last - start;
            }

            return (aims == 0 ? 0f : error / aims, seconds, shots, lead);
        }

        var easy = Play(AiSkill.Easy);
        var expert = Play(AiSkill.Expert);
        string told = $"easy {easy}, expert {expert}";
        AiTestKit.SaveReport("merc-cloak-fire", told);
        Assert.True(easy.Shots > 0 && expert.Shots > 0, told);
        Assert.True(easy.Seconds > 0f && expert.Seconds > easy.Seconds, told);
        Assert.True(easy.Error > expert.Error * 1.5f, told);
        Assert.True(expert.Lead > easy.Lead && expert.Lead > 30f, told);
    }

    /// <summary>With EMF allowed a merc who loses a spy in plain view looks through it, and finds the suit.</summary>
    [Theory]
    [InlineData(AiSkill.Easy)]
    [InlineData(AiSkill.Expert)]
    public void AMercWhoLosesASpyInPlainViewLooksThroughEmf(AiSkill skill)
    {
        using BotScene s = BotScene.Start(difficulty: AiDifficulty.For(skill));
        Assert.True(s.Pair(500f, 900f, 3));
        Cloak(s);
        s.Seen();
        s.Seen(); // An Easy merc takes 1.2 s to make a spy out.
        SBasePawn spy = s.Spy.Pawn!;
        s.Release(s.Merc);
        bool seen = false;
        var trace = new System.Text.StringBuilder();
        string last = "";
        s.Step(8f, () =>
        {
            KeepCharged(s);
            string l = $"{MercAi.GoalName(s.MercBrain.Goal)} {AiSight.ModeOf(s.Merc.Controller)} hp {spy.Health} vis {s.Merc.Memory.Find(spy)?.Visible} cloak {spy.DesiredGlassEffect}";
            if (l != last) trace.AppendLine($"{s.Now:F2} {last = l}");
            if (s.Merc.Memory.Find(spy) is not { Visible: true }) return;
            seen = true;
            // The goggles are what shows him (a tenth of a second may pass between the look and the switch back).
            Assert.True(AiSight.ModeOf(s.Merc.Controller) == AiVisionMode.Emf || spy.DesiredGlassEffect == 0, "seen without EMF");
        });
        Assert.True(s.MercBrain.EmfSweeps > 0, trace.ToString());
        // The sweep ends: he does not go on in EMF, which shows no uncloaked spy.
        s.Spy.Pawn!.SetLocation(s.Spy.Pawn.Location + new FVector(0f, 0f, 4000f));
        Assert.True(s.Until(() => AiSight.ModeOf(s.Merc.Controller) != AiVisionMode.Emf, 5f), "stuck in EMF");
        Assert.True(seen, trace.ToString());
    }

    /// <summary>
    /// A cloaked spy sits right where a merc wants to stand. The merc bumps into him, looks, bumps again and goes
    /// elsewhere. He used to push against him until his time at the post was over (half a minute).
    /// </summary>
    [Theory]
    [InlineData(AiSkill.Easy)]
    [InlineData(AiSkill.Normal)]
    public void AMercDoesNotKeepPushingAgainstACloakedSpy(AiSkill skill)
    {
        using BotScene s = BotScene.Start(difficulty: AiDifficulty.For(skill) with { MeleeUse = 0f }, rules: g => g.bAvlb_MERC_EMFVision = false);
        Cloak(s);
        s.Release(s.Merc);
        Assert.True(s.Until(() => s.MercBrain.PostFloor is { } post && NavFollower.Horizontal(post - s.Merc.Pawn!.Location) > 250f, 60f), "no post to walk to");
        SBasePawn spy = s.Spy.Pawn!;
        Assert.True(s.Put(s.Spy, s.MercBrain.PostFloor!.Value, 0));
        float beside = 0f, longest = 0f;
        s.Step(40f, () =>
        {
            KeepCharged(s);
            beside = (s.Merc.Pawn!.Location - spy.Location).Size() < 130f ? beside + Sim.DeltaTime : 0f;
            longest = System.MathF.Max(longest, beside);
        });
        Assert.True(s.MercBrain.Touches > 0, "he never walked into the spy");
        Assert.True(longest < 8f, $"{longest:F1} s beside him");
    }

    /// <summary>A trace of light is not enough, however long he looks; poor light takes longer for a spy who sits still.</summary>
    [Fact]
    public void ASpySittingInTheDarkIsNotFoundByStaring()
    {
        AiDifficulty expert = AiDifficulty.For(AiSkill.Expert);
        float needed = expert.LightThreshold * (0.5f + 0.7f);
        Assert.Equal(0f, AiSight.LitStrength(needed * 0.1f, 700f, expert));
        Assert.True(AiSight.LitStrength(needed * 0.2f, 700f, expert) > 0.1f);
    }

    /// <summary>On the game's maps: dark corners the shadow meter calls hidden hold for a crouched spy 10 s long.</summary>
    [Theory]
    [InlineData("FAC05")]
    [InlineData("BNK11")]
    public void DarkCornersHideACrouchedSpy(string map)
    {
        using BotScene s = BotScene.Start(map: map);
        int dark = 0, found = 0;
        for (int i = 0; i < 60 && dark < 6; i++)
        {
            if (!s.Pair(350f, 700f, i)) continue;
            SBasePawn spy = s.Spy.Pawn!;
            float light = s.World.LightOn(spy, AiSight.Eye(s.Merc.Pawn!));
            if (light > 0.01f) continue;
            dark++;
            var memory = new AiMemory();
            FVector eye = AiSight.Eye(s.Merc.Pawn!);
            for (int n = 0; n < 100; n++)
            {
                memory.Observe(spy, AiSight.Look(s.World, eye, (spy.Location - eye).Rotation(), 90f, AiVisionMode.Normal, spy, s.Merc.Difficulty),
                    s.Now + (n * AiK.SightSeconds), AiK.SightSeconds, s.Merc.Difficulty);
            }

            if (memory.Find(spy) is { Confirmed: true }) found++;
        }

        Assert.True(dark > 0, "no dark place was tried");
        Assert.Equal(0, found);
    }
}
