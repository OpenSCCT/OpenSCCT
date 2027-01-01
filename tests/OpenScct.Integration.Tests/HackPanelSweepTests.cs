using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Game.Svm;
using OpenScct.Physics.Movement;
using OpenScct.Physics.Collision;
using OpenScct.Server;
using OpenScctGame.Play.Session;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>
/// Uses every door panel and every door sensor of a converted Double Agent map through the ordinary key, over the
/// offline match's own network link. <c>SVM_REACH_MAPS</c> names the maps (<c>SVM_CONTENT</c> says where they are).
/// The report goes to <c>local/test-results/panels</c>.
/// </summary>
public sealed class HackPanelSweepTests(ITestOutputHelper output)
{
    private static string[] Maps() =>
        (Environment.GetEnvironmentVariable("SVM_REACH_MAPS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    [Fact]
    public void Spies_hack_every_panel_and_mercenaries_repair_it()
    {
        string[] maps = Maps();
        Assert.SkipWhen(maps.Length == 0, "Set SVM_REACH_MAPS to play the panels of converted maps.");
        ContentPaths.Configure(null, null);
        var bad = new List<string>();
        foreach (string map in maps)
        {
            var lines = new List<string>();
            void Say(bool ok, string what)
            {
                lines.Add((ok ? "ok   " : "FAIL ") + map + " " + what);
                if (!ok) bad.Add(lines[^1]);
            }

            using (var run = new PlacedPlayer(map, PlaySide.Spy))
            {
                foreach (HackPanel panel in Panels(run)) Say(Use(run, panel, true, out string how), $"hack {panel.Event} {how}");
                foreach (SPresenceTrigger sensor in Sensors(run))
                {
                    bool spies = SpyZoneAt(run, sensor);
                    if (Doors(run, sensor.Event).Any(d => Held(run, d))) continue;      // a panel hacked above holds it open
                    if (!ForSpies(sensor) && spies) continue;                           // the zone itself is tried on its own
                    Say(Enter(run, sensor) == spies, $"spy at {sensor.Event} {sensor.Location} ({(spies ? "his" : "not his")})");
                }
            }

            using (var run = new PlacedPlayer(map, PlaySide.Merc))
            {
                foreach (SPresenceTrigger sensor in Sensors(run))
                {
                    bool spies = ForSpies(sensor);
                    if (!spies) Say(Enter(run, sensor), $"merc at {sensor.Event} {sensor.Location}");
                }

                foreach (HackPanel panel in Panels(run))
                {
                    if (!panel.Hacked) panel.Used(null);
                    run.Ticks(30);
                    Say(Use(run, panel, false, out string how), $"repair {panel.Event} {how}");
                }
            }

            string folder = Path.Combine(TestPaths(), "panels");
            Directory.CreateDirectory(folder);
            File.WriteAllLines(Path.Combine(folder, map + ".txt"), lines);
            foreach (string l in lines) output.WriteLine(l);
        }

        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
    }

    /// <summary>Where players really stand: ahead of the panel, to its right, turned away from it (degrees), crouched.</summary>
    private static readonly (float Ahead, float Side, float Turned, bool Crouched)[] Poses =
    [
        (55f, 0f, 0f, false), (55f, 0f, 0f, true), (45f, 30f, 0f, false), (45f, -30f, 0f, false), (80f, 0f, 0f, false),
        (80f, 35f, 0f, false), (80f, -35f, 0f, false), (60f, 0f, 40f, false), (60f, 0f, -40f, false), (60f, 25f, -40f, false),
        (60f, -25f, 40f, false), (85f, 0f, 0f, true), (55f, 30f, 0f, true), (55f, -30f, 0f, true),
    ];

    /// <summary>
    /// Every panel on its own, from its own side: what the key offers must work, and the HUD of the spy must count down.
    /// Then again right after the other side's panel was hacked and repaired, and after a hack there was given up.
    /// </summary>
    [Fact]
    public void Every_panel_works_from_where_a_player_stands()
    {
        string[] maps = Maps();
        Assert.SkipWhen(maps.Length == 0, "Set SVM_REACH_MAPS to play the panels of converted maps.");
        ContentPaths.Configure(null, null);
        var bad = new List<string>();
        foreach (string map in maps)
        {
            var lines = new List<string>();
            using (var run = new PlacedPlayer(map, PlaySide.Spy))
            {
                foreach (HackPanel panel in Panels(run).Where(p => Environment.GetEnvironmentVariable("SVM_PANEL") is not { Length: > 0 } only || p.Event.ToString().Contains(only, StringComparison.Ordinal)))
                {
                    int offered = 0, standing = 0;
                    foreach (var pose in Poses)
                    {
                        (string verdict, string how) = Pose(run, panel, pose.Ahead, pose.Side, pose.Turned, pose.Crouched);
                        if (verdict is not ("no room" or "fell")) standing++;
                        if (verdict is not ("no room" or "not offered" or "fell")) offered++;
                        Say(verdict, panel, string.Create(CultureInfo.InvariantCulture, $"{pose.Ahead:F0} ahead {pose.Side:F0} aside turned {pose.Turned:F0} {(pose.Crouched ? "crouched" : "standing")}: {how}"));
                    }

                    Say(offered > 0 || standing == 0 ? "ok" : "FAIL", panel, $"offered from {offered} of {standing} places");
                    foreach (HackPanel twin in Panels(run).Where(p => !ReferenceEquals(p, panel) && p.Event == panel.Event))
                    {
                        Pose(run, twin, 55f, 0f, 0f, false);
                        (string verdict, string how) = Pose(run, panel, 55f, 0f, 0f, false);
                        Say(verdict, panel, "after the other panel: " + how);
                        Pose(run, twin, 55f, 0f, 0f, false, giveUp: true);
                        (verdict, how) = Pose(run, panel, 55f, 0f, 0f, false);
                        Say(verdict, panel, "after a hack given up at the other panel: " + how);
                    }
                }
            }

            string folder = Path.Combine(TestPaths(), "panels");
            Directory.CreateDirectory(folder);
            File.WriteAllLines(Path.Combine(folder, map + ".poses.txt"), lines);
            foreach (string l in lines) output.WriteLine(l);

            void Say(string verdict, HackPanel panel, string what)
            {
                lines.Add($"{verdict,-12}{map} {panel.Event} {panel.Location} {what}");
                if (verdict == "FAIL") bad.Add(lines[^1]);
            }
        }

        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
    }

    private static (string Verdict, string How) Pose(PlacedPlayer run, HackPanel panel, float ahead, float aside, float turned, bool crouched, bool giveUp = false)
    {
        if (panel.Hacked)
        {
            panel.Used(null);
            run.Ticks(150);     // a door that shuts where he is put down would push him
        }

        FVector front = panel.Rotation.Vector(), right = new(-front.Y, front.X, 0f);
        FVector at = panel.Location + front * ahead + right * aside;
        int yaw = (panel.Location - at with { Z = panel.Location.Z }).Rotation().Yaw + (int)(turned * 65536f / 360f);
        if (run.Server.bIsCrouched) run.Tap("bCrouch");
        run.Place(at, yaw);
        run.Ticks(45);
        if (crouched)
        {
            run.Tap("bCrouch");
            run.Ticks(60);
        }

        FVector stands = run.Client.Location - at;
        if (MathF.Abs(stands.Z) > 90f || stands.Size2D() > 12f || run.Client.Physics != EPhysics.PHYS_Walking) return ("no room", $"he stood {run.Client.Location}");
        // Put down inside a door leaf or a frame, where nobody walks to.
        var physics = (PhysicsDriver)run.Server.XLevel!.PhysicsDriver!;
        if (!physics.Collision.RoundClear(run.Server, run.Server.Location, run.Server.Location, 20f, run.Server.CollisionHeight - 5f, (ETraceFlags)0x2df, out _))
            return ("no room", $"he stood inside something at {run.Client.Location}");
        if (run.ClientController.IManager?.HasUsableInteractions() != true || panel.TriggerInteraction?.CanUse(run.ClientController) != true)
        {
            return ("not offered", $"at {run.Client.Location}");
        }

        run.Session.Input.Set("bUsing", true);
        var states = new List<string>();
        bool counted = false;
        int used = 0;
        for (int t = 0; t < 12 * Sim.Hz && !panel.Hacked; t++)
        {
            run.Tick();
            if (t == 12) run.Session.Input.Set("bUsing", false);
            string s = run.ClientController.GetStateName().ToString();
            if (states.Count == 0 || !states[^1].StartsWith(s + "@", StringComparison.Ordinal))
                states.Add(string.Create(CultureInfo.InvariantCulture, $"{s}@{run.Client.Location.X:F0},{run.Client.Location.Y:F0},{run.Client.Location.Z:F0}"));
            if (s == "s_Hack_Use" && ++used == Sim.Hz)
            {
                counted = panel.TriggerInteraction is { } entry && entry.MinTriggerTime != 0f;
                if (!giveUp) continue;
                run.Hold(["BT_Down"], 0.5);
                break;
            }
        }

        run.Session.Input.Set("bUsing", false);
        run.Ticks(90);      // the spy's hands come down
        string trail = string.Join(">", states);
        if (giveUp) return (panel.Hacked ? "FAIL" : "ok", trail);
        // He stood on a crate or a step and walked off it: the key works again from the floor.
        if (!panel.Hacked && trail.Contains("PlayerFalling", StringComparison.Ordinal)) return ("fell", trail);
        if (!panel.Hacked) return ("FAIL", $"not hacked, he stood {run.Client.Location} [{trail}]");
        if (!Panels(run).Where(p => p.Event == panel.Event).All(p => p.Hacked)) return ("FAIL", "the other panel does not know");
        return counted ? ("ok", "hacked") : ("FAIL", "hacked, but no time was shown");
    }

    private static string TestPaths()
    {
        DirectoryInfo? d = new(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "global.json"))) d = d.Parent;
        return Path.Combine(d?.FullName ?? AppContext.BaseDirectory, "local", "test-results");
    }

