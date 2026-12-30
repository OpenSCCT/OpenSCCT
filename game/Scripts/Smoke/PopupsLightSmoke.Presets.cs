using System;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScct.Server.Online;
using OpenScctGame.Online;
using OpenScctGame.Options;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary><c>popups-light-presets</c>: Session presets and Map playlist in every window size, then in use on Create a session and in the lobby.</summary>
public sealed partial class PopupsLightSmoke
{
    public const string PresetsTestName = "popups-light-presets";

    private static readonly string[] s_presets =
        ["presets", "presets-lobby", "presets-empty", "preset-name", "preset-question", "preset-import", "preset-share", "playlist", "playlist-empty", "playlist-add", "rules", "rules-lobby", "rules-guest"];

    private string _hostPlan = string.Empty;
    private SessionPresetLibrary _presets = SessionPresetLibrary.Empty;

    private static HostPlaylist SomeMaps(string map) => new(true, true,
        [new(map, EGameMode.GM_DiskHunt), new("SteeE", EGameMode.GM_Multi), new("A community map with a long name", EGameMode.GM_Multi), new("BankE", EGameMode.GM_MercDeathMatch)]);

    private SessionPreset Longest() => new("A preset with a name of 32 chars", LobbySetup.ForMap(_map, EGameMode.GM_DiskHunt, _maps.GetMapSettings(_map), 12) with
    {
        Bots = BotFill.Custom, SpyBots = 3, MercBots = 4, Practice = true, Revenge = true, GamesInARow = LobbySetup.RevengeGames,
        Alternate = AlternateRules.Default with { On = true },
    }, new SessionPlan(false, SomeMaps(_map)), BotLineup.Empty.With(new BotProfile(0, 1) { Name = "Quill" }));

    private void OpenPresets(SceneTree tree, string state)
    {
        HostScreen.ForgetDraft();
        SessionPresetStore.Save(state == "presets-empty" ? SessionPresetLibrary.Empty
            : SessionPresetLibrary.Empty.Add(Longest(), out _).Add(Longest().Titled("Friday"), out _).Import(SessionPresetLibrary.Examples.Presets).Library);
        var plan = new SessionPlan(true, state is "playlist-empty" or "use" ? HostPlaylist.Empty : SomeMaps(_map));
        OnlineSettings.Current.HostPlan = plan.ToText();
        OnlineSettings.Current.HostBots = string.Empty;
        if (state is not ("presets-lobby" or "rules-lobby" or "rules-guest" or "use-lobby"))
        {
            FrontEnd.ShowHost(tree);
            return;
        }

        LobbySetup setup = LobbySetup.ForMap(_map, EGameMode.GM_DiskHunt, _maps.GetMapSettings(_map), 8);
        bool guest = state == "rules-guest";
        _lobby = new FixtureLobby
        {
            CanControl = !guest, Setup = setup, Settings = _maps.GetMapSettings(_map), Plan = plan, NextInPlaylist = plan.Playlist.Entries[1],
            Maps = [.. _maps.RotationMaps().Select(m => (m, MapTitles.Of(_maps, m)))],
        };
        _lobby.Load(new(1, "Kestrel", Hud.HudSide.Spy, false, true, !guest, 0, ""), new(2, "Marlow", Hud.HudSide.Merc, true, false, guest, 24, ""));
        FrontEnd.ShowLobby(tree, _lobby);
    }

