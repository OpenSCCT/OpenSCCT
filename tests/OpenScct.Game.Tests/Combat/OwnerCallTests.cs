using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.SBase;
using Xunit;

namespace OpenScct.Game.Tests.Combat;

/// <summary>
/// A modified client gains nothing from the damage, blast, drop, elbow and grab calls it sends, and the calls an honest
/// one sends keep their effect (spec/combat/damage-pipeline.md, "Owner calls"). Everything goes through ReceiveCombatCall.
/// </summary>
public sealed class OwnerCallTests
{
    private sealed class Pair
    {
        public Pair(FVector spyAt, FVector mercAt)
        {
            Scene = new CombatScene(ENetMode.NM_ListenServer);
            Scene.Level.SetService<ICombatNet>(Net);
            (SpyPc, Spy) = Scene.Player(true, spyAt);
            (MercPc, Merc) = Scene.Player(false, mercAt, 32768);
            SpyPc.Player = new SimNetConnection();
            MercPc.Player = new SimNetConnection();
            Scene.Run(5f);
            Spy.Location = spyAt;
            Merc.Location = mercAt;
        }

        public CombatScene Scene { get; }
        public RecordingCombatNet Net { get; } = new();
        public SPlayerController SpyPc { get; }
        public SBasePawn Spy { get; }
        public SPlayerController MercPc { get; }
        public SBasePawn Merc { get; }
    }

    private static Pair Apart() => new(new FVector(0f, 0f, 100f), new FVector(4000f, 0f, 100f));

    private static void Send(SPlayerController from, string function, CombatCall call) =>
        from.ReceiveCombatCall(call with { Function = new Name(function) }, true);

    [Theory]
    [InlineData("PawnTakeDamage")]
    [InlineData("DamagePawn_C2S")]
    public void NegativeSelfDamageDoesNotHeal(string function)
    {
        Pair p = Apart();
        p.Spy.Health = 40;
        Send(p.SpyPc, function, new CombatCall { Target = function == "DamagePawn_C2S" ? p.Spy : null, Int1 = -100000, DamageType = SDamageType.SFell });
        Assert.Equal(40, p.Spy.Health);
    }

    [Fact]
    public void ReportedFallDamageIsStillTaken()
    {
        Pair p = Apart();
        int health = p.Merc.Health;
        Send(p.MercPc, "DamagePawn_C2S", new CombatCall { Target = p.Merc, Actor1 = p.Merc, Int1 = 23, DamageType = SDamageType.SFell });
        Assert.Equal(health - 23, p.Merc.Health);
    }

    [Theory]
    [InlineData(SDamageType.SFell)]
    [InlineData(SDamageType.SDTBase)]
    [InlineData(SDamageType.SDTStickyBlast)]
    [InlineData(SDamageType.DamTypeGrabBreak)]
    public void ASelfReportedDeathGivesNobodyAcrossTheMapAKill(SDamageType type)
    {
        Pair p = Apart();
        Send(p.MercPc, "PawnTakeDamage", new CombatCall { Actor1 = p.Spy, Int1 = 1000, DamageType = type });
        Assert.True(p.Merc.Health <= 0);
        // The feedback names the pawn the damage was put down to.
        Assert.DoesNotContain(p.Net.ToClients, c => ReferenceEquals(c.Call.Actor1, p.Spy));
    }

    [Theory]
    [InlineData(SDamageType.SDamage_Explosion)]
    [InlineData(SDamageType.SDTFlash)]
    [InlineData(SDamageType.SDTSnipeShot)]
    [InlineData(SDamageType.SDamage_Charged)]
    public void DamageOnlyTheServerDealsIsNotTakenFromAnOwner(SDamageType type)
    {
        Pair p = Apart();
        int health = p.Merc.Health;
        Send(p.MercPc, "PawnTakeDamage", new CombatCall { Int1 = 10, DamageType = type });
        Assert.Equal(health, p.Merc.Health);
        Assert.Empty(p.Net.ToClients);
    }

    [Fact]
    public void ABlastFlightNeedsABlastAndIsNoFasterThanOne()
    {
        Pair p = Apart();
        var up = new CombatCall { Vector1 = new FVector(0f, 0f, 50000f * 5f) };
        Send(p.SpyPc, "ServerSetVelocityAndOrientationForBlast", up);
        Assert.Equal(0f, p.Spy.Velocity.Z);

        p.SpyPc.ClientDamage(new FVector(0f, 0f, 100f), SDamageType.SDamage_Explosion, p.Spy.Location, p.Merc);
        p.Scene.Run(0.5f);
        Send(p.SpyPc, "ServerSetVelocityAndOrientationForBlast", up);
        Assert.InRange(p.Spy.Velocity.Z, 700f, p.SpyPc.BlastSpeedMax + 1f);

        p.Spy.Velocity = default;
        Send(p.SpyPc, "ServerSetVelocityAndOrientationForBlast", up);
        Assert.Equal(0f, p.Spy.Velocity.Z);
    }

