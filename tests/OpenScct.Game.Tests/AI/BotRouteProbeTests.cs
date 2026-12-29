using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using OpenScct.Bots;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Net;
using OpenScct.Physics.Collision;
using OpenScct.Server;
using OpenScct.TestBots;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>
/// Where the bots of full 2v2 matches get stuck on their way. Runs only when SVM_ROUTE_PROBE names the maps (SVM_CONTENT says
/// where they are). SVM_ROUTE_SEEDS (2) and SVM_ROUTE_SECONDS (300) set the length. The report goes to
/// <c>local/test-results/ai/routes-*.txt</c>, a line for each place, the worst first.
/// </summary>
[Collection(AiMatchCollection.Name)]
public sealed class BotRouteProbeTests
{
    private const float Cell = 128f;

    [Fact]
    public void Where_bots_get_stuck()
    {
        string? maps = Environment.GetEnvironmentVariable("SVM_ROUTE_PROBE");
        Assert.SkipWhen(string.IsNullOrEmpty(maps), "SVM_ROUTE_PROBE names no maps.");
        AiDifficulty hard = AiDifficulty.For(AiSkill.Hard);
        foreach (string map in maps!.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var places = new Dictionary<(string Side, int X, int Y, int Z), (int Count, string First)>();
            var text = new StringBuilder();
            string[] watch = (Environment.GetEnvironmentVariable("SVM_ROUTE_WATCH") ?? "").Split(',');
            StringBuilder? log = Environment.GetEnvironmentVariable("SVM_ROUTE_LOG") == "1" ? new() : null;
            for (int seed = 1; seed <= Number("SVM_ROUTE_SEEDS", 2); seed++)
            {
                using var match = new AiBotMatch(new AiBotMatchSettings
                {
                    Map = map, Seed = (ulong)seed, Classes = NetClasses.Create(), Maps = BotScene.Maps, Nav = BotScene.Nav,
                    Bots = ServerBotSettings.TwoVersusTwo(hard, hard),
                });
                match.Bots.LoginAll();
                var hooked = new HashSet<NavFollower>();
                var steps = new Dictionary<string, (int Walked, int Stuck)>();
                while (match.Frame < Number("SVM_ROUTE_SECONDS", 300) * Sim.Hz && !match.Ended)
                {
                    match.Step();
                    foreach (AiController bot in match.Bots.Bots)
                    {
                        if (bot.Brain is not { } brain || bot.Controller.Pawn is not { Health: > 0 } pawn) continue;
                        string name = bot.Controller.PlayerReplicationInfo?.PlayerName ?? "?", side = brain is MercAi ? "merc" : "spy";
                        (int walked, int stuck) = steps.GetValueOrDefault(name);
                        if (pawn.Velocity.Size2D() > 60f) walked++;
                        steps[name] = (walked, stuck);
                        if (log is not null && watch.Length == 3 && name == watch[0] && match.Frame % (Sim.Hz / 2) == 0 && match.Frame / Sim.Hz is var t && t >= int.Parse(watch[1]) && t < int.Parse(watch[2]))
                            log.AppendLine($"  {match.Frame / (float)Sim.Hz:F1} at ({pawn.Location.X:F0},{pawn.Location.Y:F0},{pawn.Location.Z:F0}) speed {pawn.Velocity.Size2D():F0} yaw {pawn.Rotation.Yaw & 65535} goal ({brain.Follower.Goal.X:F0},{brain.Follower.Goal.Y:F0},{brain.Follower.Goal.Z:F0}) {brain.Status}");
                        if (!hooked.Add(brain.Follower)) continue;
                        brain.Follower.Trace += message =>
                        {
                            if (!message.StartsWith("stuck", StringComparison.Ordinal) || bot.Controller.Pawn is not { } p) return;
                            (int w, int s) = steps.GetValueOrDefault(name);
                            steps[name] = (w, s + 1);
                            FVector at = p.Location;
                            if (log is not null && side == "merc") log.AppendLine($"seed {seed} {match.Frame / Sim.Hz,4} s {name} ({at.X:F0},{at.Y:F0},{at.Z:F0}) {message.Split(':')[^1].Trim()[..Math.Min(20, message.Split(':')[^1].Trim().Length)]} | {Ahead(bot, brain.Follower, p)}");
                            var key = (side, (int)MathF.Round(at.X / Cell), (int)MathF.Round(at.Y / Cell), (int)MathF.Round(at.Z / Cell));
                            (int count, string first) = places.GetValueOrDefault(key, (0, $"({p.Location.X:F0},{p.Location.Y:F0},{p.Location.Z:F0}) seed {seed} at {match.Frame / Sim.Hz} s, {brain.Status.Split(" posts")[0]}: {message}"));
                            places[key] = (count + 1, first);
                        };
                    }
                }

                text.AppendLine($"seed {seed}: {match.Frame / Sim.Hz} s, " +
                    string.Join(", ", steps.OrderBy(s => s.Key).Select(s => $"{s.Key} walked {s.Value.Walked / Sim.Hz} s stuck {s.Value.Stuck}")));
            }

            foreach (((string side, int _, int _, int _), (int count, string first)) in places.OrderByDescending(p => p.Value.Count).ThenBy(p => p.Value.First, StringComparer.Ordinal))
            {
                text.AppendLine($"{side} {count}x {first}");
            }

            if (log is not null) text.AppendLine().Append(log);
            AiTestKit.SaveReport($"routes-{Environment.GetEnvironmentVariable("SVM_ROUTE_LABEL") ?? "now"}-{map}", text.ToString());
        }
    }

    /// <summary>The next stops of the way, and what a body on its way to the first of them meets.</summary>
    private static string Ahead(AiController bot, NavFollower follower, Pawn pawn)
    {
        if (follower.NextIndex >= follower.Path.Count) return "at the end of the way";
        FVector foot = pawn.Location - new FVector(0f, 0f, pawn.CollisionHeight), first = follower.Path[follower.NextIndex].Point;
        string stops = string.Join(" ", follower.Path.Skip(Math.Max(0, follower.NextIndex - 2)).Take(6).Select(s => $"({s.Point.X:F0},{s.Point.Y:F0},{s.Point.Z:F0}){s.Kind}{(s.Node >= 0 && !follower.Graph.Node(s.Node).Standing ? "-low" : "")}"));
        var half = new FVector(pawn.CollisionRadius, pawn.CollisionRadius, pawn.CollisionHeight - 18f);
        FVector lift = new(0f, 0f, 18f), way = first - foot;
        way.Z = 0f;
        bool blocked = bot.World.Collision.LineCheck(out FCheckResult hit, pawn, pawn.Location + lift + way, pawn.Location + lift, half,
            ETraceFlags.TRACE_Blocking | ETraceFlags.TRACE_Level | ETraceFlags.TRACE_LevelGeometry | ETraceFlags.TRACE_Volumes | ETraceFlags.TRACE_Others | ETraceFlags.TRACE_Movers);
        return $"foot {foot.Z:F0} {(pawn.bIsCrouched ? "low" : "up")} index {follower.NextIndex} steps {stops} {(blocked ? $"hits {hit.Actor?.GetType().Name} {hit.Collider} after {hit.Time * way.Size():F0} of {way.Size():F0} normal ({hit.Normal.X:F2},{hit.Normal.Y:F2},{hit.Normal.Z:F2})" : "free")}";
    }

    private static int Number(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : fallback;
}
