using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using Xunit;

namespace OpenScct.Net.Tests;

/// <summary>Acknowledgements, resends, link simulation and the display clock.</summary>
public sealed class ReliabilityTests
{
    private const long Tick = 1_000_000 / 60;

    [Fact]
    public void ReorderedPacketsAreAcknowledgedAndNotTakenForLost()
    {
        var link = new SimLinkProfile("shuffled", 60, 0, 0f, 0f, 10f, 40);
        using var rig = new NetRig(link, 5, 1, flushEvery: 1);
        for (int i = 0; i < 60 * 20; i++)
        {
            if (i % 10 == 0) rig.ServerSide0()?.ControlChannel!.Send(ControlMessage.TextLine(i.ToString(null, null)));
            rig.Step();
        }

        NetStats server = rig.ServerSide(0).Stats, client = rig.Clients[0].ToServer.Stats;
        Assert.True(rig.Network.Reordered > 100);
        Assert.InRange(server.OutPacketsLost, 0, 5);
        Assert.InRange(client.OutPacketsLost, 0, 5);
        Assert.InRange(client.InPacketsLost, 0, 5);
        Assert.Equal(rig.Clients[0].Notify.Texts, rig.Clients[0].Notify.Texts.Distinct());
    }

    [Fact]
    public void AnOverdueReliableMessageGoesAgainWithoutAReportOfLoss()
    {
        using var rig = new NetRig(new SimLinkProfile("40", 40, 0, 0f), 5, 1, flushEvery: 1);
        rig.Step(120);
        NetConnection c = rig.ServerSide(0);
        long resent = c.Stats.OutReliableResends;
        // Nothing gets through either way for a while, so no newer packet reports this one missing.
        rig.Network.PauseLink("server", "client0", rig.Clock.NowMicroseconds + 150_000);
        rig.Network.PauseLink("client0", "server", rig.Clock.NowMicroseconds + 150_000);
        c.ControlChannel!.Send(ControlMessage.TextLine("tail"));
        rig.Step(24);
        Assert.Equal(["tail"], rig.Clients[0].Notify.Texts);
        Assert.True(c.Stats.OutReliableResends > resent);
        Assert.True(c.Stats.OutTimeoutResends > 0);
    }

    /// <summary>
    /// A fight sends every player dozens of reliable notices at once. One lost packet among them ended the connection
    /// at 128 bunches; over budget the missing one also waited behind the debt of the newer ones.
    /// </summary>
    [Theory]
    [InlineData(8_000)]
    [InlineData(100_000)]
    public void ABurstOfReliableCallsOverALostPacketKeepsTheConnection(int rate)
    {
        NetDriverSettings settings = NetProfiles.Apply(new NetDriverSettings { MaxClientRate = rate }, NetProfile.Enhanced, 60);
        using var rig = new NetRig(SimLinkProfile.B, 5, 1, server: settings, client: NetProfiles.ApplyClient(new NetDriverSettings()), flushEvery: 1);
        rig.Step(120);
        NetConnection c = rig.ServerSide(0);
        int sent = 0;
        string filler = new('x', 180);
        for (int burst = 0; burst < 4; burst++)
        {
            // The first packet of the burst is lost, the others are not.
            rig.Network.PauseLink("server", "client0", rig.Clock.NowMicroseconds + 1);
            for (int i = 0; i < 64; i++) c.ControlChannel!.Send(ControlMessage.TextLine($"{sent++} {filler}"));
            rig.Step(3);
        }

        // 48 KB at half of the slower rate.
        rig.Step(1200);
        Assert.Equal(EConnectionState.USOCK_Open, c.State);
        Assert.Equal(EConnectionState.USOCK_Open, rig.Clients[0].ToServer.State);
        Assert.Equal(sent, rig.Clients[0].Notify.Texts.Count);
    }

    /// <summary>A long fight on a full link makes more reliable calls than the window holds. They arrive late, all and in order.</summary>
    [Fact]
    public void AFloodOfReliableCallsOnASlowLinkArrivesWholeAndInOrder()
    {
        var link = new SimLinkProfile("slow", 40, 4, 1f);
        NetDriverSettings settings = NetProfiles.Apply(new NetDriverSettings(), NetProfile.Enhanced, 60);
        using var rig = new NetRig(link, 5, 1, server: settings, client: NetProfiles.ApplyClient(new NetDriverSettings()), flushEvery: 1);
        rig.Network.SetLinkProfile("server", "client0", link with { BytesPerSecond = 16_000, QueueBytes = 64_000 });
        rig.Step(120);
        NetConnection c = rig.ServerSide(0);
        var sent = new List<string>();
        string filler = new('x', 180);
        for (int i = 0; i < 1200; i++)
        {
            sent.Add($"{i} {filler}");
            c.ControlChannel!.Send(ControlMessage.TextLine(sent[^1]));
            if (i % 20 == 19) rig.Step();
        }

        for (int i = 0; i < 90 * 60 && rig.Clients[0].Notify.Texts.Count < sent.Count; i++) rig.Step();
        Assert.True(c.State == EConnectionState.USOCK_Open, c.CloseReason);
        Assert.Equal(sent, rig.Clients[0].Notify.Texts);
        Assert.True(rig.Server.Guards[NetGuard.LinkReliableHeld] > 0);
    }

