using SteamVersusMaps = OpenScct.Maps.SteamVersusMaps;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using OpenScct.Core;
using OpenScct.Server;
using OpenScct.Server.Online;
using OpenScctGame.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// Create Session (Enhanced 4.0's Create_Match LAN page, spec/game/lobby-and-match-creation.md; docs/MENUS.md): the
/// map browser beside tabbed game, rules and hosting settings. The model retains the original's session rules,
/// with direct choices and editable numbers. Hosting adds what the original took from Ubi.com (server name, UDP port, the
/// master to list on, listing and UPnP: rl:net.listing, rl:net.upnp). Create starts the listen server and opens the
/// Lobby Room. The values are kept for next time, as the original keeps them in the profile.
/// </summary>
public partial class HostScreen : MenuPage
{
    private Label? _status;
    private bool _creating;

    /// <summary>What the page sets besides the session's rules and password.</summary>
    private sealed record HostDraft(bool Offline, string Name, int Port, string Master, bool Listed, bool Upnp, bool RequireAccounts, bool Record);

    /// <summary>Opened from the Play page: Back goes there (the "In the light" look).</summary>
    public bool FromSessions { get; init; }

    protected override Vector2 ResponsiveReference => new(1600f, 900f);

    /// <summary>The page's rules (tests and the menu pilot read and drive it).</summary>
    public CreateSessionModel? Model { get; private set; }

    /// <summary>Create (the page's A button).</summary>
    public Button? HostButton { get; private set; }

    /// <summary>"Alternate Mode": opens the Alternate Mode page (enabled while Alternate is checked).</summary>
    public Button? AlternateButton { get; private set; }

    public Button? BotsButton { get; private set; }

    public override void _ExitTree()
    {
        LeaveLight();
    }

    /// <summary>Opens Customize bots over the page. Saved bots are kept at once: they are the host's, not this session's.</summary>
    private void OpenBots()
    {
        if (Model is { } model)
        {
            (int spies, int mercs) = BotLineupModel.HostAlone(model.Setup);
            var bots = new BotLineupModel(BotLineup.FromText(OnlineSettings.Current.HostBots), model.Setup, spies, mercs);
            AddChild(new BotLineupPanel(bots, lineup =>
            {
                OnlineSettings.Current.HostBots = lineup.ToText();
                OnlineSettings.Current.Save();
            }) { Note = spies > 0 ? "You count as a spy here. The lobby lists the bots for the side you pick there." : null });
        }
    }

    private void OpenPlaylist()
    {
        if (Model is { } model) AddChild(new PlaylistPanel(model.Plan.Playlist, _maps!, _installed, model.ModesOf, model.Setup.Mode, model.SetPlaylist));
    }

    private void OpenPresets()
    {
        if (Model is not { } model) return;
        AddChild(new SessionPresetsPanel(new SessionPresetTarget(
            title => new SessionPreset(title, model.Setup, model.Plan, BotLineup.FromText(OnlineSettings.Current.HostBots), model.PlayersChosen),
            (preset, useMap, useBots) =>
            {
                model.Use(preset, useMap);
                if (!useBots) return;
                OnlineSettings.Current.HostBots = preset.Bots.ToText();
                OnlineSettings.Current.Save();
            },
            map => MenuSessions.Spoken(MapTitles.Of(_maps!, map)), model.IsInstalled)));
    }

    private void OpenAlternate()
    {
        if (Model is { } model)
        {
            AddChild(new AlternateModePanel(model.Setup.Alternate, editable: true, model.SetAlternate));
        }
    }

    public override void _Ready()
    {
        Name = "Host";
        BuildLightPage();
    }

    /// <summary>The installed maps a match can be played on, with the names the menus show.</summary>
    private static List<(string Id, string Title)> Installed(MapCatalog maps)
    {
        var list = new List<(string Id, string Title)>();
        foreach (MapListEntry m in maps.ListMaps())
        {
            if (maps.GetCatalogEntry(m.Id)?.Kind is MapKind.Menu or MapKind.Training) continue;
            list.Add((m.Id, MapTitles.Of(maps, m.Id)));
        }

        return list;
    }

    private HostDraft Draft() => LightDraft();

