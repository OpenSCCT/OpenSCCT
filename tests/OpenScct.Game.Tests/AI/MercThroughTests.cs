using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>Merc bots and thin cover on the game's maps (docs/AI.md, "Seeing and shooting through cover").</summary>
[Collection(AiMatchCollection.Name)]
public sealed class MercThroughTests
{
    private static readonly FVector Chest = new(0f, 0f, 60f);

    /// <summary>The merc facing a spy he has no open line to, at a place <paramref name="fits"/> takes.</summary>
    private static bool Stage(BotScene s, int pick, float near, float far, Func<FVector, FVector, bool> fits, Func<bool> holds)
    {
        NavGraph graph = s.World.MercNav;
        SimRandom random = s.World.Level.World.CreateRandom(7000 + pick, 5);
        SBasePawn merc = s.Merc.Pawn!;
        var costs = new float[graph.NodeCount];
        graph.CostsFrom(graph.NearestNode(merc.Location, merc.CollisionHeight), costs);
        var around = new List<int>();
        var eye = new FVector(0f, 0f, graph.Profile.StandingHeight + merc.EyeHeight);
        for (int tries = 0, staged = 0; tries < 150000 && staged < 30; tries++)
        {
            int a = random.Rand(graph.NodeCount);
            if (!float.IsFinite(costs[a]) || !graph.Node(a).Standing) continue;
            FVector spyFloor = graph.Node(a).Floor;
            around.Clear();
            graph.NodesNear(spyFloor, far, around);
            if (around.Count == 0) continue;
            int b = around[random.Rand(around.Count)];
            FVector mercFloor = graph.Node(b).Floor;
            if (!float.IsFinite(costs[b]) || !graph.Node(b).Standing || (mercFloor - spyFloor).Size() < near ||
                s.World.LineOpen(mercFloor + eye, spyFloor + Chest) || !fits(mercFloor + eye, spyFloor + Chest)) continue;
            int yaw = NavFollower.YawTo(mercFloor, spyFloor);
            staged++;
            if (!s.Put(s.Merc, mercFloor, yaw) || !s.Put(s.Spy, spyFloor, yaw + 16384)) continue;
            s.Step(0.7f);
            if (s.Survived() && BotScene.Walking(s.Merc) && BotScene.Walking(s.Spy) && Hidden(s) && holds()) return true;
        }

        return false;
    }

    /// <summary>His mines are down: a search is not put off for them.</summary>
    private static void NoMines(BotScene s)
    {
        for (SGadget? g = s.Merc.Pawn!.MyGadget; g is not null; g = g.MyGadget)
        {
            if (g is SGadMultiMinesLauncher launcher) launcher.Charge = 0;
        }
    }

    private static bool Hidden(BotScene s)
    {
        SBasePawn spy = s.Spy.Pawn!;
        FVector eye = AiSight.Eye(s.Merc.Pawn!);
        return !s.World.LineOpen(eye, spy.Location) && !s.World.LineOpen(eye, spy.Location + new FVector(0f, 0f, spy.CollisionHeight * 0.8f)) &&
            !s.World.LineOpen(eye, spy.Location - new FVector(0f, 0f, spy.CollisionHeight * 0.7f));
    }

    private static bool Reaches(BotScene s, FVector from, FVector to) =>
        ThroughShot.Reaches(s.World, s.Merc.Pawn!, from, to, new List<FCheckResult>());