    [Fact]
    public void EachOfTwoQuickBlastsGetsItsFlight()
    {
        Pair p = Apart();
        var up = new CombatCall { Vector1 = new FVector(0f, 0f, 800f * 5f) };
        for (int i = 0; i < 2; i++)
        {
            p.SpyPc.ClientDamage(new FVector(0f, 0f, 100f), SDamageType.SDamage_Explosion, p.Spy.Location, p.Merc);
            p.Scene.Run(0.1f);
        }

        for (int i = 0; i < 3; i++)
        {
            p.Spy.Velocity = default;
            Send(p.SpyPc, "ServerSetVelocityAndOrientationForBlast", up);
            Assert.Equal(i < 2, p.Spy.Velocity.Z > 0f);
        }
    }

    [Fact]
    public void TheDyingPushIsForADeadBodyOnceAndCapped()
    {
        Pair p = Apart();
        var push = new CombatCall { Vector1 = new FVector(200000f, 0f, 0f) };
        Send(p.SpyPc, "ServerSetVelocityForDyingPawn", push);
        Assert.Equal(0f, p.Spy.Velocity.X);
        p.Spy.Health = 0;
        Send(p.SpyPc, "ServerSetVelocityForDyingPawn", push);
        Assert.Equal(K.DyingPushBack, p.Spy.Velocity.X, 1);
        p.Spy.Velocity = default;
        Send(p.SpyPc, "ServerSetVelocityForDyingPawn", push);
        Assert.Equal(0f, p.Spy.Velocity.X);
    }

    [Fact]
    public void AFallHitNeedsALimpBodyOverItsVictimAndCountsOnce()
    {
        var far = new Pair(new FVector(0f, 0f, 100f), new FVector(3000f, 0f, 100f));
        var hitMerc = new CombatCall { Actor1 = far.Merc };
        int health = far.Merc.Health;
        Send(far.SpyPc, "TellServerToFallAttack", hitMerc);
        far.Spy.Health = 0;
        Send(far.SpyPc, "TellServerToFallAttack", hitMerc);
        Assert.Equal(health, far.Merc.Health);

        // Standing on the merc's head, alive and not falling limp.
        float above = far.Merc.CollisionHeight + far.Spy.CollisionHeight;
        far.Spy.Health = 100;
        far.Spy.Location = far.Merc.Location + new FVector(0f, 0f, above);
        Send(far.SpyPc, "TellServerToFallAttack", hitMerc);
        Assert.Equal(health, far.Merc.Health);

        // The honest case: a corpse comes down on him, a little off because of the lag.
        far.Spy.Health = 0;
        far.Spy.Location = far.Merc.Location + new FVector(80f, 0f, above - 20f);
        Send(far.SpyPc, "TellServerToFallAttack", hitMerc);
        Assert.True(far.Merc.Health < health);

        far.Merc.Health = 100;
        far.MercPc.GotoState(new Name("s_PlayerWalkingSt2H"));
        Send(far.SpyPc, "TellServerToFallAttack", hitMerc);
        Assert.Equal(100, far.Merc.Health);
    }

    [Fact]
    public void ADropNeedsAZipLineRideIntoTheVictim()
    {
        var p = new Pair(new FVector(0f, 0f, 100f), new FVector(60f, 0f, 100f));
        int health = p.Merc.Health;
        var drop = new CombatCall { Actor1 = p.Merc };
        Send(p.SpyPc, "TellServerForDropAttack", drop);
        Assert.Equal(health, p.Merc.Health);

        p.Spy.ZipP1 = new FVector(-500f, 0f, 300f);
        p.Spy.ZipP2 = new FVector(500f, 0f, 200f);
        p.SpyPc.GotoState(new Name("s_DropAttack_Landing"));
        Send(p.SpyPc, "TellServerForDropAttack", drop);
        int once = p.Merc.Health;
        Assert.True(once < health);
        Send(p.SpyPc, "TellServerForDropAttack", drop);
        Assert.Equal(once, p.Merc.Health);
    }

    [Fact]
    public void AHarmfulReleaseNeedsAMercWhoIsHeld()
    {
        var p = new Pair(new FVector(0f, 0f, 100f), new FVector(70f, 0f, 100f));
        int health = p.Merc.Health;
        p.Spy.m_AttackTarget = p.Merc;
        p.Merc.m_AttackedBy = p.Spy;
        foreach (GrabReleaseMethode_ way in new[] { GrabReleaseMethode_.Normal, GrabReleaseMethode_.Strangled, GrabReleaseMethode_.KO, GrabReleaseMethode_.BothDie, GrabReleaseMethode_.Timed })
        {
            Send(p.SpyPc, "AskServerToUnGrabPawn", new CombatCall { Int1 = (int)way });
            Send(p.SpyPc, "AskServerToUnGrabPawnAndFreeGuy", new CombatCall { Int1 = (int)way });
        }

        Assert.Equal(health, p.Merc.Health);
        p.MercPc.GotoState(new Name("s_GrabbedByPlayer"));
        Send(p.SpyPc, "AskServerToUnGrabPawn", new CombatCall { Int1 = (int)GrabReleaseMethode_.KO });
        Assert.Equal(health - 51, p.Merc.Health);
        Send(p.SpyPc, "AskServerToUnGrabPawn", new CombatCall { Int1 = (int)GrabReleaseMethode_.KO });
        Assert.Equal(health - 51, p.Merc.Health);
    }

