using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using OpenScct.Game.Svm;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>
/// The gadgets the bots used to leave in the bag: each is used for what it is for, by an Easy bot as by an Expert
/// (docs/AI.md).
/// </summary>
[Collection(AiMatchCollection.Name)]
public sealed class BotEveryGadgetTests
{
    private static BotGear Merc(string gadget) => new(false, "", [gadget]);

    private static string Log(AiController bot) => string.Join("\n", bot.Events.Since(0).Select(e => $"{e.Time:0.0} {e.Text}"));

    private static BotGear SpyKit(string gadget) => new(true, "", [gadget]);

    /// <summary>The map at night: nothing but a trace of ambient light.</summary>
    private static void Night(BotScene s) => s.World.Light = new AiLightField([], new Dictionary<int, AiRgb> { [0] = new(0.03f, 0.03f, 0.03f) }, _ => 0);

    // ---- the flare launcher --------------------------------------------------------------------------------------

    [Theory]
    [InlineData(AiSkill.Easy)]
    [InlineData(AiSkill.Expert)]
    public void AMercLightsADarkPlaceHeSearches(AiSkill skill)
    {
        using BotScene s = BotScene.Start(difficulty: AiDifficulty.For(skill), gear: Merc("SBase.SGadFlareLauncher"));
        FVector home = s.Spy.Pawn!.Location;
        Assert.True(s.Pair(700f, 1200f, 1), "no open line on the map");
        Night(s);
        AiController merc = s.Merc;
        FVector at = s.Spy.Pawn!.Location;
        // He was heard there and is gone again: the search has nothing else to find.
        Assert.True(s.Spy.Pawn!.SetLocation(home));
        float before = s.World.LightAround(at - new FVector(0f, 0f, 87f));
        merc.Memory.Report(s.Spy.Pawn!, at, s.Now, 0.8f, AiContactSource.Heard);
        s.Release(merc);
        float brightest = 0f;
        float heard = s.Now;
        Assert.True(s.Until(() =>
        {
            if (s.Now - heard > 6f)
            {
                heard = s.Now;
                merc.Memory.Report(s.Spy.Pawn!, at, s.Now, 0.8f, AiContactSource.Heard);
            }

            foreach (SFlareEmitter flare in s.World.Level.DynamicActors<SFlareEmitter>())
                brightest = MathF.Max(brightest, s.World.LightAround(s.MercBrain.FlareSpot));
            return brightest > 0.3f;
        }, 25f), $"no flare: thrown {s.MercBrain.FlaresThrown}, light {before} then {brightest}, {merc.Status}\n{Log(merc)}");
        Assert.Equal(1, s.MercBrain.FlaresThrown);
    }

    [Fact]
    public void AMercKeepsHisFlaresInALitPlace()
    {
        using BotScene s = BotScene.Start(gear: Merc("SBase.SGadFlareLauncher"));
        Assert.True(s.Pair(700f, 1200f, 1), "no open line on the map");
        s.World.Light = new AiLightField([], new Dictionary<int, AiRgb> { [0] = new(0.7f, 0.7f, 0.7f) }, _ => 0);
        s.Merc.Memory.Report(s.Spy.Pawn!, s.Spy.Pawn!.Location, s.Now, 0.8f, AiContactSource.Heard);
        s.Release(s.Merc);
        s.Step(15f);
        Assert.Equal(0, s.MercBrain.FlaresThrown);
    }

    [Fact]
    public void ABurningFlareShowsASpyAndFadesOut()
    {
        using BotScene s = BotScene.Start();
        Assert.True(s.Pair(700f, 1000f, 2), "no open line on the map");
        Night(s);
        Pawn spy = s.Spy.Pawn!;
        FVector eye = AiSight.Eye(s.Merc.Pawn!);
        s.Step(0.1f);
        Assert.InRange(s.World.LightOn(spy, eye), 0f, 0.06f);
        FVector near = spy.Location + new FVector(0f, 0f, 60f);
        Assert.NotNull(s.World.Level.SpawnActor(new SFlareEmitter(), near, default));
        s.Step(0.2f);
        Assert.True(s.World.LightOn(spy, eye) > 0.3f, $"light {s.World.LightOn(spy, eye)}");
        s.Step(20.5f);
        Assert.InRange(s.World.LightOn(spy, eye), 0f, 0.06f);
    }

