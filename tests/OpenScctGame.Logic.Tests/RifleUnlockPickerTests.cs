using System.Linq;
using OpenScct.Game.Equipment;
using OpenScct.Server.Online;
using OpenScctGame.Options;
using OpenScctGame.UI;
using Xunit;

namespace OpenScctGame.Logic.Tests;

public sealed class RifleUnlockPickerTests
{
    [Fact]
    public void DisabledRiflesAreHiddenEvenForUnrestrictedPlayersAndSavedChoicesFallBack()
    {
        var saved = new LoadoutSettings { MercWeapon = "Svm.M4A1S" };
        var model = GearMenuModel.ForLobby(1, new LobbySetup { Rifles = false }, saved, 55, true)!;
        Assert.Equal(new[] { MercPrimarySelection.Rifle, MercPrimarySelection.Uzi, MercPrimarySelection.OriginalShotgun }, model.Weapons);
        Assert.Equal(MercPrimarySelection.Rifle, model.ChosenWeapon);
        model.ChooseWeapon("Svm.M4A1S");
        Assert.Equal(MercPrimarySelection.Rifle, model.ChosenWeapon);
        Assert.Empty(model.SidearmOptions);
        model.SaveTo(saved);
        Assert.Equal("Svm.M4A1S", saved.MercWeapon);
        model.ChooseWeapon(MercPrimarySelection.Uzi);
        model.SaveTo(saved);
        Assert.Equal(MercPrimarySelection.Uzi, saved.MercWeapon);
    }

    [Fact]
    public void ANewProfileHasTheOriginalRifleAndResetGoesBackToIt()
    {
        Assert.Equal(MercPrimarySelection.Rifle, new LoadoutSettings().MercWeapon);
        var model = GearMenuModel.ForLobby(1, new LobbySetup(), new(), 1)!;
        Assert.Equal(3, model.Weapons.Count);
        Assert.All(model.Weapons, w => Assert.True(model.IsAllowed(w)));
        model.ChooseWeapon(MercPrimarySelection.OriginalShotgun);
        model.Reset();
        Assert.Equal(MercPrimarySelection.Rifle, model.ChosenWeapon);
    }

    [Theory]
    [InlineData("Svm.M4A1S", "SBase.SWeaponDefense")]
    [InlineData("svm.compactsmg", "SBase.SWeaponDefense_Uzi")]
    [InlineData("Svm.PumpShotgun", "SBase.SWeaponDefense_Shotgun")]
    [InlineData("Svm.AK47", "Svm.AK47")]
    [InlineData("SBase.SWeaponDefense_Uzi", "SBase.SWeaponDefense_Uzi")]
    public void AnOlderFileReturnsToTheOriginalGunOnce(string saved, string expected)
    {
        var old = new GameSettings { FileVersion = 4, PlayerName = "Sam", SoundVolume = 0.25f };
        old.Loadout.MercWeapon = saved;
        old.Loadout.MercGadgets[0] = "SBase.SGadMine";
        GameSettings read = GameSettings.FromJson(old.ToJson());
        Assert.Equal(expected, read.Loadout.MercWeapon);
        Assert.Equal(("Sam", 0.25f, "SBase.SGadMine"), (read.PlayerName, read.SoundVolume, read.Loadout.MercGadgets[0]));

        // A choice made after the upgrade stays.
        read.Loadout.MercWeapon = "Svm.M4A1S";
        Assert.Equal("Svm.M4A1S", GameSettings.FromJson(read.ToJson()).Loadout.MercWeapon);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(4, 1)]
    [InlineData(5, 2)]
    [InlineData(19, 2)]
    [InlineData(20, 3)]
    [InlineData(29, 3)]
    [InlineData(30, 4)]
    public void RiflesShowInUnlockOrderAndOnlyUnlockedOnesCanBePickedOrCycled(int level, int count)
    {
        var saved = new LoadoutSettings { MercWeapon = "Svm.M4A1S" };
        var model = GearMenuModel.ForLobby(1, new LobbySetup { Rifles = true }, saved, level)!;
        var rifles = model.Weapons.Except([MercPrimarySelection.Smg, MercPrimarySelection.Shotgun]).ToArray();
        Assert.Equal(new[] { "Svm.Galil", "Svm.BoltRifle", "Svm.DesignatedMarksman", "Svm.Famas", "Svm.AK47", "Svm.M4A1S" }, rifles);
        Assert.Equal(count + 2, rifles.Count(model.IsAllowed));
        Assert.Equal(level == 30 ? "Svm.M4A1S" : MercPrimarySelection.Smg, model.ChosenWeapon);
        foreach (string rifle in rifles)
        {
            string before = model.ChosenWeapon;
            model.ChooseWeapon(rifle);
            Assert.Equal(model.IsAllowed(rifle) ? rifle : before, model.ChosenWeapon);
        }
        for (int i = 0; i < 12; i++)
        {
            model.CycleWeapon(1);
            Assert.True(model.IsAllowed(model.ChosenWeapon));
        }
    }

