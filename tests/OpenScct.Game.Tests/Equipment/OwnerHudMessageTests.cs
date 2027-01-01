using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Game.Tests.Combat;
using Xunit;

namespace OpenScct.Game.Tests.Equipment;

/// <summary>The equipment's own HUD lines: torch, laser, reload, camo suit and goggles.</summary>
public sealed class OwnerHudMessageTests
{
    private static (CombatScene Scene, SPlayerController PC, SBasePawn Pawn, SHud Hud) Player(bool spy)
    {
        CombatScene scene = GadgetKit.Scene();
        (SPlayerController pc, SBasePawn pawn) = GadgetKit.Local(scene, spy, new FVector(0f, 0f, 100f));
        SHud hud = scene.Level.SpawnActor(new SHud(), default, default)!;
        hud.PlayerOwner = pc;
        pc.myHUD = hud;
        return (scene, pc, pawn, hud);
    }

    [Fact]
    public void TorchAndLaserSayWhatTheirSwitchDid()
    {
        (CombatScene scene, _, SBasePawn pawn, SHud hud) = Player(spy: false);
        // The original texts come from the player's own install, which CI does not have.
        SGadTorche torch = scene.Give(new SGadTorche { TextTorcheOn = "torch on", TextTorcheOff = "torch off" }, pawn);
        SGadTorcheLaser laser = scene.Give(new SGadTorcheLaser { TextLaserOn = "laser on", TextLaserOff = "laser off" }, pawn);

        torch.Use(0f);
        Assert.Equal("torch on", Assert.Single(hud.AuxiliaryMessageStack).Message);
        torch.Use(0f);
        Assert.Equal("torch off", Assert.Single(hud.AuxiliaryMessageStack).Message);
        laser.Use(0f);
        Assert.Equal("laser on", Assert.Single(hud.AuxiliaryMessageStack).Message);
        laser.Unload();
        Assert.Equal("laser off", Assert.Single(hud.AuxiliaryMessageStack).Message);
    }

    [Fact]
    public void EveryReloadShowsItsLineAtTheAimPoint()
    {
        (CombatScene scene, _, SBasePawn pawn, SHud hud) = Player(spy: false);
        SWeaponDefense rifle = scene.Give(new SWeaponDefense { TextReloading = "reloading" }, pawn);
        rifle.GiveTo(pawn);

        rifle.LocalMessage(rifle.TextReloading, 3f, 2);
        Assert.Equal("reloading", hud.ReticuleMessage.Message);
        scene.Run(10f);
        rifle.LocalMessage(rifle.TextReloading, 3f, 2);
        Assert.True(hud.ReticuleMessage.StartedTime + hud.ReticuleMessage.StayInStackTime > scene.Level.TimeSeconds);
    }

    [Fact]
    public void ARefusedCamoSuitSaysSoOncePerPress()
    {
        (CombatScene scene, SPlayerController pc, SBasePawn pawn, SHud hud) = Player(spy: true);
        ((SPawnAttaque)pawn).EnergyLevel = 0f;
        pc.bCloak = 1;
        pc.EquipmentPlayerTick(0f);
        Assert.Equal("Camo. Suit unavailable", Assert.Single(hud.AuxiliaryMessageStack).Message);

        hud.AuxiliaryMessageStack.Clear();
        scene.Run(1f);
        pc.EquipmentPlayerTick(0f);
        Assert.Empty(hud.AuxiliaryMessageStack);
    }

    [Fact]
    public void GogglesRefusedByADisturbedHudShowTheMalfunctionLine()
    {
        (CombatScene scene, SPlayerController pc, _, SHud hud) = Player(spy: true);
        SGoggle goggle = scene.Level.SpawnActor(new SGoggle(), default, default)!;
        goggle.SetOwner(pc);
        goggle.SPC = pc;
        pc.Goggle = goggle;
        hud.TextMalfunction = "malfunction";
        hud.bPerturbation = true;
        pc.eventSwitchHeadset(1);
        Assert.Equal("malfunction", Assert.Single(hud.MessageStack).Message);
    }
}
