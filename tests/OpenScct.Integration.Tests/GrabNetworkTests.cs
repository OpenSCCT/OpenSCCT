using System;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.TestBots;
using OpenScctGame.Play.Session;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>A grab between two machines that is cut short: nobody stays locked in it.</summary>
public sealed class GrabNetworkTests
{
    private sealed class StandingBrain : BotBrain
    {
        private bool _stood;

        public override BotInput Think(BotContext context)
        {
            bool stand = !_stood && context.Pawn.bIsCrouched && context.Controller.IsInState("s_PlayerWalkingCr0H");
            _stood |= stand;
            return new BotInput { bCrouch = (byte)(stand ? 1 : 0) };
        }
    }

    /// <summary>A spy right behind a merc on the test box, each on his own machine.</summary>
    private sealed class Scene : IDisposable
    {
        public const int SpyClient = 0;
        public const int MercClient = 2;

        private readonly VirtualClock _clock = new();
        private readonly BotMatch _match;
        private long _frame;

        public Scene(string link)
        {
            var network = new SimLinkNetwork(_clock, 77, SimLinkProfile.Get(link));
            _match = new BotMatch(new BotMatchSettings
            {
                Map = MapCatalog.TestBox, Maps = WalkerRig.Maps, Classes = WalkerRig.Classes,
                // The second pair keeps the round going when one of the first leaves.
                Bots = BotMatchSettings.TwoVersusTwo(_ => new StandingBrain(), _ => new StandingBrain()),
            }, network.Bind, "server", 0);
            Tick(900);
            if (CrawlSpaceNetworkTests.Characters() is { } chars)
            {
                var clips = PawnAnimationSource.FromContent(chars);
                foreach (Level level in _match.Bots.Select(b => b.Session.World.Level).Append(_match.Server.World.Level))
                {
                    level.SetService(new MovementService(clips, level.GetService<MovementService>()?.Hooks));
                }
            }

            SBasePawn merc = ServerMerc.SBPawn!;
            FRotator facing = new(0, merc.Rotation.Yaw, 0);
            FVector mercAt = merc.Location;
            FVector spyAt = mercAt - facing.Vector() * 85f;
            spyAt.Z += ServerSpy.SBPawn!.CollisionHeight - merc.CollisionHeight;
            Place(ServerSpy, spyAt, facing);
            Place(Spy, spyAt, facing);
            Place(ServerMerc, mercAt, facing);
            Place(Merc, mercAt, facing);
            foreach (SPlayerController pc in new[] { ServerSpy, ServerMerc })
            {
                pc.SBPawn!.ResetNetworkHistory();
                _match.Server.Movement.PeekEndpoint(pc)!.Sequenced!.ResetLifetime();
            }

            merc.iLastWakeTime = -100;
            ServerMerc.TimeShockForGrab = -100;
            Tick(120);
        }

        public SPlayerController Spy => Client(SpyClient).Controller!;
        public SPlayerController Merc => Client(MercClient).Controller!;
        public SPlayerController ServerSpy => _match.ServerController(Client(SpyClient))!;
        public SPlayerController ServerMerc => _match.ServerController(Client(MercClient))!;

        public BotClient Client(int i) => _match.Bots[i];

        public void Tick(int count)
        {
            for (int i = 0; i < count; i++)
            {
                _clock.AdvanceTo(VirtualClock.TickToMicroseconds(++_frame, Sim.Hz));
                _match.Step(_clock.NowMicroseconds);
            }
        }

        public bool TickUntil(Func<bool> done, int most)
        {
            for (int i = 0; i < most && !done(); i++)
            {
                Tick(1);
            }

            return done();
        }

        /// <summary>The spy grabs the merc and holds him.</summary>
        public void Grab()
        {
            Assert.True(Spy.AskToGrabPawn());
            Assert.True(TickUntil(() => Spy.IsInState("s_GrabbingPlayer") && Merc.IsInState("s_GrabbedByPlayer"), 360), States());
        }

        public string States() => $"spy {Spy.GetStateName()}/{ServerSpy.GetStateName()}, merc {Merc.GetStateName()}/{ServerMerc.GetStateName()}";

        public void Dispose() => _match.Dispose();