    // ---- the camera network --------------------------------------------------------------------------------------

    [Theory]
    [InlineData(AiSkill.Easy)]
    [InlineData(AiSkill.Expert)]
    public void AMercAtHisPostLooksThroughTheCamerasAndFindsASpyThere(AiSkill skill)
    {
        using BotScene s = BotScene.Start(difficulty: AiDifficulty.For(skill), gear: Merc("SBase.SGadCamNetwork"));
        // The spy is where no patrol passes, high above the map; only the cameras look at him.
        FVector spy = s.Spy.Pawn!.Location + new FVector(0f, 0f, 14000f);
        void HoldUp()
        {
            s.Spy.Pawn!.SetLocation(spy);
            s.Spy.Pawn.Velocity = default;
        }

        HoldUp();
        FVector mount = default;
        for (int i = 0; i < 16 && mount == default; i++)
        {
            FVector at = spy + new FRotator(0, i * 4096, 0).Vector() * 320f + new FVector(0f, 0f, 60f);
            if (s.World.LineOpen(spy, at)) mount = at;
        }

        Assert.NotEqual(default, mount);
        int yaw = (spy - mount).Rotation().Yaw;
        Level level = s.World.Level;
        SCamNetwork a = level.SpawnActor(new SCamNetwork { bNoDelete = false }, mount, new FRotator(0, yaw, 0))!;
        SCamNetwork b = level.SpawnActor(new SCamNetwork { bNoDelete = false }, mount + new FVector(0f, 0f, 20f), new FRotator(0, yaw, 0))!;
        a.bFirstCam = true;
        a.NextCam = a.PrevCam = b;
        b.NextCam = b.PrevCam = a;
        foreach (SCamNetwork c in new[] { a, b })
        {
            c.iYaw = yaw & 0xFFFF;
            c.YawConstraint = new FVector(yaw & 0xFFFF, -14000f, 14000f);
        }

        s.World.Light = new AiLightField([], new Dictionary<int, AiRgb> { [0] = new(1f, 1f, 1f) }, _ => 0);
        s.Release(s.Merc);
        bool viewed = false, seenByCamera = false, sheltered = false;
        Assert.True(s.Until(() =>
        {
            HoldUp();
            if (!viewed && s.MercBrain.CamerasWatched > 0)
            {
                SBasePawn merc = s.Merc.Pawn!;
                viewed = true;
                sheltered = s.World.Sheltered(s.World.MercNav.NearestNode(merc.Location, merc.CollisionHeight));
            }

            seenByCamera |= s.MercBrain.CameraView(out _, out _, out _) && s.Merc.Memory.Find(s.Spy.Pawn!) is { Visible: true, Confirmed: true };
            return seenByCamera && BotScene.Walking(s.Merc);
        }, 150f), $"viewed {viewed} seen {seenByCamera} state {s.Merc.Controller.GetStateName()} {s.Merc.Status}\n{Log(s.Merc)}");
        Assert.True(sheltered, "he opened the cameras in the open");
    }

    // ---- the clone -----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(AiSkill.Easy)]
    [InlineData(AiSkill.Expert)]
    public void ASpyInAMercsSightsSendsHisCloneAcrossHisView(AiSkill skill)
    {
        using BotScene s = BotScene.Start(difficulty: AiDifficulty.For(skill), spyGear: SpyKit("Svm.CloneGadget"));
        // He sends it from about three starts in four, whichever way he means to go.
        Assert.True(s.Pair(700f, 1300f, 15), "no open line on the map");
        AiController spy = s.Spy;
        SeenBySpy(s);
        s.Release(spy);
        SpyClone? clone = null;
        Assert.True(s.Until(() =>
        {
            foreach (SpyClone c in s.World.Level.DynamicActors<SpyClone>()) clone ??= c;
            return clone is not null;
        }, 15f), $"no clone: {spy.Status}\n{Log(spy)}");
        FVector way = clone!.Rotation.Vector();
        FVector toMerc = (s.Merc.Pawn!.Location - clone.Location).SafeNormal();
        Assert.InRange(way | toMerc, -0.95f, 0.95f);
        s.Step(0.1f);
        Assert.Equal(1, spy.Gadgets.Clones);
    }

