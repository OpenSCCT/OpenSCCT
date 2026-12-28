using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Animation;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.TestBots;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>
/// Snapshot deltas: every snapshot a client takes in is compared with the whole one the server would have sent it at
/// that tick, encoded beside the delta and decoded beside it.
/// </summary>
public sealed class SnapshotDeltaTests
{
    private readonly ITestOutputHelper _output;
    public SnapshotDeltaTests(ITestOutputHelper output) => _output = output;

    public static readonly SimLinkProfile Clean = new("0", 0, 0, 0f);
    public static readonly SimLinkProfile Home = new("66", 66, 0, 1f);
    public static readonly SimLinkProfile Far = new("150j", 150, 20, 2f, 1f, 1f, 30);
    public static readonly SimLinkProfile Worst = new("250j", 250, 40, 3f, 2f, 2f, 50);

    /// <summary>A third of the packets are overtaken, most of them by more than one.</summary>
    public static readonly SimLinkProfile Shuffled = new("shuffled", 120, 60, 3f, 2f, 35f, 80);
    public static readonly SimLinkProfile ShuffledOnly = new("shuffled-only", 120, 60, 0f, 0f, 35f, 80);

    public static SimLinkProfile Link(string name) => name switch { "shuffled" => Shuffled, "shuffled-only" => ShuffledOnly, "0" => Clean, "66" => Home, "150" => Far, _ => Worst };

    /// <summary>Compares each received snapshot with its whole form.</summary>
    private sealed class Twin
    {
        private readonly Dictionary<(ClientSession, int, long), (byte[] Data, int Bits)> _whole = new();
        private readonly Func<NetConnection, ClientSession?> _clientOf;
        public long Compared;
        public string? Difference;
        public long WholeBytes;

        public Twin(ServerHost server, Func<NetConnection, ClientSession?> clientOf)
        {
            _clientOf = clientOf;
            var writer = new FBitWriter(8192);
            server.PawnStates.SnapshotWritten += (pawn, connection, tick) =>
            {
                if (_clientOf(connection) is not { } client) return;
                writer.Reset();
                server.PawnStates.WriteWhole(pawn, connection, tick, writer);
                WholeBytes += writer.NumBytes;
                _whole[(client, pawn.ActorId, tick)] = (writer.Data.ToArray(), writer.NumBits);
            };
        }

        public void Watch(ClientSession client)
        {
            PawnStateReplication states = client.PawnStates!;
            states.SnapshotRead += (pawn, tick) =>
            {
                uint guid = client.Driver.ServerConnection!.FindActorChannel(pawn)!.NetGuid;
                if (!_whole.Remove((client, (int)guid, tick), out var whole)) { Difference ??= $"no whole snapshot of {guid} at {tick}"; return; }
                var reader = new FBitReader(); reader.SetData(whole.Data, 0, whole.Bits);
                string? difference = states.DifferenceFromWhole(pawn, tick, reader, client.Driver.ServerConnection!);
                Compared++;
                if (difference is not null) Difference ??= $"{pawn} at {tick}: {difference}";
            };
        }
    }

