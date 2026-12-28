using System.Collections.Generic;
using System.Linq;
using OpenScct.Bots;
using OpenScct.Core;
using OpenScct.Game.AI;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.TestBots;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>Whole Story rounds on retail maps: the errands happen on their own and the round is still about the objectives.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class ErrandMatchTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("Map12", 41UL)]
    [InlineData("Map12", 42UL)]
    [InlineData("FAC05", 52UL)]
    [InlineData("WAR10", 54UL)]
    public void RoundWithErrands(string map, ulong seed)
    {
        Assert.SkipUnless(BotScene.Has(map), $"The map {map} is not in this checkout (SVM_CONTENT names converted maps).");
        Assert.SkipUnless(AiTestKit.LongRuns, "Set SVM_AI_MATCHES=1 for whole rounds on retail maps.");
        AiDifficulty skill = AiDifficulty.For(AiSkill.Hard);
        var bots = new List<ServerBotSpec>();
        for (int i = 0; i < 3; i++) bots.Add(new ServerBotSpec("Spy" + (i + 1), 0, skill));
        for (int i = 0; i < 3; i++) bots.Add(new ServerBotSpec("Merc" + (i + 1), 1, skill));
        using var match = new AiBotMatch(new AiBotMatchSettings
        {
            Map = map, Bots = bots, Seed = seed, Classes = NetClasses.Create(), Maps = BotScene.Maps, Nav = BotScene.Nav,
        });
        var seen = match.Bots.Bots;
        var log = new System.Text.StringBuilder();
        var totals = new Dictionary<AiController, int>();
        AiBotMatchReport report = match.Run(660f, everySecond: m =>
        {
            foreach (AiController bot in m.Bots.Bots)
            {
                foreach ((float at, string text) in bot.Events.Since(totals.GetValueOrDefault(bot)))
                    if (text.Contains("errand", System.StringComparison.Ordinal) || text.StartsWith("team", System.StringComparison.Ordinal))
                        log.AppendLine($"{at:F1} {bot.Controller.PlayerReplicationInfo?.PlayerName} {text}");
                totals[bot] = bot.Events.Total;
            }
        });
        log.AppendLine(report.ToString());
        foreach (string line in match.Bots.Log) log.AppendLine("log: " + line);
        AiTestKit.SaveReport($"errands-{map}-{seed}", log.ToString());
        output.WriteLine(log.ToString());
        Assert.Empty(match.Bots.Log);
        Assert.True(report.Ended, "the round did not end");
        Assert.True(report.Bots.Where(b => b.Team == 0).Sum(b => b.UseRequests) > 0 && report.Bots.Where(b => b.Team == 1).Sum(b => b.Bursts) > 0, "no attack or no defence");
        // Every merc still walks his round, and every spy still goes for the objectives.
        foreach (AiController bot in seen)
        {
            int[] goals = bot.Brain!.GoalCounts;
            Assert.True(bot.Brain is MercAi merc ? merc.TrapsPlaced > 0 && goals[MercAi.GGuard] > 0 : goals[SpyAi.GHack] + goals[SpyAi.GObjective] > 0, bot.Status);
        }

        Assert.True(report.Bots.Sum(b => b.Errands.Sum()) > 0, "no errand was done");
    }
}
