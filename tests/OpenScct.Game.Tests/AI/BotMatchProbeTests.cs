using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using OpenScct.Bots;
using OpenScct.Core;
using OpenScct.Game.AI;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.TestBots;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>
/// Whole Hard matches with what each bot did and what a server tick cost, for a comparison before and after a change.
/// Runs only when SVM_AI_PROBE names the maps; SVM_AI_PROBE_SEEDS (3) and SVM_AI_PROBE_SECONDS (240) set the length,
/// SVM_AI_PROBE_WEAPON the mercs' gun.
/// </summary>
[Collection(AiMatchCollection.Name)]
public sealed class BotMatchProbeTests
{
    [Fact]
    public void ProbeMatches()
    {
        string? maps = Environment.GetEnvironmentVariable("SVM_AI_PROBE");
        Assert.SkipWhen(string.IsNullOrEmpty(maps), "SVM_AI_PROBE names no maps.");
        int seeds = Number("SVM_AI_PROBE_SEEDS", 3);
        int seconds = Number("SVM_AI_PROBE_SECONDS", 240);
        string? weapon = Environment.GetEnvironmentVariable("SVM_AI_PROBE_WEAPON"); // A merc gun by class path.
        string label = Environment.GetEnvironmentVariable("SVM_AI_PROBE_LABEL") ?? "now";
        AiDifficulty hard = AiDifficulty.For(AiSkill.Hard);
        foreach (string map in maps!.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var text = new StringBuilder();
            for (int seed = 1; seed <= seeds; seed++)
            {
                using var match = new AiBotMatch(new AiBotMatchSettings
                {
                    Map = map, Seed = (ulong)seed, Classes = NetClasses.Create(), Maps = BotScene.Maps, Nav = BotScene.Nav,
                    Bots = weapon is null ? ServerBotSettings.TwoVersusTwo(hard, hard)
                        : ServerBotSettings.TwoVersusTwo(hard, hard).Select(b => b.Team == 0 ? b : b with { Gear = new BotGear(false, weapon, null) }).ToArray(),
                });
                match.Bots.LoginAll();
                var ticks = new List<double>();
                while (match.Frame < seconds * Sim.Hz && !match.Ended)
                {
                    long from = Stopwatch.GetTimestamp();
                    match.Step();
                    ticks.Add(Stopwatch.GetElapsedTime(from).TotalMilliseconds);
                }

                ticks.Sort();
                double sum = 0;
                foreach (double t in ticks) sum += t;
                text.AppendLine(string.Create(CultureInfo.InvariantCulture,
                    $"seed {seed}: tick ms average {sum / ticks.Count:F3} median {ticks[ticks.Count / 2]:F3} p99 {ticks[ticks.Count * 99 / 100]:F3} p99.9 {ticks[ticks.Count * 999 / 1000]:F3}"));
                text.AppendLine(match.Report().ToString());
                foreach (AiController bot in match.Bots.Bots)
                {
                    if (bot.Brain is not MercAi merc) continue;
                    // By name: the same probe then builds against an older checkout.
                    object? Count(string name) => typeof(MercAi).GetProperty(name)?.GetValue(merc);
                    text.AppendLine($"  {bot.Controller.PlayerReplicationInfo?.PlayerName}: EMF looks {merc.EmfSweeps} (through cover {Count("ThroughSweeps")}), bursts through cover {Count("ThroughBursts")}");
                }

            }

            AiTestKit.SaveReport($"probe-{label}-{map}", text.ToString());
        }
    }

    private static int Number(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : fallback;
}
