using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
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
        // The spy stays where he came in, away from the posts; the cameras look at him.
        FVector spy = s.Spy.Pawn!.Location;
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
        bool viewed = false, seenByCamera = false;
        Assert.True(s.Until(() =>
        {
            viewed |= s.MercBrain.CamerasWatched > 0;
            seenByCamera |= s.MercBrain.CameraView(out _, out _, out _) && s.Merc.Memory.Find(s.Spy.Pawn!) is { Visible: true, Confirmed: true };
            return seenByCamera && BotScene.Walking(s.Merc);
        }, 150f), $"viewed {viewed} seen {seenByCamera} state {s.Merc.Controller.GetStateName()} {s.Merc.Status}\n{Log(s.Merc)}");
    }
}
