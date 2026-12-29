using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Physics.Collision;
using OpenScct.Physics.Movement;
using OpenScctGame.Play.Session;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>
/// A player goes through named places of a map with the forward key: up a platform, through a vent, over a fence. Runs
/// only when SVM_PLACE_WALKS names a JSON file: a list of walks with <c>name</c>, <c>map</c>, <c>side</c>, optional
/// <c>crouch</c> and <c>jump</c> (how far from the next point he jumps), and <c>points</c> of the floor, the first where
/// the player starts. A point without a height is reached at any height. It fails when one is not reached.
/// </summary>
public sealed class PlaceWalkTests
{
    [Fact]
    public void Every_place_is_reached()
    {
        string file = Environment.GetEnvironmentVariable("SVM_PLACE_WALKS") ?? "";
        Assert.SkipWhen(file.Length == 0, "SVM_PLACE_WALKS names no walks.");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file));
        var text = new StringBuilder();
        bool all = true;
        foreach (JsonElement walk in doc.RootElement.EnumerateArray())
        {
            PlaySide side = walk.TryGetProperty("side", out JsonElement s) && s.GetString() == "merc" ? PlaySide.Merc : PlaySide.Spy;
            using var run = new PlacedPlayer(walk.GetProperty("map").GetString()!, side);
            all &= Walk(run, walk, text);
        }

        TestContext.Current.TestOutputHelper?.WriteLine(text.ToString());
        Assert.True(all, text.ToString());
    }

    private static bool Walk(PlacedPlayer run, JsonElement walk, StringBuilder text)
    {
        FVector[] way = [.. walk.GetProperty("points").EnumerateArray().Select(p => new FVector(p[0].GetSingle(), p[1].GetSingle(), p.GetArrayLength() > 2 ? p[2].GetSingle() : float.NaN))];
        float jump = walk.TryGetProperty("jump", out JsonElement from) ? from.GetSingle() : 0f;
        run.Place(way[0] + new FVector(0f, 0f, run.Client.CollisionHeight + 10f), Yaw(way[1] - way[0]));
        if (walk.TryGetProperty("crouch", out JsonElement crouch) && crouch.GetBoolean())
        {
            run.Tap("bCrouch");
            run.Ticks(40);
        }

        text.AppendLine(CultureInfo.InvariantCulture, $"{walk.GetProperty("name").GetString()}: starts {Where(run)}");
        run.Session.Input.Set("BT_Up", true);
        Name state = default;
        int next = 1;
        for (int left = 6 * Sim.Hz; next < way.Length && left > 0; left--)
        {
            FVector to = way[next] - run.Client.Location;
            float feet = run.Client.Location.Z - run.Client.CollisionHeight - way[next].Z;
            if (to.Size2D() < 45f && !(MathF.Abs(feet) >= 60f))
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"  point {next}: {Where(run)}");
                next++;
                left = 6 * Sim.Hz;
                continue;
            }

            if (run.Client.Physics is EPhysics.PHYS_Walking or EPhysics.PHYS_Falling) run.ClientController.SetViewRotation(new FRotator(0, Yaw(to), 0));
            if (jump > 0f && to.Size2D() < jump)
            {
                jump = 0f;
                run.Tap("Jump");
            }

            run.Tick();
            if (run.ClientController.GetStateName() == state) continue;
            bool over = state == MovementStateNames.OnTopFence;
            state = run.ClientController.GetStateName();
            text.AppendLine(CultureInfo.InvariantCulture, $"    {state} {Where(run)}");
            if (over && state == MovementStateNames.OnFence) run.Tap("bCrouch"); // over the top: let go on the far side
        }

        run.Session.Input.Set("BT_Up", false);
        bool there = next == way.Length;
        text.AppendLine(there ? "  REACHED" : $"  STUCK before point {next}: {Where(run)}, met {Ahead(run, way[next])}");
        return there;
    }

    private static string Where(PlacedPlayer run) => string.Create(CultureInfo.InvariantCulture,
        $"{run.Client.Location.X:F0},{run.Client.Location.Y:F0} feet {run.Client.Location.Z - run.Client.CollisionHeight:F0} {run.Client.Physics}{(run.Client.IsCrawling ? " crawling" : "")}");

    /// <summary>What a body meets on its way to a place, from here and from a step higher.</summary>
    private static string Ahead(PlacedPlayer run, FVector to)
    {
        Pawn p = run.Client;
        FVector dir = to - p.Location;
        dir = new FVector(dir.X, dir.Y, 0f).SafeNormal() * 60f;
        var body = new FVector(p.CollisionRadius, p.CollisionRadius, p.CollisionHeight);
        var met = new List<string>();
        foreach (float up in (float[])[0f, 10f, 34f])
        {
            FVector from = p.Location + new FVector(0f, 0f, up);
            met.Add(((PhysicsDriver)p.XLevel!.PhysicsDriver!).Collision.LineCheck(out FCheckResult hit, p, from + dir, from, body, (ETraceFlags)0x2df)
                ? string.Create(CultureInfo.InvariantCulture, $"+{up}: {hit.Actor?.GetType().Name} collider {hit.Collider} normal {hit.Normal.X:F1},{hit.Normal.Y:F1},{hit.Normal.Z:F1} after {hit.Time * 60f:F0}")
                : $"+{up}: nothing");
        }

        return string.Join("; ", met);
    }

    private static int Yaw(FVector d) => new FVector(d.X, d.Y, 0f).Rotation().Yaw & 0xFFFF;
}
