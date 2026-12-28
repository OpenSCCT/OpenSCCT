using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using Xunit;
using K = OpenScct.Game.Combat.K;

namespace OpenScct.Game.Tests.Combat;

/// <summary>Alternate Mode's knock-out time, grabs that never kill, a Shocker that does not fire and a cloak that stays off (docs/MENUS.md).</summary>
public sealed class HostCombatRulesTests
{
    private static (CombatScene Scene, SPlayerController SpyPc, SBasePawn Spy, SPlayerController MercPc, SBasePawn Merc) Pair(USPersistentData pd)
    {
        var scene = new CombatScene();
        (SPlayerController spyPc, SBasePawn spy) = scene.Player(true, new FVector(0f, 0f, 100f));
        (SPlayerController mercPc, SBasePawn merc) = scene.Player(false, new FVector(70f, 0f, 100f));
        var team = scene.Level.Spawn<STeamAttaquant>()!;
        team.TakeRules(pd);
        var gri = scene.Level.Spawn<GameReplicationInfo>()!;
        gri.Teams[0] = team;
        spyPc.GameReplicationInfo = mercPc.GameReplicationInfo = gri;
        scene.Run(5f);
        return (scene, spyPc, spy, mercPc, merc);
    }

    [Theory]
    [InlineData(GrabReleaseMethode_.Normal, 100)]
    [InlineData(GrabReleaseMethode_.KO, 100)]
    [InlineData(GrabReleaseMethode_.KO, 20)]
    [InlineData(GrabReleaseMethode_.Strangled, 20)]
    public void A_grab_that_may_not_kill_knocks_out(GrabReleaseMethode_ way, int health)
    {
        USPersistentData pd = USPersistentData.CreateInitialized();
        pd.NonLethalGrabs = true;
        (_, SPlayerController spyPc, SBasePawn spy, SPlayerController mercPc, SBasePawn merc) = Pair(pd);
        merc.Health = health;
        spy.m_AttackTarget = merc;
        merc.m_AttackedBy = spy;
        spyPc.AskServerToUnGrabPawn(way);
        Assert.True(merc.Health > 0);
        Assert.Equal(new Name("s_GrabbedByPlayer_Released_KO"), mercPc.GetStateName());
        Assert.Equal(new Name("s_ReleaseGrabbedPlayer_KO"), spyPc.GetStateName());
    }

    [Theory]
    [InlineData(7f, 7, 7f)]
    [InlineData(7f, 15, 15f)]
    [InlineData(7f, 2, 2f)]
    [InlineData(K.CounterGrabLyingTime, 15, K.CounterGrabLyingTime)] // a short fall keeps its time
    public void The_host_sets_how_long_a_knock_out_lasts(float asked, byte seconds, float expected)
    {
        USPersistentData pd = USPersistentData.CreateInitialized();
        pd.KnockoutSeconds = seconds;
        (_, _, _, SPlayerController mercPc, _) = Pair(pd);
        mercPc.fLyingOnGroundDuration = asked;
        mercPc.GotoState("s_LyingOnGround");
        Assert.Equal(expected, mercPc.fLyingOnGroundDuration);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_server_refuses_the_Shocker_when_its_shot_is_off(bool off)
    {
        USPersistentData pd = USPersistentData.CreateInitialized();
        pd.ShockerDisabled = off;
        (CombatScene scene, SPlayerController spyPc, SBasePawn spy, _, _) = Pair(pd);
        var hits = new CountingHitZones();
        scene.Level.SetService<IHitZones>(hits);
        SStickyShocker gun = scene.Give(new SStickyShocker(), spy);
        gun.Controller = spyPc;
        gun.GiveTo(spy);
        spy.WeaponLoaded = 2;
        // What a changed client would send past its own trigger.
        gun.ServerFireWeaponWithLocation(spy.Location, 0, 0, 0);
        Assert.Equal(off, hits.Shots == 0);
        Assert.Same(gun, spy.MyWeapon);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_cloak_comes_on_only_while_the_host_allows_it(bool off)
    {
        USPersistentData pd = USPersistentData.CreateInitialized();
        pd.CloakDisabled = off;
        (_, _, SBasePawn spy, _, _) = Pair(pd);
        SpyCloak.SetActive((SPawnAttaque)spy, true);
        Assert.Equal(off ? 0 : 255, spy.DesiredGlassEffect);
        // What a changed client would send past its own test.
        PawnVision.SetDesiredGlassValue(spy, 255);
        Assert.Equal(off ? 0 : 255, spy.DesiredGlassEffect);
    }

    [Fact]
    public void A_suit_that_is_on_goes_off_with_the_rule()
    {
        (CombatScene scene, SPlayerController spyPc, SBasePawn spy, _, _) = Pair(USPersistentData.CreateInitialized());
        SpyCloak.SetActive((SPawnAttaque)spy, true);
        scene.Run(3f);
        Assert.Equal(255, spy.DesiredGlassEffect);
        spyPc.HostRules!.CloakDisabled = true;
        scene.Run(3f);
        Assert.Equal((0, 0), ((int)spy.DesiredGlassEffect, (int)spy.GlassEffect));
    }

    private sealed class CountingHitZones : IHitZones
    {
        public int Shots { get; private set; }

        public BoneTraceResult TraceBone(Actor Source, FVector TraceEnd, FVector TraceStart, bool bTraceActors)
        {
            Shots++;
            return default;
        }
    }
}