    private static List<T> All<T>(PlacedPlayer run) where T : Actor
    {
        var all = new List<T>();
        foreach (T a in run.Server.XLevel!.AllActors<T>()) all.Add(a);
        return all;
    }

    private static List<HackPanel> Panels(PlacedPlayer run) => All<HackPanel>(run);

    private static List<SPresenceTrigger> Sensors(PlacedPlayer run) =>
        All<SPresenceTrigger>(run).Where(s => s.Event.ToString().StartsWith("Door_", StringComparison.Ordinal)).ToList();

    private static List<Mover> Doors(PlacedPlayer run, Name tag) => All<Mover>(run).Where(m => m.Tag == tag).ToList();

    private static bool Held(PlacedPlayer run, Mover door) => Panels(run).Any(p => p.Hacked && p.Event == door.Tag);

    private static bool Open(Mover door) => door.KeyNum != 0;

    /// <summary>His own team's first start.</summary>
    private static FVector Home(PlacedPlayer run) =>
        All<PlayerStart>(run).First(s => s.TeamNumber == (run.Server is SPAWNDEFENSE ? 1 : 0)).Location;

    /// <summary>A spy zone of the same door that reaches the middle of <paramref name="sensor"/>.</summary>
    private static bool SpyZoneAt(PlacedPlayer run, SPresenceTrigger sensor) => Sensors(run).Any(s =>
        s.Event == sensor.Event && ForSpies(s) && MathF.Abs(s.Location.Z - sensor.Location.Z) < s.CollisionHeight + 90f &&
        new FVector(s.Location.X - sensor.Location.X, s.Location.Y - sensor.Location.Y, 0f).Size() < s.CollisionRadius + 50f);

