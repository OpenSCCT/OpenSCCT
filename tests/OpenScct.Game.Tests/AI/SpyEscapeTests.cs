using OpenScct.Core;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>How a spy who is told where the mercs are gets away from one (docs/AI.md, "What the spies are told").</summary>
[Collection(AiMatchCollection.Name)]
public sealed class SpyEscapeTests
{
    private static BotScene Scene(ulong seed, float intel, params string[] gadgets)
    {
        BotScene s = BotScene.Start(seed: seed, difficulty: AiDifficulty.For(AiSkill.Expert) with { MeleeUse = 0f, MercIntel = intel }, spyGear: new BotGear(true, "", [.. gadgets]));
        Assert.True(s.Pair(450f, 900f, 2), "no open line on the map");
        // The refire time counts from the start of the match, which is only a moment ago.
        for (SGadget? g = s.Spy.Pawn!.MyGadget; g is not null; g = g.MyGadget) g.LastUsed = -10f;
        s.Spy.Controller.fDateLaunchedLastQuickGadget = -10f;
        return s;
    }

    private static void Look(BotScene s, int turn)
    {
        var look = new FRotator(0, (NavFollower.YawTo(s.Merc.Pawn!.Location, s.Spy.Pawn!.Location) + turn) & 0xFFFF, 0);
        s.Merc.Pawn.Rotation = look;
        s.Merc.Controller.SetViewRotation(look);
    }

    /// <summary>A merc who had turned away when it went off can still see, and the spy knows it.</summary>
    [Theory]
    [InlineData(0, true)]
    [InlineData(32768, false)]
    public void HeThrowsAFlashAtOnceAndSeesWhetherItBlinds(int turnsAway, bool blinds)
    {
        int thrown = 0;
        for (ulong seed = 1; seed <= 4; seed++)
        {
            using BotScene s = Scene(seed, 1f, "SBase.SGadFlashBang");
            s.Release(s.Spy);
            if (!s.Until(() =>
            {
                Look(s, 0);
                return s.Spy.Gadgets.Flashes > 0;
            }, 2.5f)) continue;
            s.Step(0.7f, () => Look(s, turnsAway));
            if (blinds && s.Merc.Controller.FlashedAt < 0f) continue;
            thrown++;
            Assert.Equal(blinds, s.Spy.Gadgets.BlindFor(s.Merc.Pawn!, s.Now) > 0f);
        }

        Assert.True(thrown >= 2, $"thrown in {thrown} of 4");
    }

    /// <summary>In a merc's view he does not stand still to draw. One who is told nothing tries his luck.</summary>
    [Theory]
    [InlineData(1f, false)]
    [InlineData(0f, true)]
    public void HeDrawsNoGunWhileAMercLooksAtHim(float intel, bool draws)
    {
        bool drew = false;
        for (ulong seed = 1; seed <= 4; seed++)
        {
            using BotScene s = Scene(seed, intel);
            s.Release(s.Spy);
            s.Step(1.5f, () =>
            {
                Look(s, 0);
                if (s.World.LineOpen(AiSight.Eye(s.Merc.Pawn!), AiSight.BodyCenter(s.Spy.Pawn!))) drew |= s.Spy.Brain!.Goal == SpyAi.GShock;
            });
        }

        Assert.Equal(draws, drew);
    }

    /// <summary>In a merc's view he is off at once, by the plain way, while the careful one is still searched.</summary>
    [Fact]
    public void HeDoesNotStandInAMercsViewWhileHisWayIsSearched()
    {
        int seen = 0, stood = 0, tick = 0;
        for (ulong seed = 1; seed <= 4; seed++)
        {
            using BotScene s = Scene(seed, 1f);
            s.Release(s.Spy);
            s.Step(4f, () =>
            {
                Look(s, 0);
                // The tick's budget is gone, as with a full server: a search takes its smallest steps.
                s.World.ChargeWork(1_000_000);
                if (!s.World.LineOpen(AiSight.Eye(s.Merc.Pawn!), AiSight.BodyCenter(s.Spy.Pawn!))) return;
                seen++;
                if (s.Spy.Brain!.Follower.Planning) stood++;
                // Something else to walk to, twice a second.
                else if (++tick % 15 == 0) s.Spy.Brain.Follower.Clear();
            });
        }

        Assert.True(seen > 60, $"in view for {seen} ticks");
        Assert.Equal(0, stood);
    }
}
