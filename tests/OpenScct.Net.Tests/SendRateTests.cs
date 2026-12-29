using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using Xunit;

namespace OpenScct.Net.Tests;

/// <summary>Send rate, shares, priority and recovery of a server with a budget per client (OpenSCCT additions).</summary>
public sealed class SendRateTests
{
    /// <summary>Stands in for the pawns: unreliable calls written before the map's actors.</summary>
    public sealed class Talker : Actor
    {
        public int Received;

        public Talker()
        {
            RemoteRole = ENetRole.ROLE_SimulatedProxy;
            bAlwaysRelevant = true;
        }
    }

    public sealed class Wordy : Actor
    {
        public string Words = string.Empty;
        public int After;

        public Wordy()
        {
            RemoteRole = ENetRole.ROLE_SimulatedProxy;
            bAlwaysRelevant = true;
        }
    }

    private const int CallBytes = 100;

    [Fact]
    public void AFileMayPassTheUsualRateUnlessTheOwnerSetOne()
    {
        NetDriverSettings usual = NetProfiles.Apply(new NetDriverSettings(), NetProfile.Enhanced, 60);
        Assert.Equal(K.EnhancedBulkClientRate, usual.BulkClientRate);
        Assert.Equal(usual, NetProfiles.Apply(usual, NetProfile.Enhanced, 60));
        Assert.Equal(0, NetProfiles.Apply(new NetDriverSettings { MaxClientRate = 50_000 }, NetProfile.Enhanced, 60).BulkClientRate);

        var rate = new RateControl(10_000, 100_000, 100_000);
        rate.SetMaximum(300_000);
        Assert.Equal((300_000, 100_000), (rate.Maximum, rate.Rate)); // It climbs from where it was.
        rate.SetMaximum(50_000);
        Assert.Equal((50_000, 50_000), (rate.Maximum, rate.Rate));
    }

    private static NetClassRegistry Registry()
    {
        NetClassRegistry registry = NetRig.CreateRegistry();
        var talk = new RepExtension();
        talk.Functions.Add(new("Talk", false, false, "talk", (actor, reader, _) =>
        {
            for (int i = 0; i < CallBytes; i++) reader.ReadByte();
            ((Talker)actor).Received++;
        }));
        registry.Register<Talker>(talk);
        var wordy = new RepExtension();
        wordy.Properties.Add(new RepExtensionProperty("Words", nameof(Wordy.Words), RepLeafKind.String));
        wordy.Properties.Add(new RepExtensionProperty("After", nameof(Wordy.After), RepLeafKind.Int));
        registry.Register<Wordy>(wordy);
        return registry;
    }

    private static NetDriverSettings Enhanced(int rate = K.EnhancedMaxClientRate) =>
        NetProfiles.Apply(new NetDriverSettings { MaxClientRate = rate, UpdateGate = NetUpdateGate.Always }, NetProfile.Enhanced, 60);

    private static NetRig Rig(SimLinkProfile link, int clients, NetDriverSettings settings, ENetMode mode = ENetMode.NM_DedicatedServer) =>
        new(link, 9, clients, server: settings, client: NetProfiles.ApplyClient(new NetDriverSettings()), mode: mode, flushEvery: 1, registry: Registry());

    /// <summary>One tick in the order ServerHost sends: pawn traffic (as much as asked for and allowed), then the map.</summary>
    private static void Step(NetRig rig, Talker? talker, Func<int, int> callsPerTick, bool server = true, bool clients = true)
    {
        long now = VirtualClock.TickToMicroseconds(++rig.Frame, Sim.Hz);
        rig.Clock.AdvanceTo(now);
        if (server)
        {
            rig.Server.TickDispatch(now);
            rig.Server.PrepareSendFrame(now);
            rig.ServerWorld.Step();
            rig.Server.WritingPresentation = true;
            for (int i = 0; talker is not null && i < rig.Server.ClientConnections.Count; i++)
            {
                NetConnection c = rig.ServerSide(i);
                if (c.FindActorChannel(talker) is not { OpenAcked: true } channel) continue;
                RepFunction talk = channel.Layout!.FindFunction("Talk")!;
                for (int n = 0; n < callsPerTick(i) && c.IsNetReady; n++)
                {
                    FOutBunch bunch = channel.BeginFunction(talk, false);
                    for (int b = 0; b < CallBytes; b++) bunch.Writer.WriteByte(1);
                    channel.SendFunction(bunch);
                }
            }

            rig.Server.WritingPresentation = false;
            rig.Server.TickFlush(now);
        }

        if (!clients) return;
        foreach (NetRig.Client c in rig.Clients)
        {
            c.Driver.LocalTick = rig.Frame;
            c.Driver.TickDispatch(now);
            c.World.Step();
            c.Driver.TickFlush(now);
        }
    }

