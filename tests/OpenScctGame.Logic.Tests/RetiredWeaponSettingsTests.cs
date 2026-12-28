using System.Linq;
using System.Text.Json.Nodes;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Server.Online;
using OpenScctGame.Controls;
using OpenScctGame.Options;
using OpenScctGame.UI;
using Xunit;

namespace OpenScctGame.Logic.Tests;

/// <summary>Settings saved by a release that had added guns and carried pistols.</summary>
public sealed class RetiredWeaponSettingsTests
{
    [Theory]
    [InlineData("Svm.M4A1S")]
    [InlineData("svm.compactsmg")]
    [InlineData("Svm.PumpShotgun")]
    [InlineData("Svm.DesignatedMarksman")]
    public void ASavedAddedGunIsReadAsTheOriginalRifleAndNothingElseChanges(string gun)
    {
        GameSettings s = GameSettings.FromJson($$"""{ "version": 4, "player_name": "Sam", "loadout": { "merc_weapon": "{{gun}}", "weapon_attachments": { "Svm.M4A1S": 6 } } }""");
        Assert.Equal((MercPrimarySelection.Rifle, "Sam"), (s.Loadout.MercWeapon, s.PlayerName));
        var model = GearMenuModel.ForLobby(1, new LobbySetup(), s.Loadout, 55, true)!;
        Assert.Equal(MercPrimarySelection.Rifle, model.ChosenWeapon);
        s.Loadout.MercWeapon = MercPrimarySelection.Uzi;
        Assert.Equal(MercPrimarySelection.Uzi, GameSettings.FromJson(s.ToJson()).Loadout.MercWeapon);
    }

    [Fact]
    public void ASavedPistolIsIgnoredAndWrittenBackUnchanged()
    {
        GameSettings s = GameSettings.FromJson("""{ "loadout": { "merc_sidearm": "OpenScct.Sidearm_magnum44" }, "low_latency_mode": "On" }""");
        Assert.Equal("On", s.LowLatencyMode);
        Assert.Equal("OpenScct.Sidearm_magnum44", (string?)Loadout(s)["merc_sidearm"]);
        // A new profile has no such line.
        Assert.False(Loadout(GameSettings.FromJson("{}")).ContainsKey("merc_sidearm"));
        var model = GearMenuModel.ForLobby(1, new LobbySetup(), s.Loadout, 55, true)!;
        Assert.DoesNotContain(model.Weapons, RetiredSidearms.Is);
        model.SaveTo(s.Loadout);
        Assert.Equal("OpenScct.Sidearm_magnum44", (string?)Loadout(s)["merc_sidearm"]);

        static JsonObject Loadout(GameSettings settings) => JsonNode.Parse(settings.ToJson())!["loadout"]!.AsObject();
    }

    [Fact]
    public void APistolInAGadgetSlotBecomesAGadget()
    {
        string[] gadgets = LoadoutSettings.DefaultMerc();
        string kept = gadgets[1];
        string json = $$"""{ "loadout": { "merc_gadgets": ["OpenScct.Sidearm_suppressed", {{string.Join(", ", gadgets.Skip(1).Select(g => "\"" + g + "\""))}}] } }""";
        LoadoutSettings loaded = GameSettings.FromJson(json).Loadout;
        Assert.Equal(gadgets.Length, loaded.MercGadgets.Length);
        Assert.DoesNotContain(loaded.MercGadgets, RetiredSidearms.Is);
        Assert.DoesNotContain("", loaded.MercGadgets);
        Assert.Equal(kept, loaded.MercGadgets[1]);
        Assert.Equal(loaded.MercGadgets.Length, loaded.MercGadgets.Distinct().Count());
    }

    [Fact]
    public void SwapWeaponLeavesTheSavedKeyboardAndController()
    {
        KeyLayout old = DefaultKeyLayout.ApplyProfile(DefaultKeyLayout.Create(), null, "Gadget");
        string ini = old.ToIni().Replace("[Engine.Input]\n", "[Engine.Input]\nIK_G=SwapWeapon | HubEmotes | OwnCommand\n", System.StringComparison.Ordinal);
        Assert.Contains("SwapWeapon", ini);
        KeyLayout layout = DefaultKeyLayout.ApplyProfile(DefaultKeyLayout.Create(), ini, "Gadget");
        Assert.Equal("OwnCommand", Assert.Single(layout.Resolve("G")).Name);
        Assert.DoesNotContain("SwapWeapon", layout.ToIni());
        Assert.DoesNotContain("HubEmotes", layout.ToIni());

        GameSettings s = GameSettings.FromJson("""{ "controller": { "merc_buttons": { "LB": "Action:swapweapon", "X": "Action:reload" } } }""");
        Assert.Equal("", s.Pad.MercButtons["LB"]);
        Assert.Equal("Action:reload", s.Pad.MercButtons["X"]);
        Assert.DoesNotContain(ControlActions.All, a => a.Id == "swapweapon");
    }
}
