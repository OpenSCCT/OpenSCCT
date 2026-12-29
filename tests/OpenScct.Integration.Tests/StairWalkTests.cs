using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScctGame.Play.Session;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>
/// A player walks every flight of steps of a map up and down with the forward key. Runs only when SVM_STAIR_MAPS names the
/// maps and SVM_STAIR_FLIGHTS the folder with a JSON file for each: a list of flights with their mesh and the middle of
/// each step, lowest first. The reports, <c>stairs-*.txt</c>, go to the folder
/// SVM_STAIR_REPORTS names, or the temporary one.
/// </summary>
public sealed class StairWalkTests
{
    [Fact]
    public void Every_flight_is_walked_up_and_down()
    {
        string maps = Environment.GetEnvironmentVariable("SVM_STAIR_MAPS") ?? "", folder = Environment.GetEnvironmentVariable("SVM_STAIR_FLIGHTS") ?? "";
        Assert.SkipWhen(maps.Length == 0 || folder.Length == 0, "SVM_STAIR_MAPS and SVM_STAIR_FLIGHTS name no flights.");
        foreach (string map in maps.Split(','))
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, map + ".json")));
            var text = new StringBuilder();
            int bad = 0, walked = 0;
            foreach (PlaySide side in new[] { PlaySide.Merc, PlaySide.Spy })
            {
                using var run = new PlacedPlayer(map, side);
                if (side == PlaySide.Spy) run.Tap("ChangeSpeed");
                foreach (JsonElement flight in doc.RootElement.EnumerateArray())
                {
                    FVector[] line = [.. flight.GetProperty("line").EnumerateArray().Select(p => new FVector(p[0].GetSingle(), p[1].GetSingle(), p[2].GetSingle()))];
                    foreach (bool up in new[] { true, false })
                    {
                        FVector[] way = up ? line : [.. line.Reverse()];
                        string result = Walk(run, way, up);
                        walked++;
                        if (result.StartsWith("BAD", StringComparison.Ordinal)) bad++;
                        text.AppendLine(string.Create(CultureInfo.InvariantCulture,
                            $"{result} {side} {(up ? "up" : "down")} {flight.GetProperty("mesh").GetString()} {flight.GetProperty("actor").GetString()} from {way[0].X:F0},{way[0].Y:F0},{way[0].Z:F0}"));
                    }
                }
            }

            string file = Path.Combine(Environment.GetEnvironmentVariable("SVM_STAIR_REPORTS") ?? Path.GetTempPath(), $"stairs-{map}.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, $"{map}: {walked} walks, {bad} bad\n" + text);
        }
    }

    private static string Walk(PlacedPlayer run, FVector[] way, bool up)
    {
        const float NearEnough = 45f;
        // From the floor in front of the first step, as a player comes to it. Some flights start at a wall or a drop.
        FVector ahead = new FVector(way[1].X - way[0].X, way[1].Y - way[0].Y, 0f).SafeNormal();
        FVector stood = default;
        bool stands = false;
        foreach (float back in new[] { 75f, 55f, 95f, 35f })
        {
            FVector start = way[0] - ahead * back;
            run.Place(start + new FVector(0f, 0f, run.Client.CollisionHeight + (up ? 12f : 20f)), Yaw(ahead));
            stood = run.Client.Location;
            float feet = stood.Z - run.Client.CollisionHeight;
            stands = (stood - start).Size2D() < 25f && MathF.Abs(feet - way[0].Z) < 45f && run.Client.Physics == EPhysics.PHYS_Walking;
            if (stands) break;
        }

        if (!stands)
        {
            return "skip (no floor in front of it)";
        }

        float length = 0f;
        for (int i = 1; i < way.Length; i++) length += (way[i] - way[i - 1]).Size2D();
        int next = 0, limit = (int)((length / 90f + 2.5f) * Sim.Hz), still = 0, longest = 0, fell = 0;
        float roughest = 0f, z = stood.Z, speed = 0f;
        var changes = new List<float>();
        run.Session.Input.Set("BT_Up", true);
        int tick = 0;
        for (; tick < limit && next < way.Length; tick++)
        {
            FVector at = run.Client.Location;
            while (next < way.Length && (way[next] - at).Size2D() < NearEnough) next++;
            if (next == way.Length) break;
            run.ClientController.SetViewRotation(new FRotator(0, Yaw(way[next] - at), 0));
            run.Tick();
            float moved = (run.Client.Location - at).Size2D() * Sim.Hz;
            speed += moved;
            still = moved < 30f ? still + 1 : 0;
            longest = Math.Max(longest, still);
            if (run.Client.Physics == EPhysics.PHYS_Falling) fell++;
            float change = run.Client.Location.Z - z;
            z = run.Client.Location.Z;
            changes.Add(change);
            roughest = MathF.Max(roughest, MathF.Abs(change));
        }

        run.Session.Input.Set("BT_Up", false);
        run.Ticks(5);
        bool there = next == way.Length;
        string facts = string.Create(CultureInfo.InvariantCulture,
            $"{tick / (float)Sim.Hz:F1}s speed {speed / Math.Max(1, tick):F0} still {longest / (float)Sim.Hz:F2}s jump {roughest:F0} hops {changes.FindAll(c => MathF.Abs(c) > 9f).Count} air {fell / (float)Sim.Hz:F2}s{(there ? "" : $" ended {(way[^1] - run.Client.Location).Size2D():F0} short at step {next}/{way.Length} z {run.Client.Location.Z - run.Client.CollisionHeight - way[^1].Z:F0}")}");
        return (!there || longest > Sim.Hz / 3 ? "BAD " : up && fell > Sim.Hz / 3 ? "air " : "ok  ") + facts;
    }

    private static int Yaw(FVector d) => new FVector(d.X, d.Y, 0f).Rotation().Yaw & 0xFFFF;
}