    [Theory]
    [InlineData("0")]
    [InlineData("66")]
    [InlineData("150")]
    [InlineData("250")]
    [InlineData("shuffled")]
    [InlineData("shuffled-only")]
    public void DeltasDecodeToExactlyTheWholeSnapshotInABotMatch(string link)
    {
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 91, Link(link));
        using var match = new BotMatch(new BotMatchSettings
        {
            Map = MapCatalog.TestBox, Seed = 91, Bots = StoryScripts.Bots("mercs"), Maps = WalkerRig.Maps, Classes = WalkerRig.Classes,
            GameOptions = "?GameMode=5?TimeLimit=10?LivesATT=40?TimesRespawnsATT=3?LivesDEF=30",
        }, network.Bind, "server", clock.NowMicroseconds);
        ClientSession? ClientOf(NetConnection connection) => match.Server.Players.FirstOrDefault(p => ReferenceEquals(p.Connection, connection)) is { } slot
            ? match.Bots.First(b => b.Name == slot.Name).Session : null;
        var twin = new Twin(match.Server, ClientOf);
        var watched = new HashSet<ClientSession>();
        float worstLoss = 0f;
        for (int frame = 1; frame <= 60 * Sim.Hz; frame++)
        {
            clock.AdvanceTo(VirtualClock.TickToMicroseconds(frame, Sim.Hz));
            // A client that stalls for half a second and a server that stalls for a whole one.
            if (frame < 1200)
                foreach (NetConnection c in match.Server.Driver.ClientConnections) worstLoss = Math.Max(worstLoss, c.Rate?.Loss ?? 0f);
            bool serverStalls = frame is >= 1800 and < 1860;
            if (!serverStalls) match.Server.Tick(clock.NowMicroseconds);
            for (int i = 0; i < match.Bots.Count; i++)
                if (i != 0 || frame is < 1200 or >= 1230) match.Bots[i].Tick(clock.NowMicroseconds);
            foreach (BotClient bot in match.Bots)
                if (bot.Session.PawnStates is not null && watched.Add(bot.Session)) twin.Watch(bot.Session);
        }
        PawnStateReplication states = match.Server.PawnStates;
        _output.WriteLine($"{link}: {states.SnapshotPayloadBytes / (double)states.SnapshotsSent:F1} B a snapshot for {twin.WholeBytes / (double)states.SnapshotsSent:F1} B whole, " +
            $"{states.DeltaSnapshotsSent} of {states.SnapshotsSent} deltas; body keys {states.PresentationPayloadBytes} B / {states.PresentationRecordsSent}");
        Assert.Null(twin.Difference);
        Assert.True(twin.Compared > 3000, $"only {twin.Compared} compared");
        Assert.True(states.DeltaSnapshotsSent > states.SnapshotsSent * 0.9, $"{states.DeltaSnapshotsSent} of {states.SnapshotsSent}");
        Assert.All(match.Bots, b => Assert.Equal(0, b.Session.PawnStates!.MissingBaselines));
        Assert.True(states.SnapshotPayloadBytes < twin.WholeBytes * 0.6);
        long late = match.Bots.Sum(b => b.Session.PawnStates!.LateSnapshots);
        if (link.StartsWith("shuffled", StringComparison.Ordinal)) Assert.True(late > 200, $"only {late} late");
        // Overtaken packets are no loss: well under the tenth that cuts a send rate. (Holding a third of them back by
        // 80 ms still looks like a queue to the rate control now and then, with or without snapshots.)
        if (link == "shuffled-only") Assert.True(worstLoss < 0.07f, $"loss {worstLoss}");
    }

    /// <summary>
    /// A pawn that changes clips all the time appears on a slow link too: its newest clip is always still on its way
    /// there, and a copy that waited for that one stayed invisible.
    /// </summary>
    [Theory]
    [InlineData(3000)]
    [InlineData(5000)]
    [InlineData(20000)]
    public void ABusyPawnAppearsOnASlowLink(int rate)
    {
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 17, Worst);
        using var match = new BotMatch(new BotMatchSettings
        {
            Map = MapCatalog.TestBox, Seed = 17, Bots = StoryScripts.Bots("mercs"), Maps = WalkerRig.Maps, Classes = WalkerRig.Classes,
            GameOptions = "?GameMode=5?TimeLimit=10?LivesATT=40?TimesRespawnsATT=3?LivesDEF=30",
            ServerNet = new NetDriverSettings { UpdateGate = NetUpdateGate.DecodedGuarded, MaxClientRate = rate },
        }, network.Bind, "server", clock.NowMicroseconds);
        var clips = new[] { new Name("WaitStNmFd0"), new Name("RunStNmFd0") };
        var waiting = new Dictionary<(ClientSession, SBasePawn), int>();
        int joining = 0, longest = 0, seen = 0;
        for (int frame = 1; frame <= 40 * Sim.Hz; frame++)
        {
            clock.AdvanceTo(VirtualClock.TickToMicroseconds(frame, Sim.Hz));
            foreach (SBasePawn pawn in match.Server.World.Level.DynamicActors<SBasePawn>())
                if (!pawn.bDeleteMe && frame % 3 == 0) match.Server.PawnStates.Authored(pawn, 14, new NetworkAnimChannel { Sequence = clips[frame / 3 % 2], Alpha = 1f, Rate = 1f });
            match.Server.Tick(clock.NowMicroseconds);
            foreach (BotClient bot in match.Bots)
            {
                bot.Tick(clock.NowMicroseconds);
                if (bot.Session.PawnStates is null || bot.Session.Driver.World is not { } world) continue;
                foreach (SBasePawn copy in world.Level.DynamicActors<SBasePawn>())
                {
                    if (copy.bDeleteMe || !bot.Session.PawnStates.HasSnapshot(copy)) continue;
                    if (copy.NetworkPoseReady) { seen++; waiting.Remove((bot.Session, copy)); continue; }
                    waiting.TryGetValue((bot.Session, copy), out int waited);
                    waiting[(bot.Session, copy)] = ++waited;
                    if (frame - waited < 10 * Sim.Hz) joining = Math.Max(joining, waited); else longest = Math.Max(longest, waited);
                }
            }
        }
        _output.WriteLine($"only {rate}: longest wait {longest} ticks, {joining} while joining, shown {seen}");
        Assert.True(seen > 0);
        // The first seconds also bring the whole map's actors over the same link.
        Assert.True(joining < 180, $"not shown for {joining} ticks while joining at {rate} B/s");
        Assert.True(longest < (rate < 20000 ? 180 : 60), $"not shown for {longest} ticks at {rate} B/s");
    }

    /// <summary>An enemy's exact health never leaves the server; a teammate's does, since the HUD shows it.</summary>
    [Fact]
    public void AnOpponentLearnsOnlyThatAnEnemyLives()
    {
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 5, Clean);
        using var match = new BotMatch(new BotMatchSettings
        {
            Map = MapCatalog.TestBox, Seed = 5, Bots = StoryScripts.Bots("mercs"), Maps = WalkerRig.Maps, Classes = WalkerRig.Classes,
            GameOptions = "?GameMode=5?TimeLimit=10?LivesATT=40?TimesRespawnsATT=3?LivesDEF=30",
        }, network.Bind, "server", clock.NowMicroseconds);
        int friends = 0, enemies = 0;
        for (int frame = 1; frame <= 30 * Sim.Hz; frame++)
        {
            clock.AdvanceTo(VirtualClock.TickToMicroseconds(frame, Sim.Hz));
            foreach (SBasePawn pawn in match.Server.World.Level.DynamicActors<SBasePawn>())
                if (pawn.Health > 0) pawn.Health = 63;
            match.Server.Tick(clock.NowMicroseconds);
            foreach (BotClient bot in match.Bots) bot.Tick(clock.NowMicroseconds);
            if (frame < 15 * Sim.Hz) continue;
            foreach (BotClient bot in match.Bots)
            {
                if (bot.Session.World?.Level is not { } level || bot.Session.Driver.ServerConnection?.Actor is not SPlayerController { SBPawn: { } own }) continue;
                foreach (SBasePawn copy in level.DynamicActors<SBasePawn>())
                {
                    if (ReferenceEquals(copy, own) || copy.Role != ENetRole.ROLE_SimulatedProxy || !copy.NetworkPoseReady || copy.Health <= 0) continue;
                    bool friend = copy.SPawnType == own.SPawnType;
                    if (friend) { if (copy.Health == 63) friends++; } // Others were hit within the tick.
                    else { enemies++; Assert.Equal(100, copy.Health); }
                }
            }
        }
        Assert.True(friends > 500 && enemies > 500, $"{friends} friends, {enemies} enemies");
    }

    /// <summary>Every body field, teleports, history resets and a channel that closes and opens again, at random.</summary>
    [Theory]
    [InlineData("0", 1UL)]
    [InlineData("66", 2UL)]
    [InlineData("150", 3UL)]
    [InlineData("250", 4UL)]
    [InlineData("250", 5UL)]
    [InlineData("shuffled", 6UL)]
    [InlineData("shuffled", 7UL)]
    public void RandomBodyStatesDecodeToExactlyTheWholeSnapshot(string link, ulong seed)
    {
        using var rig = WalkerRig.Create(Link(link), seed, 1, new ServerSettings { SpawnWalkers = false }, new ClientSettings { Gameplay = true });
        Level level = rig.Server.World.Level;
        rig.Server.PlayerJoined += slot =>
        {
            var pc = level.Spawn<PlayerController>()!;
            pc.Player = new SimNetConnection(); pc.RemoteRole = ENetRole.ROLE_AutonomousProxy;
            slot.Connection.Actor = pc;
        };
        level.SetService(new MovementService());
        var random = new SimRandom(seed, 3, 7);
        var pawn = level.Spawn<SPawnDefense_1Mesh>()!;
        var partner = level.Spawn<SPawnAttaque>()!;
        pawn.bAlwaysRelevant = partner.bAlwaysRelevant = true;
        pawn.RemoteRole = partner.RemoteRole = ENetRole.ROLE_SimulatedProxy;
        PawnClip[] clips = [PawnActions.Clip(pawn, new Name("WaitStAlFd0")), PawnActions.Clip(pawn, new Name("WalkStAlFd0"))];
        FVector at = new(100, 100, 1000), speed = default;
        int yaw = 0, pitch = 0;
        rig.Server.BeforeWorldTick += host =>
        {
            pawn.Physics = partner.Physics = EPhysics.PHYS_None;
            partner.Location = new FVector(300, 100, 1000);
            if (random.FRand() < 0.05f) speed = new FVector(random.FRand() * 900 - 450, random.FRand() * 900 - 450, random.FRand() < 0.3f ? random.FRand() * 600 - 300 : 0);
            if (random.FRand() < 0.1f) speed = default;
            at += speed * Sim.DeltaTime;
            if (random.FRand() < 0.005f) at = new FVector(random.FRand() * 60000 - 30000, random.FRand() * 60000 - 30000, random.FRand() * 9000);
            if (random.FRand() < 0.01f) pawn.ResetNetworkHistory();
            yaw += random.FRand() < 0.5f ? 0 : random.Rand(3000) - 1500; pitch = random.FRand() < 0.8f ? pitch : random.Rand(65536);
            pawn.Location = at; pawn.Velocity = speed; pawn.Rotation = new FRotator(random.FRand() < 0.02f ? random.Rand(65536) : 0, yaw, 0);
            pawn.iDesiredYawPitch = (yaw & 65535) | (pitch << 16);
            pawn.iYawPitchFromView = random.FRand() < 0.5f ? pawn.iDesiredYawPitch : random.Rand(int.MaxValue);
            if (random.FRand() < 0.05f) pawn.Health = random.Rand(200) - 50;
            if (random.FRand() < 0.05f) pawn.bIsCrouched = !pawn.bIsCrouched;
            if (random.FRand() < 0.05f) pawn.PrePivot = new FVector(0, 0, random.Rand(3) * 7.3f);
            if (random.FRand() < 0.05f) pawn.CollisionRadius = 20 + random.Rand(9);
            if (random.FRand() < 0.05f) pawn.m_AttackTarget = pawn.m_AttackTarget is null ? partner : null;
            if (random.FRand() < 0.05f) pawn.UsedObject = pawn.UsedObject is null ? partner : null;
            if (random.FRand() < 0.05f) pawn.bStickyShocking = !pawn.bStickyShocking;
            if (random.FRand() < 0.06f) pawn.PawnAnim.Play(random.Rand(3), clips[random.Rand(2)], random.FRand() * 2, random.FRand() * 0.2f, loop: random.FRand() < 0.5f);
            for (int i = 2; i < 6; i++)
                if (random.FRand() < 0.5f)
                {
                    NetworkAnimChannel channel = NetworkAnimChannel.Capture(pawn.PawnAnim[i]);
                    channel.Sequence = clips[1].Name; channel.Frame = random.FRand(); channel.Alpha = random.FRand() < 0.3f ? 0f : random.FRand();
                    channel.Apply(pawn, i, false);
                }
            // As when relevance ends: the channel closes and a new one opens.
            if (host.World.TickCount % 1500 == 1300 && rig.Server.Players.Count > 0) rig.Server.Players[0].Connection.FindActorChannel(pawn)?.Close();
        };
        ClientSession client = rig.Clients[0];
        var twin = new Twin(rig.Server, _ => client);
        bool watching = false;
        for (int n = 0; n < 6000; n++)
        {
            rig.Step();
            if (!watching && client.PawnStates is not null) { watching = true; twin.Watch(client); }
        }
        PawnStateReplication states = rig.Server.PawnStates;
        _output.WriteLine($"{twin.Compared} compared, {states.DeltaSnapshotsSent}/{states.SnapshotsSent} deltas, {states.SnapshotPayloadBytes / states.SnapshotsSent} B for {twin.WholeBytes / states.SnapshotsSent} B, resets {client.PawnStates!.Resets}");
        Assert.Null(twin.Difference);
        Assert.True(twin.Compared > 2000, $"only {twin.Compared} compared");
        Assert.True(client.PawnStates!.Resets > 20);
        Assert.Equal(0, client.PawnStates!.MissingBaselines);
        Assert.True(states.DeltaSnapshotsSent > states.SnapshotsSent / 2);
    }
}
