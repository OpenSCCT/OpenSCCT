using System;
using System.Linq;
using OpenScct.Bots;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.TestBots;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>Merc Deathmatch: every bot for himself.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class MercDeathmatchTests(ITestOutputHelper output)
{
    private static AiBotMatch Start(string map, int bots, ulong seed, AiSkill skill = AiSkill.Hard)
    {
        Assert.SkipUnless(BotScene.Has(map), $"The map {map} is not in this checkout (SVM_CONTENT names converted maps).");
        var match = new AiBotMatch(new AiBotMatchSettings
        {
            Map = map, Seed = seed, Classes = NetClasses.Create(), Maps = BotScene.Maps, Nav = BotScene.Nav,
            GameOptions = "?GameMode=7?TimeLimit=10?LivesATT=0?TimesRespawnsATT=5?LivesDEF=0?GoalScore=50",
            Bots = Enumerable.Range(1, bots).Select(i => new ServerBotSpec("Merc" + i, 1, AiDifficulty.For(skill))).ToList(),
        });
        match.Bots.LoginAll();
        return match;
    }

    [Theory]
    [InlineData(MapCatalog.TestBox, 3)]
    [InlineData("BNK11", 4)]
    [InlineData("FAC05", 4)]
    public void BotsHuntEachOther(string map, int bots)
    {
        using AiBotMatch match = Start(map, bots, 5);
        bool enemies = false, helped = false, called = false;
        AiBotMatchReport report = match.Run(150f, everySecond: m =>
        {
            Assert.Equal(EGameMode.GM_MercDeathMatch, m.Host.Game!.MatchInfo!.GameMode);
            if (m.Bots.World is not { } world) return;
            enemies |= m.Bots.Bots.Any(b => b.Pawn is not null && b.Enemies.Count == bots - 1);
            helped |= m.Bots.Bots.Any(b => b.TeamPlay.Goal != TeamGoal.None);
            called |= world.Teams.Any(t => t.Callouts.Count > 0);
        });
        output.WriteLine(report.ToString());
        Assert.True(enemies);
        Assert.False(helped);
        Assert.False(called);
        Assert.True(report.Bots.Sum(b => b.Kills) >= 3, report.ToString());
        Assert.True(report.Bots.Count(b => b.Kills > 0) >= 2, report.ToString());
    }

    /// <summary>Use on a sleeping rival would revive him, so he is shot where he lies.</summary>
    [Fact]
    public void ARivalOnTheFloorIsShotAndNotHelpedUp()
    {
        using AiBotMatch match = Start(MapCatalog.TestBox, 2, 3);
        AiController[] bots = match.Bots.Bots.ToArray();
        for (int i = 0; i < 40 * Sim.Hz && !bots.All(BotScene.Walking); i++) match.Step();
        AiController hunter = bots[0], down = bots[1];
        down.Held = hunter.Held = true;
        SBasePawn body = down.Controller.SBPawn!, merc = hunter.Controller.SBPawn!;
        NavGraph graph = match.Bots.World!.MercNav;
        FVector lift = new(0f, 0f, 120f);
        int home = graph.NearestNode(merc.Location, merc.CollisionHeight);
        FVector from = graph.Node(home).Floor;
        FVector at = Enumerable.Range(0, graph.NodeCount).Select(n => graph.Node(n)).First(n => n.Standing &&
            (n.Floor - from).Size() is > 450f and < 700f && MathF.Abs(n.Floor.Z - from.Z) < 8f && match.Bots.World.LineOpen(n.Floor + lift, from + lift)).Floor;
        Assert.True(body.SetLocation(at + new FVector(0f, 0f, body.CollisionHeight + 2f)));
        hunter.Controller.SetViewRotation(new FRotator(0, NavFollower.YawTo(from, at), 0));
        down.Controller.eventMirrorState(new Name("s_FallDown"), new Name("DIE_InPlace"));
        for (int i = 0; i < 9 * Sim.Hz && !body.bSleeping; i++) match.Step();
        Assert.True(body.bLyingOnGround, down.Controller.GetStateName().ToString());
        hunter.Held = false;
        int uses = 0;
        for (int i = 0; i < 15 * Sim.Hz && body.Health > 0 && !body.bDeleteMe; i++)
        {
            match.Step();
            uses += hunter.LastInput.bUsing;
            Assert.False(hunter.Controller.GetStateName().ToString().StartsWith("s_Reanimate", StringComparison.Ordinal));
        }

        Assert.True(body.Health <= 0 || body.bDeleteMe, hunter.Status);
        Assert.Equal(0, uses);
    }
}
