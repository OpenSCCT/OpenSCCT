using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using OpenScct.Physics.Movement;
using OpenScct.Server;
using OpenScctGame.Play.Session;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>
/// Hangs a spy on both sides of every ledge of a converted map and moves him along it to the left and to the right, as
/// the local player of an offline match. <c>SVM_REACH_MAPS</c> names the maps (<c>SVM_CONTENT</c> says where they are).
/// The report goes to <c>local/test-results/ledges</c>, one line for each way he stopped. END: the ledge ends there.
/// WALL: something solid is beside him or behind the corner. CORNER: another ledge starts at the end, but he does not go
/// on to it. STOP: he stops before the end and the way along is free. FELL: he lost his hold. These three fail the test.
/// OFF: he left the ledge for a pipe or stands on a floor.
/// </summary>
public sealed class LedgeSweepTests(ITestOutputHelper output)
{
    [Fact]
    public void A_spy_moves_along_every_ledge_to_its_end()
    {
        if (Environment.GetEnvironmentVariable("SVM_REACH_MAPS") is { Length: > 0 }) ContentPaths.Configure(null, null);
        string[] maps = (Environment.GetEnvironmentVariable("SVM_REACH_MAPS") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Where(m => WalkerRig.Maps.FindFolder(m) is not null).ToArray();
        Assert.SkipWhen(maps.Length == 0, "SVM_REACH_MAPS names no converted maps (SVM_CONTENT says where they are).");
        string folder = Path.Combine(AppContext.BaseDirectory, "ledges");
        for (DirectoryInfo? d = new(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            if (!Directory.Exists(Path.Combine(d.FullName, "tests"))) continue;
            folder = Path.Combine(d.FullName, "local", "test-results", "ledges");
            break;
        }

        Directory.CreateDirectory(folder);
        var faults = new List<string>();
        foreach (string map in maps)
        {
            TraversalDoc doc = SvMap.Load(WalkerRig.Maps.FindFolder(map)!).Traversal!;
            GERecord[] ledges = doc.Ges.Where(g => g.Kind == GEKind.LG && MathF.Abs(g.P0.Z - g.P1.Z) < 5f && (g.P1 - g.P0).Size2D() >= 80f).ToArray();
            string? only = Environment.GetEnvironmentVariable("SVM_LEDGE");
            var lines = new List<string>();
            var run = new PlacedPlayer(map, PlaySide.Spy);
            // What he passed on the way to the left and to the right, by ledge and side.
            var done = new HashSet<(string, int, string)>();
            foreach (GERecord ge in ledges)
            {
                if (only is not null && !only.Split(',').Contains(ge.Id.ToString())) continue;
                for (int side = -1; side <= 1; side += 2)
                {
                    string id = ge.Id.ToString();
                    if (done.Contains((id, side, "BT_Left")) && done.Contains((id, side, "BT_Right"))) continue;
                    // A fall from a place where he found no hold may kill him a while later.
                    Renew(ref run, map);
                    bool hangs = Hang(run, ge, side);
                    if (Renew(ref run, map)) hangs = Hang(run, ge, side);
                    if (!hangs)
                    {
                        lines.Add($"{map} {id} side {side} NOHANG");
                        continue;
                    }

                    foreach (string key in new[] { "BT_Left", "BT_Right" })
                    {
                        if (State(run) != "OnLedge" && !Hang(run, ge, side)) break;
                        string line = $"{map} {id} side {side} {key[3..]} {Shimmy(run, doc, key, done)}";
                        lines.Add(line);
                        if (line.Contains(" STOP ", StringComparison.Ordinal) || line.Contains(" CORNER ", StringComparison.Ordinal) ||
                            line.Contains(" FELL ", StringComparison.Ordinal)) faults.Add(line);
                    }
                }
            }

            run.Dispose();
            File.WriteAllLines(Path.Combine(folder, map + ".txt"), lines);
            foreach (string l in lines) output.WriteLine(l);
        }

        Assert.True(faults.Count == 0, "He stopped with nothing in the way or fell: " + Environment.NewLine + string.Join(Environment.NewLine, faults));
    }

    /// <summary>Starts a new match when he is dead, and says whether it did.</summary>
    private static bool Renew(ref PlacedPlayer run, string map)
    {
        if (run.Client.Health > 0 && run.Server.Health > 0) return false;
        run.Dispose();
        run = new PlacedPlayer(map, PlaySide.Spy);
        return true;
    }

    private static string State(PlacedPlayer run) => run.ClientController.GetStateName().ToString();

    /// <summary>Drops him past the ledge, facing it, where his body has room.</summary>
    private static bool Hang(PlacedPlayer run, GERecord ge, int side)
    {
        FVector along = (ge.P1 - ge.P0) with { Z = 0f };
        float length = along.Size();
        along *= 1f / length;
        FVector n = new FVector(-along.Y, along.X, 0f) * side;
        foreach (float part in new[] { 0.5f, 0.3f, 0.7f, 0.15f, 0.85f })
        {
            float at = Math.Clamp(length * part, 30f, length - 30f);
            FVector hang = ge.P0 + along * at + n * 38f;
            hang.Z = ge.P0.Z - 95f;
            var physics = (PhysicsDriver)run.Server.XLevel!.PhysicsDriver!;
            if (!physics.Collision.RoundClear(run.Server, hang, hang, 33f, 85f, (ETraceFlags)0x2df, out _)) continue;
            run.Place(hang, (-n).Rotation().Yaw);
            for (int i = 0; i < 30 && State(run) != "OnLedge"; i++) run.Tick();
            if (State(run) == "OnLedge" && Current(run, ge)) return true;
        }

        return false;
    }

    private static bool Current(PlacedPlayer run, GERecord ge)
    {
        SBasePawn p = run.Client;
        return (p.ZipP1 - ge.P0).Size() < 2f && (p.ZipP2 - ge.P1).Size() < 2f || (p.ZipP1 - ge.P1).Size() < 2f && (p.ZipP2 - ge.P0).Size() < 2f;
    }

    private static string Shimmy(PlacedPlayer run, TraversalDoc doc, string key, HashSet<(string, int, string)> done)
    {
        SBasePawn p = run.Client;
        FVector from = p.Location, last = from;
        float way = 0f;
        int still = 0, onPipe = 0;
        string now = "";
        GERecord? ge = null;
        run.Session.Input.Set(key, true);
        for (int i = 0; i < 60 * Sim.Hz && still < 20; i++)
        {
            run.Tick();
            now = State(run);
            if (now == "OnLedge")
            {
                onPipe = 0;
                GERecord? here = doc.Ges.FirstOrDefault(g => g.Kind == GEKind.LG && Current(run, g));
                if (here is not null)
                {
                    FVector l = (here.P1 - here.P0) with { Z = 0f };
                    int side = (new FVector(-l.Y, l.X, 0f) | (p.Location - here.P0)) > 0f ? 1 : -1;
                    if (here != ge && !done.Add((here.Id.ToString(), side, key)) && ge is not null) { ge = here; now = "round"; break; }
                    ge = here;
                }
            }
            else if (now is "s_GrabPipe" or "s_OnPipe")
            {
                // A pole in the way: the same key takes him on to the ledge behind it.
                if (++onPipe > 150) break;
            }
            else if (!now.Contains("Ledge", StringComparison.Ordinal))
            {
                break;
            }

            float moved = (p.Location - last).Size();
            way += moved;
            still = moved > 0.3f || now != "OnLedge" ? 0 : still + 1;
            last = p.Location;
        }

        run.Session.Input.Set(key, false);
        FVector stop = p.Location;
        for (int i = 0; i < 40 && now != "OnLedge" && State(run) != "OnLedge"; i++) run.Tick();
        string where = string.Create(CultureInfo.InvariantCulture, $"way {way:F0} from {from} to {stop} on {ge?.Id}");
        if (now == "round") return "GOES ON " + where;
        if (now != "OnLedge") return $"{(now is "s_PlayerJump" or "PlayerFalling" ? "FELL" : "OFF")} {now} {where}";
        if (still < 20) return "GOES ON " + where;

        p.Rotation.GetAxes(out FVector fwd, out FVector right, out _);
        FVector go = key == "BT_Left" ? -right : right;
        FVector hands = stop + fwd * 37f + new FVector(0f, 0f, 90.3f);
        FVector end = ((p.ZipP1 - hands) | go) > ((p.ZipP2 - hands) | go) ? p.ZipP1 : p.ZipP2;
        float left = (end - hands) with { Z = 0f } | go;
        var physics = (PhysicsDriver)p.XLevel!.PhysicsDriver!;
        bool Round(FVector a, FVector b, float r) => physics.Collision.RoundClear(p, a, b, r, 85f, (ETraceFlags)0x2df, out _);
        if (left < 48f)
        {
            string others = string.Join(" ", doc.Ges.Where(g => g.Kind == GEKind.LG && g != ge && MathF.Abs(g.P0.Z - end.Z) < 20f && Near(g, end) < 20f && LeadsOn(g))
                .Select(g => string.Create(CultureInfo.InvariantCulture, $"{g.Id}[{g.P0}-{g.P1} off {Near(g, end):F1}]")));
            float beside = Widest(stop, stop + go * 75f), behind = Widest(stop + go * 75f, stop + go * 75f + fwd * 75f);
            if (others.Length == 0) return $"END {where}";
            return $"{(beside < 23f || behind < 23f ? "WALL at the corner" : "CORNER")} {where} next {others} room {beside} then {behind}";

            // The other side of the same beam ends where this one does.
            bool LeadsOn(GERecord g)
            {
                FVector l = ((g.P1 - g.P0) with { Z = 0f }).SafeNormal();
                return MathF.Abs(l | go) < 0.95f || MathF.Max((g.P0 - end) | go, (g.P1 - end) | go) > 25f;
            }
        }

        float free = Widest(stop, stop + go * 10f), above = Widest(stop + go * 10f, stop + go * 10f + new FVector(0f, 0f, 50f));
        string detail = string.Create(CultureInfo.InvariantCulture, $"{left:F0} before the end, room {free} ahead, {above} above");
        // A pane stops the square body. The round one would only get a little nearer.
        bool pane = new[] { 35f, 33f }.Any(r => !physics.Collision.RoundClear(p, stop, stop + go * 10f, r, 85f, (ETraceFlags)0x2df, out FCheckResult inWay) && inWay.Actor is SVitre);
        return (pane ? "WALL (pane) " : free < 20f || above < 20f ? "WALL " : "STOP ") + detail + " " + where;

        float Widest(FVector a, FVector b)
        {
            for (float r = 35f; r > 0f; r -= 3f)
            {
                if (Round(a, b, r)) return r;
            }

            return 0f;
        }
    }

    private static float Near(GERecord g, FVector at)
    {
        FVector l = g.P1 - g.P0;
        float t = Math.Clamp(((at - g.P0) | l) / MathF.Max(1f, l.SizeSquared()), 0f, 1f);
        return (g.P0 + l * t - at).Size2D();
    }
}