    private static bool ForSpies(SPresenceTrigger s) => s.DetectedClass.ToString().Contains("SPawnAttaque", StringComparison.OrdinalIgnoreCase);

    /// <summary>Stands at the panel and holds the use key until its state turns; then its doors must follow, and stay.</summary>
    private static bool Use(PlacedPlayer run, HackPanel panel, bool hack, out string how)
    {
        if (panel.Hacked == hack)
        {
            how = "already done by its twin";
            return true;
        }

        FVector front = panel.Rotation.Vector();
        FVector at = panel.Location + front * 50f;
        FVector use = panel.UseRelativeLocation, side = new(-front.Y, front.X, 0f);
        at = panel.Location + front * (use.X + 8f) + side * use.Y;
        run.Place(at, (-front).Rotation().Yaw);
        run.Ticks(90);
        if (MathF.Abs(run.Client.Location.Z - at.Z) > 150f)
        {
            how = string.Create(CultureInfo.InvariantCulture, $"at {panel.Location} NO FLOOR in front, he fell to {run.Client.Location.Z:F0}");
            return Panels(run).Any(p => !ReferenceEquals(p, panel) && p.Event == panel.Event);      // its twin serves the door
        }

        run.Session.Input.Set("bUsing", true);
        int t = 0;
        var states = new List<string>();
        for (; t < 12 * Sim.Hz && panel.Hacked != hack; t++)
        {
            run.Tick();
            string s = run.ClientController.GetStateName().ToString();
            if (states.Count == 0 || states[^1] != s) states.Add(s);
            if (t == 12) run.Session.Input.Set("bUsing", false);
        }

        run.Session.Input.Set("bUsing", false);
        bool done = panel.Hacked == hack;
        FVector stood = run.Client.Location;
        string dbg = "";
        if (!done && states.Contains("s_Hack_GoTo")) foreach (SBasePawn p in new[] { run.Client, run.Server })
        {
            var w = ((OpenScct.Physics.Movement.PhysicsDriver)p.XLevel!.PhysicsDriver!).Collision;
            FVector to = panel.Location + front * 47f; to.Z = p.Location.Z;
            bool h = w.LineCheck(out OpenScct.Physics.Collision.FCheckResult r, p, to, p.Location, new FVector(35, 35, 87.5f), (OpenScct.Physics.Collision.ETraceFlags)0x2df);
            dbg += $" DBG phys {p.Physics} loc {p.Location} rot {p.Rotation.Yaw} van {p.vVandammePos} wall {p.vWallJumpDir} speed {p.fPhysReposLinearSpeed} last {p.fLastRootMotionTimeCalled} now {p.Level.TimeSeconds} add {p.bUseAdditionnalPhysicsForRepos} hit {h} {(h ? r.Actor?.GetType().Name + " " + r.Actor?.Tag + " " + r.Actor?.Location + " t" + r.Time + " n" + r.Normal : "")} role {p.Role} base {p.Base?.GetType().Name}";
        }
        run.Place(Home(run), 0);        // a mercenary at the door keeps it open, and anybody can stand in its way
        run.Ticks(9 * Sim.Hz);          // longer than any door's own time
        List<Mover> doors = Doors(run, panel.Event);
        bool follow = doors.All(d => Open(d) == hack), twins = Panels(run).Where(p => p.Event == panel.Event).All(p => p.Hacked == hack);
        how = string.Create(CultureInfo.InvariantCulture,
            $"at {panel.Location} {t / (float)Sim.Hz:F1} s doors {doors.Count} {(follow ? "follow" : "DO NOT FOLLOW")} twins {twins} stood {stood} [{string.Join(">", states)}]") + dbg;
        return done && doors.Count > 0 && follow && twins;
    }

    private static bool Enter(PlacedPlayer run, SPresenceTrigger sensor)
    {
        FVector home = Home(run);
        run.Place(sensor.Location, 0);
        bool open = false;
        for (int i = 0; i < 3 * Sim.Hz && !open; i++)
        {
            run.Tick();
            open = Doors(run, sensor.Event).Any(d => Open(d));
        }

        run.Place(home, 0);
        run.Ticks(9 * Sim.Hz);
        return open;
    }
}