    /// <summary>Closing a destroyed actor's channel can end a hopelessly congested connection. The server and the others play on.</summary>
    [Fact]
    public void AConnectionThatEndsWhileActorsAreDestroyedDoesNotTakeTheServerAlong()
    {
        NetDriverSettings settings = NetProfiles.Apply(new NetDriverSettings { MaxClientRate = 8000 }, NetProfile.Enhanced, 60);
        using var rig = new NetRig(SimLinkProfile.A, 5, 2, server: settings, client: NetProfiles.ApplyClient(new NetDriverSettings()), flushEvery: 1);
        TestMover mover = rig.ServerWorld.Level.Spawn<TestMover>()!;
        rig.Step(120);
        NetConnection full = rig.ServerSide(1), other = rig.ServerSide(0);
        string filler = new('x', 180);
        while (full.ReliableBunchesInFlight < K.MaxHeldBunches || full.State == EConnectionState.USOCK_Open && rig.Server.Guards[NetGuard.LinkReliableHeld] < K.MaxHeldBunches)
        {
            full.ControlChannel!.Send(ControlMessage.TextLine(filler));
        }

        mover.Destroy();
        rig.Step(5);
        Assert.Equal(EConnectionState.USOCK_Closed, full.State);
        Assert.Equal(EConnectionState.USOCK_Open, other.State);
    }

    /// <summary>
    /// The opening of an actor waits at the sender behind a flood of calls while the actor moves on, stops, and others
    /// are destroyed and replaced. In the end every client has exactly the server's actors with their last values.
    /// </summary>
    [Theory]
    [InlineData("A", 1)]
    [InlineData("C", 2)]
    [InlineData("C", 3)]
    [InlineData("300", 4)]
    public void WhatWaitedAtTheSenderDoesNotLeaveOldOrMissingState(string link, int seed)
    {
        NetDriverSettings settings = NetProfiles.Apply(new NetDriverSettings { MaxClientRate = 20_000, UpdateGate = NetUpdateGate.Always }, NetProfile.Enhanced, 60);
        using var rig = new NetRig(SimLinkProfile.Get(link), (ulong)seed, 1, server: settings, client: NetProfiles.ApplyClient(new NetDriverSettings()), flushEvery: 1);
        rig.Step(180);
        NetConnection c = rig.ServerSide(0);
        string filler = new('x', 180);
        var movers = new List<TestMover>();
        int openedBehind = 0;
        for (int round = 0; round < 6; round++)
        {
            for (int i = 0; i < 60; i++) c.ControlChannel!.Send(ControlMessage.TextLine(filler));
            // Closes and openings, both made while the flood waits; the closes free their indexes only when acknowledged.
            for (int i = 0; i < 3 && movers.Count > 6; i++)
            {
                movers[0].Destroy();
                movers.RemoveAt(0);
            }

            for (int i = 0; i < 6; i++)
            {
                TestMover mover = rig.ServerWorld.Level.Spawn<TestMover>(new FVector(round * 100f, i * 100f, 0f))!;
                mover.bOnlyDirtyReplication = i % 2 == 0;
                movers.Add(mover);
            }

            for (int i = 0; i < 40; i++)
            {
                foreach (TestMover m in movers) m.Location += new FVector(1f, 0f, 2f);
                int channels = c.ActorChannels.Count;
                rig.Step();
                if (c.ActorChannels.Count > channels && c.HeldBunches > 0) openedBehind++;
            }
        }

        Assert.True(openedBehind > 0, "no opening had to wait");
        rig.Step(1500);
        Assert.Equal(0, c.HeldBunches);
        Assert.Equal(EConnectionState.USOCK_Open, c.State);
        foreach (TestMover m in movers)
        {
            TestMover copy = rig.Clients[0].Copy<TestMover>(m)!;
            Assert.NotNull(copy);
            Assert.True((copy.Location - m.Location).Size() < 1f, $"{copy.Location} instead of {m.Location}");
        }

        int copies = 0;
        foreach (TestMover copy in rig.Clients[0].World.Level.DynamicActors<TestMover>()) if (!copy.bDeleteMe) copies++;
        Assert.Equal(movers.Count, copies);
    }