    /// <summary>A spy who has just gone behind something bullets pass is shot through it; from the memory of him alone.</summary>
    [Theory]
    [InlineData("FAC05")]
    [InlineData("RiveD")]
    public void AnExpertShootsASpyThroughCoverThatBulletsPass(string map)
    {
        var lines = new List<string>();
        int fired = 0, hits = 0;
        for (int i = 0; i < 6; i++)
        {
            using BotScene s = BotScene.Start(map: map, difficulty: AiDifficulty.For(AiSkill.Expert));
            if (!Stage(s, i, 300f, 1100f, (a, b) => Reaches(s, a, b), () => Reaches(s, AiSight.Eye(s.Merc.Pawn!), s.Spy.Pawn!.Location))) continue;
            SBasePawn spy = s.Spy.Pawn!;
            int health = spy.Health;
            float start = s.Now, range = (spy.Location - s.Merc.Pawn!.Location).Size();
            s.Seen();
            s.Release(s.Merc);
            var trace = new System.Text.StringBuilder();
            string last = "";
            FVector place = spy.Location;
            s.Step(3f, () =>
            {
                string l = $"{MercAi.GoalName(s.MercBrain.Goal)} vis {s.Merc.Memory.Find(spy)?.Visible} open {s.World.LineOpen(AiSight.Eye(s.Merc.Pawn), place)} reach {Reaches(s, ((SWeapon)s.Merc.Pawn.MyWeapon!).GetFireStart(), place)} t {s.MercBrain.ThroughBursts} fire {s.Merc.Controller.bFire}";
                if (l != last) trace.Append($"\n   {s.Now - start:F2} {last = l}");
            });
            fired += s.MercBrain.ThroughBursts > 0 ? 1 : 0;
            hits += spy.Health < health ? 1 : 0;
            lines.Add($"{map} {i}: range {range:F0}, bursts through {s.MercBrain.ThroughBursts} of {s.MercBrain.Bursts}, health {health} to {spy.Health}, {MercAi.GoalName(s.MercBrain.Goal)}{trace}");
        }

        AiTestKit.SaveReport("merc-through-" + map, string.Join('\n', lines));
        Assert.SkipWhen(lines.Count == 0, $"{map} has no such place within reach.");
        Assert.True(fired * 3 >= lines.Count * 2 && hits > 0, string.Join('\n', lines));
    }

    /// <summary>Behind a wall he gets nothing: no magazine goes into it.</summary>
    [Theory]
    [InlineData("FAC05")]
    [InlineData("BNK11")]
    public void NoBurstGoesIntoAWall(string map)
    {
        int staged = 0;
        for (int i = 0; i < 4; i++)
        {
            using BotScene s = BotScene.Start(map: map, difficulty: AiDifficulty.For(AiSkill.Expert));
            if (!Stage(s, i, 300f, 900f, (a, b) => !Reaches(s, a, b), () => !Reaches(s, AiSight.Eye(s.Merc.Pawn!), s.Spy.Pawn!.Location))) continue;
            staged++;
            s.Seen();
            FVector place = s.Spy.Pawn!.Location;
            s.Release(s.Merc);
            int through = 0;
            s.Step(3f, () =>
            {
                if (s.MercBrain.ThroughBursts == through) return;
                through = s.MercBrain.ThroughBursts;
                // He may have walked to where they do pass.
                Assert.True(Reaches(s, ((SWeapon)s.Merc.Pawn!.MyWeapon!).GetFireStart(), place), $"{map} {i}: a burst into a wall");
            });
        }

        Assert.True(staged > 0, "nothing was staged");
    }

    /// <summary>EMF shows a spy with his electronics on through a crate the picture draws see-through, and only then.</summary>
    [Theory]
    [InlineData("BNK11")]
    [InlineData("RiveD")]
    public void EmfFindsElectronicsBehindSeeThroughThings(string map)
    {
        using BotScene s = BotScene.Start(map: map, difficulty: AiDifficulty.For(AiSkill.Expert));
        Assert.True(Stage(s, 1, 250f, 900f, (a, b) => s.World.EmfThrough(a, b) > 0.15f,
            () => s.World.EmfThrough(AiSight.Eye(s.Merc.Pawn!), s.Spy.Pawn!.Location) > 0.15f), "no such place");
        SBasePawn merc = s.Merc.Pawn!, spy = s.Spy.Pawn!;
        FVector eye = AiSight.Eye(merc);
        FRotator view = (spy.Location - eye).Rotation();
        AiSighting Look(AiVisionMode mode) => AiSight.Look(s.World, eye, view, 90f, mode, spy, s.Merc.Difficulty);
        Assert.False(PawnVision.IsSpyEmfVisible(spy));
        Assert.False(Look(AiVisionMode.Emf).Visible, "seen with his electronics off");
        spy.PhosphoSkinTime = s.Now + 60f;
        Assert.True(Look(AiVisionMode.Emf).Visible);
        Assert.False(Look(AiVisionMode.Normal).Visible);
        Assert.False(Look(AiVisionMode.Motion).Visible);

        NoMines(s);
        s.Seen();
        s.Release(s.Merc);
        bool seen = s.Until(() => s.Merc.Memory.Find(spy) is { Visible: true } && AiSight.ModeOf(s.Merc.Controller) == AiVisionMode.Emf, 5f);
        Assert.True(s.MercBrain.EmfSweeps > 0 && seen, $"sweeps {s.MercBrain.EmfSweeps}, seen {seen}, {s.Merc.Status}");
    }

