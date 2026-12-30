using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using OpenScct.Content;
using OpenScct.Content.Collision;
using OpenScct.Core;
using OpenScct.Net;
using OpenScct.Net.Discovery;
using OpenScct.Server;
using OpenScct.Server.Online;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

/// <summary>A listen host's "Keep my rules" and map playlist in a real session (docs/ONLINE.md, "Rotation").</summary>
public sealed class HostPlaylistSessionTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("svm-host-playlist-").FullName;

    private static bool TestBoxMissing => WalkerRig.Maps.FindFolder(MapCatalog.TestBox) is null;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static HostPlaylist List(bool repeat, params string[] maps) => new(true, repeat, maps.Select(m => new PlaylistEntry(m, EGameMode.GM_Multi)));

    private OnlineRig Host(SessionPlan plan, out OnlineClient host, out OnlineClient guest, Func<LobbySetup, LobbySetup>? change = null, bool dedicated = false)
    {
        foreach (string id in new[] { "AquaE", "TSP20" }) WriteMap(id);
        string fixtures = Path.Combine(MapCatalog.FindRepoRoot(AppContext.BaseDirectory)!, "fixtures");
        var maps = new MapCatalog(_root, fixtures);
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 41, SimLinkProfile.A);
        OnlineServerSettings settings = OnlineRig.Settings(MapCatalog.TestBox, timeLimit: 1);
        settings = settings with { Maps = maps, Dedicated = dedicated, HostKey = "k", AutoLaunch = false, Plan = plan, Setup = change?.Invoke(settings.Setup) ?? settings.Setup };
        var rig = new OnlineRig(new OnlineServer(network.Bind("server"), settings, clock.NowMicroseconds), clock);
        host = Join("Host", 0, "k");
        guest = Join("Guest", 1, null);
        OnlineClient a = host, b = guest;
        Assert.True(rig.RunUntil(() => a.State == OnlineClientState.Lobby && b.State == OnlineClientState.Lobby && a.Lobby.Players.Count == 2, 15), rig.Server.Status());
        return rig;

        OnlineClient Join(string name, int team, string? key)
        {
            int n = 0;
            var target = JoinTarget.Custom("Playlist server", () => network.Bind(name + "-" + (n++).ToString(CultureInfo.InvariantCulture)), "server");
            return rig.Add(new OnlineClient(target, OnlineRig.ClientSettings(name, team) with { Maps = maps, HostKey = key }, rig.Now));
        }
    }

    [Fact]
    public void After_a_match_the_next_map_of_the_list_is_set_up_with_the_hosts_rules()
    {
        Assert.SkipWhen(TestBoxMissing, "The TestBox fixture is not in this checkout.");
        using OnlineRig rig = Host(new SessionPlan(true, List(false, MapCatalog.TestBox, "NotHere", "AquaE")), out OnlineClient host, out OnlineClient guest,
            s => s with { SpyLives = 9, RespawnSeconds = 2 });
        Assert.Equal("NotHere", guest.Lobby.NextInPlaylist!.Map);
        guest.SetReady(true);
        Assert.True(rig.RunUntil(() => host.Lobby.Players.Any(p => p.Name == "Guest" && p.Ready), 5));
        host.Launch();
        Assert.True(rig.RunUntil(() => guest.Results is not null && host.Results is not null, 120), rig.Server.Status());
        host.SetReady(true);
        guest.SetReady(true);
        Assert.True(rig.RunUntil(() => host.State == OnlineClientState.Lobby && guest.State == OnlineClientState.Lobby && guest.Lobby.Setup.Map == "AquaE", 40), rig.Server.Status());
        Assert.Equal((1, 9, 2), (guest.Lobby.Setup.TimeLimit, guest.Lobby.Setup.SpyLives, guest.Lobby.Setup.RespawnSeconds));
        Assert.Contains(guest.Lobby.Messages, m => m.Text.Contains("Skipped NotHere", StringComparison.Ordinal));
        Assert.Null(guest.Lobby.NextInPlaylist);

        // The list does not start over: the last map stays and everyone is told.
        rig.Server.Execute("next");
        Assert.True(rig.RunUntil(() => guest.Lobby.Messages.Any(m => m.Text.Contains("playlist is over", StringComparison.Ordinal)) && !guest.Lobby.Plan!.Playlist.On, 5));
        Assert.Equal("AquaE", rig.Server.Setup.Map);
    }

    [Fact]
    public void Only_the_host_changes_the_list_and_a_random_map_ends_it()
    {
        Assert.SkipWhen(TestBoxMissing, "The TestBox fixture is not in this checkout.");
        using OnlineRig rig = Host(SessionPlan.Default, out OnlineClient host, out OnlineClient guest, s => s with { RandomMap = true });
        Assert.Equal(SessionPlan.Default, guest.Lobby.Plan);
        var plan = new SessionPlan(false, List(true, "AquaE", MapCatalog.TestBox, "TSP20"));
        guest.SetPlan(plan);
        rig.RunUntil(() => false, 1);
        Assert.Equal(SessionPlan.Default, rig.Server.Plan);

        host.SetPlan(plan);
        Assert.True(rig.RunUntil(() => plan.Equals(guest.Lobby.Plan) && !guest.Lobby.Setup.RandomMap, 5), rig.Server.Status());
        Assert.Equal("TSP20", guest.Lobby.NextInPlaylist!.Map);

        // Another map of the list by hand: it goes on from there, with the map's own rules as the switch is off.
        rig.Server.Execute("next");
        Assert.True(rig.RunUntil(() => guest.Lobby.Setup.Map == "TSP20" && guest.Lobby.NextInPlaylist?.Map == "AquaE", 5), rig.Server.Status());
        Assert.Equal((13, 2, 7), (guest.Lobby.Setup.TimeLimit, guest.Lobby.Setup.SpyLives, guest.Lobby.Setup.RespawnSeconds));

        host.SetSetup(host.Lobby.Setup with { RandomMap = true });
        Assert.True(rig.RunUntil(() => guest.Lobby.Plan is { Playlist: { On: false, Entries.Count: 3 } }, 5), rig.Server.Status());
        Assert.True(rig.Server.Setup.RandomMap);
    }

    [Fact]
    public void A_dedicated_server_keeps_its_own_rotation()
    {
        Assert.SkipWhen(TestBoxMissing, "The TestBox fixture is not in this checkout.");
        using OnlineRig rig = Host(new SessionPlan(true, List(true, "AquaE")), out OnlineClient host, out _, dedicated: true);
        Assert.Null(host.Lobby.Plan);
        Assert.False(rig.Server.Plan.Playlist.On);
    }

    /// <summary>
    /// What reaches a client of 0.8.182 to 0.8.185. The setup's line has the keys it had in 0.8.185 and no others, and a key
    /// nobody knows changes nothing. The plan is a command of its own, which those clients pass over (their command switch
    /// has no default).
    /// </summary>
    [Fact]
    public void The_setup_line_is_the_one_older_clients_know()
    {
        string options = new LobbySetup { Map = "AquaE", Revenge = true }.ToOptions();
        Assert.DoesNotContain(options.Split('?', StringSplitOptions.RemoveEmptyEntries).Select(o => o.Split('=')[0]), key =>
            key.Contains("plan", StringComparison.OrdinalIgnoreCase) || key.Contains("playlist", StringComparison.OrdinalIgnoreCase) || key.Contains("keep", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(LobbySetup.FromOptions(options), LobbySetup.FromOptions(options + "?SvmLater=1?Another=x"));
        Assert.All(new SessionPlan(true, List(true, "AquaE")).ToLines(0), line => Assert.StartsWith("#svm plan ", line, StringComparison.Ordinal));
    }

    private void WriteMap(string id)
    {
        string folder = Path.Combine(_root, id);
        Directory.CreateDirectory(Path.Combine(folder, "sim"));
        File.WriteAllBytes(Path.Combine(folder, "sim", "collision.bin"), CollisionWriter.Write(CollisionData.Empty));
        File.WriteAllText(Path.Combine(folder, "sim", "traversal.json"), $$"""{"formatVersion":"1.0.0","map":"{{id}}","ges":[]}""");
        File.WriteAllText(Path.Combine(folder, "sim", "gameplay.json"), $$$"""
            {"formatVersion":"1.0.0","map":"{{{id}}}",
             "levelInfo":{"class":"Engine.LevelInfo","id":"LevelInfo0","props":{"GEActivationMask":0}},
             "actors":[{"class":"Engine.PlayerStart","id":"SpyStart","props":{"TeamNumber":0}},
                       {"class":"Engine.PlayerStart","id":"MercStart","props":{"TeamNumber":1}}],
             "mapSettings":{"Story":{"GameModeId":5,"TimeLimit":13,"SpiesLives":2,"SentriesLives":5,"RespawnTime":7}},
             "tagIndex":{},"eventEdges":[],
             "missionTree":[{"mission":"Mission0","gameMode":5,"minimumObjectives":1,"objectives":[{"objective":"Objective0","triggers":[]}]}]}
            """);
        File.WriteAllText(Path.Combine(folder, "manifest.json"), JsonSerializer.Serialize(new
        {
            format = "svmap", formatVersion = "1.0.0", map = id, title = id,
            files = new { }, hashes = new { sim = SvMapHash.ComputeSimHash(folder) }, requires = Array.Empty<string>(),
            source = new { generator = "test", generatorVersion = 1, kind = "converted",
                original = new { file = "Packages/Maps/" + id + ".sdc", sha256 = new string('0', 64) } },
        }));
    }
}
