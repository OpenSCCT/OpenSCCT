using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenScct.Bots;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.Movement;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.TestBots;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>
/// Full 2v2 Story rounds of bots, one line per round, to compare the spies' win rate with that of human rounds.
/// Runs only when SVM_WINRATE names the maps; SVM_WINRATE_SEEDS "first-last", SVM_WINRATE_SKILL (Expert) and
/// SVM_WINRATE_OUT (the file the lines are added to) set the rest, SVM_WINRATE_LOG=1 adds each round's report and the spies' lives.
/// SVM_WINRATE_TRACE=1 adds what every bot decided, with the time and the place.
/// SVM_WINRATE_CLIPS names the converted character clips: without them some climbs do not work as in the game.
/// </summary>
[Collection(AiMatchCollection.Name)]
public sealed class BotWinRateTests
{
    [Fact]
    public void PlaysRounds()
    {
        string? maps = Environment.GetEnvironmentVariable("SVM_WINRATE");
        Assert.SkipWhen(string.IsNullOrEmpty(maps), "SVM_WINRATE names no maps.");
        int[] seeds = (Environment.GetEnvironmentVariable("SVM_WINRATE_SEEDS") ?? "1-4").Split('-').Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        AiSkill skill = AiDifficulty.TryParse(Environment.GetEnvironmentVariable("SVM_WINRATE_SKILL"), out AiSkill s0) ? s0 : AiSkill.Expert;
        string file = Environment.GetEnvironmentVariable("SVM_WINRATE_OUT") ?? "winrate.txt";
        bool log = Environment.GetEnvironmentVariable("SVM_WINRATE_LOG") == "1";
        bool trace = Environment.GetEnvironmentVariable("SVM_WINRATE_TRACE") == "1";
        IPawnAnimationSource? clips = Environment.GetEnvironmentVariable("SVM_WINRATE_CLIPS") is { Length: > 0 } chars ? PawnAnimationSource.FromContent(chars) : null;
        NetClassRegistry classes = NetClasses.Create();
        foreach (string map in maps!.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(BotScene.Has))
        {
            for (int seed = seeds[0]; seed <= seeds[1]; seed++)
            {
                using var match = new AiBotMatch(new AiBotMatchSettings
                {
                    Map = map, Seed = (ulong)seed, Classes = classes, Maps = BotScene.Maps, Nav = BotScene.Nav,
                    Bots = ServerBotSettings.TwoVersusTwo(AiDifficulty.For(skill), AiDifficulty.For(skill)),
                });
                // The climbs that a clip's own root carries need the converted clips, as the game has them.
                if (clips is not null)
                {
                    Level level = match.Host.World.Level;
                    level.SetService(new MovementService(clips, level.GetService<MovementService>()?.Hooks));
                }

                AiLifeTrace? lives = log ? new AiLifeTrace(match) : null;
                var told = new List<string>();
                var read = new Dictionary<AiController, int>();
                AiBotMatchReport r = match.Run(720f, 0f, trace ? m => Told(m, read, told) : null, lives);
                File.AppendAllText(file, string.Create(CultureInfo.InvariantCulture,
                    $"ROUND {map} {seed} {skill} winner={(r.Ended ? r.WinningTeam == 0 ? "spies" : "mercs" : "none")} raw={r.WinningTeam} reason={r.WinningReason} t={r.MatchSeconds:F0} obj={r.ObjectivesTaken}/{r.ObjectivesNeeded} spydeaths={r.MercKills} mercdeaths={r.SpyKills}{Environment.NewLine}") +
                    string.Concat(told) + (log ? r + Environment.NewLine + string.Join(Environment.NewLine, lives!.Lines) + Environment.NewLine : ""));
            }
        }
    }

    /// <summary>What the bots decided in the last second.</summary>
    private static void Told(AiBotMatch match, Dictionary<AiController, int> read, List<string> told)
    {
        foreach (AiController bot in match.Bots.Bots)
        {
            FVector at = bot.Controller.Pawn?.Location ?? default;
            foreach ((float time, string text) in bot.Events.Since(read.GetValueOrDefault(bot)))
                told.Add(string.Create(CultureInfo.InvariantCulture, $"TOLD {time:F1} {(bot.Brain is SpyAi ? "spy" : "merc")} {bot.Controller.PlayerReplicationInfo?.PlayerName} ({at.X:F0},{at.Y:F0},{at.Z:F0}) {text}{Environment.NewLine}"));
            read[bot] = bot.Events.Total;
        }
    }
}
