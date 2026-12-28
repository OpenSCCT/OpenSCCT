using System;
using System.Collections.Generic;
using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Net.Moves;
using OpenScct.Physics.Collision;
using OpenScct.Physics.Movement;
using OpenScct.Physics.Traversal;
using OpenScct.Server;
using OpenScctGame.Play.Session;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>
/// What a changed client can make the server's pawn do. Every claim goes out through the client's own transport and
/// arrives through the server's receive path.
/// </summary>
public sealed class MovementTrustTests
{
    private sealed class Rig : IDisposable
    {
        private readonly StepClock _clock = new();
        public readonly PlaySession Session;
        public readonly SPlayerController Owner, Authority;
        public readonly SequencedMoveTransport OwnerMoves, AuthorityMoves;
        public readonly ServerMoves Server;

        public Rig(SimLinkProfile? link = null, string map = "TestBox")
        {
            Assert.SkipWhen(MapCatalog.CreateDefault().FindFolder(map) is null, map + " content is required.");
            Session = new PlaySession(new PlaySettings
            {
                Map = map, Side = PlaySide.Spy, Rules = PlayRules.PlayLevel, HostMode = PlayHostMode.Inline, SimLink = link ?? SimLinkProfile.A, MatchSeed = 119,
            }, _clock);
            Tick(600);
            Owner = Assert.IsAssignableFrom<SPlayerController>(Session.LocalController);
            Authority = Assert.IsAssignableFrom<SPlayerController>(Session.ServerController);
            OwnerMoves = End(Owner).Sequenced!;
            AuthorityMoves = End(Authority).Sequenced!;
            Server = End(Authority).Server!;
        }

        public SBasePawn OwnerPawn => (SBasePawn)Owner.Pawn!;
        public SBasePawn ServerPawn => (SBasePawn)Authority.Pawn!;
        public long Now => _clock.NowMicroseconds;
        public static MoveEndpoint End(SPlayerController pc) => ((NetMovementBridge)pc.XLevel.GetService<IMovementNet>()!).EndpointOf(pc)!;
        public IMovementNet Calls => Owner.XLevel.GetService<IMovementNet>()!;

        public void Tick(int count = 1, Action? cheat = null)
        {
            for (int i = 0; i < count; i++)
            {
                _clock.NowMicroseconds += 1_000_000 / Sim.Hz;
                Session.Step(_clock.NowMicroseconds);
                Session.Input.EndTick();
                Session.Input.Up = 0f;
                cheat?.Invoke();
            }
        }

        /// <summary>A big move without time of its own, as the client's transport sends one.</summary>
        public void Claim(FVector location, FVector velocity, ReadOnlySpan<int> actions)
        {
            MovePacking.CompressActions(actions, actions.Length, out int val0, out int val1);
            OwnerMoves.DeltaTime = 0f;
            OwnerMoves.BigServerMove(Owner.MirrorStateAcknowledgementTime, Owner.Level.TimeSeconds, default, location,
                velocity * MoveK.VelocityWireScale, 0, (byte)((int)OwnerPawn.Physics << 4), val0, val1);
            OwnerMoves.DeltaTime = Sim.DeltaTime;
        }

        public void Dispose() => Session.Dispose();
    }

    [Fact]
    public void ABigMoveWithoutActionsDoesNotPutThePawnAnywhere()
    {
        using var rig = new Rig();
        FVector start = rig.ServerPawn.Location;
        rig.Tick(60, () =>
        {
            for (int i = 0; i < 2; i++) rig.Claim(rig.ServerPawn.Location + new FVector(80f, 0f, 0f), default, []);
        });
        float moved = (rig.ServerPawn.Location - start).Size();
        Assert.True(moved < 2f, $"the server's pawn went {moved} uu without a step");
    }

    [Theory]
    [InlineData(80f, 0f)]
    [InlineData(0f, 60f)]
    public void ActionsDoNotCarryAPawnFartherThanTheyMayDiffer(float forward, float up)
    {
        using var rig = new Rig();
        FVector start = rig.ServerPawn.Location;
        float farthest = 0f;
        rig.Tick(120, () =>
        {
            for (int i = 0; i < 2; i++) rig.Claim(rig.ServerPawn.Location + new FVector(forward, 0f, up), new FVector(0f, 0f, up > 0f ? 600f : 0f), [SBasePawn.SA_RELOAD]);
            farthest = Math.Max(farthest, (rig.ServerPawn.Location - start).Size());
        });
        Assert.True(rig.Server.PlacesRefused > 0, $"farthest {farthest}, physics {rig.ServerPawn.Physics}, big moves {rig.AuthorityMoves.CommandsRejected} rejected; {rig.AuthorityMoves.DescribePending()}");
        // 200 uu in hand and 120 a second; a jump's lift adds about as much upward.
        Assert.True(farthest < (up > 0f ? 700f : 460f), $"the server's pawn went {farthest} uu");
    }