        private static void Place(SPlayerController pc, FVector at, FRotator facing)
        {
            SBasePawn pawn = pc.SBPawn!;
            Assert.True(MovementNatives.Driver(pawn)!.FarMoveActor(pawn, at));
            pawn.Rotation = facing;
            pawn.Velocity = pawn.Acceleration = default;
            pc.SetViewRotation(facing);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnElbowIsShownAtOnceAndOnlyOnce(bool accepted)
    {
        using var scene = new Scene("200");
        scene.ServerMerc.SBPawn!.bStickyShocking = !accepted;
        int hits = 0, strikes = 0;
        bool striking = false;

        Assert.True(scene.Spy.FindPawnToElbowShotAndGoForIt(true));

        Assert.Equal(new Name("s_ElbowShooting"), scene.Spy.GetStateName());
        for (int i = 0; i < 180; i++)
        {
            bool now = scene.Spy.IsInState("s_ElbowShooting");
            strikes += now && !striking ? 1 : 0;
            striking = now;
            hits += scene.ServerMerc.IsInState("s_ElbowShot_GoBackward") ? 1 : 0;
            scene.Tick(1);
            if (!accepted && i == 30) Assert.True(scene.Spy.StateNode is SPlayerController.s_PlayerWalking, scene.States());
        }

        Assert.Equal(1, strikes);
        Assert.Equal(accepted, hits > 0);
        Assert.Equal(accepted, scene.Spy.fLastElbowAttackTime > 0f);
        Assert.True(scene.Spy.StateNode is SPlayerController.s_PlayerWalking, scene.States());
        Assert.True(scene.ServerSpy.StateNode is SPlayerController.s_PlayerWalking, scene.States());
    }

    [Fact]
    public void AHeldMercIsFreeTheMomentHisHolderIsShot()
    {
        using var scene = new Scene("200");
        scene.Grab();
        scene.Tick(60);
        SBasePawn spy = scene.ServerSpy.SBPawn!;
        SBasePawn merc = scene.ServerMerc.SBPawn!;
        scene.ServerSpy.fSpawnProtectionEnd = 0f;

        scene.ServerSpy.PawnTakeDamage(1000, merc, spy.Location, new FVector(1f, 0f, 0f), SDamageType.SDTBase, 6, 0);

        Assert.True(spy.Health <= 0);
        Assert.Equal(new Name("s_GrabbedByPlayer_Released_GrabbingDMG"), scene.ServerMerc.GetStateName());
        Assert.Equal(100, merc.Health);
        scene.Tick(300);
        Assert.True(scene.Merc.StateNode is SPlayerController.s_PlayerWalking, scene.States());
        Assert.True(scene.ServerMerc.StateNode is SPlayerController.s_PlayerWalking, scene.States());
        Assert.Equal(100, merc.Health);
        Assert.True((merc.Location - scene.Merc.Pawn!.Location).Size() < 2f);
    }

    [Fact]
    public void ARefusedReleaseIsAskedAgain()
    {
        using var scene = new Scene("100");
        scene.Grab();
        // The server still sees the merc being caught when the release arrives.
        scene.ServerMerc.GotoState(new Name("s_GrabbedByPlayer_Begin"));
        int health = scene.ServerMerc.SBPawn!.Health;
        Assert.True(scene.Spy.CheckForRoomToFreeGrabbedGuy(GrabReleaseMethode_.KO));
        scene.Tick(30);
        Assert.Equal(health, scene.ServerMerc.SBPawn.Health);

        scene.ServerMerc.GotoState(new Name("s_GrabbedByPlayer"));

        Assert.True(scene.TickUntil(() => scene.ServerMerc.SBPawn.Health == health - 51, 60), scene.States());
        scene.Tick(300);
        Assert.Equal(health - 51, scene.ServerMerc.SBPawn.Health);
    }

    [Theory]
    [InlineData(true, "s_GrabbedByPlayer")]
    [InlineData(false, "s_GrabbedByPlayer")]
    [InlineData(true, "s_GrabbedByPlayer_Begin")]
    [InlineData(false, "s_GrabbedByPlayer_Begin")]
    public void APlayerWhosePartnerLeavesTheGameGetsOutOfTheGrab(bool spyLeaves, string when)
    {
        using var scene = new Scene("100");
        Assert.True(scene.Spy.AskToGrabPawn());
        Assert.True(scene.TickUntil(() => scene.ServerMerc.IsInState(when), 360), scene.States());

        SPlayerController left = spyLeaves ? scene.Merc : scene.Spy;
        SPlayerController server = spyLeaves ? scene.ServerMerc : scene.ServerSpy;
        scene.Client(spyLeaves ? Scene.SpyClient : Scene.MercClient).Session.Disconnect();
        scene.Tick(420);

        Assert.True(left.StateNode is SPlayerController.s_PlayerWalking, left.GetStateName().ToString());
        Assert.True(server.StateNode is SPlayerController.s_PlayerWalking, server.GetStateName().ToString());
        Assert.Null(server.SBPawn!.m_AttackTarget);
        Assert.Null(server.SBPawn.m_AttackedBy);
        Assert.NotEqual(EPhysics.PHYS_FollowParent, server.SBPawn.Physics);
    }
}