    /// <summary>
    /// A merc fires at a spy he has in EMF through something bullets pass, and then EMF shows nothing any more. He does
    /// not stop in that instant: he goes on wildly, or takes a moment to stop. The spy is moved away at once, so nothing
    /// the merc does can come from where the spy is. (The sightings are the test's own: few such places let EMF through.)
    /// </summary>
    [Theory]
    [InlineData(100)]
    [InlineData(0)]
    public void AMercWhoLosesASpyInEmfDoesNotStopAtOnce(int blindFire)
    {
        var lines = new List<string>();
        var tried = new List<string>();
        int wild = 0, late = 0;
        for (int i = 0; i < 6; i++)
        {
            AiDifficulty difficulty = AiDifficulty.For(AiSkill.Expert).With(AiTraits.None.With(AiTrait.BlindFire, blindFire));
            using BotScene s = BotScene.Start(map: i % 2 == 0 ? "FAC05" : "RiveD", difficulty: difficulty);
            if (!Stage(s, i, 300f, 1100f, (a, b) => Reaches(s, a, b), () => Reaches(s, AiSight.Eye(s.Merc.Pawn!), s.Spy.Pawn!.Location)))
            {
                tried.Add($"{i}: no place");
                continue;
            }

            SBasePawn spy = s.Spy.Pawn!;
            spy.Health = 100000;
            NoMines(s);
            s.Seen();
            s.Release(s.Merc);
            bool firing = false;
            for (int n = 0; n < 4 * Sim.Hz && !firing; n++)
            {
                s.Seen();
                s.Merc.Memory.Find(spy)!.VisibleSince = s.Now - 1f; // His own looks, which find nothing, do not start it anew.
                s.Step(Sim.DeltaTime * 1.01f);
                firing = s.MercBrain.BlindPoint is null && s.Merc.Controller.bFire != 0 && Hidden(s) && s.MercBrain.Goal == MercAi.GEngage;
            }

            if (!firing)
            {
                tried.Add($"{i}: no fight, sweeps {s.MercBrain.EmfSweeps}, bursts {s.MercBrain.Bursts}, {s.Merc.Status}");
                continue;
            }

            FVector place = spy.Location;
            float lost = s.Now, last = s.Now;
            int before = s.MercBrain.WildRuns + s.MercBrain.LateStops, wildBefore = s.MercBrain.WildRuns, lateBefore = s.MercBrain.LateStops;
            spy.SetLocation(place + new FVector(0f, 0f, 4000f));
            spy.Physics = EPhysics.PHYS_None;
            s.Step(3f, () =>
            {
                if (s.MercBrain.BlindPoint is not { } at) return;
                Assert.True((at - place).Size() < 400f, $"he aims {(at - place).Size():F0} from where he saw him");
                if (s.Merc.Controller.bFire != 0) last = s.Now;
            });
            wild += s.MercBrain.WildRuns - wildBefore;
            late += s.MercBrain.LateStops - lateBefore;
            lines.Add($"{i}: {s.MercBrain.WildRuns} wild, {s.MercBrain.LateStops} late, {s.MercBrain.VanishRuns} vanished, fired {last - lost:F2} s on");
            Assert.True(s.MercBrain.WildRuns + s.MercBrain.LateStops > before, lines[^1]);
            Assert.True(last > lost + 0.05f, lines[^1]);
        }

        AiTestKit.SaveReport("merc-emf-lost-" + blindFire, string.Join('\n', lines));
        Assert.SkipWhen(lines.Count == 0, "no fight through cover came about: " + string.Join('\n', tried));
        Assert.True(blindFire == 0 ? wild == 0 && late > 0 : wild > 0, string.Join('\n', lines));
    }

