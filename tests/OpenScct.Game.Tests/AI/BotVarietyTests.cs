using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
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

/// <summary>
/// How much the bots' play differs from round to round, over match seeds: the spies' routes and first objectives and
/// the mercs' mines. The measurement runs only when SVM_AI_VARIETY names the maps (docs/AI.md, "Variety").
/// </summary>
[Collection(AiMatchCollection.Name)]
public sealed class BotVarietyTests
{
    private sealed class Life
    {
        public int Bot;
        public int Number, Requests;
        public string First = "-";
        public readonly HashSet<(int, int, int)> Cells = new();
        public float Start, HackAt = -1f;
        public float Length;
    }

    private sealed class Sample
    {
        public readonly List<Life> Lives = new();
        public readonly List<(string Kind, FVector At)> Mines = new();
        public float TrapLoss;
        public int TrapPicks;
        public int Hacked, SpyDeaths, MercDeaths, Taken;
        public float FirstHack = -1f;
    }

    private static Sample Play(string map, ulong seed, float seconds)
    {
        using var match = new AiBotMatch(new AiBotMatchSettings
        {
            Map = map, Seed = seed, Classes = NetClasses.Create(), Maps = BotScene.Maps, Nav = BotScene.Nav,
            Bots = ServerBotSettings.TwoVersusTwo(AiDifficulty.For(AiSkill.Hard), AiDifficulty.For(AiSkill.Hard)),
        });
        match.Bots.LoginAll();
        var sample = new Sample();
        var now = new Life?[8];
        var last = new FVector[8];
        var mines = new HashSet<SMines>();
        while (match.Frame < 40 * Sim.Hz && !match.Bots.Bots.All(BotScene.Walking)) match.Step();
        long end = match.Frame + (long)(seconds * Sim.Hz);
        while (match.Frame < end && !match.Ended)
        {
            match.Step();
            if (match.Frame % 6 != 0) continue;
            float t = match.Frame / (float)Sim.Hz;
            for (int i = 0; i < match.Bots.Bots.Count; i++)
            {
                AiController bot = match.Bots.Bots[i];
                if (bot.Brain is not SpyAi spy || bot.Pawn is not { Health: > 0 } pawn)
                {
                    now[i] = null;
                    continue;
                }

                if (now[i] is not { } life)
                {
                    sample.Lives.Add(life = now[i] = new Life { Bot = i, Number = sample.Lives.Count(l => l.Bot == i), Start = t, Requests = spy.Requests });
                    last[i] = pawn.Location;
                }

                if (life.HackAt >= 0f || t - life.Start > 60f) continue;
                life.Length += (pawn.Location - last[i]).Size();
                last[i] = pawn.Location;
                life.Cells.Add(((int)MathF.Floor(pawn.Location.X / 384f), (int)MathF.Floor(pawn.Location.Y / 384f), (int)MathF.Floor(pawn.Location.Z / 256f)));
                if (life.First == "-" && spy.Objective is { } target) life.First = target.Location.ToString();
                if (spy.Requests > life.Requests) life.HackAt = t;
            }

            foreach (SMines mine in match.Bots.World!.Level.AllActors<SMines>())
            {
                if (!mine.bDeleteMe && mines.Add(mine)) sample.Mines.Add((mine.GetType().Name, mine.Location));
            }
        }

        AiBotMatchReport report = match.Report();
        foreach (AiController bot in match.Bots.Bots)
        {
            if (bot.Brain is not MercAi merc) continue;
            sample.TrapPicks += merc.TrapPicks;
            sample.TrapLoss += merc.TrapScoreLoss;
        }

        sample.Hacked = report.Bots.Sum(b => b.Hacked);
        sample.Taken = report.ObjectivesTaken;
        sample.SpyDeaths = report.Bots.Where(b => b.Team == 0).Sum(b => b.Deaths);
        sample.MercDeaths = report.Bots.Where(b => b.Team == 1).Sum(b => b.Deaths);
        return sample;
    }

    private static double Apart(Life a, Life b) => a.Cells.Count == 0 || b.Cells.Count == 0 ? 1.0
        : 1.0 - ((double)a.Cells.Intersect(b.Cells).Count() / a.Cells.Union(b.Cells).Count());

