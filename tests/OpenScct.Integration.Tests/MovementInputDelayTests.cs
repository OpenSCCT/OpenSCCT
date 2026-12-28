using System;
using System.Collections.Generic;
using System.Globalization;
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
/// How long the server holds a player's input, and what the player sees of it, over simulated links: a player runs, turns
/// and jumps on the synthetic box, then his client stops for half a second as a loading hitch would stop it.
/// </summary>
public sealed class MovementInputDelayTests
{
    internal sealed record Figures(double Steady, double AfterHitch, double LateAfterHitch, int CorrectionsBefore, int CorrectionsAfter,
        float LargestCorrection, int UnevenTicks, double UploadBytesPerSecond, long Resyncs)
    {
        public override string ToString() => string.Create(CultureInfo.InvariantCulture,
            $"input delay {Steady:F2} ticks, just after a hitch {AfterHitch:F2}, 5 s after it {LateAfterHitch:F2}; corrections {CorrectionsBefore} before, {CorrectionsAfter} after, largest {LargestCorrection:F1} uu; {UnevenTicks} uneven server ticks; upload {UploadBytesPerSecond:F0} B/s; resyncs {Resyncs}");
    }

    internal static SimLinkProfile Link(int ping) => ping switch
    {
        0 => SimLinkProfile.A,
        66 => new("66", 66, 10, 1f, 0.5f, 0.5f, 20),
        150 => new("150j", 150, 20, 2f, 1f, 1f, 30),
        _ => new("250j", 250, 30, 3f, 1f, 1f, 40),
    };

    internal static Figures Measure(int ping, int ahead = 0, ulong seed = 119)
    {
        var clock = new StepClock();
        using var session = new PlaySession(new PlaySettings
        {
            Map = "TestBox", Rules = PlayRules.PlayLevel, HostMode = PlayHostMode.Inline, SimLink = Link(ping), MatchSeed = seed,
        }, clock);
        var made = new Dictionary<uint, long>();
        long tick = 0;
        SequencedMoveTransport? owner = null, authority = null;
        uint seen = 0, applied = 0;
        double sum = 0;
        int count = 0, uneven = 0;
        void Note()
        {
            if (session.LocalController is not { Pawn: not null } pc || session.ServerController is not { Pawn: not null } sc) return;
            owner ??= ((NetMovementBridge)pc.XLevel.GetService<IMovementNet>()!).EndpointOf(pc)!.Sequenced!;
            authority ??= ((NetMovementBridge)sc.XLevel.GetService<IMovementNet>()!).EndpointOf(sc)!.Sequenced!;
            for (uint s = seen + 1; s < owner.NextSequence; s++) made[s] = tick;
            seen = owner.NextSequence - 1;
            int steps = 0;
            for (uint s = applied + 1; s <= authority.LastApplied; s++)
                if (made.TryGetValue(s, out long at)) { sum += tick - at; count++; steps++; }
            if (steps != 1) uneven++;
            applied = authority.LastApplied;
        }
        void Tick()
        {
            tick++;
            clock.NowMicroseconds += 1_000_000 / Sim.Hz;
            session.Step(clock.NowMicroseconds);
            Note();
            session.Input.EndTick();
        }
        double Take() { double mean = count > 0 ? sum / count : 0; sum = 0; count = 0; return mean; }
        float largest = 0;
        void Run(int ticks)
        {
            string[] keys = ["BT_Up", "BT_Left", "BT_Down", "BT_Right"];
            for (int i = 0; i < ticks; i++)
            {
                for (int k = 0; k < 4; k++) session.Input.Set(keys[k], i / 45 % 4 == k);
                if (i % 150 == 100) { session.Input.Commands.Add(new InputCommand("Jump")); session.Input.Up = 280f; }
                Tick();
                session.Input.Up = 0f;
                if (session.LocalPawn is SBasePawn p) largest = Math.Max(largest, p.NetworkCorrectionOffset.Size());
            }
        }
        void Stop()
        {
            // The client stops for 30 ticks. Its loop catches five of them up and drops the rest (PlaySession.Update).
            Hitch(session, clock, ref tick, 30);
            session.Client.SkipTicks(25);
            for (int i = 0; i < 5; i++) { session.Client.Tick(clock.NowMicroseconds); Note(); }
        }
        for (int i = 0; i < 600; i++) Tick();
        Take(); uneven = 0;
        var client = ((NetMovementBridge)session.LocalController!.XLevel.GetService<IMovementNet>()!).EndpointOf(session.LocalController!)!.Client!;
        int corrections0 = client.CorrectionsApplied;
        long up0 = session.Client.Connection!.Stats.OutBytes;
        Run(900);
        double upload = (session.Client.Connection!.Stats.OutBytes - up0) / 15.0;
        double steady = Take();
        int before = client.CorrectionsApplied - corrections0;
        int unevenSteady = uneven;
        // The client's clock slips ahead: it runs ticks the server does not.
        for (int i = 0; i < ahead; i++) { session.Client.Tick(clock.NowMicroseconds); Note(); }
        if (ahead == 0) Stop();
        Take();
        int corrections1 = client.CorrectionsApplied;
        Run(60);
        double after = Take();
        Run(240);
        Take();
        Run(180);
        return new(steady, after, Take(), before, client.CorrectionsApplied - corrections1, largest, unevenSteady, upload, owner!.ResynchronizationRequests);
    }

