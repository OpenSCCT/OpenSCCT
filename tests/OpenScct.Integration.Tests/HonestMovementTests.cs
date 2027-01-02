using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Net.Moves;
using OpenScct.Server;
using OpenScctGame.Play.Session;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>
/// Honest players on poor links, slow machines and stalls: none of the server's checks may act on them
/// (<see cref="NetGuardStats"/>).
/// </summary>
public sealed class HonestMovementTests(ITestOutputHelper output)
{
    private static readonly SimLinkProfile[] Links =
    [
        new("0", 0, 0, 0f), new("66", 66, 0, 1f), new("150", 150, 20, 2f), new("250", 250, 40, 3f, 1f, 2f, 40),
    ];

    private static SimLinkProfile Link(int ping) => Links.Single(l => l.LatencyMs == ping);

    /// <summary>Every recorded movement and traversal scenario: runs, falls, ledges, pipes, ladders, fences, zip lines, vents.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(66)]
    [InlineData(150)]
    [InlineData(250)]
    public void NoCheckActsOnAnyRecordedMove(int ping)
    {
        int played = 0, corrections = 0;
        float largest = 0f, total = 0f;
        var acted = new List<string>();
        foreach (string folder in new[] { "traversal", "moveset", "movement" })
        {
            foreach (string file in Directory.GetFiles(Path.Combine(RubberBandRun.RepoRoot, "tests", "scenarios", folder), "*.scenario.json"))
            {
                string scenario = folder + "/" + Path.GetFileName(file)[..^".scenario.json".Length];
                if (MapCatalog.CreateDefault().FindFolder(RubberBandRun.MapOf(scenario)) is null) continue;
                RubberBandRun run = RubberBandRun.Play(scenario, Link(ping));
                played++;
                corrections += run.Corrections.Count;
                total += run.Corrections.Sum(c => c.Size);
                largest = Math.Max(largest, run.LargestCorrection());
                if (run.Guards.Length != 0) acted.Add($"{scenario}: {run.Guards}");
                Assert.True(run.FinalError < 3f, run.Describe());
            }
        }

        Assert.SkipWhen(played == 0, "No scenario map has been converted.");
        output.WriteLine($"{ping} ms: {played} scenarios, {corrections} corrections, {total:F0} uu in all, largest {largest:F1} uu");
        Assert.True(acted.Count == 0, string.Join("; ", acted));
    }

    public enum Trouble { None, ClientHitch, ServerHitch, TwentyFrames, FastClock, SlowClock, UnevenTicks }

