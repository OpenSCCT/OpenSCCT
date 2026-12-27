using OpenScct.Game.Equipment;
using OpenScct.Server.Online;
using OpenScctGame.Options;
using OpenScctGame.UI;
using Xunit;

namespace OpenScctGame.Logic.Tests;

public sealed class GearPickerTests
{
    [Fact]
    public void AMercPicksFromTheThreeOriginalGunsAtEveryLevel()
    {
        Assert.Equal(MercPrimarySelection.Rifle, new LoadoutSettings().MercWeapon);
        string[] guns = [MercPrimarySelection.Rifle, MercPrimarySelection.Uzi, MercPrimarySelection.Shotgun];
        var saved = new LoadoutSettings();
        var model = GearMenuModel.ForLobby(1, new LobbySetup(), saved, 1)!;
        Assert.Equal(guns, model.Weapons);
        Assert.All(model.Weapons, w => Assert.True(model.IsAllowed(w)));
        foreach (string next in new[] { guns[1], guns[2], guns[0] })
        {
            model.CycleWeapon(1);
            Assert.Equal(next, model.ChosenWeapon);
        }
        model.ChooseWeapon("Svm.M4A1S");
        Assert.Equal(guns[0], model.ChosenWeapon);
        model.ChooseWeapon(guns[2]);
        model.SaveTo(saved);
        Assert.Equal(guns[2], saved.MercWeapon);
        model.Reset();
        Assert.Equal(guns[0], model.ChosenWeapon);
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
    public void PracticeUnlocksGear() =>
        Assert.True(GearMenuModel.ForLobby(0, new LobbySetup { Practice = true }, new(), 1)!.IsAllowed("Svm.CloneGadget"));
}