    [Theory]
    [InlineData(1, false, false)]
    [InlineData(4, false, false)]
    [InlineData(5, true, false)]
    [InlineData(9, true, false)]
    [InlineData(10, true, true)]
    public void LockedGadgetsStayVisibleShowTheirLevelAndCannotBeEquipped(int level, bool hack, bool clone)
    {
        var saved = new LoadoutSettings();
        saved.SpyGadgets[0] = "Svm.MineHackGadget";
        saved.SpyGadgets[1] = "Svm.CloneGadget";
        var model = GearMenuModel.ForLobby(0, new LobbySetup(), saved, level)!;
        Assert.Contains("Svm.MineHackGadget", model.Options);
        Assert.Contains("Svm.CloneGadget", model.Options);
        Assert.Equal(hack, model.IsAllowed("Svm.MineHackGadget"));
        Assert.Equal(clone, model.IsAllowed("Svm.CloneGadget"));
        Assert.Equal(5, model.RequiredLevel("Svm.MineHackGadget"));
        Assert.Equal(10, model.RequiredLevel("Svm.CloneGadget"));
        if (!clone)
        {
            Assert.Equal("Requires level 10.", model.Restriction("Svm.CloneGadget"));
            Assert.DoesNotContain("Svm.CloneGadget", model.Gadgets);
            string before = model.Gadgets[0];
            model.Choose(0, "Svm.CloneGadget");
            Assert.Equal(before, model.Gadgets[0]);
        }
    }

    [Fact]
    public void PracticeUnlocksGearButStillRequiresTheRifleHostOption()
    {
        var setup = new LobbySetup { Practice = true, Rifles = false };
        Assert.DoesNotContain(GearMenuModel.ForLobby(1, setup, new(), 1)!.Weapons, MercPrimarySelection.RequiresRifleOption);
        var merc = GearMenuModel.ForLobby(1, setup with { Rifles = true }, new(), 1)!;
        Assert.All(merc.Weapons, w => Assert.True(merc.IsAllowed(w)));
        var spy = GearMenuModel.ForLobby(0, setup, new(), 1)!;
        Assert.True(spy.IsAllowed("Svm.CloneGadget"));
    }

    [Theory]
    [InlineData("SBase.SWeaponDefense", WeaponAttachments.M4, MercPrimarySelection.Rifle)]
    [InlineData("Svm.AK47", "Svm.AK47", MercPrimarySelection.Rifle)]
    [InlineData("sbase.sweapondefense_uzi", MercPrimarySelection.Smg, MercPrimarySelection.Uzi)]
    [InlineData("SBase.SWeaponDefense_Shotgun", MercPrimarySelection.Shotgun, MercPrimarySelection.OriginalShotgun)]
    public void PreferencesFollowTheirCounterpartAcrossRooms(string previous, string unrestricted, string stock)
    {
        var profile = new LoadoutSettings { MercWeapon = previous };
        var stockRoom = GearMenuModel.ForLobby(1, new LobbySetup { Rifles = false }, profile, 1)!;
        Assert.Equal(stock, stockRoom.ChosenWeapon);
        stockRoom.SaveTo(profile);
        var openRoom = GearMenuModel.ForLobby(1, new LobbySetup { Rifles = true }, profile, 30)!;
        Assert.Equal(unrestricted, openRoom.ChosenWeapon);
        Assert.DoesNotContain(openRoom.Weapons, MercPrimarySelection.IsLegacy);
    }
}
