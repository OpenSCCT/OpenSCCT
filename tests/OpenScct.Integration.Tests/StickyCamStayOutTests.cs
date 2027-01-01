using OpenScct.Core;
using OpenScct.Core.Uc;
using OpenScct.Game.Equipment;
using OpenScct.Game.GameFlow;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using OpenScctGame.Play.Session;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>The "keep your view" sticky cam option for a remote spy: his machine predicts the cam and the server makes it.</summary>
public sealed class StickyCamStayOutTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARemoteSpysChoiceHoldsOnBothMachines(bool stayOut)
    {
        var clock = new StepClock();
        using var session = new PlaySession(new PlaySettings
        {
            Map = "TestBox", Side = PlaySide.Spy, Rules = PlayRules.MapSettings,
            HostMode = PlayHostMode.Inline, MatchSeed = 3, SimLink = SimLinkProfile.B,
        }, clock) { StickyCamStayOut = stayOut };
        void Tick(int count = 1)
        {
            for (int i = 0; i < count; i++)
            {
                clock.NowMicroseconds += 1_000_000 / Sim.Hz;
                session.Step(clock.NowMicroseconds);
                session.Input.EndTick();
            }
        }

        for (int i = 0; i < 1800 && (session.LocalPawn?.MyWeapon is null ||
            session.ServerController?.SBPawn?.MyWeapon is null || session.LocalController!.IsInState("WaitingForPawn")); i++) Tick();
        Tick(120);
        SPlayerController pc = Assert.IsType<SPlayerController>(session.LocalController);
        SPlayerController server = Assert.IsType<SPlayerController>(session.ServerController);
        var cam = new ClassRef("SBase.SGadStickyCam");
        if (PawnInventory.FindGadgetType(server.SBPawn!, cam) is null)
        {
            PawnInventory.DeleteAllInventory(server.SBPawn!);
            Loadouts.OpenGrant(server.SBPawn!, EGameMode.GM_Multi);
            Loadouts.ServerSpawnWeapon(pc.SBPawn!, Loadouts.SpyWeapon);
            Loadouts.ServerSpawnInventory(pc.SBPawn!, cam);
            Tick(120);
        }

        var gad = Assert.IsType<SGadStickyCam>(PawnInventory.FindGadgetType(pc.SBPawn!, cam));
        pc.SBPawn!.WeaponLoaded = server.SBPawn!.WeaponLoaded = 2;
        int charge = gad.Charge;
        for (int yaw = 0; yaw < 65536 && !gad.UseStickyCam(true); yaw += 2048)
        {
            pc.Rotation = pc.MyDesiredRotation = new FRotator(0, yaw, 0);
            pc.SBPawn.Rotation = pc.Rotation;
        }

        Assert.True(gad.UseStickyCam(true), "no wall in range");
        gad.Use(1f);
        Assert.NotNull(pc.PredictedStickyCam);
        Tick();

        // The predicted cam can be entered before the server's cam is here.
        Assert.Same(pc.PredictedStickyCam, pc.SBPawn.UsedObject);
        Assert.Equal(!stayOut, GadgetStates.InStickyCamView(pc));
        for (int i = 0; i < 120; i++)
        {
            Tick();
            Assert.False(stayOut && (GadgetStates.InStickyCamView(pc) || GadgetStates.InStickyCamView(server)),
                $"tick {i}: {pc.GetStateName()}, server {server.GetStateName()}");
        }

        Assert.Equal(!stayOut, GadgetStates.InStickyCamView(server));
        Assert.Equal(!stayOut, GadgetStates.InStickyCamView(pc));
        Assert.Null(pc.PredictedStickyCam);
        Assert.IsType<SStickyCam>(server.SBPawn.UsedObject);
        SStickyCam real = Assert.IsType<SStickyCam>(pc.SBPawn.UsedObject);
        Assert.False(real.bDeleteMe);
        Assert.Equal(charge - 1, gad.Charge);
        if (!stayOut) return;

        pc.eventPrevStickyCam();
        Tick(60);
        Assert.True(pc.IsInState(GadgetStates.s_UseObject_StickyCam), pc.GetStateName().ToString());
        Assert.True(server.IsInState(GadgetStates.s_UseObject_StickyCam), server.GetStateName().ToString());
        Assert.Same(real, pc.SBPawn.UsedObject);
    }
}