    [Fact]
    public void AcknowledgingAPacketThatWasNeverSentDoesNothing()
    {
        using var rig = new NetRig(SimLinkProfile.A, 1, 1, flushEvery: 1);
        rig.Step(30);
        NetConnection c = rig.ServerSide(0);
        c.ControlChannel!.Send(ControlMessage.TextLine("kept"));
        c.FlushNet(rig.Clock.NowMicroseconds, force: true);
        int waiting = c.ReliableBunchesInFlight;
        var packet = new FBitWriter(4096);
        new PacketHeader { Salt = c.Salt, Seq = 5000, HasAck = true, Ack = (ushort)(c.Stats.OutPackets + 500), AckBits = uint.MaxValue }.Write(packet);
        packet.WriteBit(true);
        c.ReceivedRawPacket(packet.Buffer, packet.NumBytes, rig.Clock.NowMicroseconds);
        Assert.True(waiting > 0);
        Assert.Equal(waiting, c.ReliableBunchesInFlight);
        Assert.Equal(0, c.Stats.OutPacketsLost);
        Assert.Equal(1, rig.Server.Guards[NetGuard.LinkAckNeverSent]);
    }

    [Fact]
    public void TheLongestWelcomeAndLoginFitInAPacket()
    {
        using var rig = new NetRig(SimLinkProfile.A, 1, 1);
        rig.Step(30);
        ControlChannel channel = rig.ServerSide(0).ControlChannel!;
        channel.Send(ControlMessage.Welcome(int.MaxValue, new string('m', 500), uint.MaxValue, 60, ulong.MaxValue, new string('f', 5000), PawnProxyMode.Snapshots));
        rig.Clients[0].ToServer.ControlChannel!.Send(ControlMessage.Hello(ulong.MaxValue, ulong.MaxValue, new string('n', 5000), int.MaxValue, ulong.MaxValue));
        NetConnection server = rig.ServerSide(0);
        rig.Step(10);
        Assert.True(server.State == EConnectionState.USOCK_Open, server.CloseReason);
        Assert.Equal(EConnectionState.USOCK_Open, rig.Clients[0].ToServer.State);
    }

    [Fact]
    public void ALimitedLinkDelaysByItsQueueAndDropsWhatDoesNotFit()
    {
        var clock = new VirtualClock();
        var link = SimLinkProfile.A with { BytesPerSecond = 10_000, QueueBytes = 5_000 };
        var network = new SimLinkNetwork(clock, 1, link);
        using SimLinkTransport a = network.Bind("a"), b = network.Bind("b");
        EndpointId to = a.Connect("b");
        for (int i = 0; i < 8; i++) a.Send(to, new byte[1000 - NetConnection.PacketOverheadBytes]);
        Assert.Equal(3, network.LinkDrops);
        var buffer = new byte[1500];
        for (int i = 1; i <= 5; i++)
        {
            clock.AdvanceTo(i * 100_000 - 1);
            Assert.False(b.TryReceive(buffer, out _, out _));
            clock.AdvanceTo(i * 100_000);
            Assert.True(b.TryReceive(buffer, out _, out _));
        }

        // The other direction has its own queue.
        EndpointId back = b.Connect("a");
        b.Send(back, new byte[1000 - NetConnection.PacketOverheadBytes]);
        clock.Advance(100_000);
        Assert.True(a.TryReceive(buffer, out _, out _));
    }

    [Fact]
    public void AnUplinkIsSharedByEveryoneItSendsTo()
    {
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 1, SimLinkProfile.A);
        network.SetUplink("host", 10_000, 50_000);
        using SimLinkTransport host = network.Bind("host"), a = network.Bind("a"), b = network.Bind("b");
        host.Send(host.Connect("a"), new byte[1000 - NetConnection.PacketOverheadBytes]);
        host.Send(host.Connect("b"), new byte[1000 - NetConnection.PacketOverheadBytes]);
        var buffer = new byte[1500];
        clock.Advance(100_000);
        Assert.True(a.TryReceive(buffer, out _, out _));
        Assert.False(b.TryReceive(buffer, out _, out _));
        clock.Advance(100_000);
        Assert.True(b.TryReceive(buffer, out _, out _));
    }

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(180)]
    public void DisplayTimeDoesNotRunAwayWhileTheServerIsSilent(int stall)
    {
        var timeline = new NetTimeline();
        var clock = new PresentationClock();
        long server = 300;
        int still = 0;
        long previous = 0;
        for (int tick = 0; tick < 600; tick++)
        {
            bool stalled = tick >= 200 && tick < 200 + stall;
            if (!stalled)
            {
                server++;
                timeline.AddSample(server, tick);
                clock.Observe(server, tick);
            }

            timeline.Advance();
            long now = clock.Advance(tick, timeline, 4);
            Assert.True(now >= previous);
            Assert.True(now <= (server + 6) * NetTimeline.Fraction);
            if (tick >= 200 + stall && now == previous) still++;
            previous = now;
        }

        Assert.InRange(still, 0, 14);
        Assert.InRange(server * NetTimeline.Fraction - previous, 2 * NetTimeline.Fraction, 6 * NetTimeline.Fraction);
    }
}

internal static class RigExtensions
{
    public static NetConnection? ServerSide0(this NetRig rig) =>
        rig.Server.ClientConnections.Count > 0 && rig.ServerSide(0).State == EConnectionState.USOCK_Open ? rig.ServerSide(0) : null;
}