    /// <summary>Keeps the map list's playlist for the next time (settings key <c>active_map_playlist</c>).</summary>
    internal static void RememberPlaylist(string name)
    {
        GameSettings settings = SettingsStore.Current;
        if (settings.ActiveMapPlaylist != name)
        {
            settings.ActiveMapPlaylist = name;
            SettingsStore.Save(settings);
        }
    }

    /// <summary>The last session's values (<see cref="SessionDraft.StartFrom"/>) when its map is still installed, else the first map's defaults. The player
    /// slots are the host's last pick, else what the map gets (<see cref="CreateSessionModel.FollowedPlayers"/>).</summary>
    internal static LobbySetup StartSetup(OnlineSettings s, MapCatalog maps, List<(string Id, string Title)> list)
    {
        int Players(string map) => s.HostPlayersChosen ? s.HostMaxPlayers : CreateSessionModel.FollowedPlayers(maps.GetCatalogEntry(map)?.StatedPlayers);
        if (s.HostSetup.Length > 0)
        {
            LobbySetup last = SessionDraft.StartFrom(LobbySetup.FromOptions(s.HostSetup));
            if (maps.FindMap(last.Map) is not null)
            {
                return last with { MaxPlayers = Players(last.Map) };
            }
        }

        string map = maps.FindMap(SteamVersusMaps.DefaultHostMap) is not null ? SteamVersusMaps.DefaultHostMap : list.Count > 0 ? list[0].Id : MapCatalog.TestBox;
        return LobbySetup.ForMap(map, EGameMode.GM_Multi, maps.GetMapSettings(map), Players(map));
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        ProcessLight();
    }

    private async void Host()
    {
        if (_creating) return;
        HostDraft draft = Draft();
        bool linksMaster = !draft.Offline && draft.Master.Trim().Length > 0;
        _creating = true;
        HostButton!.Disabled = true;
        HostButton.Text = "Creating session…";
        _status!.Text = "Preparing your session…";
        _status.Show();
        OnlineSettings s = OnlineSettings.Current;
        LobbySetup setup = Model!.Setup;
        s.HostName = draft.Name.Trim();
        s.HostPort = draft.Port;
        s.HostMaxPlayers = setup.MaxPlayers;
        s.HostPlayersChosen = Model.PlayersChosen;
        s.HostPassword = Model.Password;
        s.MasterUrl = draft.Master.Trim();
        s.HostOffline = draft.Offline;
        s.HostListed = draft.Listed;
        s.HostUpnp = draft.Upnp;
        s.HostRequireAccounts = draft.RequireAccounts;
        s.RecordDemos = draft.Record;
        s.HostSetup = setup.ToOptions();
        s.HostPlan = Model.Plan.ToText();
        s.HostKeptRules = Model.KeptRules.ToText();
        s.Save();

        OnlineService service = OnlineService.Get(GetTree());
        var request = new HostRequest
        {
            Name = s.HostName.Length > 0 ? s.HostName : "OpenSCCT game",
            Setup = setup,
            BotLineup = BotLineup.FromText(s.HostBots),
            Plan = Model.Plan,
            KeptRules = Model.KeptRules,
            Port = s.HostPort,
            MaxPlayers = setup.MaxPlayers,
            Password = Model.Password.Length > 0 ? Model.Password : null,
            Listed = s.HostListed,
            Upnp = s.HostUpnp && !s.HostOffline,
            MasterUrl = linksMaster ? s.MasterUrl : null,
            InviteKey = s.InviteKey.Length > 0 ? s.InviteKey : null,
            LanPort = s.LanPort,
            RequireAccounts = s.HostRequireAccounts && linksMaster,
        };
        // Give the busy state a rendered frame before synchronous host setup or appearance preparation.
        SceneTree tree = GetTree();
        await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        if (!IsInstanceValid(this) || !IsInsideTree() || tree.CurrentScene != this) return;
        AccountService.Get(tree).PrepareAppearance(() =>
        {
            if (!IsInstanceValid(this) || !IsInsideTree() || tree.CurrentScene != this) return;
            if (!service.Host(request))
            {
                _creating = false;
                HostButton.Disabled = false;
                HostButton.Text = "Create session";
                _status.Text = service.LastError ?? "Could not host.";
                _status.Show();
            }
        });
    }

    /// <summary>The page's port as text (tests).</summary>
    public string PortText => (Draft().Port).ToString(CultureInfo.InvariantCulture);
}
