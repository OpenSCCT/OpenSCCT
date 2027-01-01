using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.TestBots;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>A merc player on a client walks to a downed spy and finishes him (knockout-and-terminate.md rules 36 to 42).</summary>
public sealed class FinishingMoveNetworkTests(ITestOutputHelper output)
{
    private sealed class InputBrain : BotBrain
    {
        public bool Use;
        public int Yaw;

        public override BotInput Think(BotContext context) =>
            new() { View = new FRotator(0, Yaw, 0), FastSpeed = true, bUsing = (byte)(Use ? 1 : 0) };
    }

    /// <summary>
    /// The finishing spot lies 110 uu behind the spy, seen along his own rotation. <paramref name="side"/> is the merc's
    /// direction from the spy in degrees: 180 is behind him, 90 and -90 beside him. From 75 the walk just passes the body.
    /// </summary>
    [Theory]
    [InlineData(NetProfile.Enhanced, "A", 180)]
    [InlineData(NetProfile.Enhanced, "200", 180)]
    [InlineData(NetProfile.Stock, "A", 180)]
    [InlineData(NetProfile.Stock, "200", 180)]
    [InlineData(NetProfile.Enhanced, "200", 90)]
    [InlineData(NetProfile.Enhanced, "200", -90)]
    [InlineData(NetProfile.Enhanced, "200", 75)]
    [InlineData(NetProfile.Enhanced, "200", -75)]
    public void AUsePressWalksTheMercToTheSpyAndKillsHim(NetProfile profile, string link, int side) => Finish(profile, link, side, finishes: true);

    /// <summary>
    /// Rule 36: the lying body still collides, so it stops the clearance box of a merc at the spy's front. That is the
    /// original's rule. The press gives the merc his swing round (s_Berserk360), as with no spy there.
    /// </summary>
    [Theory]
    [InlineData("A", 0)]
    [InlineData("200", 0)]
    [InlineData("200", 30)]
    public void TheBodyIsInTheWayOfAMercAtTheSpysFront(string link, int side) => Finish(NetProfile.Enhanced, link, side, finishes: false);

    private void Finish(NetProfile profile, string link, int side, bool finishes)
    {
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 5517, SimLinkProfile.Get(link));
        var spyInput = new InputBrain();
        var mercInput = new InputBrain();
        using var match = new BotMatch(new BotMatchSettings
        {
            Map = MapCatalog.TestBox, Maps = WalkerRig.Maps, Classes = WalkerRig.Classes, NetMode = ENetMode.NM_ListenServer, Profile = profile,
            GameOptions = "?GameMode=5?TimeLimit=0?LivesATT=2?LivesDEF=2",
            Bots = [new("Spy", BotTeam.Spy, () => spyInput), new("Merc", BotTeam.Merc, () => mercInput)],
        }, network.Bind, "server", 0);
        long frame = 0;
        var states = new List<string>();
        void Tick(int count)
        {
            for (int n = 0; n < count; n++)
            {
                clock.AdvanceTo(VirtualClock.TickToMicroseconds(++frame, Sim.Hz));
                match.Step(clock.NowMicroseconds);
                string state = $"{match.Bots[1].Controller?.GetStateName()} / {match.ServerController(match.Bots[1])?.GetStateName()}";
                if (states.Count == 0 || states[^1] != state) states.Add(state);
            }
        }

        Tick(120);
        match.ServerController(match.Bots[0])!.StartMatchOnServer();
        Tick(780);
        SPlayerController sourceSpy = match.ServerController(match.Bots[0])!, sourceMerc = match.ServerController(match.Bots[1])!;
        var spy = (SBasePawn)sourceSpy.Pawn!;
        var merc = (SBasePawn)sourceMerc.Pawn!;
        FVector floor = merc.Location - new FVector(0f, 0f, merc.CollisionHeight);
        FVector ahead = floor + (new FRotator(0, merc.Rotation.Yaw, 0).Vector() * 200f);
        mercInput.Yaw = merc.Rotation.Yaw & 0xFFFF;
        Place(match.Bots[0].Controller!, ahead);
        Place(sourceSpy, ahead);
        Tick(120);
        sourceSpy.eventMirrorState(new Name("s_FallDown"), new Name("DIE_InPlace"));
        for (int i = 0; i < 600 && !spy.bCanBeTerminated; i++) Tick(1);
        Assert.True(spy.bCanBeTerminated);
        // The fall turns him, by an amount that depends on the converted clips: place the merc by where he lies now.
        FVector spyFeet = spy.Location - new FVector(0f, 0f, spy.CollisionHeight);
        FVector from = new FRotator(0, spy.Rotation.Yaw + (side * 65536 / 360), 0).Vector();
        Place(match.Bots[1].Controller!, spyFeet + (from * 150f));
        Place(sourceMerc, spyFeet + (from * 150f));
        mercInput.Yaw = (-from).Rotation().Yaw & 0xFFFF;
        Tick(60);
        Assert.InRange((merc.Location - spy.Location).Size2D(), 145f, 155f);
        states.Clear();
        mercInput.Use = true;
        Tick(6);
        mercInput.Use = false;
        if (!finishes)
        {
            Tick(150);
            foreach (string state in states) output.WriteLine(state);
            Assert.DoesNotContain(states, s => s.Contains("s_TerminatePawn", StringComparison.Ordinal));
            Assert.Equal(100, spy.Health);
            Assert.Equal(sourceMerc.GetStateName(), match.Bots[1].Controller!.GetStateName());
            return;
        }

        // The walk ends at the spot, on the far side of the body where it has to pass it.
        FVector spot = spyFeet - (spy.Rotation.Vector() * 110f);
        int walk = 0;
        for (; walk < 120 && sourceMerc.GetStateName() != new Name("s_TerminatePawn"); walk++) Tick(1);
        output.WriteLine($"side {side}: walked {walk} ticks, {(merc.Location - spot).Size2D():F1} uu from the spot, spy yaw {spy.Rotation.Yaw & 0xFFFF}");
        Assert.True(walk < 120, string.Join('\n', states));
        Assert.InRange((merc.Location - spot).Size2D(), 0f, 5f);
        // The hold starts when the clip ends, later with the converted clips. A second press ends it.
        for (int i = 0; i < 600 && match.Bots[1].Controller!.GetStateName() != new Name("s_TerminatePawn_Maintain"); i++) Tick(1);
        Tick(30);
        mercInput.Use = true;
        Tick(6);
        mercInput.Use = false;
        for (int i = 0; i < 240 && spy.Health > 0; i++) Tick(1);
        foreach (string state in states) output.WriteLine(state);
        Assert.Contains(states, s => s.Contains("s_TerminatePawn_Kill", StringComparison.Ordinal));
        Assert.True(spy.Health <= 0, string.Join('\n', states));
        Tick(120);
        Assert.Equal(sourceMerc.GetStateName(), match.Bots[1].Controller!.GetStateName());
    }

    /// <summary>Puts one machine's copy of a player on the floor at a place, with no movement history left.</summary>
    private static void Place(SPlayerController pc, FVector floor)
    {
        var pawn = (SBasePawn)pc.Pawn!;
        Assert.True(MovementNatives.Driver(pawn)!.FarMoveActor(pawn, floor + new FVector(0f, 0f, pawn.CollisionHeight + 2f)));
        pawn.Velocity = pawn.Acceleration = default;
        pawn.ResetNetworkHistory();
        var endpoint = pc.XLevel.GetService<NetMovementBridge>()!.EndpointOf(pc)!;
        endpoint.Client?.ResetPredictionHistory();
        endpoint.Sequenced!.ResetLifetime();
    }
}
