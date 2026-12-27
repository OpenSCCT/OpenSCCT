using System.Linq;
using System.Text.Json.Nodes;
using OpenScct.Core.Engine;
using OpenScct.Server.Online;
using OpenScctGame.Controls;
using OpenScctGame.Options;
using OpenScctGame.UI;
using Xunit;

namespace OpenScctGame.Logic.Tests;

/// <summary>Settings saved by a release that had carried pistols.</summary>
public sealed class RetiredSidearmSettingsTests
{
    [Fact]
    public void ASavedPistolIsIgnoredAndWrittenBackUnchanged()
    {
        GameSettings s = GameSettings.FromJson("""{ "loadout": { "merc_sidearm": "OpenScct.Sidearm_magnum44" }, "low_latency_mode": "On" }""");
        Assert.Equal("On", s.LowLatencyMode);
        Assert.Equal("OpenScct.Sidearm_magnum44", (string?)Loadout(s)["merc_sidearm"]);
        // A new profile has no such line.
        Assert.False(Loadout(GameSettings.FromJson("{}")).ContainsKey("merc_sidearm"));
        var model = GearMenuModel.ForLobby(1, new LobbySetup { Rifles = true }, s.Loadout, 55, true)!;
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
        string ini = old.ToIni().Replace("G=HubEmotes", "G=SwapWeapon | HubEmotes", System.StringComparison.Ordinal);
        Assert.Contains("SwapWeapon", ini);
        KeyLayout layout = DefaultKeyLayout.ApplyProfile(DefaultKeyLayout.Create(), ini, "Gadget");
        Assert.Equal("HubEmotes", Assert.Single(layout.Resolve("G")).Name);
        Assert.DoesNotContain("SwapWeapon", layout.ToIni());

        GameSettings s = GameSettings.FromJson("""{ "controller": { "merc_buttons": { "LB": "Action:swapweapon", "X": "Action:reload" } } }""");
        Assert.Equal("", s.Pad.MercButtons["LB"]);
        Assert.Equal("Action:reload", s.Pad.MercButtons["X"]);
        Assert.DoesNotContain(ControlActions.All, a => a.Id == "swapweapon");
    }
}