    [Fact]
    public void AMercShootsACloneAndIsBlindedByIt()
    {
        using BotScene s = BotScene.Start(difficulty: AiDifficulty.For(AiSkill.Expert));
        FVector home = s.Spy.Pawn!.Location;
        Assert.True(s.Pair(500f, 800f, 4), "no open line on the map");
        FVector at = s.Spy.Pawn!.Location;
        Assert.True(s.Spy.Pawn!.SetLocation(home));
        Bright(s);
        var clone = new SpyClone();
        clone.CopyAppearance((SPawnAttaque)s.Spy.Pawn!);
        Assert.NotNull(s.World.Level.SpawnActor(clone, at, (at - s.Merc.Pawn!.Location).Rotation() with { Pitch = 0 }));
        s.Merc.Memory.Observe(clone, new AiSighting(true, 1f, 1f, 1f, true), s.Now, 1f, s.Merc.Difficulty);
        s.Release(s.Merc);
        bool believed = false;
        Assert.True(s.Until(() =>
        {
            believed |= s.Merc.Memory.Find(clone) is { Confirmed: true };
            return clone.bDeleteMe;
        }, 8f), $"{s.Merc.Status}\n{Log(s.Merc)}");
        Assert.True(believed, "he never took it for a spy");
        Assert.InRange(s.Now - s.Merc.Controller.FlashedAt, 0f, 0.5f);
        s.Step(0.2f);
        Assert.Null(s.Merc.Memory.Find(clone));
    }

    // ---- the alarm snare -----------------------------------------------------------------------------------------

    [Theory]
    [InlineData(AiSkill.Easy)]
    [InlineData(AiSkill.Expert)]
    public void ASpySetsASnareAwayFromTheTerminalAGuardWatches(AiSkill skill)
    {
        using BotScene s = BotScene.Start(difficulty: AiDifficulty.For(skill), spyGear: SpyKit("SBase.SGadNoiseEmitter"));
        AiController spy = s.Spy;
        s.Release(spy);
        SNoiseEmitter? snare = null;
        FVector terminal = default;
        Assert.True(s.Until(() =>
        {
            if (((SpyAi)spy.Brain!).Objective is { } t)
            {
                terminal = t.Location;
                spy.Memory.Report(s.Merc.Pawn!, t.Location + (spy.Pawn!.Location - t.Location).SafeNormal() * 200f, s.Now, 0.8f, AiContactSource.Sensed);
            }

            snare ??= s.World.Snares.FirstOrDefault();
            return snare is not null;
        }, 60f), $"no snare: {spy.Status}\n{Log(spy)}");
        Assert.True((snare!.Location - terminal).Size() > 500f, "the noise is at the terminal");
        Assert.True((snare.Location - spy.Pawn!.Location).Size() > 300f, "the noise is at the spy");
        Assert.Equal(1, spy.Gadgets.Snares);
    }

    [Theory]
    [InlineData(AiSkill.Easy)]
    [InlineData(AiSkill.Expert)]
    public void AMercGoesToASnareUntilHeSeesWhatItIs(AiSkill skill)
    {
        using BotScene s = BotScene.Start(difficulty: AiDifficulty.For(skill));
        FVector home = s.Spy.Pawn!.Location;
        Assert.True(s.Pair(700f, 900f, 5, facing: false), "no open line on the map");
        FVector at = s.Spy.Pawn!.Location + new FVector(0f, 0f, 30f);
        Assert.True(s.Spy.Pawn!.SetLocation(home));
        SNoiseEmitter snare = s.World.Level.SpawnActor(new SNoiseEmitter(), at, (s.Merc.Pawn!.Location - at).Rotation() with { Pitch = 0 })!;
        snare.LifeSpan = 60f;
        snare.Owner = s.Spy.Controller;
        // His mines are up: until they are he does not follow a noise.
        foreach (SGadMultiMinesLauncher launcher in s.World.Level.AllActors<SGadMultiMinesLauncher>()) launcher.Charge = 0;
        s.Release(s.Merc);
        bool heard = false;
        Assert.True(s.Until(() =>
        {
            heard |= s.Merc.Memory.Find(s.Spy.Pawn!) is { Source: AiContactSource.Heard } c && (c.Position - at).Size() < 250f;
            return heard && (s.Merc.Pawn!.Location - at).Size() < AiK.SnareSeenRange;
        }, 30f), $"heard {heard} {s.Merc.Status}\n{Log(s.Merc)}");
        // Once he has seen it, it no longer fools him.
        Assert.True(s.Until(() => s.Merc.Memory.Find(s.Spy.Pawn!) is null or { Confidence: < 0.1f }, 10f), s.Merc.Status);
        s.Step(4f);
        Assert.True(s.Merc.Memory.Find(s.Spy.Pawn!) is null or { Confidence: < 0.1f }, "fooled again");
    }