    /// <summary>A match's worth of movement keys, with the machine's own troubles on top of the link's.</summary>
    [Theory]
    [MemberData(nameof(Troubles))]
    public void NoCheckActsOnABusyPlayer(bool merc, int ping, Trouble trouble)
    {
        Assert.SkipWhen(MapCatalog.CreateDefault().FindFolder("TestBox") is null, "TestBox content is required.");
        var clock = new StepClock();
        using var session = new PlaySession(new PlaySettings
        {
            Map = "TestBox", Side = merc ? PlaySide.Merc : PlaySide.Spy, Rules = PlayRules.PlayLevel, HostMode = PlayHostMode.Inline,
            SimLink = Link(ping), MatchSeed = 7,
        }, clock);
        long tick = 0;
        void Pass() { tick++; clock.NowMicroseconds += 1_000_000 / Sim.Hz; }
        void Client() { session.Client.Tick(clock.NowMicroseconds); session.Input.EndTick(); session.Input.Up = 0f; }
        void Both() { Pass(); session.Host.Tick(clock.NowMicroseconds); Client(); }
        for (int i = 0; i < 600; i++) Both();
        var owner = (SPlayerController)session.LocalController!;
        var authority = (SPlayerController)session.ServerController!;
        MoveEndpoint end = ((NetMovementBridge)authority.XLevel.GetService<IMovementNet>()!).EndpointOf(authority)!;
        ClientMoves client = ((NetMovementBridge)owner.XLevel.GetService<IMovementNet>()!).EndpointOf(owner)!.Client!;
        int corrections0 = client.CorrectionsApplied;
        float largest = 0f, fastest = 0f;
        var random = new Random(ping + (merc ? 1000 : 0));
        int behind = 0, charges = 0;
        bool charging = false;
        double drift = 0;
        string[] keys = ["BT_Up", "BT_Left", "BT_Down", "BT_Right"];
        const int Ticks = 3600;
        for (int i = 0; i < Ticks; i++)
        {
            for (int k = 0; k < 4; k++) session.Input.Set(keys[k], i / 40 % 4 == k || (i / 200 % 2 == 0 && k == 0));
            // Crouch and stand as fast as a hand can, jumps on every landing, rolls and charges as often as they come.
            session.Input.Set("bCrouch", i / 300 % 4 == 1 && i % 25 < 3);
            // Use without forward is the merc's spin, which takes over a second and bars a charge for 3 s more. So every
            // other time he only charges.
            bool forward = i / 40 % 4 == 0 || (i / 200 % 2 == 0 && i / 40 % 4 != 2);
            session.Input.Set("bUsing", i / 300 % 4 == 2 && i % 30 < 4 && (forward || !merc || i / 1200 % 2 == 0));
            if (i / 300 % 4 == 3 && i % 10 == 0) { session.Input.Commands.Add(new InputCommand("Jump")); session.Input.Up = 280f; }
            if (i % 700 == 350) authority.PlayAnimDmg(0, default);
            switch (trouble)
            {
                case Trouble.ClientHitch when i % 600 == 300:
                    for (int n = 0; n < 30; n++) { Pass(); session.Host.Tick(clock.NowMicroseconds); }
                    session.Client.SkipTicks(25);
                    for (int n = 0; n < 5; n++) Client();
                    break;
                case Trouble.ServerHitch when i % 900 == 300:
                    for (int n = 0; n < 60; n++) { Pass(); Client(); }
                    session.Host.Driver.SkippedTicks += 55;
                    for (int n = 0; n < 5; n++) session.Host.Tick(clock.NowMicroseconds);
                    break;
                case Trouble.TwentyFrames:
                    Pass(); session.Host.Tick(clock.NowMicroseconds);
                    if (++behind == 3) { for (; behind > 0; behind--) Client(); }
                    break;
                case Trouble.FastClock or Trouble.SlowClock:
                    Pass(); session.Host.Tick(clock.NowMicroseconds);
                    // 0.3 %: many times what a real clock drifts.
                    drift += trouble == Trouble.FastClock ? 1.003 : 0.997;
                    for (; drift >= 1; drift--) Client();
                    break;
                case Trouble.UnevenTicks:
                    Pass(); session.Host.Tick(clock.NowMicroseconds); behind++;
                    if (random.Next(3) != 0) for (; behind > 0; behind--) Client();
                    break;
                default: Both(); break;
            }
            if (owner.Pawn is SBasePawn p) largest = Math.Max(largest, p.NetworkCorrectionOffset.Size());
            if (authority.Pawn is { } s) fastest = Math.Max(fastest, s.Velocity.Size2D());
            if (owner.bIsCharging && !charging) charges++;
            charging = owner.bIsCharging;
        }
        foreach (string key in keys) session.Input.Set(key, false);
        behind = 0;
        for (int i = 0; i < 150; i++) Both();
        string guards = RubberBandRun.GuardsOf(session.Host.Driver.Guards);
        output.WriteLine($"{(merc ? "merc" : "spy")} {ping} ms {trouble}: corrections {client.CorrectionsApplied - corrections0}, largest {largest:F1} uu, fastest {fastest:F0}, charges {charges}, " +
            $"hold {end.Sequenced!.InputHoldTicks}, guards [{guards}]");
        // After the server's own stall the budget saved up is capped, which costs a player nothing.
        if (trouble == Trouble.ServerHitch) guards = string.Join(", ", guards.Split(", ").Where(g => !g.StartsWith(nameof(NetGuard.LinkHitchBurst), StringComparison.Ordinal)));
        Assert.True(guards.Length == 0, guards);
        Assert.True((owner.Pawn!.Location - authority.Pawn!.Location).Size() < 2f, $"owner {owner.Pawn.Location}, server {authority.Pawn.Location}");
        if (merc) Assert.True(charges > 0 && fastest > 500f, $"{charges} charges, {fastest} uu/s");
    }

    public static TheoryData<bool, int, Trouble> Troubles()
    {
        var data = new TheoryData<bool, int, Trouble>();
        foreach (bool merc in new[] { false, true })
            foreach (SimLinkProfile link in Links)
                foreach (Trouble trouble in Enum.GetValues<Trouble>()) data.Add(merc, link.LatencyMs, trouble);
        return data;
    }
}