    [Fact]
    public void AVelocityReportedWithAnActionIsNoFasterThanAPlayerGoes()
    {
        using var rig = new Rig();
        float fastest = 0f;
        MovementServerFunctions.ReplicateActionToServer(rig.Authority, rig.Server, 1e9f, rig.Authority.MirrorStateAcknowledgementTime, 0, 0,
            new FVector(300000f, 0f, 0f));
        fastest = rig.ServerPawn.Velocity.Size2D();
        Assert.InRange(fastest, 1f, 730f);
    }

    [Theory]
    [InlineData(float.NaN, 0f, 0f)]
    [InlineData(0f, float.NaN, 0f)]
    [InlineData(0f, 0f, float.PositiveInfinity)]
    public void AnActionCallWithANumberThatIsNoneDoesNothing(float stamp, float acknowledgement, float speed)
    {
        using var rig = new Rig();
        FVector before = rig.ServerPawn.Velocity;
        MovementServerFunctions.ReplicateActionToServer(rig.Authority, rig.Server, stamp,
            rig.Authority.MirrorStateAcknowledgementTime + acknowledgement, 0, 0, new FVector(5000f + speed, 0f, 0f));
        Assert.Equal(before, rig.ServerPawn.Velocity);
    }

    [Fact]
    public void ARepositionTargetOutOfReachIsNotTaken()
    {
        using var rig = new Rig();
        FVector here = rig.ServerPawn.Location;
        FVector Go(FVector target)
        {
            rig.Calls.ServerSetInfoForVandamme(rig.Owner, target, new FVector(1000f, 0f, 0f));
            rig.Tick(10);
            // The step an action that starts a reposition is followed by.
            rig.ServerPawn.Physics = EPhysics.PHYS_Repositionnal;
            ((SBasePawnMoves)rig.Server.Pawn).MoveAutonomous(Sim.DeltaTime, default, false);
            FVector taken = rig.ServerPawn.vVandammePos;
            rig.ServerPawn.Physics = EPhysics.PHYS_Walking;
            return taken;
        }

        FVector near = here + new FVector(20f, 0f, 0f);
        Assert.True((Go(near) - near).Size() < 1f);
        Assert.True((Go(here + new FVector(3000f, 0f, 0f)) - here).Size() < 30f, $"target {rig.ServerPawn.vVandammePos}");
        Assert.Equal(1, rig.Session.Host.Driver.Guards[NetGuard.MoveRepositionTarget]);
    }

    [Fact]
    public void ARepositionTargetBehindAWallIsNotTaken()
    {
        using var rig = new Rig();
        SBasePawn pawn = rig.ServerPawn;
        // The box's outer wall, found by walking the check outward: past it nothing within reach is taken.
        var driver = (PhysicsDriver)pawn.XLevel.PhysicsDriver!;
        Assert.True(driver.Collision.LineCheck(out FCheckResult wall, pawn, pawn.Location + new FVector(20000f, 0f, 0f), pawn.Location, default,
            ETraceFlags.TRACE_Level | ETraceFlags.TRACE_LevelGeometry));
        Assert.True(driver.FarMoveActor(pawn, wall.Location - new FVector(60f, 0f, 0f), bNoCheck: true));
        FVector inside = pawn.Location + new FVector(20f, 0f, 0f), behind = pawn.Location + new FVector(300f, 0f, 0f);
        Assert.Equal(inside, RepositionCheck.Accept(pawn, inside));
        Assert.Equal(pawn.Location, RepositionCheck.Accept(pawn, behind));
    }