    private static void Run(NetRig rig, Talker? talker, int seconds, int calls = 1000)
    {
        for (int i = 0; i < seconds * 60; i++) Step(rig, talker, _ => calls);
    }

    [Theory]
    [InlineData(5000)]
    [InlineData(8000)]
    [InlineData(20000)]
    [InlineData(100000)]
    public void NeitherPawnsNorTheMapStarveTheOther(int rate)
    {
        using NetRig rig = Rig(SimLinkProfile.A, 1, Enhanced(rate));
        Talker talker = rig.ServerWorld.Level.Spawn<Talker>()!;
        var movers = new List<TestMover>();
        for (int i = 0; i < 30; i++) movers.Add(rig.ServerWorld.Level.Spawn<TestMover>(new FVector(i * 50f, 0f, 0f))!);
        Run(rig, talker, 15);
        NetConnection c = rig.ServerSide(0);
        long talked = c.FindActorChannel(talker)!.PayloadBytesSent;
        long[] map = [.. movers.Select(m => c.FindActorChannel(m)?.PayloadBytesSent ?? 0)];
        Assert.DoesNotContain(0L, map);

        // Both now have more to say than fits, for twenty seconds.
        for (int i = 0; i < 20 * 60; i++)
        {
            foreach (TestMover m in movers) m.Location += new FVector(1f, 0f, 0f);
            Step(rig, talker, _ => 1000);
        }

        talked = c.FindActorChannel(talker)!.PayloadBytesSent - talked;
        long[] moved = [.. movers.Select((m, i) => c.FindActorChannel(m)!.PayloadBytesSent - map[i])];
        double share = moved.Sum() / (double)(moved.Sum() + talked);
        Assert.InRange(share, 0.15, 0.6);
        Assert.All(moved, bytes => Assert.True(bytes > moved.Average() / 4, "a mover was left behind"));
    }

    [Fact]
    public void NearActorsGoFirstAndFarOnesStillGetTheirTurn()
    {
        using NetRig rig = Rig(SimLinkProfile.A, 1, Enhanced(8000));
        // The far ones come first in the level's list, which used to decide.
        var far = new List<TestMover>();
        for (int i = 0; i < 20; i++)
        {
            TestMover m = rig.ServerWorld.Level.Spawn<TestMover>(new FVector(9000f, i * 10f, 0f))!;
            m.bAlwaysRelevant = true;
            far.Add(m);
        }

        TestMover near = rig.ServerWorld.Level.Spawn<TestMover>(new FVector(100f, 0f, 0f))!;
        Run(rig, null, 5);
        NetConnection c = rig.ServerSide(0);
        int nearBefore = c.FindActorChannel(near)!.PropertyBunchesSent;
        int[] farBefore = [.. far.Select(m => c.FindActorChannel(m)!.PropertyBunchesSent)];
        for (int i = 0; i < 10 * 60; i++)
        {
            near.Location += new FVector(0f, 0.1f, 0f);
            foreach (TestMover m in far) m.Location += new FVector(0f, 1f, 0f);
            Step(rig, null, _ => 0);
        }

        int nearSent = c.FindActorChannel(near)!.PropertyBunchesSent - nearBefore;
        int[] farSent = [.. far.Select((m, i) => c.FindActorChannel(m)!.PropertyBunchesSent - farBefore[i])];
        Assert.True(nearSent > 2 * farSent.Max(), $"near {nearSent}, far {farSent.Max()}");
        Assert.True(farSent.Min() >= 10, $"a far mover was sent {farSent.Min()} times in ten seconds");
    }

