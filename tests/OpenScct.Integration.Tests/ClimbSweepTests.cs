using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using OpenScct.Server;
using OpenScct.Physics.Movement;
using OpenScctGame.Play.Session;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>
/// Climbs every pipe and ladder of a converted map with the forward key held, as the local player of an offline match.
/// <c>SVM_REACH_MAPS</c> names the maps (<c>SVM_CONTENT</c> says where they are). The report goes to
/// <c>local/test-results/climb</c>. TOP: he reached the top and climbed off, or changed to a bar, cable or ledge there.
/// TOPSTUCK: his hands are at the top and nothing leads on. CROSSED: the map itself has a surface across the climb's own
/// line. NOGRAB: no place to take hold. CUT: he stopped short although the line is free, which fails the test.
/// </summary>
public sealed class ClimbSweepTests(ITestOutputHelper output)
{
    /// <summary>The furthest the hands may stay under the top before a climb counts as cut short.</summary>
    private const float Slack = 40f;

    [Fact]
    public void ASpyClimbsEveryPipeAndLadderToItsTop()
    {
        if (Environment.GetEnvironmentVariable("SVM_REACH_MAPS") is { Length: > 0 }) ContentPaths.Configure(null, null);
        string[] maps = (Environment.GetEnvironmentVariable("SVM_REACH_MAPS") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Where(m => WalkerRig.Maps.FindFolder(m) is not null).ToArray();
        Assert.SkipWhen(maps.Length == 0, "SVM_REACH_MAPS names no converted maps (SVM_CONTENT says where they are).");
        string folder = Path.Combine(AppContext.BaseDirectory, "climb");
        for (DirectoryInfo? d = new(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "OpenScct.slnx")) || Directory.Exists(Path.Combine(d.FullName, "tests")))
            {
                folder = Path.Combine(d.FullName, "local", "test-results", "climb");
                break;
            }
        }

        Directory.CreateDirectory(folder);
        var cut = new List<string>();
        foreach (string map in maps)
        {
            var lines = new List<string>();
            var run = new PlacedPlayer(map, PlaySide.Spy);
            TraversalDoc doc = SvMap.Load(WalkerRig.Maps.FindFolder(map)!).Traversal!;
            foreach (GERecord ge in doc.Ges)
            {
                if (ge.Kind is not (GEKind.PIPE or GEKind.LADDER)) continue;
                (string verdict, string detail) = Climb(run, ge);
                // A ride on a cable or a hang goes on after the test: start afresh.
                if (run.Client.Health <= 0 || run.Server.Health <= 0 || detail.Contains(" feet ", StringComparison.Ordinal))
                {
                    run.Dispose();
                    run = new PlacedPlayer(map, PlaySide.Spy);
                    if (verdict == "DEAD") (verdict, detail) = Climb(run, ge);
                }

                string line = string.Create(CultureInfo.InvariantCulture,
                    $"{map} {ge.Id} {ge.Kind} ({ge.P0.X:F0},{ge.P0.Y:F0}) z {ge.P0.Z:F0}..{ge.P1.Z:F0} {verdict} {detail}");
                lines.Add(line);
                if (verdict == "CUT") cut.Add(line);
            }

            run.Dispose();
            File.WriteAllLines(Path.Combine(folder, map + ".txt"), lines);
            foreach (string l in lines) output.WriteLine(l);
        }