    [Fact]
    public void AHoldNeedsALedgeOrPipeOfTheMapNearThePawn()
    {
        using var rig = new Rig(map: RubberBandRun.MapOf("traversal/spy-zip-line-29"));
        SBasePawn pawn = rig.ServerPawn;
        FVector here = pawn.Location, had = pawn.ZipP1;
        // A line in the air above the player.
        rig.Calls.ServerGetZipP(rig.Owner, here + new FVector(-100f, 40f, 200f), here + new FVector(100f, 40f, 200f));
        rig.Tick(10);
        Assert.Equal(had, pawn.ZipP1);
        // A real ledge at the other end of the map: the hold does not last and does not carry the pawn there.
        GERecord? far = null;
        GEIndex ges = ((PhysicsDriver)pawn.XLevel.PhysicsDriver!).GEs!;
        for (int i = 0; i < ges.Count; i++)
        {
            GERecord ge = ges.Stored(i);
            if (ge.Kind == GEKind.LG && ge.AttachedTo is null && (ge.Points[0] - here).Size() > 1500f && (ge.Points[1] - here).Size() > 1500f) { far = ge; break; }
        }
        Assert.NotNull(far);
        rig.Calls.ServerGetZipP(rig.Owner, far.Points[0], far.Points[1]);
        rig.Tick(10);
        Assert.True((pawn.ZipP1 - far.Points[0]).Size() < 1f);
        MovementNatives.SetPhysics(pawn, EPhysics.PHYS_Ledge);
        rig.Tick(120);
        Assert.NotEqual(EPhysics.PHYS_Ledge, pawn.Physics);
        Assert.True((pawn.Location - here).Size() < 150f, $"the pawn went {(pawn.Location - here).Size()} uu toward the ledge");
        Assert.True((pawn.Location - rig.OwnerPawn.Location).Size() < 5f, "the owner was not told");
    }

    /// <summary>Asking for a new lifetime over and over, with input stamped ahead of time, must not buy simulation time.</summary>
    [Fact]
    public void NewLifetimesGiveNoExtraTime()
    {
        using var rig = new Rig();
        long applied = rig.Server.MovesApplied, resets = rig.AuthorityMoves.HistoryResets;
        uint epoch = rig.OwnerMoves.CommandEpoch;
        const int Ticks = 600;
        rig.Tick(Ticks, () =>
        {
            float stamp = rig.Owner.Level.TimeSeconds;
            for (int i = 0; i < 7; i++)
            {
                rig.Session.Client.Driver.SkippedTicks++;
                stamp += Sim.DeltaTime;
                rig.OwnerMoves.MyServerMove(stamp, new FVector(30000f, 0f, 0f), rig.OwnerPawn.Location, 0, 0x10, 0, 0);
            }
            rig.OwnerMoves.SealPredictionTick();
            rig.OwnerMoves.RequestResynchronization();
        });
        Assert.NotEqual(epoch, rig.OwnerMoves.CommandEpoch);
        long steps = rig.Server.MovesApplied - applied;
        Assert.True(steps <= Ticks * 1.01 + 70, $"{steps} steps in {Ticks} ticks");
        Assert.True(rig.AuthorityMoves.HistoryResets - resets <= Ticks / SequencedMoveTransport.ResynchronizationTicks + SequencedMoveTransport.ResynchronizationBurst);
    }

    /// <summary>A spy who says he was hit runs no faster on the server; one the server saw hit does.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheSpeedFlagNeedsAHitTheServerKnowsOf(bool hit)
    {
        using var rig = new Rig();
        // A spy spawns crouched. A jump stands him up.
        rig.Session.Input.Commands.Add(new InputCommand("Jump"));
        rig.Session.Input.Up = 280f;
        rig.Tick(150);
        if (hit) rig.Authority.PlayAnimDmg(0, default);
        rig.Session.Input.Set("BT_Up", true);
        float fastest = 0f;
        rig.Tick(90, () =>
        {
            rig.Owner.fTimeWhenHit = rig.Owner.Level.TimeSeconds;
            fastest = Math.Max(fastest, rig.ServerPawn.GroundSpeed);
        });
        if (hit) Assert.True(fastest > MoveK.SpyWalkCap + 5f, $"ground speed {fastest}");
        else Assert.InRange(fastest, MoveK.SpyWalkCap - 5f, MoveK.SpyWalkCap + 0.1f);
    }