    private void EnterPresets(SceneTree tree, Control scene, string state)
    {
        if (state is "presets-lobby" or "rules-lobby" or "rules-guest") Take(scene, "MatchSettings");
        switch (state)
        {
            case "rules-guest":
                return;
            case "rules" or "rules-lobby":
                Take(scene, "MoreRules");
                Named(scene, "MapPlaylist").GrabFocus();
                return;
            case "playlist" or "playlist-empty" or "playlist-add":
                Take(scene, "MoreRules");
                Take(scene, "MapPlaylist");
                if (state == "playlist-add") Take(Top(tree)!, "AddMaps");
                return;
        }

        Take(scene, "SessionPresets");
        Control panel = Top(tree)!;
        switch (state)
        {
            case "preset-name":
                Take(panel, "SavePreset");
                break;
            case "preset-question":
                Take(panel, "DeletePreset");
                break;
            case "preset-import":
                _clipboard = SessionPresetCode.Encode([Longest().Titled("From a friend"), .. SessionPresetLibrary.Examples.Presets]);
                Take(panel, "ImportPresets");
                break;
            case "preset-share":
                Take(panel, "SharePresets");
                break;
        }
    }

    private void PlanPresets(SceneTree tree)
    {
        void Do(Action step) => _steps.Add(step);
        Control Scene() => (Control)tree.CurrentScene!;
        CreateSessionModel Model() => Scene() is HostScreen host ? host.Model! : ((LobbyRoomScreen)Scene()).Parameters!;
        string other = _maps.RotationMaps().First(m => m != _map && Has(m, EGameMode.GM_Multi));

        // Keep my rules and the presets on Create a session.
        Do(() => Open(tree, "use", new Vector2I(1600, 900)));
        Do(() =>
        {
            Take(Scene(), "MoreRules");
            var keep = (LightValueRow)Named(Scene(), "KeepRules");
            Expect(keep.Value == "On" && ((LightValueRow)Named(Scene(), "MapPlaylist")).Value == "Off", "the rules do not start with the host's own kept");
            Model().SelectMode(EGameMode.GM_Multi);
            Model().SetNumber(SessionRow.TimeLimit, 17);
            Model().SelectMap(other);
            Expect(Model().Setup.Map == other && Model().Setup.TimeLimit == 17, "a new map changed the host's rules");
            Take(Scene(), "KeepRules");
            Model().SelectMap(_map);
            Expect(keep.Value == "Off" && Model().Setup.TimeLimit != 17, "without the switch a new map does not bring its own rules");
            Take(Scene(), "KeepRules");
            Model().SetNumber(SessionRow.TimeLimit, 17);
            Take(Scene(), "SessionPresets");
        });
        Do(() =>
        {
            Expect(Top(tree) is SessionPresetsPanel && Focus(tree) == "Preset0" && Lit(Scene()) == 1, "Session presets does not start on the first one: " + Focus(tree));
            Press(tree, Key.Down);
            Press(tree, Key.Enter);
            Expect(((Label)Named(Top(tree)!, "PresetName")).Text == "Friday", "Enter did not choose the second preset");
            Press(tree, Key.Enter);
            Expect(Focus(tree) == "LoadPreset", "a second Enter did not go on to Load: " + Focus(tree));
            Take(Top(tree)!, "SavePreset");
        });
        Do(() =>
        {
            Expect(Top(tree) is SessionPresetNameDialog && Focus(tree) == "PresetTitle", "Save this setup does not start on the name: " + Focus(tree));
            Take(Top(tree)!, "PresetNameOk");
            Expect(Shown(Top(tree)!, "Status"), "a preset without a name was not refused");
            Type(Top(tree)!, "PresetTitle", "friday");
            Take(Top(tree)!, "PresetNameOk");
        });
        Do(() =>
        {
            Expect(Question(tree) is not null, "a taken name was not asked about");
            Press(tree, Key.Escape);
        });
        Do(() =>
        {
            Expect(Focus(tree) == "PresetTitle" && SessionPresetStore.Current.Find("Friday")!.Setup.TimeLimit != 17, "the question did not go back to the name: " + Focus(tree));
            Type(Top(tree)!, "PresetTitle", "Mine");
            Take(Top(tree)!, "PresetNameOk");
        });
        Do(() =>
        {
            Expect(SessionPresetStore.Current.Find("Mine") is { Setup.TimeLimit: 17 } && Top(tree) is SessionPresetsPanel && Focus(tree) == "SavePreset" && ((Label)Named(Top(tree)!, "PresetName")).Text == "Mine", "the preset was not saved: " + Focus(tree));
            Take(Top(tree)!, "RenamePreset");
        });
        Do(() =>
        {
            Type(Top(tree)!, "PresetTitle", "FRIDAY");
            Take(Top(tree)!, "PresetNameOk");
            Expect(Top(tree) is SessionPresetNameDialog, "a preset took another one's name");
            Type(Top(tree)!, "PresetTitle", "Our nights");
            Take(Top(tree)!, "PresetNameOk");
        });
        Do(() =>
        {
            Expect(SessionPresetStore.Current.Find("Our nights") is not null && SessionPresetStore.Current.Find("Mine") is null, "the preset was not renamed");
            Take(Top(tree)!, "SharePresets");
        });
        Do(() =>
        {
            Expect(Focus(tree) == "ShareCopy", "Share does not start on Copy code: " + Focus(tree));
            Press(tree, Key.Enter);
            Expect(SessionPresetCode.Decode(_clipboard).Presets.Single().Title == "Our nights", "Copy code did not copy the chosen preset");
            Press(tree, Key.Escape);
        });
        Do(() =>
        {
            Expect(Top(tree) is SessionPresetsPanel && Focus(tree) == "SharePresets", "closing Share left the focus on " + Focus(tree));
            Take(Top(tree)!, "DeletePreset");
        });
        Do(() => Take(Question(tree)!, "Yes"));
        Do(() =>
        {
            Expect(SessionPresetStore.Current.Find("Our nights") is null && Top(tree)!.IsAncestorOf(tree.Root.GuiGetFocusOwner()!), "the preset was not deleted: " + Focus(tree));
            Take(Top(tree)!, "ImportPresets");
        });
        Do(() =>
        {
            Expect(Focus(tree) == "ImportAdd", "the code on the clipboard is not ready to add: " + Focus(tree));
            Type(Top(tree)!, "ImportCode", _clipboard[..^3]);
            Expect(((Button)Named(Top(tree)!, "ImportAdd")).Disabled, "a cut code can be added");
            Take(Top(tree)!, "ImportPaste");
            Take(Top(tree)!, "ImportAdd");
        });
        Do(() =>
        {
            Expect(SessionPresetStore.Current.Find("Our nights") is { Setup.TimeLimit: 17 }, "the import did not add the preset");
            Model().SetNumber(SessionRow.TimeLimit, 3);
            Model().SelectMap(other);
            Take(Top(tree)!, "UsePresetMap");
            Take(Top(tree)!, "LoadPreset");
        });
        Do(() =>
        {
            Expect(Top(tree) is null && Focus(tree) == "SessionPresets" && Model().Setup.Map == other && Model().Setup.TimeLimit == 17, "the preset was not loaded on the present map: " + Focus(tree));
            Take(Scene(), "SessionPresets");
        });
        Do(() =>
        {
            Take(Top(tree)!, "Preset1");
            Take(Top(tree)!, "LoadPreset");
        });
        Do(() =>
        {
            Expect(Model().Setup.Map == _map && Model().Plan is { KeepRules: false, Playlist: { On: true, Entries.Count: 4 } }, "the preset's own map or playlist did not come");
            Expect(BotLineup.FromText(OnlineSettings.Current.HostBots)[0, 1].Name == "Quill", "the preset's bots did not come");
            Take(Scene(), "MapPlaylist");
        });

        // The playlist.
        PlaylistEditModel List() => ((PlaylistPanel)Scene().FindChild("MapPlaylist", false, false)).Model;
        Do(() =>
        {
            Expect(Top(tree) is PlaylistPanel && Focus(tree) == "Entry0", "the playlist does not start on its first map: " + Focus(tree));
            Expect(((LightOptionRow)Named(Top(tree)!, "Entry2")).Note.Contains("Not installed", StringComparison.Ordinal), "a missing map is not marked");
            Take(Top(tree)!, "Entry2");
            Take(Top(tree)!, "RemoveMap");
            Take(Top(tree)!, "Entry0");
            Take(Top(tree)!, "MoveDown");
            Expect(List().Playlist.Entries.Count == 3 && List().Playlist.Entries[1].Map == _map && List().Selected == 1, "Remove or Move down did not");
            Take(Top(tree)!, "AddMaps");
        });
        Do(() =>
        {
            int before = List().Playlist.Entries.Count;
            Expect(Top(tree) is PlaylistAddDialog && Focus(tree) == "Ready0", "Add maps does not start on the ready-made playlists: " + Focus(tree));
            Press(tree, Key.Enter);
            Expect(List().Playlist.Entries.Count > before && Shown(Top(tree)!, "Status"), "the ready-made playlist was not added");
            before = List().Playlist.Entries.Count;
            Take(Top(tree)!, "Add_" + other);
            Expect(List().Playlist.Entries.Count == before + 1 && List().Entry!.Map == other, "the map was not added");
            Press(tree, Key.Escape);
        });
        Do(() =>
        {
            Expect(Top(tree) is PlaylistPanel && Focus(tree) == "AddMaps", "closing Add maps left the focus on " + Focus(tree));
            Press(tree, Key.Escape);
        });
        Do(() =>
        {
            Expect(Question(tree) is not null, "leaving the changed playlist did not ask");
            Press(tree, Key.Escape);
        });
        Do(() => Take(Top(tree)!, "PlaylistSave"));
        Do(() =>
        {
            Expect(Top(tree) is null && Focus(tree) == "MapPlaylist" && Model().Plan.Playlist.Entries.Count > 4 && Shown(Scene(), "PlaylistNote"), "the playlist was not saved: " + Focus(tree));
            Take(Scene(), "RandomMap");
            Expect(Model().Setup.RandomMap && !Model().Plan.Playlist.On && ((LightValueRow)Named(Scene(), "MapPlaylist")).Value == "Off", "Random map next did not turn the playlist off");
            Open(tree, "use-lobby", new Vector2I(1600, 900));
        });

        // In the lobby a preset is a draft until Apply.
        Do(() => Take(Scene(), "MatchSettings"));
        Do(() => Take(((LobbyRoomScreen)Scene()).MatchSettingsPanel!, "SessionPresets"));
        Do(() =>
        {
            Expect(Top(tree) is SessionPresetsPanel panel && panel.IsAncestorOf(tree.Root.GuiGetFocusOwner()!), "the presets over Match rules: " + Focus(tree));
            Press(tree, Key.Escape);
        });
        Do(() =>
        {
            Expect(Top(tree) is null && ((LobbyRoomScreen)Scene()).MatchSettingsPanel!.Visible && Focus(tree) == "SessionPresets", "Escape closed more than the presets: " + Focus(tree));
            Take(((LobbyRoomScreen)Scene()).MatchSettingsPanel!, "SessionPresets");
        });
        Do(() =>
        {
            Take(Top(tree)!, "Preset3");
            Take(Top(tree)!, "LoadPreset");
        });
        Do(() =>
        {
            Expect(Model().Setup.Practice && !_lobby.Setup.Practice && _lobby.Plan!.Playlist.On, "a loaded preset reached the others before Apply");
            Press(tree, Key.Escape);
        });
        Do(() =>
        {
            Expect(Question(tree) is not null, "leaving a loaded preset did not ask");
            Press(tree, Key.Escape);
        });
        Do(() => Take(((LobbyRoomScreen)Scene()).MatchSettingsPanel!, "Apply"));
        Do(() => Expect(_lobby.Setup.Practice && _lobby.Plan is { Playlist.On: false }, "Apply did not give the preset to the session"));

        bool Has(string map, EGameMode mode) => _maps.GetMapSettings(map)?.Modes.Any(m => m.GameModeId == mode) == true;
    }
}
