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

    [Theory]
    [InlineData(NetProfile.Enhanced, "A")]
    [InlineData(NetProfile.Enhanced, "200")]
    [InlineData(NetProfile.Stock, "A")]
    [InlineData(NetProfile.Stock, "200")]
    public void AUsePressWalksTheMercToTheSpyAndKillsHim(NetProfile profile, string link)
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
        foreach (SPlayerController pc in new[] { match.Bots[0].Controller!, sourceSpy })
        {
            var pawn = (SBasePawn)pc.Pawn!;
            Assert.True(MovementNatives.Driver(pawn)!.FarMoveActor(pawn, ahead + new FVector(0f, 0f, pawn.CollisionHeight + 2f)));
            pawn.Velocity = pawn.Acceleration = default;
            pawn.ResetNetworkHistory();
            var endpoint = pc.XLevel.GetService<NetMovementBridge>()!.EndpointOf(pc)!;
            endpoint.Client?.ResetPredictionHistory();
            endpoint.Sequenced!.ResetLifetime();
        }

        Tick(120);
        sourceSpy.eventMirrorState(new Name("s_FallDown"), new Name("DIE_InPlace"));
        for (int i = 0; i < 600 && !spy.bCanBeTerminated; i++) Tick(1);
        Assert.True(spy.bCanBeTerminated);
        Tick(60);
        states.Clear();
        mercInput.Use = true;
        Tick(6);
        mercInput.Use = false;
        Tick(150);
        // The hold: a second press ends it.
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
}