    [Theory]
    [InlineData(64_000, 32_000)]   // 512 kbit/s
    [InlineData(125_000, 62_500)]  // 1 Mbit/s
    [InlineData(250_000, 125_000)] // 2 Mbit/s
    [InlineData(64_000, 4_000)]    // 512 kbit/s before a very short queue: loss instead of delay
    public void ALimitedLinkIsFilledWithoutFillingItsQueue(int bytesPerSecond, int queue)
    {
        var link = new SimLinkProfile("dsl", 40, 4, 0f);
        using NetRig rig = Rig(link, 1, Enhanced(1_000_000));
        rig.Network.SetLinkProfile("server", "client0", link with { BytesPerSecond = bytesPerSecond, QueueBytes = queue });
        Talker talker = rig.ServerWorld.Level.Spawn<Talker>()!;
        Run(rig, talker, 10);
        NetConnection c = rig.ServerSide(0);
        int received = rig.Clients[0].Copy<Talker>(talker)!.Received;
        double delay = 0;
        int samples = 0;
        for (int i = 0; i < 20 * 60; i++)
        {
            Step(rig, talker, _ => 1000);
            delay += c.Stats.LastRttMicros;
            samples++;
        }

        double goodput = (rig.Clients[0].Copy<Talker>(talker)!.Received - received) * (double)CallBytes / 20;
        Assert.True(goodput > bytesPerSecond * 0.6, $"carried {goodput:F0} of {bytesPerSecond} B/s");
        Assert.True(delay / samples < 160_000, $"mean round trip {delay / samples / 1000:F0} ms on a 40 ms link");
    }

    [Theory]
    [InlineData("C")]
    [InlineData("250")]
    [InlineData("wifi")]
    [InlineData("D")]
    public void OrdinaryLossAndJitterDoNotSlowAnHonestPlayer(string name)
    {
        SimLinkProfile link = name switch
        {
            "250" => new SimLinkProfile("250", 250, 40, 3f, 1f, 2f, 40),
            "wifi" => new SimLinkProfile("wifi", 30, 30, 3f, 0f, 1f, 30),
            _ => SimLinkProfile.Get(name),
        };
        using NetRig rig = Rig(link, 1, Enhanced());
        Talker talker = rig.ServerWorld.Level.Spawn<Talker>()!;
        Run(rig, talker, 5, calls: 4);
        NetConnection c = rig.ServerSide(0);
        for (int i = 0; i < 60 * 60; i++)
        {
            Step(rig, talker, _ => 4);
            Assert.Equal(K.EnhancedMaxClientRate, c.SendRate);
            Assert.Equal(K.EnhancedClientUploadRate, rig.Clients[0].ToServer.CurrentNetSpeed);
        }

        for (NetGuard guard = 0; guard < NetGuard.Count; guard++)
        {
            Assert.True(rig.Server.Guards[guard] == 0, $"server {guard}");
            Assert.True(rig.Clients[0].Driver.Guards[guard] == 0, $"client {guard}");
        }
    }

    /// <summary>Jitter overtakes a third of the packets. Their properties are skipped and sent again, the link lost nothing.</summary>
    [Fact]
    public void HeavyJitterIsNotTakenForLoss()
    {
        using NetRig rig = Rig(new SimLinkProfile("jitter", 250, 80, 1f), 1, Enhanced());
        var movers = new List<TestMover>();
        for (int i = 0; i < 6; i++) movers.Add(rig.ServerWorld.Level.Spawn<TestMover>(new FVector(i * 50f, 0f, 0f))!);
        for (int i = 0; i < 60 * 60; i++)
        {
            foreach (TestMover m in movers) m.Location += new FVector(1f, 0f, 0f);
            Step(rig, null, _ => 0);
        }

        Assert.True(rig.Network.Reordered + rig.ServerSide(0).Stats.OutPacketsLost > 300, "the link did not reorder");
        Assert.Equal(0, rig.Server.Guards[NetGuard.LinkRateCut]);
        Assert.Equal(K.EnhancedMaxClientRate, rig.ServerSide(0).SendRate);
    }

    [Fact]
    public void AFrozenClientIsNotTakenForACongestedLink()
    {
        using NetRig rig = Rig(SimLinkProfile.B, 1, Enhanced());
        Talker talker = rig.ServerWorld.Level.Spawn<Talker>()!;
        Run(rig, talker, 5, calls: 4);
        NetConnection c = rig.ServerSide(0);
        Assert.Equal(K.EnhancedMaxClientRate, c.SendRate);
        for (int i = 0; i < 60; i++) Step(rig, talker, _ => 4, clients: false);
        for (int i = 0; i < 5 * 60; i++)
        {
            Step(rig, talker, _ => 4);
            Assert.Equal(K.EnhancedMaxClientRate, c.SendRate);
        }

        // The other way round: the server stood still.
        for (int i = 0; i < 60; i++) Step(rig, talker, _ => 4, server: false);
        for (int i = 0; i < 5 * 60; i++)
        {
            Step(rig, talker, _ => 4);
            Assert.Equal(K.EnhancedClientUploadRate, rig.Clients[0].ToServer.CurrentNetSpeed);
        }
    }

