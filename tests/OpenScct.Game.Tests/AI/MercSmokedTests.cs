using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>A merc bot with smoke on him, or between him and the spy he was fighting.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class MercSmokedTests
{
    private sealed record Run(float Inside, float FirstOut, int Bursts, float LastShot, float Moved, float StoodStill, bool Asleep, bool SawThroughSmoke);

    /// <summary>
    /// Merc and spy face each other; a cloud opens on the merc or on the spy. The spy walks off to the side unseen.
    /// </summary>
    private static Run Play(string map, bool onMerc, bool mask, int pick, float seconds = 9f)
    {
        using BotScene s = BotScene.Start(map: map, seed: 9);
        Assert.True(s.Pair(450f, 800f, pick), "no pair of places");
        SBasePawn merc = s.Merc.Pawn!, spy = s.Spy.Pawn!;
        // His mines are out: he is at his post, not busy with walls.
        for (SGadget? g = merc.MyGadget; g is not null; g = g.MyGadget)
        {
            if (g is SGadMultiMinesLauncher or SGadFragGrenade || !mask && g is SGadGasMask) g.Charge = 0;
            if (!mask && g is SGadGasMask m) m.MaskDuration = 0f;
        }

        s.Seen();
        FVector cloud = onMerc ? merc.Location : spy.Location;
        s.World.Level.SpawnActor(new SSmokeEmitter { RadiusEffect = 300f }, cloud, default);
        s.Step(0.05f);
        s.Release(s.Merc);
        float start = s.Now, inside = 0f, firstOut = -1f, lastShot = -1f, moved = 0f, still = 0f;
        int bursts = 0;
        bool asleep = false, saw = false;
        float through = 0f;
        FVector last = merc.Location;
        s.Step(seconds, () =>
        {
            float t = s.Now - start;
            if (merc.Health <= 0) return;
            if (s.World.InSmoke(AiSight.Eye(merc))) inside += Sim.DeltaTime;
            else if (firstOut < 0f) firstOut = t;
            float step = (merc.Location - last).Size2D();
            last = merc.Location;
            moved += step;
            if (step < 0.2f) still += Sim.DeltaTime;
            if (s.MercBrain.Bursts > bursts)
            {
                bursts = s.MercBrain.Bursts;
                lastShot = t;
            }

            asleep |= merc.bSleeping;
            // (A head over the edge of the cloud, or a look a tenth of a second old, is no sight through it.)
            through = s.Merc.Memory.Find(spy) is { BodyVisible: true } && s.World.SmokeBetween(AiSight.Eye(merc), spy.Location) &&
                s.World.SmokeBetween(AiSight.Eye(merc), AiSight.Eye(spy)) ? through + Sim.DeltaTime : 0f;
            saw |= through > 0.25f;
        });
        return new Run(inside, firstOut, bursts, lastShot, moved, still, asleep, saw);
    }

    [Theory]
    [InlineData("TestBox", false)]
    [InlineData("TestBox", true)]
    [InlineData("FAC05", false)]
    [InlineData("BNK11", true)]
    public void AMercInACloudWalksOutOfIt(string map, bool mask)
    {
        Run[] runs = Enumerable.Range(0, 4).Select(i => Play(map, onMerc: true, mask, i)).ToArray();
        AiTestKit.SaveReport($"merc-in-smoke-{map}-{mask}", string.Join('\n', runs.Select(r => r.ToString())));
        Assert.All(runs, r =>
        {
            Assert.InRange(r.FirstOut, 0f, 3.5f);
            Assert.True(r.Inside < 4f, r.ToString());
            Assert.False(r.Asleep, r.ToString());
            Assert.False(r.SawThroughSmoke, r.ToString());
        });
    }

    [Theory]
    [InlineData("TestBox")]
    [InlineData("FAC05")]
    [InlineData("BNK11")]
    public void AMercWithACloudBeforeHimFiresShortlyThenGoesThroughIt(string map)
    {
        Run[] runs = Enumerable.Range(0, 4).Select(i => Play(map, onMerc: false, mask: false, i)).ToArray();
        AiTestKit.SaveReport($"merc-before-smoke-{map}", string.Join('\n', runs.Select(r => r.ToString())));
        Assert.All(runs, r =>
        {
            Assert.True(r.Bursts > 0, r.ToString());
            Assert.True(r.LastShot < 4f, r.ToString());
            Assert.True(r.Inside < 4.5f, r.ToString());
            Assert.False(r.Asleep, r.ToString());
            Assert.False(r.SawThroughSmoke, r.ToString());
        });
        Assert.Contains(runs, r => r.Inside > 0.3f);
        Assert.True(runs.Average(r => r.Moved) > 150f, "he stands and stares at the smoke");
    }
}
