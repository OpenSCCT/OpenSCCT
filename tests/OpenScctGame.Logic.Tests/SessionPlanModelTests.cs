using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Game.SBase;
using OpenScct.Server;
using OpenScct.Server.Online;
using OpenScctGame.UI;
using Xunit;

namespace OpenScctGame.Logic.Tests;

/// <summary>"Keep my rules", the map playlist and session presets on Create a session (docs/MENUS.md).</summary>
public sealed class SessionPlanModelTests
{
    private static readonly List<(string Id, string Title)> s_maps = [("Big", "BIG MAP"), ("Small", "SMALL MAP"), ("StoryOnly", "STORY MAP")];

    private static USMapSettings Settings(string map)
    {
        var s = new USMapSettings();
        int minutes = map == "Big" ? 10 : 12;
        s.Modes.Add(new FGameModeInfo { GameModeId = EGameMode.GM_Multi, TimeLimit = minutes, SpiesLives = 4, SentriesLives = 3, RespawnTime = 10 });
        if (map != "StoryOnly")
        {
            s.Modes.Add(new FGameModeInfo
            {
                GameModeId = EGameMode.GM_DiskHunt, TimeLimit = minutes, ScoreLimit = 4, SpiesLives = 4, SentriesLives = 3, RespawnTime = 10,
                Handicap = 8, NumDisksMax = map == "Big" ? 30 : 12,
            });
        }

        return s;
    }

    private static CreateSessionModel Page(bool keep = true, HostPlaylist? playlist = null)
    {
        var page = new CreateSessionModel(s_maps, Settings, LobbySetup.ForMap("Big", EGameMode.GM_Multi, Settings("Big"), 0));
        page.LoadPlan(new SessionPlan(keep, playlist ?? HostPlaylist.Empty));
        return page;
    }

    private static HostPlaylist List(params (string Map, EGameMode Mode)[] maps) => new(true, true, maps.Select(m => new PlaylistEntry(m.Map, m.Mode)));

    [Fact]
    public void My_rules_stay_on_another_map_and_come_back_with_their_mode()
    {
        CreateSessionModel page = Page();
        page.SetNumber(SessionRow.TimeLimit, 18);
        page.SetNumber(SessionRow.SpyLives, 7);
        page.SetNumber(SessionRow.Respawn, 2);
        page.SetNumber(SessionRow.GamesInARow, 3);
        page.SelectMap("Small");
        Assert.Equal(("Small", 18, 7, 3, 2, 3), (page.Setup.Map, page.Setup.TimeLimit, page.Setup.SpyLives, page.Setup.MercLives, page.Setup.RespawnSeconds, page.Setup.GamesInARow));

        // Merc Deathmatch has its own lives and respawn. They do not reach the other modes, and the kill limit is kept for it.
        page.SelectMode(EGameMode.GM_MercDeathMatch);
        Assert.Equal((18, 0, 1), (page.Setup.TimeLimit, page.Setup.MercLives, page.Setup.RespawnSeconds));
        page.SetNumber(SessionRow.SpyLives, 50);
        page.SelectMode(EGameMode.GM_Multi);
        Assert.Equal((18, 7, 3, 2), (page.Setup.TimeLimit, page.Setup.SpyLives, page.Setup.MercLives, page.Setup.RespawnSeconds));
        page.SelectMap("Big");
        page.SelectMode(EGameMode.GM_MercDeathMatch);
        Assert.Equal(50, page.Setup.ScoreLimit);
    }

    [Fact]
    public void Disks_are_held_to_the_map_and_come_back_on_a_larger_one()
    {
        CreateSessionModel page = Page();
        page.SelectMode(EGameMode.GM_DiskHunt);
        page.SetNumber(SessionRow.ActiveDisks, 28);
        page.SetNumber(SessionRow.DisksToTake, 20);
        page.SelectMap("Small");
        Assert.Equal((12, 12, 12), (page.Setup.DisksMax, page.Setup.Disks, page.Setup.DisksToWin));
        page.SelectMap("Big");
        Assert.Equal((30, 28, 20), (page.Setup.DisksMax, page.Setup.Disks, page.Setup.DisksToWin));

        // A map without the mode falls back to one it has. The disks are kept for later.
        page.SelectMap("StoryOnly");
        Assert.Equal(EGameMode.GM_Multi, page.Setup.Mode);
        page.SelectMap("Big");
        page.SelectMode(EGameMode.GM_DiskHunt);
        Assert.Equal((28, 20), (page.Setup.Disks, page.Setup.DisksToWin));
    }

    [Fact]
    public void Without_the_switch_every_map_brings_its_own_rules()
    {
        CreateSessionModel page = Page(keep: false);
        page.SetNumber(SessionRow.TimeLimit, 18);
        page.SetNumber(SessionRow.SpyLives, 7);
        page.SelectMap("Small");
        Assert.Equal((12, 4), (page.Setup.TimeLimit, page.Setup.SpyLives));
        page.SetNumber(SessionRow.TimeLimit, 18);
        page.SetKeepRules(true);
        page.SelectMap("Big");
        Assert.Equal(18, page.Setup.TimeLimit);
    }

