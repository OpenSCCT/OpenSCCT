using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Net;
using OpenScct.Net.Cosmetics;
using OpenScct.Server.Online;
using OpenScctGame.Play;
using OpenScctGame.Play.Session;
using Xunit;

namespace OpenScctGame.Logic.Tests;

/// <summary>The host's customized bots in an offline game (docs/ONLINE.md, "Customized bots").</summary>
public sealed class BotLineupSessionTests
{
    [Fact]
    public void Offline_bots_have_the_names_and_cosmetics_of_the_host()
    {
        CosmeticItem suit = CosmeticCatalog.For(CosmeticSide.Merc, CosmeticSlot.Body).First();
        CosmeticLook look = CosmeticLook.FromIds(CosmeticSide.Merc, [suit.Id]);
        var clock = new VirtualClock();
        using var session = new PlaySession(new PlaySettings
        {
            Map = "TestBox", Side = PlaySide.Spy, PlayerName = "Shadow", Rules = PlayRules.PlayLevel, HostMode = PlayHostMode.Inline, Bots = 3,
            BotLineup = BotLineup.Empty.With(new BotProfile(1, 1) { Name = "Gravel", Look = look })
                .With(new BotProfile(0, 1) { Name = "Shadow" }), // The player's own name: the bot does without it.
        }, clock);
        for (int i = 0; i < 20 * Sim.Hz && session.LocalPawn is null; i++)
        {
            clock.Advance(1_000_000 / Sim.Hz);
            session.Step(clock.NowMicroseconds);
        }

        var seen = new Dictionary<string, long>();
        foreach (PlayerReplicationInfo p in session.Client.World.Level.AllActors<PlayerReplicationInfo>())
        {
            Assert.True(seen.TryAdd(p.PlayerName, p.SvmLook), "two players are called " + p.PlayerName);
        }

        Assert.Equal(4, seen.Count);
        Assert.Contains("Shadow", seen);
        Assert.Equal(look.Packed, seen["Gravel"]);
    }
}