    /// <summary>
    /// A player whose connection stops in a jump: the server's pawn comes down to the floor, and the input of the gap is not played in a
    /// burst afterwards.
    /// </summary>
    [Fact]
    public void APawnWithoutInputFallsAndLandsAndItsLateInputIsDropped()
    {
        using var rig = new Rig(SimLinkProfile.Get("100"));
        rig.Session.Input.Commands.Add(new InputCommand("Jump"));
        rig.Session.Input.Up = 280f;
        for (int i = 0; i < 60 && rig.ServerPawn.Physics != EPhysics.PHYS_Falling; i++) rig.Tick();
        Assert.Equal(EPhysics.PHYS_Falling, rig.ServerPawn.Physics);
        float air = rig.ServerPawn.Location.Z;
        rig.Session.SimLink!.PauseLink("local-player-1", PlaySession.HostAddress, rig.Now + 2_000_000);
        rig.Session.Input.Set("BT_Up", true);
        rig.Tick(110);
        Assert.True(rig.AuthorityMoves.StepsWithoutInput > 0, rig.AuthorityMoves.DescribePending());
        Assert.True(rig.ServerPawn.Location.Z < air && Math.Abs(rig.ServerPawn.Location.Z - rig.OwnerPawn.Location.Z) < 3f && rig.ServerPawn.Velocity.Z > -30f, $"{rig.ServerPawn.Physics} at {rig.ServerPawn.Location} {rig.ServerPawn.Velocity}; {rig.AuthorityMoves.DescribePending()}");
        FVector stood = rig.ServerPawn.Location;
        float fastest = 0f;
        FVector last = stood;
        rig.Tick(90, () =>
        {
            fastest = Math.Max(fastest, (rig.ServerPawn.Location - last).Size2D());
            last = rig.ServerPawn.Location;
        });
        Assert.True(rig.AuthorityMoves.LateCommandsDropped > 0, rig.AuthorityMoves.DescribePending());
        // Eight steps in a tick would be 50 uu and more.
        Assert.True(fastest < 26f, $"the server's pawn went {fastest} uu in a tick after the gap");
        rig.Session.Input.Set("BT_Up", false);
        rig.Tick(120);
        Assert.Equal(0, rig.OwnerMoves.ResynchronizationRequests);
        Assert.True((rig.ServerPawn.Location - rig.OwnerPawn.Location).Size() < 2f,
            $"server {rig.ServerPawn.Location}, owner {rig.OwnerPawn.Location}");
        Assert.True(rig.OwnerMoves.NextSequence - rig.OwnerMoves.LastAcknowledged < 20, rig.OwnerMoves.DescribePending());
    }

    /// <summary>A gap inside the half second plays back as before: nothing is dropped.</summary>
    [Fact]
    public void AShortGapLosesNoInput()
    {
        using var rig = new Rig(SimLinkProfile.Get("100"));
        rig.Session.Input.Set("BT_Up", true);
        rig.Tick(20);
        rig.Session.SimLink!.PauseLink("local-player-1", PlaySession.HostAddress, rig.Now + 350_000);
        rig.Tick(120);
        Assert.Equal(0, rig.AuthorityMoves.StepsWithoutInput);
        Assert.Equal(0, rig.AuthorityMoves.LateCommandsDropped);
    }

    /// <summary>
    /// The packet with a jump's control call is lost. The commands behind it wait for the call, so it must not take a round
    /// trip to come again.
    /// </summary>
    [Fact]
    public void ALostControlCallCostsAPacketNotARoundTrip()
    {
        var link = new SimLinkProfile("150 clean", 150, 0, 0f);
        int plain = Delay(lose: false), lost = Delay(lose: true);
        Assert.True(lost - plain <= 3, $"the jump arrived after {plain} ticks, and after {lost} with its packet lost");

        int Delay(bool lose)
        {
            using var rig = new Rig(link);
            rig.Session.Input.Commands.Add(new InputCommand("Jump"));
            rig.Session.Input.Up = 280f;
            if (lose) rig.Session.SimLink!.SetLinkProfile("local-player-1", PlaySession.HostAddress, link with { LossPercent = 100f });
            rig.Tick();
            for (int i = 0; i < 5 && rig.OwnerPawn.Physics != EPhysics.PHYS_Falling; i++) rig.Tick();
            Assert.Equal(EPhysics.PHYS_Falling, rig.OwnerPawn.Physics);
            rig.Session.SimLink!.SetLinkProfile("local-player-1", PlaySession.HostAddress, link);
            int ticks = 0;
            while (rig.ServerPawn.Physics != EPhysics.PHYS_Falling && ticks < 120) { rig.Tick(); ticks++; }
            return ticks;
        }
    }
}