    [Fact]
    public void The_playlist_and_the_random_map_turn_each_other_off()
    {
        CreateSessionModel page = Page();
        page.SetChecked(SessionRow.RandomMap, true);
        page.SetPlaylist(List(("NotHere", EGameMode.GM_Multi), ("Small", EGameMode.GM_DiskHunt), ("Big", EGameMode.GM_Multi)));
        // It begins with the first map that is installed.
        Assert.Equal(("Small", EGameMode.GM_DiskHunt, false), (page.Setup.Map, page.Setup.Mode, page.Setup.RandomMap));
        page.SetChecked(SessionRow.RandomMap, true);
        Assert.True(page.Setup.RandomMap);
        Assert.False(page.Plan.Playlist.On);
        Assert.Equal(3, page.Plan.Playlist.Entries.Count);

        // Switched on again it starts over. A change to a list that is on leaves the map alone.
        page.SelectMap("Big");
        page.SelectMode(EGameMode.GM_Multi);
        page.SetPlaylist(page.Plan.Playlist.Turned(true));
        Assert.Equal(("Small", false), (page.Setup.Map, page.Setup.RandomMap));
        page.SelectMap("Big");
        page.SelectMode(EGameMode.GM_Multi);
        page.SetPlaylist(page.Plan.Playlist.Repeating(false));
        Assert.Equal("Big", page.Setup.Map);
    }

    [Fact]
    public void A_preset_brings_its_map_only_when_asked_and_installed()
    {
        CreateSessionModel page = Page();
        page.SelectMap("Small");
        page.SelectMode(EGameMode.GM_DiskHunt);
        page.SetNumber(SessionRow.TimeLimit, 19);
        page.SetNumber(SessionRow.ActiveDisks, 11);
        var preset = new SessionPreset("Disks", page.Setup, page.Plan, BotLineup.Empty, page.PlayersChosen);

        CreateSessionModel other = Page();
        other.Use(preset, useMap: false);
        Assert.Equal(("Big", EGameMode.GM_DiskHunt, 19, 11, 30), (other.Setup.Map, other.Setup.Mode, other.Setup.TimeLimit, other.Setup.Disks, other.Setup.DisksMax));
        other.Use(preset, useMap: true);
        Assert.Equal("Small", other.Setup.Map);
        var gone = new SessionPreset("Gone", page.Setup with { Map = "NotHere" }, page.Plan, BotLineup.Empty);
        other.Use(gone, useMap: true);
        Assert.Equal(("Small", EGameMode.GM_DiskHunt), (other.Setup.Map, other.Setup.Mode));
    }

    [Fact]
    public void The_example_presets_keep_the_map_and_the_mode()
    {
        foreach (SessionPreset example in SessionPresetLibrary.Examples.Presets)
        {
            CreateSessionModel page = Page();
            page.SelectMap("Small");
            int players = page.Setup.MaxPlayers;
            page.Use(example, useMap: true);
            Assert.Equal(("Small", EGameMode.GM_Multi, players), (page.Setup.Map, page.Setup.Mode, page.Setup.MaxPlayers));
            Assert.Equal(example.Setup.Practice, page.Setup.Practice);
            Assert.Equal(example.Setup.Alternate, page.Setup.Alternate);
            Assert.Equal("Any map and mode", SessionPresetWords.Where(example, m => m));
        }
    }

    [Fact]
    public void The_playlist_editor_adds_moves_and_removes()
    {
        var model = new PlaylistEditModel(HostPlaylist.Empty, map => map != "NotHere", map => map == "StoryOnly" ? [EGameMode.GM_Multi] : [EGameMode.GM_Multi, EGameMode.GM_DiskHunt]);
        Assert.Null(model.Entry);
        Assert.False(model.CanMove(1));
        Assert.True(model.Add("Big", EGameMode.GM_DiskHunt));
        Assert.True(model.Playlist.On, "the first map switches the list on");
        Assert.True(model.Add("StoryOnly", EGameMode.GM_DiskHunt));
        Assert.Equal(EGameMode.GM_Multi, model.Entry!.Mode);
        Assert.Equal(2, model.Add(new MapPlaylist("Two", "", EGameMode.GM_Multi, ["Small", "Big"], [])));
        Assert.Equal(["Big", "StoryOnly", "Small", "Big"], model.Playlist.Entries.Select(e => e.Map));
        model.Move(-1);
        Assert.Equal((2, "Big"), (model.Selected, model.Entry!.Map));
        model.SetMode(EGameMode.GM_DiskHunt);
        model.SetMode(EGameMode.GM_MercDeathMatch); // Not one of the map's here.
        Assert.Equal(EGameMode.GM_DiskHunt, model.Entry.Mode);
        model.Remove();
        Assert.Equal((2, "Small"), (model.Selected, model.Entry!.Map));
        string[] before = [.. model.Playlist.Entries.Select(e => e.Map).Order()];
        model.Shuffle(new Random(3));
        Assert.Equal(before, model.Playlist.Entries.Select(e => e.Map).Order());
        model.Clear();
        Assert.False(model.Playlist.On || model.IsChanged);
        Assert.Equal(-1, model.Selected);
        Assert.Equal(HostPlaylist.MaxEntries, model.Add(new MapPlaylist("Many", "", EGameMode.GM_Multi, [.. Enumerable.Repeat("Big", 140)], [])));
        Assert.False(model.Add("Big", EGameMode.GM_Multi));
    }
}
