using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.TestBots;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>The server's early copies of the calls that matter to a player (<c>NetConnection.RepeatReliableForPlayer</c>).</summary>
public sealed class ServerCallRepeatTests(ITestOutputHelper output)
{
    private sealed class Hands : BotBrain
    {
        public BotInput Input;
        public override BotInput Think(BotContext context) => Input;
    }

    private sealed class Rig : IDisposable
    {
        private readonly VirtualClock _clock = new();
        private long _frame;

        public Rig(SimLinkProfile link)
        {
            Network = new SimLinkNetwork(_clock, 618, link);
            Match = new BotMatch(new BotMatchSettings
            {
                Map = MapCatalog.TestBox, Maps = WalkerRig.Maps, Classes = WalkerRig.Classes,
                Bots = [new BotSpec("Spy", BotTeam.Spy, () => new Hands()), new BotSpec("Merc", BotTeam.Merc, () => Merc)],
            }, Network.Bind, "server", 0);
            Tick(900);
            Spy.fSpawnProtectionEnd = 0f;
        }

        public SimLinkNetwork Network { get; }
        public BotMatch Match { get; }
        public Hands Merc { get; } = new();
        public long Now => _clock.NowMicroseconds;
        public SPlayerController Spy => Match.ServerController(Match.Bots[0])!;

        public NetStats StatsOf(int bot)
        {
            foreach (PlayerSlot player in Match.Server.Players)
            {
                if (ReferenceEquals(player.Controller, Match.ServerController(Match.Bots[bot]))) return player.Connection.Stats;
            }

            throw new InvalidOperationException("no such player");
        }

        public void Tick(int count = 1)
        {
            for (int i = 0; i < count; i++)
            {
                _clock.AdvanceTo(VirtualClock.TickToMicroseconds(++_frame, Sim.Hz));
                Match.Step(_clock.NowMicroseconds);
            }
        }

        public void Dispose() => Match.Dispose();
    }

    [Fact]
    public void AHitReachesItsPlayerThoughThePacketWithItIsLost()
    {
        using var rig = new Rig(new SimLinkProfile("200", 200, 0, 0f));
        NetCombatBridge owner = rig.Match.Bots[0].Session.World.Level.GetService<NetCombatBridge>()!;
        owner.Trace = [];
        rig.Spy.PawnTakeDamage(5, null, rig.Spy.Pawn!.Location, default, SDamageType.SDTBase, 2, 0);
        rig.Network.PauseLink("server", "Spy", rig.Now + 20_000);
        int ticks = 0;
        while (ticks < 60 && !owner.Trace.Exists(static t => t.StartsWith("recv ClientDamage", StringComparison.Ordinal)))
        {
            rig.Tick();
            ticks++;
        }

        // A resend takes a whole round trip more: 18 ticks at least.
        Assert.InRange(ticks, 6, 10);
        rig.Tick(60);
        Assert.Single(owner.Trace, static t => t.StartsWith("recv ClientDamage", StringComparison.Ordinal));
    }

    [Fact]
    public void TheCopiesCostLittleInAFight()
    {
        using var rig = new Rig(new SimLinkProfile("200", 200, 40, 3f));
        rig.Match.Server.World.Level.SetService<IHitZones>(new AlwaysHits(rig.Spy.Pawn!));
        rig.Merc.Input = new BotInput { FireHeld = true, FirePressed = true };
        NetStats spy = rig.StatsOf(0), merc = rig.StatsOf(1);
        var before = (spy.OutBytes, spy.OutRepeatBytes, merc.OutBytes, merc.OutRepeatBytes);
        const int Seconds = 20;
        for (int i = 0; i < Seconds * Sim.Hz; i++)
        {
            ((SBasePawn)rig.Spy.Pawn!).Health = 1000;
            rig.Tick();
            rig.Merc.Input.FirePressed = false;
        }

        foreach ((string name, long all, long copies) in new[]
        {
            ("spy", spy.OutBytes - before.Item1, spy.OutRepeatBytes - before.Item2),
            ("merc", merc.OutBytes - before.Item3, merc.OutRepeatBytes - before.Item4),
        })
        {
            output.WriteLine($"{name}: {all / Seconds} B/s, copies {copies / Seconds} B/s");
            Assert.InRange(copies, 1, all / 4);
        }
    }

    private sealed class AlwaysHits(Actor target) : IHitZones
    {
        public BoneTraceResult TraceBone(Actor shooter, FVector end, FVector start, bool real) =>
            new() { Actor = target, bHit = true, PillTag = 2, HitLocation = target.Location };
    }
}