    [Fact]
    public void TheRateComesBackWithinSecondsOfCongestion()
    {
        var link = new SimLinkProfile("dsl", 40, 4, 0f);
        using NetRig rig = Rig(link, 1, Enhanced());
        rig.Network.SetLinkProfile("server", "client0", link with { BytesPerSecond = 20_000, QueueBytes = 20_000 });
        Talker talker = rig.ServerWorld.Level.Spawn<Talker>()!;
        Run(rig, talker, 10);
        NetConnection c = rig.ServerSide(0);
        Assert.InRange(c.SendRate, 8_000, 32_000);
        rig.Network.SetLinkProfile("server", "client0", null);
        Run(rig, talker, 8);
        Assert.True(c.SendRate > 90_000, $"after eight seconds: {c.SendRate}");
    }

    [Fact]
    public void ALongerRouteBecomesTheNewNormal()
    {
        using NetRig rig = Rig(new SimLinkProfile("near", 40, 0, 0f), 1, Enhanced());
        Talker talker = rig.ServerWorld.Level.Spawn<Talker>()!;
        Run(rig, talker, 5, calls: 4);
        rig.Network.Profile = new SimLinkProfile("far", 180, 0, 0f);
        Run(rig, talker, 13, calls: 4);
        NetConnection c = rig.ServerSide(0);
        Assert.InRange(c.Stats.MinimumRttMicros, 170_000, 215_000);
        Assert.Equal(K.EnhancedMaxClientRate, c.SendRate);
    }

    [Theory]
    [InlineData(NetProfile.Stock)]
    [InlineData(NetProfile.Enhanced)]
    public void OnePlayersSpawnLeavesTheRatesOfTheOthersAlone(NetProfile profile)
    {
        NetDriverSettings settings = NetProfiles.Apply(new NetDriverSettings(), profile, 60);
        var link = new SimLinkProfile("dsl", 40, 0, 0f);
        using NetRig rig = Rig(link, 2, settings);
        // Slow enough to be cut by either law.
        rig.Network.SetLinkProfile("server", "client1", link with { BytesPerSecond = 10_000, QueueBytes = 20_000 });
        Talker talker = rig.ServerWorld.Level.Spawn<Talker>()!;
        Run(rig, talker, 12);
        NetConnection slow = rig.ServerSide(1);
        int before = slow.SendRate;
        Assert.True(before < 15_000, $"{before}");
        rig.Server.ResetConnectionPing(rig.ServerSide(0));
        for (int i = 0; i < 61; i++) Step(rig, talker, _ => 1000);
        Assert.True(slow.SendRate < 15_000, $"{slow.SendRate}");
    }

    [Fact]
    public void AStallIsNotFollowedByABurst()
    {
        using NetRig rig = Rig(SimLinkProfile.A, 1, Enhanced());
        Talker talker = rig.ServerWorld.Level.Spawn<Talker>()!;
        Run(rig, talker, 5);
        NetConnection c = rig.ServerSide(0);
        for (int i = 0; i < 120; i++) Step(rig, talker, _ => 0, server: false);
        long before = c.Stats.OutBytes;
        Step(rig, talker, _ => 1000);
        Assert.InRange(c.Stats.OutBytes - before, 1000, 22_000);
    }

    [Fact]
    public void AHostsUploadIsSharedEvenlyAndSmallNeedsAreMetFirst()
    {
        const int Upload = 60_000;
        using NetRig rig = Rig(SimLinkProfile.B, 4, Enhanced() with { MaxUploadRate = Upload });
        Talker talker = rig.ServerWorld.Level.Spawn<Talker>()!;
        for (int i = 0; i < 5 * 60; i++) Step(rig, talker, n => n == 0 ? 1 : 1000);
        long[] before = [.. rig.Clients.Select((_, i) => Wire(rig.ServerSide(i)))];
        int heard = rig.Clients[0].Copy<Talker>(talker)!.Received;
        for (int i = 0; i < 10 * 60; i++) Step(rig, talker, n => n == 0 ? 1 : 1000);
        double[] rates = [.. rig.Clients.Select((_, i) => (Wire(rig.ServerSide(i)) - before[i]) / 10.0)];
        Assert.InRange(rates.Sum(), Upload * 0.85, Upload * 1.05);
        Assert.InRange(rates[1] / rates[3], 0.9, 1.1);
        Assert.True(rig.Clients[0].Copy<Talker>(talker)!.Received - heard > 570, "the client that wants little was held back");
    }

    [Fact]
    public void AListenHostHasAnUploadLimitAndADedicatedServerHasNone()
    {
        using NetRig listen = Rig(SimLinkProfile.A, 1, Enhanced(), ENetMode.NM_ListenServer);
        using NetRig dedicated = Rig(SimLinkProfile.A, 1, Enhanced());
        listen.Step(10);
        dedicated.Step(10);
        Assert.Equal(K.ListenHostUploadRate, listen.Server.UploadRate);
        Assert.Equal(0, dedicated.Server.UploadRate);
    }

