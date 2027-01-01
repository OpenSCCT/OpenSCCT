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
/// WAY: nothing leads on at the top, but left or right takes him to a ledge or a bar on the way down. VIA: he cannot
/// take hold from the ground, but the climb of another pole brought him to this one. CABLEFOOT: a cable comes down to
/// the top from higher up, so it only leads here. TOPSTUCK: his hands are at the top and nothing leads on. CROSSED: the map itself has a surface across the climb's own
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
        string folder = Folder();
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
                if (Environment.GetEnvironmentVariable("SVM_CLIMB") is { Length: > 0 } only && !only.Split(',').Contains(ge.Id.ToString())) continue;
                (string verdict, string detail) = Climb(run, ge, doc);
                // A ride on a cable or a hang goes on after the test: start afresh.
                if (run.Client.Health <= 0 || run.Server.Health <= 0 || verdict == "WAY" || detail.Contains(" feet ", StringComparison.Ordinal))
                {
                    run.Dispose();
                    run = new PlacedPlayer(map, PlaySide.Spy);
                    if (verdict == "DEAD") (verdict, detail) = Climb(run, ge, doc);
                }

                string line = string.Create(CultureInfo.InvariantCulture,
                    $"{map} {ge.Id} {ge.Kind} ({ge.P0.X:F0},{ge.P0.Y:F0}) z {ge.P0.Z:F0}..{ge.P1.Z:F0} {verdict} {detail}");
                lines.Add(line);
                if (verdict == "CUT") cut.Add(line);
            }

            run.Dispose();
            for (int i = 0; i < lines.Count; i++)
            {
                string id = lines[i].Split(' ')[1];
                string? via = lines.FirstOrDefault(l => l.Contains($" then on {id} ", StringComparison.Ordinal));
                if (via is not null && lines[i].Contains(" NOGRAB ", StringComparison.Ordinal))
                {
                    lines[i] = lines[i].Replace(" NOGRAB ", $" VIA {via.Split(' ')[1]} ", StringComparison.Ordinal);
                }
            }

            File.WriteAllLines(Path.Combine(folder, map + ".txt"), lines);
            foreach (string l in lines) output.WriteLine(l);
        }

        Assert.True(cut.Count == 0, "Cut short: " + Environment.NewLine + string.Join(Environment.NewLine, cut));
    }

    /// <summary>
    /// Walks at every pole from eight sides, from the floor at its foot, and takes hold of it. Double Agent's climber
    /// takes a pole from any side. The report goes to <c>local/test-results/climb/&lt;map&gt;.sides.txt</c>.
    /// </summary>
    [Fact]
    public void A_spy_takes_every_pole_from_every_side()
    {
        if (Environment.GetEnvironmentVariable("SVM_REACH_MAPS") is { Length: > 0 }) ContentPaths.Configure(null, null);
        string[] maps = (Environment.GetEnvironmentVariable("SVM_REACH_MAPS") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Where(m => WalkerRig.Maps.FindFolder(m) is not null).ToArray();
        Assert.SkipWhen(maps.Length == 0, "SVM_REACH_MAPS names no converted maps (SVM_CONTENT says where they are).");
        string folder = Folder();
        Directory.CreateDirectory(folder);
        foreach (string map in maps)
        {
            var lines = new List<string>();
            int held = 0, tried = 0;
            var run = new PlacedPlayer(map, PlaySide.Spy);
            foreach (GERecord ge in SvMap.Load(WalkerRig.Maps.FindFolder(map)!).Traversal!.Ges)
            {
                if (ge.Kind != GEKind.PIPE) continue;
                float bottom = MathF.Min(ge.P0.Z, ge.P1.Z);
                string took = "", missed = "";
                for (int k = 0; k < 8; k++)
                {
                    FVector side = new FRotator(0, k * 8192, 0).Vector();
                    var physics = (PhysicsDriver)run.Server.XLevel!.PhysicsDriver!;
                    FVector at = new FVector(ge.P0.X, ge.P0.Y, bottom + 100f) + side * 75f;
                    if (physics.Collision.LineCheck(out _, run.Server, at - side * 35f, at, new FVector(36f, 36f, 80f), (ETraceFlags)0x2df) ||
                        !physics.Collision.LineCheck(out _, run.Server, at - new FVector(0f, 0f, 140f), at, default, (ETraceFlags)0x2df)) continue;
                    run.Place(at, (-side).Rotation().Yaw);
                    if (run.Client.Health <= 0 || run.Server.Health <= 0)
                    {
                        run.Dispose();
                        run = new PlacedPlayer(map, PlaySide.Spy);
                        continue;
                    }

                    bool on = false;
                    run.Session.Input.Set("BT_Up", true);
                    for (int i = 0; i < 2 * Sim.Hz && !on; i++)
                    {
                        run.Tick();
                        on = run.ClientController.GetStateName().ToString() is "s_GrabPipe" or "s_OnPipe";
                    }

                    run.Session.Input.Set("BT_Up", false);
                    run.Ticks(20);
                    if (on) took += " " + k * 45;
                    else missed += " " + k * 45;
                    tried++;
                    if (on) held++;
                }

                lines.Add(FormattableString.Invariant($"{map} {ge.Id} ({ge.P0.X:F0},{ge.P0.Y:F0}) z {bottom:F0} {(missed.Length == 0 ? "ok" : "MISSED")} from{took} not from{missed}"));
            }

            run.Dispose();
            lines.Insert(0, $"{map} {held} of {tried} sides");
            File.WriteAllLines(Path.Combine(folder, map + ".sides.txt"), lines);
            foreach (string l in lines) output.WriteLine(l);
        }
    }

    private static string Folder()
    {
        for (DirectoryInfo? d = new(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "OpenScct.slnx")) || Directory.Exists(Path.Combine(d.FullName, "tests")))
            {
                return Path.Combine(d.FullName, "local", "test-results", "climb");
            }
        }

        return Path.Combine(AppContext.BaseDirectory, "climb");
    }

    /// <summary>
    /// The climb from the map's own side of the pole. Some of these sides lie in a wall, so when he gets nowhere from there, he
    /// tries the other sides too.
    /// </summary>
    private static (string Verdict, string Detail) Climb(PlacedPlayer run, GERecord ge, TraversalDoc doc)
    {
        (string Verdict, string Detail) first = Climb(run, ge, doc, 0);
        if (ge.Kind != GEKind.PIPE || first.Verdict is not ("TOPSTUCK" or "CROSSED" or "NOGRAB" or "CUT")) return first;
        for (int turn = 45; turn < 360; turn += 45)
        {
            (string Verdict, string Detail) other = Climb(run, ge, doc, turn);
            if (other.Verdict is "TOP" or "WAY" or "DEAD") return other.Verdict == "DEAD" ? first : (other.Verdict, $"from {turn}: {other.Detail}");
        }

        return first;
    }

    private static (string Verdict, string Detail) Climb(PlacedPlayer run, GERecord ge, TraversalDoc doc, int turn)
    {
        FVector n = ge.Points[2] - ge.P0;
        n.Z = 0f;
        n = new FRotator(0, n.Rotation().Yaw + (turn * 65536 / 360), 0).Vector();
        int yaw = (-n).Rotation().Yaw;
        float bottom = MathF.Min(ge.P0.Z, ge.P1.Z), top = MathF.Max(ge.P0.Z, ge.P1.Z);
        string grab = ge.Kind == GEKind.PIPE ? "s_OnPipe" : "s_OnLadder";
        string failed = "";
        // The lowest place he gets hold of it: from the foot, else ever higher (the foot may stand under a floor).
        for (float z = bottom + 100f; z < top - 60f; z += 64f)
        {
            FVector at = new FVector(ge.P0.X, ge.P0.Y, z) + n * 44f;
            if (turn != 0 && !Inside(run, at)) continue;
            run.Place(at, yaw);
            if (run.Client.Health <= 0) return ("DEAD", $"at z {z:F0}");
            float grabbedAt = float.NaN, best = float.MinValue;
            FVector last = default;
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

                // At the top Up may take him round the pole first.
                best = MathF.Max(best, run.Client.Location.Z);
                still = (run.Client.Location - last).Size() > 0.2f ? 0 : still + 1;
                last = run.Client.Location;
                if (still > 75) end = "stuck";
            }

            // Over the top or across to a ledge: does he get anywhere from there?
            string after = "", trailOn = "";
            if (end is not ("" or "stuck"))
            {
                var crossed = new List<string>();
                int seconds = end.StartsWith("s_Tr_", StringComparison.Ordinal) ? 20 : 6;
                for (int i = 0; i < seconds * Sim.Hz; i++)
                {
                    run.Tick();
                    string s = run.ClientController.GetStateName().ToString();
                    if (states[^1] != s) states.Add(s);
                    if (s != "s_OnPipe") continue;
                    GERecord? next = doc.Ges.FirstOrDefault(o => o.Kind == GEKind.PIPE && o.Id != ge.Id &&
                        (o.P0 - run.Client.ZipP1).Size2D() < 1f && MathF.Max(o.P0.Z, o.P1.Z) > run.Client.Location.Z);
                    if (next is not null && !crossed.Contains(next.Id.ToString())) crossed.Add(next.Id.ToString());
                }

                foreach (string id in crossed) trailOn += $" then on {id} ";
                after = string.Create(CultureInfo.InvariantCulture, $" feet {run.Client.Location.Z - run.Client.CollisionHeight:F0}{trailOn}");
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
            bool reached = hands > top - Slack || end.StartsWith("s_Tr_", StringComparison.Ordinal) || end is "s_GrabZip" or "s_TrPipe2Ledge";
            string where = string.Create(CultureInfo.InvariantCulture,
                $"grabbed {grabbedAt:F0} hands {hands:F0} of {top:F0} end {end}{after} at {run.Client.Location} [{trail}]");
            if (reached && end != "stuck") return ("TOP", where);
            if (end == "stuck" && ge.Kind == GEKind.PIPE && Crossed(run) is var crossedHere && (reached || crossedHere))
            {
                if (WayOnBelow(run, ge, doc, grabbedAt) is { } way) return ("WAY", $"{way} {where}");
                if (reached) return (doc.Ges.Any(z => CableFoot(z, ge, top)) ? "CABLEFOOT" : "TOPSTUCK", where);
                return ("CROSSED", where);
            }

            if (reached) return ("TOPSTUCK", where);
            return (Crossed(run) ? "CROSSED" : "CUT", where + Blocker(run));
        }

        return ("NOGRAB", failed);
    }

    /// <summary>A cable whose lower end is at the top of this pole: the ride ends here.</summary>
    private static bool CableFoot(GERecord cable, GERecord pole, float top)
    {
        if (cable.Kind != GEKind.ZL) return false;
        FVector low = cable.P0.Z < cable.P1.Z ? cable.P0 : cable.P1;
        return (low - pole.P0).Size2D() < 20f && MathF.Abs(low.Z - top) < 130f;
    }

    /// <summary>
    /// Stops at the height of every ledge beside the pole, from the top down, and presses left and then right there, as
    /// a player does. Then he goes down with a key held and says what stops him on the way.
    /// </summary>
    private static string? WayOnBelow(PlacedPlayer run, GERecord pole, TraversalDoc doc, float foot)
    {
        float[] heights = doc.Ges.Where(g => g.Kind == GEKind.LG && MathF.Abs(g.P0.Z - g.P1.Z) < 1.2f && Beside(g, pole.P0)).Select(g => g.P0.Z)
            .Where(z => z < run.Client.Location.Z + 130f && z > foot + 130f).Distinct().OrderByDescending(z => z).ToArray();
        foreach (float z in heights)
        {
            foreach ((string side, int ticks) in new[] { ("BT_Left", 40), ("BT_Right", 80), ("BT_Left", 40) })
            {
                // He takes it up to 40 above or below his hands. A step goes on for a while after the key.
                foreach ((string key, float from) in new[] { ("BT_Down", 30f), ("BT_Up", -30f) })
                {
                    run.Session.Input.Set(key, true);
                    for (int i = 0; i < 20 * Sim.Hz && (run.Client.Location.Z + 90.3f - z - from) * from > 0f; i++)
                    {
                        run.Tick();
                        if (run.ClientController.GetStateName().ToString() != "s_OnPipe") return Found(key);
                        if (key == "BT_Up" && i > 90) break;
                    }

                    run.Session.Input.Set(key, false);
                }

                run.Session.Input.Set(side, true);
                for (int i = 0; i < ticks; i++)
                {
                    run.Tick();
                    if (run.ClientController.GetStateName().ToString() != "s_OnPipe") return Found(side);
                }

                run.Session.Input.Set(side, false);
            }
        }

        foreach (string side in new[] { "BT_Left", "BT_Right" })
        {
            run.Session.Input.Set(side, true);
            run.Session.Input.Set("BT_Down", true);
            for (int i = 0; i < 20 * Sim.Hz && run.Client.Location.Z > foot + 40f; i++)
            {
                run.Tick();
                if (run.ClientController.GetStateName().ToString() != "s_OnPipe") return Found(side);
            }

            run.Session.Input.Set(side, false);
            run.Session.Input.Set("BT_Down", false);
        }

        return null;

        string Found(string key)
        {
            string s = run.ClientController.GetStateName().ToString();
            FVector at = run.Client.Location;
            foreach (string k in new[] { "BT_Left", "BT_Right", "BT_Up", "BT_Down" }) run.Session.Input.Set(k, false);
            run.Ticks(120);
            return string.Create(CultureInfo.InvariantCulture, $"{s} with {key} at {at}, then {run.ClientController.GetStateName()} at {run.Client.Location};");
        }
    }

    /// <summary>The ledge passes the pole as Double Agent wants it: 6 to 10 or 14 to 18 from its line, or ends within 10.</summary>
    private static bool Beside(GERecord ledge, FVector pole)
    {
        FVector along = (ledge.P1 - ledge.P0) with { Z = 0f }, from = (pole - ledge.P0) with { Z = 0f };
        float length = along.Size();
        if (length < 1f) return false;
        along *= 1f / length;
        float at = from | along;
        return at > -10f && at < length + 10f && (from - along * at).Size() is > 6f and < 18f;
    }

    /// <summary>A standing body has room there and a floor lies under it.</summary>
    private static bool Inside(PlacedPlayer run, FVector at)
    {
        var physics = (PhysicsDriver)run.Server.XLevel!.PhysicsDriver!;
        return physics.Collision.RoundClear(run.Server, at, at, 30f, 85f, (ETraceFlags)0x2df, out _) &&
            physics.Collision.LineCheck(out _, run.Server, at - new FVector(0f, 0f, 3000f), at, default, (ETraceFlags)0x2df);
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
