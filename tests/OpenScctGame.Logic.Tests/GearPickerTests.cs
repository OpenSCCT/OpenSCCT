using System.Linq;
using OpenScct.Game.Equipment;
using OpenScct.Server.Online;
using OpenScctGame.Options;
using OpenScctGame.UI;
using Xunit;

namespace OpenScctGame.Logic.Tests;

public sealed class GearPickerTests
{
    [Fact]
    public void OnlySpiesInARemoteHackingMatchReadHowToUseIt()
    {
        string Rule(int team, bool on) => GearMenuModel.ForLobby(team, new OpenScct.Server.Online.LobbySetup
        {
            Alternate = OpenScct.Server.Online.AlternateRules.Default with { On = true, RemoteHacking = on },
        }, new LoadoutSettings())!.Rule;

        Assert.StartsWith(GearMenuModel.RemoteHackingRule, Rule(0, on: true));
        Assert.DoesNotContain("hacking", Rule(0, on: false));
        Assert.DoesNotContain("hacking", Rule(1, on: true));
    }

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

    [Fact]
    public void AGunTheHostSwitchedOffCannotBePickedAndTheSavedOneIsKept()
    {
        var saved = new LoadoutSettings { MercWeapon = MercPrimarySelection.Shotgun };
        AlternateRules rules = (AlternateRules.Default with { On = true }).WithMercWeapon(0, false).WithMercWeapon(2, false);
        var model = GearMenuModel.ForLobby(1, new LobbySetup { Alternate = rules }, saved)!;
        Assert.Equal(3, model.Weapons.Count); // What is off stays in the list.
        Assert.Equal([MercPrimarySelection.Uzi], model.Weapons.Where(model.IsAllowed));
        Assert.Equal(MercPrimarySelection.Uzi, model.ChosenWeapon);
        model.ChooseWeapon(MercPrimarySelection.Rifle);
        model.CycleWeapon(1);
        Assert.Equal(MercPrimarySelection.Uzi, model.ChosenWeapon);
        model.Choose(0, "SBase.SGadGasMask");
        model.SaveTo(saved);
        Assert.Equal(MercPrimarySelection.Shotgun, saved.MercWeapon);

        // Without Alternate Mode the switches do not count.
        model = GearMenuModel.ForLobby(1, new LobbySetup { Alternate = rules with { On = false } }, saved)!;
        Assert.Equal(MercPrimarySelection.Shotgun, model.ChosenWeapon);
        Assert.All(model.Weapons, w => Assert.True(model.IsAllowed(w)));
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