        Assert.True(cut.Count == 0, "Cut short: " + Environment.NewLine + string.Join(Environment.NewLine, cut));
    }

    private static (string Verdict, string Detail) Climb(PlacedPlayer run, GERecord ge)
    {
        FVector n = ge.Points[2] - ge.P0;
        n.Z = 0f;
        n = n.SafeNormal();
        int yaw = (-n).Rotation().Yaw;
        float bottom = MathF.Min(ge.P0.Z, ge.P1.Z), top = MathF.Max(ge.P0.Z, ge.P1.Z);
        string grab = ge.Kind == GEKind.PIPE ? "s_OnPipe" : "s_OnLadder";
        string failed = "";
        // The lowest place he gets hold of it: from the foot, else ever higher (the foot may stand under a floor).
        for (float z = bottom + 100f; z < top - 60f; z += 64f)
        {
            FVector at = new FVector(ge.P0.X, ge.P0.Y, z) + n * 44f;
            run.Place(at, yaw);
            if (run.Client.Health <= 0) return ("DEAD", $"at z {z:F0}");
            float grabbedAt = float.NaN, best = float.MinValue;
            int still = 0;
            var states = new List<string>();
            string end = "";
            run.Session.Input.Set("BT_Up", true);
            for (int i = 0; i < 45 * Sim.Hz && end.Length == 0; i++)
            {
                run.Tick();
                string s = run.ClientController.GetStateName().ToString();
                if (states.Count == 0 || states[^1] != s) states.Add(s);
                bool on = s == grab;
                if (on && float.IsNaN(grabbedAt)) grabbedAt = run.Client.Location.Z;
                if (float.IsNaN(grabbedAt))
                {
                    if (i > 75) break;
                    continue;
                }

                if (!on && states.Contains(grab))
                {
                    end = s;
                    break;
                }

                if (run.Client.Location.Z > best + 0.5f)
                {
                    best = run.Client.Location.Z;
                    still = 0;
                }
                else if (++still > 75) end = "stuck";
            }

            // Over the top or across to a ledge: does he get anywhere from there?
            string after = "";
            if (end is not ("" or "stuck"))
            {
                for (int i = 0; i < 6 * Sim.Hz; i++)
                {
                    run.Tick();
                    string s = run.ClientController.GetStateName().ToString();
                    if (states[^1] != s) states.Add(s);
                }

                after = string.Create(CultureInfo.InvariantCulture, $" feet {run.Client.Location.Z - run.Client.CollisionHeight:F0}");
            }

            run.Session.Input.Set("BT_Up", false);
            string trail = string.Join(">", states);
            if (float.IsNaN(grabbedAt))
            {
                failed = trail;
                continue;
            }

            float hands = MathF.Max(best, run.Client.Location.Z) + (ge.Kind == GEKind.PIPE ? 90.3f : 100.5f);
            // Handing over to a bar, a cable or a ledge under the top ends the climb where the map wants it.
            bool reached = hands > top - Slack || end.StartsWith("s_Tr_", StringComparison.Ordinal) || end == "s_GrabZip";
            string where = string.Create(CultureInfo.InvariantCulture,
                $"grabbed {grabbedAt:F0} hands {hands:F0} of {top:F0} end {end}{after} at {run.Client.Location} [{trail}]");
            if (reached) return (end == "stuck" ? "TOPSTUCK" : "TOP", where);
            return (Crossed(run) ? "CROSSED" : "CUT", where + Blocker(run));
        }

        return ("NOGRAB", failed);
    }

    /// <summary>A surface lies across the middle of the body just above where it hangs.</summary>
    private static bool Crossed(PlacedPlayer run)
    {
        SBasePawn p = run.Client;
        var physics = (PhysicsDriver)p.XLevel!.PhysicsDriver!;
        FVector body = physics.ClimbingBody(new FVector(p.CollisionRadius, p.CollisionRadius, p.CollisionHeight));
        return physics.Collision.LineCheck(out _, p, p.Location + new FVector(0f, 0f, 30f), p.Location, body, (ETraceFlags)0x2df);
    }

    /// <summary>What the standing body meets just above where it hangs.</summary>
    private static string Blocker(PlacedPlayer run)
    {
        SBasePawn p = run.Client;
        FVector box = new(p.CollisionRadius, p.CollisionRadius, p.CollisionHeight);
        return ((PhysicsDriver)p.XLevel!.PhysicsDriver!).Collision.LineCheck(out FCheckResult hit, p, p.Location + new FVector(0f, 0f, 30f), p.Location, box, (ETraceFlags)0x2df)
            ? string.Create(CultureInfo.InvariantCulture, $" blocked by collider {hit.Collider} {hit.Actor?.GetType().Name} normal {hit.Normal} at {hit.Location}")
            : " nothing above";
    }
}