    [Fact]
    public void AMercCannotFreeHimselfOrPickTheCounterGrabNumber()
    {
        var p = new Pair(new FVector(0f, 0f, 100f), new FVector(70f, 0f, 100f));
        p.Spy.m_AttackTarget = p.Merc;
        p.Merc.m_AttackedBy = p.Spy;
        p.MercPc.GotoState(new Name("s_GrabbedByPlayer"));
        Name held = p.MercPc.GetStateName();
        Send(p.MercPc, "AskServerToUnGrabPawn", new CombatCall { Int1 = (int)GrabReleaseMethode_.GrabbedAvoid });
        Send(p.MercPc, "GrabSendServerCounterValue", new CombatCall { Target = p.Merc, Int1 = 99, Int2 = (int)PawnType.SPAWNDEFENSE });
        Assert.Equal(held, p.MercPc.GetStateName());
        Assert.Same(p.Merc, p.Spy.m_AttackTarget);
        Assert.Empty(p.Net.ToClients);
    }

    [Theory]
    [InlineData("s_PlayerWalkingSt0H", "s_ElbowShooting")]
    [InlineData("s_LyingOnGround", "s_LyingOnGround")]
    public void AKnockedDownPlayerCannotElbow(string from, string after)
    {
        var p = new Pair(new FVector(0f, 0f, 100f), new FVector(70f, 0f, 100f));
        p.MercPc.GotoState(new Name("s_PlayerWalkingSt2H"));
        p.SpyPc.GotoState(new Name(from));
        Assert.Equal(new Name(from), p.SpyPc.GetStateName());
        p.Scene.Run(1.5f);
        Send(p.SpyPc, "AskServerToElbowAttack", new CombatCall { Actor1 = p.Merc });
        Assert.Equal(new Name(after), p.SpyPc.GetStateName());
    }

    [Theory]
    [InlineData(70f, true)]
    [InlineData(700f, false)]
    public void AChargeHitIsJudgedWhereTheVictimWas(float from, bool hits)
    {
        var p = new Pair(new FVector(from, 0f, 100f), new FVector(0f, 0f, 100f));
        p.Scene.Run(0.3f);
        // The spy has run on by the time the hit arrives.
        p.Spy.Location = new FVector(800f, 0f, 100f);
        p.MercPc.GotoState(new Name("s_PlayerCharging"));
        int health = p.Spy.Health;

        Send(p.MercPc, "DamagePawn_C2S", new CombatCall
        {
            Target = p.Spy, Actor1 = p.Merc, Int1 = (int)p.MercPc.iChargeDamage, Int3 = 100, DamageType = SDamageType.SDamage_Charged,
        });

        Assert.Equal(hits, p.Spy.Health < health);
    }

    [Theory]
    [InlineData("s_PlayerWalkingSt0H", true)]
    [InlineData("s_LyingOnGround", false)]
    public void AKnockedDownSpyCannotGrab(string from, bool grabs)
    {
        var p = new Pair(new FVector(0f, 0f, 100f), new FVector(70f, 0f, 100f));
        p.Merc.Rotation = default;
        p.Merc.iLastWakeTime = -100;
        p.MercPc.TimeShockForGrab = -100;
        p.MercPc.GotoState(new Name("s_PlayerWalkingSt2H"));
        p.SpyPc.GotoState(new Name(from));
        p.Scene.Run(1.5f);
        Send(p.SpyPc, "AskServerToGrabPawn", new CombatCall { Actor1 = p.Merc });
        Assert.Equal(grabs, p.Spy.m_AttackTarget is not null);
    }

    [Fact]
    public void ASpyOnALedgeHearsThatHisPullWasRefused()
    {
        Pair p = Apart();
        p.MercPc.GotoState(new Name("s_LyingOnGround"));
        Send(p.SpyPc, "AskServerToGrabPawnFromLedge", new CombatCall { Actor1 = p.Merc });
        Assert.Contains(p.Net.ToClients, c => ReferenceEquals(c.To, p.SpyPc) && c.Call.Function == new Name("ServerSendAnEvent") &&
            c.Call.Int1 == (int)SentEventType_.SE_GrabFromLedgePb);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(1e30f)]
    public void ACallWithAnImpossibleNumberIsDropped(float bad)
    {
        Pair p = Apart();
        int health = p.Merc.Health;
        Send(p.MercPc, "PawnTakeDamage", new CombatCall { Int1 = 10, DamageType = SDamageType.SFell, Vector2 = new FVector(0f, bad, 0f) });
        Assert.Equal(health, p.Merc.Health);
    }
}