    // ---- the spy bullet ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(AiSkill.Easy)]
    [InlineData(AiSkill.Expert)]
    public void ASpyMarksAMercForHisWholeSide(AiSkill skill)
    {
        using BotScene s = BotScene.Start(spies: 2, difficulty: AiDifficulty.For(skill), spyGear: SpyKit("SBase.SSpyBulletLauncher"));
        // Not every start does: he may lose sight of the merc before he fires (37 of 40 starts on Easy, all on Expert).
        Assert.True(s.Pair(700f, 1300f, 9, facing: false), "no open line on the map");
        Bright(s);
        FRotator look = (s.Merc.Pawn!.Location - s.Spy.Pawn!.Location).Rotation() with { Pitch = 0 };
        s.Spy.Controller.SetViewRotation(look);
        SeenBySpy(s);
        s.Release([.. s.Spies]);
        Assert.True(s.Until(() => s.Merc.Pawn!.bSpyBulletOn, 25f), $"no mark: {s.Spy.Gadgets.Bullets} shots, {s.Spy.Status}\n{Log(s.Spy)}");
        Assert.True(s.Until(() => s.Spies.All(b => b.Memory.Find(s.Merc.Pawn!) is { Confidence: > 0.5f }), 1f), "his mate does not know");
    }

    // ---- the mine hack -------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(AiSkill.Easy, false)]
    [InlineData(AiSkill.Expert, false)]
    [InlineData(AiSkill.Easy, true)]
    [InlineData(AiSkill.Expert, true)]
    public void ASpyTurnsAMineBesideHisWayOnTheMercs(AiSkill skill, bool poison)
    {
        using BotScene s = BotScene.Start(difficulty: AiDifficulty.For(skill), spyGear: SpyKit("Svm.MineHackGadget"));
        FVector mercAt = s.Merc.Pawn!.Location;
        Assert.True(s.Pair(350f, 500f, 7), "no open line on the map");
        // The mine stands where the merc stood, on the floor, looking up (the poison beam goes the same way).
        FVector at = NavFollower.Feet(s.Merc.Pawn!) + new FVector(0f, 0f, 3f);
        Assert.True(s.Merc.Pawn!.SetLocation(mercAt));
        SMines mine = poison
            ? s.World.Level.SpawnActor(new SMinePoison(), at, new FRotator(16384, 0, 0))!
            : s.World.Level.SpawnActor(new SMineProx(), at, new FRotator(16384, 0, 0))!;
        AiController spy = s.Spy;
        spy.Controller.SetViewRotation((at - spy.Pawn!.Location).Rotation() with { Pitch = 0 });
        s.Release(spy);
        Assert.True(s.Until(() => mine.IsHacked || mine.bDeleteMe, 40f),
            $"not hacked, spy at {(spy.Pawn!.Location - at).Size():0} {spy.Gadgets.Active} {spy.Status}\n{Log(spy)}");
        Assert.True(mine.IsHacked, "he set it off");
        Assert.True(BotScene.Walking(spy), "he did not live through it");
        Assert.False(SpySecurity.Active(mine));
        s.Step(0.2f);
        Assert.Equal(1, spy.Gadgets.MinesHacked);
    }

    private static void Bright(BotScene s) => s.World.Light = new AiLightField([], new Dictionary<int, AiRgb> { [0] = new(1f, 1f, 1f) }, _ => 0);

    /// <summary>The spy has just seen the merc where he is.</summary>
    private static void SeenBySpy(BotScene s) => s.Spy.Memory.Observe(s.Merc.Pawn!, new AiSighting(true, 1f, 1f, 1f, true), s.Now, 1f, s.Spy.Difficulty);
}
