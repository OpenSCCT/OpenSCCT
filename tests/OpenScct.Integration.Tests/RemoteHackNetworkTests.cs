using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.TestBots;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>docs/REMOTE-HACKING.md over real links: the owner asks, the server decides, everyone sees it.</summary>
public sealed class RemoteHackNetworkTests
{
    private sealed class Hands : BotBrain
    {
        public BotInput Input;

        public override BotInput Think(BotContext context) => Input;
    }

    [Theory]
    [InlineData("A")]
    [InlineData("200")]
    public void The_server_checks_the_hack_and_everyone_sees_it(string link)
    {
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 91, SimLinkProfile.Get(link));
        using var match = new BotMatch(new BotMatchSettings
        {
            Map = MapCatalog.TestBox, Maps = WalkerRig.Maps, Classes = WalkerRig.Classes,
            Bots = [new("Spy", BotTeam.Spy, () => new Hands()), new("Merc", BotTeam.Merc, () => new Hands())],
        }, network.Bind, "server", 0);
        ClientSession? late = null;
        long frame = 0;
        void Tick(int count)
        {
            for (int i = 0; i < count; i++)
            {
                clock.AdvanceTo(VirtualClock.TickToMicroseconds(++frame, Sim.Hz));
                match.Step(clock.NowMicroseconds);
                late?.Tick(clock.NowMicroseconds);
            }
        }

        Tick(900);
        BotClient bot = match.Bots[0];
        var owner = bot.Controller!;
        var pawn = Assert.IsAssignableFrom<SPawnAttaque>(owner.Pawn);
        var server = (SPlayerController)match.ServerController(bot)!;
        var body = Assert.IsAssignableFrom<SPawnAttaque>(server.Pawn);
        body.bAlwaysRelevant = true;
        var terminal = TerminalC(match.Server.World.Level);
        terminal.bActive = true;
        terminal.bLocked = false;
        terminal.CaptureTime = terminal.DominationCaptureTime = 6;
        var copy = TerminalC(bot.Session.World.Level);

        void Stand(float distance)
        {
            FVector at = new(terminal.Location.X, terminal.Location.Y + distance, body.Location.Z);
            MovementNatives.FarMoveActor(body, at);
            body.Velocity = body.Acceleration = default;
            ((NetMovementBridge)match.Server.World.Level.GetService<IMovementNet>()!).EndpointOf(server)!.Server!.ReinitPawn();
            for (int i = 0; i < 120; i++)
            {
                ((Hands)bot.Brain).Input = new BotInput { View = (RemoteHacking.PointOf(copy) - pawn.Location - new FVector(0f, 0f, pawn.BaseEyeHeight)).Rotation() };
                Tick(1);
            }
        }

        // The rule is off on the server. A client that says otherwise gets nothing.
        Stand(500f);
        Rules(owner).RemoteHacking = true;
        Assert.True(owner.AskRemoteHack(copy));
        Tick(90);
        Assert.Null(body.RemoteHackTarget);
        Assert.False(terminal.bTriggering);

        // The host's rules, which every login applies again.
        ((SGameInfo)match.Server.World.Level.Info.Game!).PersistentData!.RemoteHacking = true;
        Rules(server).RemoteHacking = true;
        Tick(120);
        Assert.True(Rules(owner).RemoteHacking);

        // Too far, whatever the client believes.
        Stand(1300f);
        Assert.True(owner.AskRemoteHack(copy));
        Tick(1);
        Assert.Same(copy, pawn.RemoteHackSeen); // the owner's own arms do not wait for the server
        Tick(120);
        Assert.Null(body.RemoteHackTarget);
        Assert.Null(pawn.RemoteHackSeen); // and come down when it says nothing
        Assert.False(terminal.bTriggering);

        Stand(500f);
        Assert.True(owner.TryRemoteHack(), $"at {pawn.Location}, target {copy.Location}");
        Tick(120);
        Assert.Same(terminal, body.RemoteHackTarget);
        Assert.Same(copy, pawn.RemoteHackTarget);
        Assert.True(terminal.bTriggering && copy.bTriggering);
        ClientSession merc = match.Bots[1].Session;
        var seen = Copy(merc);
        Assert.True(seen.RemoteHackTarget is SComputerObjectiveTrigger { TriggerName: "Terminal C" });
        Assert.Equal(1f, seen.RemoteHackBlend);
        Assert.Equal(1f, pawn.RemoteHackBlend);

        using var spectator = new ClientSession(network.Bind("late"), "server", clock.NowMicroseconds,
            new ClientSettings
            {
                PlayerName = "Late", Gameplay = true, Classes = WalkerRig.Classes, Maps = WalkerRig.Maps,
                LoginOptions = "?SpectatorOnly=true?Team=255",
            }, ownsTransport: true);
        late = spectator;
        Tick(300);
        Assert.True(late.State == EClientState.Joined, late.RejectReason);
        Assert.True(Copy(late).RemoteHackTarget is SComputerObjectiveTrigger, $"server {body.RemoteHackTarget}, {terminal.GetHackPercent()}%");

        // However short the map's own time is, a hack from afar takes 25 s in the nearest zone.
        Stand(300f);
        for (int i = 0; i < 1800 && terminal.Objective is { ObjectiveTaken: false }; i++) Tick(1);
        Assert.True(terminal.Objective is { ObjectiveTaken: true }, $"{terminal.GetHackPercent()}%");
        Tick(120);
        Assert.Null(pawn.RemoteHackTarget);
        Assert.Null(seen.RemoteHackTarget);
        Assert.Equal((0f, 0f), (pawn.RemoteHackBlend, seen.RemoteHackBlend));

        static STeamAttaquant Rules(SPlayerController c) => (STeamAttaquant)c.GameReplicationInfo!.Teams[0]!;
        static SComputerObjectiveTrigger TerminalC(Level level)
        {
            foreach (SComputerObjectiveTrigger t in level.AllActors<SComputerObjectiveTrigger>())
            {
                if (t.TriggerName == "Terminal C") return t;
            }

            throw new Xunit.Sdk.XunitException("no Terminal C");
        }

        SPawnAttaque Copy(ClientSession s) => Assert.IsAssignableFrom<SPawnAttaque>(s.Driver.FindActorByNetGuid((uint)body.ActorId));
    }
}
