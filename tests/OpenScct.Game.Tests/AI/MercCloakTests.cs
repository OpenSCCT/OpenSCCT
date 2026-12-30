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

    /// <summary>
    /// In full light, in front of him: EMF shows the suit whole. The normal view has a shimmer of it, faint for a spy who
    /// stands still close by and nothing from farther off. The motion pass has nothing.
    /// </summary>
    [Theory]
    [InlineData(180f, 260f, true)]
    [InlineData(500f, 1000f, false)]
    [InlineData(1150f, 1500f, false)]
    public void OnlyEmfShowsACloakedSpyWhole(float near, float far, bool still)
    {
        using BotScene s = BotScene.Start();
        Assert.True(s.Pair(near, far, 2));
        SBasePawn merc = s.Merc.Pawn!, spy = s.Spy.Pawn!;
        FVector eye = AiSight.Eye(merc);
        AiSighting Look(AiVisionMode mode, int aside = 0) => AiSight.Look(s.World, eye,
            (spy.Location - eye).Rotation() + new FRotator(0, aside * 182, 0), 90f, mode, spy, s.Merc.Difficulty);
        float plain = Look(AiVisionMode.Normal).Strength;
        Assert.True(plain > 0f);
        Cloak(s);
        spy.Velocity = default;
        AiSighting quiet = Look(AiVisionMode.Normal);
        Assert.Equal(still, quiet.Visible);
        Assert.True(quiet.Strength < AiShimmer.Sure && quiet.Strength < plain * 0.3f, $"{quiet.Strength} of {plain}");
        spy.Velocity = new FVector(200f, 0f, 0f);
        AiSighting moving = Look(AiVisionMode.Normal);
        Assert.Equal(far <= 1000f, moving.Visible);
        Assert.True(moving.Strength >= quiet.Strength && (!moving.Visible || moving is { Shimmer: true } && moving.Strength > Look(AiVisionMode.Normal, 25).Strength));
        // In the dark there is nothing for it to bend.
        AiLightField lit = s.World.Light;
        s.World.Light = new AiLightField([], new System.Collections.Generic.Dictionary<int, AiRgb> { [0] = new(0.02f, 0.02f, 0.02f) }, _ => 0);
        Assert.False(Look(AiVisionMode.Normal).Visible);
        s.World.Light = lit;
        Assert.False(Look(AiVisionMode.Motion).Visible);
        Assert.True(Look(AiVisionMode.Emf).Visible);
    }

    /// <summary>First something odd, then a spy: one who walks in his suit close by is made out, sooner by the better eyes.</summary>
    [Fact]
    public void AMovingShimmerIsMadeOutInTime()
    {
        using BotScene s = BotScene.Start();
        Assert.True(s.Pair(300f, 500f, 2));
        SBasePawn spy = s.Spy.Pawn!;
        float Seconds(AiSkill skill, float speed)
        {
            AiDifficulty d = AiDifficulty.For(skill);
            var memory = new AiMemory();
            for (int n = 0; n < 300; n++)
            {
                float strength = AiShimmer.Strength(400f, speed, 0.6f, d.LightThreshold);
                AiContact c = memory.Observe(spy, new AiSighting(strength >= AiShimmer.Least, strength, 400f, 0.6f, true) { Shimmer = true }, s.Now + (n * AiK.SightSeconds), AiK.SightSeconds, d);
                Assert.False(c.BodyVisible);
                if (c.Confirmed) return n * AiK.SightSeconds;
            }

            return float.MaxValue;
        }

        float expert = Seconds(AiSkill.Expert, 180f), hard = Seconds(AiSkill.Hard, 180f), easy = Seconds(AiSkill.Easy, 180f);
        Assert.True(expert > 0.5f && hard > expert && easy > hard && easy < 12f, $"expert {expert}, hard {hard}, easy {easy}");
        Assert.Equal(float.MaxValue, Seconds(AiSkill.Expert, 0f));
    }

    /// <summary>
    /// Two mercs, a spy who cloaks in front of them and is gone at once, no EMF: whatever they do about it goes to the
    /// place they know, never to where he is.
    /// </summary>
    [Fact]
    public void NobodyKnowsWhereASpyWentWhoCloaks()
    {
        using BotScene s = BotScene.Start(mercs: 2, rules: g => g.bAvlb_MERC_EMFVision = false);
        Assert.True(s.Pair(500f, 900f, 3));
        SBasePawn spy = s.Spy.Pawn!;
        FVector place = spy.Location;
        s.Release(s.Mercs.ToArray());
        Assert.True(s.Until(() => s.Merc.Memory.Find(spy) is { Confirmed: true, Visible: true }, 4f));
        Cloak(s);
        spy.SetLocation(spy.Location + new FVector(0f, 0f, 4000f));
        spy.Physics = EPhysics.PHYS_None;
        s.Step(0.2f);
        float hidden = s.Now;
        s.Step(8f, () =>
        {
            KeepCharged(s);
            foreach (AiController merc in s.Mercs)
            {
                AiContact? c = merc.Memory.Find(spy);
                Assert.False(c is { Visible: true }, "a cloaked spy was seen");
                Assert.False(c is { Source: AiContactSource.Seen } && c.Time > hidden + 0.01f, "his place was refreshed by sight");
                Assert.False(AiSight.ModeOf(merc.Controller) == AiVisionMode.Emf, "EMF is forbidden here");
                var brain = (MercAi)merc.Brain!;
                foreach (FVector? at in new[] { brain.BlindPoint, brain.ProbePoint })
                    Assert.False(at is { } p && (p - place).Size() > 450f, $"he knows more than he saw: {at} against {place}");
            }
        });
    }

    /// <summary>
    /// A merc at his post, in no fight, sees a spy put his suit on in front of him: he shoots at the place, or runs him
    /// down when he is near. With no taste for blind shots and none for close combat he does neither.
    /// </summary>
    [Fact]
    public void ASpyWhoCloaksInFrontOfAMercIsShotAtOrCharged()
    {
        (int Fired, int Charged) Play(AiTraits traits, float near, float far)
        {
            int fired = 0, charged = 0;
            for (int i = 0; i < 8; i++)
            {
                using BotScene s = BotScene.Start(seed: (ulong)(20 + i), difficulty: AiDifficulty.For(AiSkill.Hard).With(traits), rules: g => g.bAvlb_MERC_EMFVision = false);
                if (!s.Pair(near, far, 5 + i)) continue;
                var spy = (SPawnAttaque)s.Spy.Pawn!;
                spy.Health = 100000;
                s.Seen();
                s.Release(s.Merc);
                s.Step(0.1f);
                SpyCloak.SetActive(spy, true);
                spy.GlassEffect = byte.MaxValue;
                spy.SetLocation(spy.Location + new FVector(0f, 0f, 4000f));
                spy.Physics = EPhysics.PHYS_None;
                s.Step(3f, () => KeepCharged(s));
                fired += s.MercBrain.VanishRuns;
                charged += s.MercBrain.PlaceCharges + s.MercBrain.ProbeStrikes;
            }

            return (fired, charged);
        }

        var far = Play(AiTraits.None, 700f, 1000f);
        var near = Play(AiTraits.None.With(AiTrait.CloseCombat, 100).With(AiTrait.Aggression, 100), 220f, 480f);
        var meek = Play(AiTraits.None.With(AiTrait.CloseCombat, 0).With(AiTrait.BlindFire, 0), 220f, 480f);
        string told = $"far {far}, near {near}, meek {meek}";
        Assert.True(far.Fired >= 4 && far.Charged == 0, told);
        Assert.True(near.Charged >= 3, told);
        Assert.Equal((0, 0), meek);
    }

    /// <summary>
    /// He walked into something and sees nobody: he strikes at it, by his taste for close combat, a few times and not on
    /// and on. The strikes go to the place he felt, though the spy has left it.
    /// </summary>
    [Fact]
    public void AMercStrikesAtWhatHeWalkedInto()
    {
        int Play(int? closeCombat, bool allowed = true)
        {
            int strikes = 0;
            for (int i = 0; i < 10; i++)
            {
                using BotScene s = BotScene.Start(seed: (ulong)(40 + (i * 977)), difficulty: AiDifficulty.For(AiSkill.Hard).With(AiTraits.None.With(AiTrait.CloseCombat, closeCombat)),
                    rules: g =>
                    {
                        g.bAvlb_MERC_EMFVision = false;
                        g.bAvlb_MERC_Elbow = g.bAvlb_MERC_Berserk = g.bAvlb_MERC_Charge = allowed;
                    });
                if (!s.Pair(70f, 100f, i)) continue;
                Cloak(s);
                SBasePawn spy = s.Spy.Pawn!, merc = s.Merc.Pawn!;
                FVector felt = spy.Location;
                s.Release(s.Merc);
                s.Step(0.05f);
                s.MercBrain.SuspectForTest(s.Merc.Memory.For(spy), felt, s.Now);
                spy.SetLocation(spy.Location + new FVector(0f, 0f, 4000f));
                spy.Physics = EPhysics.PHYS_None;
                s.Step(6f, () =>
                {
                    KeepCharged(s);
                    Assert.False(s.MercBrain.ProbePoint is { } at && (at - felt).Size() > 120f);
                });
                Assert.InRange(s.MercBrain.ProbeStrikes, 0, ProbeK.Tries);
                strikes += s.MercBrain.ProbeStrikes;
            }

            return strikes;
        }

        int often = Play(100), usual = Play(null);
        Assert.True(often >= 3 && usual >= 2, $"{often} at 100, {usual} usual");
        Assert.Equal(0, Play(0));
        Assert.Equal(0, Play(100, allowed: false));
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
            Assert.True(AiSight.ModeOf(s.Merc.Controller) == AiVisionMode.Emf || spy.DesiredGlassEffect == 0 ||
                s.Merc.Memory.Find(spy) is { Shimmers: true }, "seen whole without EMF");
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