    private static void Hitch(PlaySession session, StepClock clock, ref long tick, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            tick++;
            clock.NowMicroseconds += 1_000_000 / Sim.Hz;
            session.Host.Tick(clock.NowMicroseconds);
        }
    }

    /// <summary>
    /// The server plays input as soon as the link lets it: two ticks after nearly all of it has arrived. A stop of the
    /// client changes neither that nor what the player sees.
    /// </summary>
    [Theory]
    [InlineData(0, 3.2, 3800)]
    [InlineData(66, 5.6, 5600)]
    [InlineData(150, 8.3, 4800)]
    [InlineData(250, 11.3, 4800)]
    public void InputWaitsNoLongerThanTheLinkNeeds(int ping, double ticks, double upload)
    {
        Assert.SkipWhen(MapCatalog.CreateDefault().FindFolder("TestBox") is null, "TestBox content is required.");
        Figures f = Measure(ping);
        TestContext.Current.TestOutputHelper!.WriteLine($"{ping} ms: {f}");
        Assert.True(f.Steady <= ticks && f.LateAfterHitch <= ticks, f.ToString());
        // A hitch must not leave the server without its cushion either: input would arrive late for good.
        Assert.True(f.AfterHitch >= f.Steady - 0.5, f.ToString());
        Assert.True(f.CorrectionsBefore == 0 && f.CorrectionsAfter == 0 && f.Resyncs == 0, f.ToString());
        // Repeated input is packed against the command before it.
        Assert.True(f.UploadBytesPerSecond < upload, f.ToString());
    }

    /// <summary>
    /// A client whose clock slipped ten ticks ahead sends each input that much earlier than the server plays it. The wait
    /// goes away in a few seconds, without a correction anyone could see.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(150)]
    public void InputDelayFallsBackAfterTheClientsClockSlipsAhead(int ping)
    {
        Assert.SkipWhen(MapCatalog.CreateDefault().FindFolder("TestBox") is null, "TestBox content is required.");
        Figures f = Measure(ping, ahead: 10);
        TestContext.Current.TestOutputHelper!.WriteLine($"{ping} ms: {f}");
        Assert.True(f.AfterHitch > f.Steady + 2, f.ToString());
        Assert.True(f.LateAfterHitch < f.Steady + 0.75, f.ToString());
        Assert.True(f.CorrectionsBefore == 0 && f.CorrectionsAfter <= 1 && f.LargestCorrection < 2f && f.Resyncs == 0, f.ToString());
    }
}
