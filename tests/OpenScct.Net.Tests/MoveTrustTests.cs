using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Net.Moves;
using Xunit;

namespace OpenScct.Net.Tests;

public sealed class MoveTrustTests
{
    private const byte WalkingWithSpeed = ((int)EPhysics.PHYS_Walking << 4) | 4;

    private static ServerMoves Server(TestMovePawn pawn) =>
        new(pawn, new TestMoveController(), new MoveRig().ToClient) { FixedTickSimulation = true };

    /// <summary>A merc's charge pace ends with the charge's second, and comes back after the pause between two charges.</summary>
    [Fact]
    public void AChargeDoesNotLastLongerThanACharge()
    {
        var pawn = new TestMovePawn { IsMerc = true, RunningSpeed = 385f };
        ServerMoves server = Server(pawn);
        float stamp = 0f;
        int Fast(int ticks)
        {
            int fast = 0;
            for (int i = 0; i < ticks; i++)
            {
                stamp += Sim.DeltaTime;
                server.CommandDeltaTime = Sim.DeltaTime;
                server.ProcessServerMove(EServerMoveKind.Full, stamp, new FVector(6000f, 0f, 0f) * MoveK.AccelWireScale, pawn.Location, 0,
                    WalkingWithSpeed, -1, 0, false);
                server.CommandDeltaTime = null;
                if (pawn.GroundSpeed > MoveK.MercCap + 1f) fast++;
            }
            return fast;
        }
        Assert.Equal(60, Fast(60));
        Assert.InRange(Fast(300), 30, 220);
        for (int i = 0; i < 180; i++) { server.CommandDeltaTime = Sim.DeltaTime; server.CommandDeltaTime = null; }
        Assert.Equal(60, Fast(60));
    }

    [Fact]
    public void AZipLinesPaceIsBounded()
    {
        var pawn = new TestMovePawn { Physics = EPhysics.PHYS_Linear, RunningSpeed = 385f };
        Server(pawn).ProcessServerMove(EServerMoveKind.Full, 1f, new FVector(6000f, 0f, 0f) * MoveK.AccelWireScale, default, 0,
            (int)EPhysics.PHYS_Linear << 4, -1, 0, false);
        Assert.True(pawn.GroundSpeed <= 385f * 360f / 191f + 0.1f, $"{pawn.GroundSpeed}");
    }

    /// <summary>The clock follows the soonest arrival of the last few batches at once and nearly all of them slowly.</summary>
    [Fact]
    public void ArrivalsIgnoreOneLateBatchInTwenty()
    {
        var arrivals = new InputArrivals();
        for (int i = 0; i < 100; i++) arrivals.Add(i % 25 == 0 ? 40 : 5 + i % 2);
        Assert.Equal(6, arrivals.NearlyAll);
        for (int i = 0; i < InputArrivals.Recent; i++) arrivals.Add(12 + i % 3);
        Assert.Equal(12, arrivals.SoonestRecent);
    }
}
