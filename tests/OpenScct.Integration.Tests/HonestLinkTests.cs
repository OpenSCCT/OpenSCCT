using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.TestBots;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>None of the connection's limits may act on players who only play, whatever their link is like.</summary>
[Collection(BotMatchCollection.Name)]
public sealed class HonestLinkTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(ENetMode.NM_DedicatedServer, 0, 0, 0f, 0f)]
    [InlineData(ENetMode.NM_DedicatedServer, 66, 0, 1f, 0f)]
    [InlineData(ENetMode.NM_DedicatedServer, 150, 20, 2f, 0f)]
    [InlineData(ENetMode.NM_DedicatedServer, 250, 40, 3f, 2f)]
    [InlineData(ENetMode.NM_ListenServer, 66, 0, 1f, 0f)]
    [InlineData(ENetMode.NM_ListenServer, 250, 40, 3f, 2f)]
    public void NoLimitActsInAnEightPlayerFight(ENetMode mode, int ping, int jitter, float loss, float reorder)
    {
        Assert.SkipWhen(WalkerRig.Maps.FindFolder(MapCatalog.TestBox) is null, "TestBox content is required.");
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 4711, new SimLinkProfile("honest", ping, jitter, loss, 0f, reorder, 40), maxBufferedDatagrams: 16384);
        var bots = new List<BotSpec>();
        while (bots.Count < 8)
        {
            foreach (BotSpec bot in StoryScripts.Bots("mercs"))
            {
                if (bots.Count < 8) bots.Add(bot with { Name = $"{bot.Name}_{bots.Count}" });
            }
        }

        using var match = new BotMatch(new BotMatchSettings
        {
            Map = MapCatalog.TestBox, Maps = WalkerRig.Maps, Classes = WalkerRig.Classes, NetMode = mode, Bots = bots, Seed = 9,
            GameOptions = "?GameMode=5?TimeLimit=0?LivesATT=40?TimesRespawnsATT=5?LivesDEF=40",
        }, network.Bind, "server", 0);
        long frame = 0;
        void Run(int frames, bool server = true, int without = -1)
        {
            for (int i = 0; i < frames; i++)
            {
                clock.AdvanceTo(VirtualClock.TickToMicroseconds(++frame, Sim.Hz));
                if (server) match.Server.Tick(clock.NowMicroseconds);
                for (int b = 0; b < match.Bots.Count; b++)
                {
                    if (b != without) match.Bots[b].Tick(clock.NowMicroseconds);
                }
            }
        }

        Run(300);
        if (mode == ENetMode.NM_ListenServer) match.ServerController(match.Bots[0])!.StartMatchOnServer();
        Run(60 * 60);
        Assert.Equal(8, match.Server.Players.Count);
        // Several packets lost in a row can leave a client a tick or two without news for longer than 100 ms.
        AssertUnused(match, NetGuard.LinkDisplayTimeHeld);
        Assert.InRange(match.Bots.Sum(b => b.Session.Driver.Guards[NetGuard.LinkDisplayTimeHeld]), 0, 50);
        long snapshots = match.Server.PawnStates!.SnapshotsSent;

        // One player's game hangs for half a second, later the server for a whole one. Nobody is dropped or slowed.
        // The game's own loops report the ticks of a stall they do not make up for.
        Run(30, without: 2);
        match.Bots[2].Session.SkipTicks(30);
        Run(5 * 60);
        // Half a second and a slow link's jitter come close to the late input a server still plays: a step or two may go without.
        NetGuard[] hung = [NetGuard.LinkDisplayTimeHeld, NetGuard.MoveWithoutInput, NetGuard.MoveLateInput];
        AssertUnused(match, ping >= 250 ? hung : [NetGuard.LinkDisplayTimeHeld]);
        Assert.InRange(match.Server.Driver.Guards[NetGuard.MoveWithoutInput], 0, 10);
        Run(60, server: false);
        match.Server.Driver.SkippedTicks += 60;
        Run(5 * 60);
        AssertUnused(match, ping >= 250 ? [.. hung, NetGuard.LinkHitchBurst] : [NetGuard.LinkDisplayTimeHeld, NetGuard.LinkHitchBurst]);
        Assert.Equal(8, match.Server.Players.Count);
        Assert.True(snapshots > 10_000, $"{snapshots}: the match was not played");
        Assert.All(match.Server.Players, p => Assert.True(p.Connection.IsLocal || p.Connection.SendRate == K.EnhancedMaxClientRate));
    }

    private void AssertUnused(BotMatch match, params NetGuard[] allowed)
    {
        for (NetGuard guard = 0; guard < NetGuard.Count; guard++)
        {
            long count = match.Server.Driver.Guards[guard] + match.Bots.Sum(b => b.Session.Driver.Guards[guard]);
            if (count > 0) output.WriteLine($"{guard}={count}");
            if (Array.IndexOf(allowed, guard) < 0) Assert.True(count == 0, $"{guard} acted {count} times");
        }
    }

    /// <summary>
    /// A viewer short of budget still sees every other player move. Those on his screen are drawn between two snapshots,
    /// where the server had them at the displayed time, so a shot at what is shown is judged fairly.
    /// </summary>
    [Fact]
    public void PawnsOnAShortBudgetStaySmoothAndWhereTheyWere()
    {
        using var rig = WalkerRig.Create(new SimLinkProfile("clean", 60, 0, 0f), 510, 1,
            new ServerSettings
            {
                SpawnWalkers = false, Profile = NetProfile.Enhanced,
                Net = new NetDriverSettings { UpdateGate = NetUpdateGate.Always, MaxClientRate = 13_000 },
            }, new ClientSettings { Gameplay = true });
        Level level = rig.Server.World.Level;
        level.SetService(new MovementService());
        rig.Server.PlayerJoined += slot =>
        {
            var pc = level.Spawn<PlayerController>()!;
            pc.Player = new SimNetConnection();
            pc.RemoteRole = ENetRole.ROLE_AutonomousProxy;
            slot.Connection.Actor = pc;
        };
        var pawns = new List<SPawnAttaque>();
        for (int i = 0; i < 24; i++)
        {
            var pawn = level.Spawn<SPawnAttaque>()!;
            pawn.bAlwaysRelevant = true;
            pawn.RemoteRole = ENetRole.ROLE_SimulatedProxy;
            pawns.Add(pawn);
        }

        // All on screen to the side, far away, each running in a circle.
        FVector Place(int i, long tick) => new(3000 + 60 * i + 100 * MathF.Cos(tick * 0.05f), 2500 + 100 * MathF.Sin(tick * 0.05f), 1000);
        rig.Server.BeforeWorldTick += host =>
        {
            for (int i = 0; i < pawns.Count; i++)
            {
                pawns[i].Physics = EPhysics.PHYS_None;
                pawns[i].Location = Place(i, host.World.TickCount + 1);
            }
        };
        for (int i = 0; i < 900; i++) rig.Step();
        ClientSession client = rig.Clients[0];
        int shown = 0, unbuffered = 0;
        float worst = 0;
        long spaced = rig.Server.Driver.Guards[NetGuard.LinkPawnSpacing];
        for (int step = 0; step < 600; step++)
        {
            rig.Step();
            long tick = client.RenderTimeFixed / NetTimeline.Fraction;
            float part = client.RenderTimeFixed % NetTimeline.Fraction / (float)NetTimeline.Fraction;
            for (int i = 0; i < pawns.Count; i++)
            {
                var copy = Assert.IsType<SPawnAttaque>(client.Driver.FindActorByNetGuid((uint)pawns[i].ActorId));
                shown++;
                if (!client.PawnStates!.IsMotionBuffered(copy, client.RenderTimeFixed)) unbuffered++;
                FVector was = Place(i, tick) + (Place(i, tick + 1) - Place(i, tick)) * part;
                worst = Math.Max(worst, (copy.Location - was).Size());
            }
        }

        output.WriteLine($"worst={worst} unbuffered={unbuffered}/{shown} spaced={rig.Server.Driver.Guards[NetGuard.LinkPawnSpacing] - spaced}");
        Assert.True(rig.Server.Driver.Guards[NetGuard.LinkPawnSpacing] > spaced, "the budget was not short");
        Assert.True(unbuffered < shown / 50, $"{unbuffered} of {shown} drawn past the newest snapshot");
        Assert.True(worst < 10f, $"{worst} uu from where the server had it");
    }
}