    /// <summary>With EMF switched off by the rules no merc puts it on, whatever he is behind.</summary>
    [Fact]
    public void ARuleWithoutEmfHolds()
    {
        using BotScene s = BotScene.Start(map: "BNK11", difficulty: AiDifficulty.For(AiSkill.Expert), rules: g => g.bAvlb_MERC_EMFVision = false);
        Assert.True(Stage(s, 1, 250f, 900f, (a, b) => s.World.EmfThrough(a, b) > 0.15f, () => true), "no such place");
        s.Spy.Pawn!.PhosphoSkinTime = s.Now + 60f;
        NoMines(s);
        s.Seen();
        s.Release(s.Merc);
        s.Step(5f, () => Assert.NotEqual(AiVisionMode.Emf, AiSight.ModeOf(s.Merc.Controller)));
        Assert.Equal(0, s.MercBrain.EmfSweeps);
    }

    /// <summary>The EMF picture ends in its fog.</summary>
    [Fact]
    public void EmfEndsInItsFog()
    {
        Assert.Equal(1f, AiEmfView.FogLeaves(1400f));
        Assert.Equal(0.5f, AiEmfView.FogLeaves(1750f), 0.001f);
        Assert.Equal(0f, AiEmfView.FogLeaves(2000f));
    }

    /// <summary>A team mate in the line, before or behind the spy, holds the fire.</summary>
    [Fact]
    public void NoBurstWithAMateInTheLine()
    {
        using BotScene s = BotScene.Start(mercs: 2, map: "FAC05", difficulty: AiDifficulty.For(AiSkill.Expert));
        bool staged = false;
        for (int i = 0; i < 12 && !staged; i++)
        {
            if (!Stage(s, i, 300f, 900f, (a, b) => Reaches(s, a, b), () => Reaches(s, AiSight.Eye(s.Merc.Pawn!), s.Spy.Pawn!.Location))) continue;
            SBasePawn spy = s.Spy.Pawn!, mate = s.Mercs[1].Pawn!;
            FVector eye = AiSight.Eye(s.Merc.Pawn!), dir = (spy.Location - eye).SafeNormal();
            var near = new List<int>();
            s.World.MercNav.NodesNear(spy.Location - new FVector(0f, 0f, 85f), 600f, near);
            foreach (int n in near)
            {
                FVector floor = s.World.MercNav.Node(n).Floor, at = floor + new FVector(0f, 0f, mate.CollisionHeight + 2f) - eye;
                if ((at - dir * (at | dir)).Size() > 45f || (at | dir) is < 120f or > 1500f ||
                    MathF.Abs((at | dir) - (spy.Location - eye).Size()) < 90f || (at | dir) > (spy.Location - eye).Size() + 600f || !s.Put(s.Mercs[1], floor, 0)) continue;
                s.Step(0.3f);
                if ((mate.Location - eye - at).Size() > 15f) continue;
                staged = true;
                break;
            }
        }

        Assert.SkipUnless(staged, "no room for a mate in the line");
        s.Seen();
        s.Release(s.Merc);
        s.Step(1.5f);
        FVector off = s.Mercs[1].Pawn!.Location - s.Spy.Pawn!.Location;
        Assert.True(s.MercBrain.ThroughBursts == 0, $"{s.MercBrain.ThroughBursts} bursts, mate at {off} from the spy, merc at {s.Merc.Pawn!.Location - s.Spy.Pawn.Location}, mate health {s.Mercs[1].Pawn!.Health}");
    }

    /// <summary>A spy takes his goggles off for a merc he sees looking his way in EMF, and for no other.</summary>
    [Fact]
    public void ASpyKnowsAMercWhoLooksHisWayInEmf()
    {
        using BotScene s = BotScene.Start();
        Assert.True(s.Pair(500f, 900f, 2));
        SBasePawn merc = s.Merc.Pawn!, spy = s.Spy.Pawn!;
        var brain = (SpyAi)s.Spy.Brain!;
        void Look() => s.Spy.Memory.Observe(merc, new AiSighting(true, 1f, 1f, 1f, true), s.Now, 1f, s.Spy.Difficulty);
        Look();
        Assert.False(brain.WatchedInEmf(), "his goggles are normal");
        s.Merc.Controller.eventSwitchHeadset(2);
        // The goggle clip's notify lights the lenses.
        Assert.SkipUnless(s.Until(() => PawnVision.MercGlowMode(merc) == 2, 4f), "no goggle clips in this content");
        Look();
        Assert.True(brain.WatchedInEmf());
        s.Put(s.Merc, merc.Location - new FVector(0f, 0f, merc.CollisionHeight + 2f), NavFollower.YawTo(spy.Location, merc.Location));
        Look();
        Assert.False(brain.WatchedInEmf(), "he looks away");
    }
}