    [Fact]
    public void AFullHostUplinkIsFoundAndSharedFairly()
    {
        using NetRig rig = Rig(new SimLinkProfile("home", 40, 4, 0f), 4, Enhanced(), ENetMode.NM_ListenServer);
        rig.Network.SetUplink("server", 125_000, 100_000);
        Talker talker = rig.ServerWorld.Level.Spawn<Talker>()!;
        Run(rig, talker, 15);
        long[] before = [.. rig.Clients.Select((_, i) => Wire(rig.ServerSide(i)))];
        double delay = 0;
        for (int i = 0; i < 20 * 60; i++)
        {
            Step(rig, talker, _ => 1000);
            delay += rig.ServerSide(0).Stats.LastRttMicros / 1200.0;
        }

        double[] rates = [.. rig.Clients.Select((_, i) => (Wire(rig.ServerSide(i)) - before[i]) / 20.0)];
        Assert.True(rates.Sum() > 125_000 * 0.55, $"used {rates.Sum():F0}");
        Assert.True(rates.Max() < rates.Min() * 1.6, string.Join(' ', rates.Select(r => r.ToString("F0", null))));
        Assert.True(delay < 250_000, $"mean round trip {delay / 1000:F0} ms");
        Assert.True(rig.Server.UploadRate < 200_000, $"{rig.Server.UploadRate}");
    }

    [Fact]
    public void AJoiningPlayerDoesNotHoldUpTheOthers()
    {
        using NetRig rig = Rig(SimLinkProfile.B, 1, Enhanced() with { MaxUploadRate = 40_000 });
        Talker talker = rig.ServerWorld.Level.Spawn<Talker>()!;
        for (int i = 0; i < 300; i++) rig.ServerWorld.Level.Spawn<TestMover>(new FVector(i * 5f, 0f, 0f));
        Run(rig, talker, 10, calls: 2);
        int heard = rig.Clients[0].Copy<Talker>(talker)!.Received;
        rig.AddClient(settings: NetProfiles.ApplyClient(new NetDriverSettings()));
        for (int i = 0; i < 120; i++) Step(rig, talker, n => n == 0 ? 2 : 0);
        Assert.True(rig.Clients[0].Copy<Talker>(talker)!.Received - heard > 220);
        Assert.True(rig.ServerSide(1).ActorChannels.Count > 250);
    }

    [Fact]
    public void ASaturatedPassAllocatesNothing()
    {
        using NetRig rig = Rig(SimLinkProfile.A, 1, Enhanced(8000));
        var movers = new List<TestMover>();
        for (int i = 0; i < 60; i++) movers.Add(rig.ServerWorld.Level.Spawn<TestMover>(new FVector(i * 50f, 0f, 0f))!);
        void Tick()
        {
            foreach (TestMover m in movers) m.Location += new FVector(1f, 0f, 0f);
            rig.Step();
        }

        for (int i = 0; i < 1200; i++) Tick();
        Assert.InRange(OpenScct.Testing.AllocationProbe.Least(() =>
        {
            for (int i = 0; i < 600; i++) Tick();
        }, allowed: 2048), 0, 2048);
    }

    [Fact]
    public void APropertyTooLongForAPacketIsLeftOutAndTheRestStillArrives()
    {
        using NetRig rig = Rig(SimLinkProfile.A, 1, Enhanced());
        Wordy wordy = rig.ServerWorld.Level.Spawn<Wordy>()!;
        rig.Step(30);
        NetConnection c = rig.ServerSide(0);
        wordy.Words = new string('x', 2000);
        rig.Step(5);
        wordy.After = 7;
        rig.Step(10);
        Assert.Equal(EConnectionState.USOCK_Open, c.State);
        Assert.Equal(7, rig.Clients[0].Copy<Wordy>(wordy)!.After);
        Assert.Equal(1, rig.Server.Guards[NetGuard.LinkPropertyTooLong]);
        Assert.EndsWith(".Words", rig.Server.Stats.LastPropertyTooLong, StringComparison.Ordinal);
        wordy.Words = "short again";
        rig.Step(10);
        Assert.Equal("short again", rig.Clients[0].Copy<Wordy>(wordy)!.Words);
    }

    private static long Wire(NetConnection c) => c.Stats.OutBytes + c.Stats.OutPackets * NetConnection.PacketOverheadBytes;
}