    [Fact]
    public void MeasureVarietyOverSeeds()
    {
        string? maps = Environment.GetEnvironmentVariable("SVM_AI_VARIETY");
        Assert.SkipWhen(string.IsNullOrEmpty(maps), "SVM_AI_VARIETY names the maps to measure.");
        int seeds = int.TryParse(Environment.GetEnvironmentVariable("SVM_AI_VARIETY_SEEDS"), out int n) ? n : 20;
        var text = new StringBuilder();
        foreach (string map in maps!.Split(','))
        {
            _ = Play(map, 1, 0.1f);
            var samples = new Sample[seeds];
            Parallel.For(0, seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => samples[i] = Play(map, (ulong)(i + 1), 150f));
            text.AppendLine($"{map}, {seeds} seeds");
            Life[] firsts = samples.SelectMany(s => s.Lives.Where(l => l.Number == 0)).ToArray();
            foreach (IGrouping<int, Life> bot in firsts.GroupBy(l => l.Bot).OrderBy(g => g.Key))
            {
                Life[] l = bot.ToArray();
                var pairs = (from a in Enumerable.Range(0, l.Length) from b in Enumerable.Range(0, a) select Apart(l[a], l[b])).ToArray();
                text.AppendLine(Line($"  spy {bot.Key}: first objectives {l.Select(x => x.First).Distinct().Count()} ({string.Join(' ', l.GroupBy(x => x.First).Select(g => g.Count()).OrderDescending())}), route difference {pairs.Average():F3}, cells used {l.SelectMany(x => x.Cells).Distinct().Count()}, walked {l.Average(x => x.Length):F0} uu"));
            }

            var twice = samples.SelectMany(s => s.Lives.GroupBy(l => l.Bot).SelectMany(g => g.Zip(g.Skip(1), Apart))).ToArray();
            if (twice.Length > 0) text.AppendLine(Line($"  one spy, life after life: route difference {twice.Average():F3} ({twice.Length} pairs)"));
            (int Seed, FVector At)[] mines = samples.SelectMany((s, i) => s.Mines.Select(m => (i, m.At))).ToArray();
            var spots = new List<(FVector At, int Count)>();
            foreach ((_, FVector at) in mines)
            {
                int k = spots.FindIndex(p => (p.At - at).Size() < 120f);
                if (k < 0) spots.Add((at, 1));
                else spots[k] = (spots[k].At, spots[k].Count + 1);
            }

            // Of the mines of one round, the part a player finds within 120 uu of where a mine of another round was.
            double known = 0, pairsOfRounds = 0;
            for (int a = 0; a < seeds; a++)
            for (int b = 0; b < seeds; b++)
            {
                if (a == b || samples[a].Mines.Count == 0) continue;
                known += samples[a].Mines.Count(m => samples[b].Mines.Any(o => (o.At - m.At).Size() < 120f)) / (double)samples[a].Mines.Count;
                pairsOfRounds++;
            }

            text.AppendLine(Line($"  mines {mines.Length}, spots {spots.Count}, most used spot {(spots.Count == 0 ? 0 : spots.Max(p => p.Count))}, repeated from another round {known / Math.Max(1, pairsOfRounds):P1}, score behind the best wall {samples.Sum(s => s.TrapLoss) / Math.Max(1, samples.Sum(s => s.TrapPicks)):F0}"));
            text.AppendLine(Line($"  hacked {samples.Sum(s => s.Hacked)}, objectives {samples.Sum(s => s.Taken)}, spy deaths {samples.Sum(s => s.SpyDeaths)}, merc deaths {samples.Sum(s => s.MercDeaths)}, first hack {firsts.Where(l => l.HackAt >= 0).Select(l => l.HackAt - l.Start).DefaultIfEmpty(-1).Average():F1} s ({firsts.Count(l => l.HackAt >= 0)} of {firsts.Length})"));
        }

        AiTestKit.SaveReport("bot-variety", text.ToString());
    }

    private static string Line(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
}
