using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Net.Discovery;

namespace OpenScct.Server.Online;

/// <summary>A listen host's way from map to map (docs/ONLINE.md, "Rotation"). A dedicated server has its own rotation and none of this.</summary>
public sealed partial class OnlineServer
{
    private readonly SessionPlanLines _planLines = new();
    private KeptRules _kept = KeptRules.None;

    /// <summary>The place in the playlist of the match that is set up or played, or -1 before the first.</summary>
    private int _playlistAt = -1;

    /// <summary>"Keep my rules" and the playlist.</summary>
    public SessionPlan Plan { get; private set; } = SessionPlan.Default;

    private bool FollowsPlaylist => !Settings.Dedicated && Plan.Playlist.On;

    private void StartPlan()
    {
        _kept = Settings.KeptRules.Remember(Setup);
        if (Settings.Dedicated) return;
        Plan = Settings.Plan;
        if (Plan.Playlist.On) Setup = Setup with { RandomMap = false };
        _playlistAt = Plan.Playlist.IndexOf(Setup.Map, Setup.Mode);
    }

    /// <summary>The setup on another map or in another mode, with the host's rules or the map's own.</summary>
    private LobbySetup SetupOn(string map, EGameMode mode) => Settings.Dedicated || !Plan.KeepRules
        ? KeptRules.MapRules(Setup, map, mode, Maps.GetMapSettings(map), Setup.MaxPlayers)
        : _kept.On(Setup, map, mode, Maps.GetMapSettings(map), Setup.MaxPlayers);

    /// <summary>Someone who may change the setup sent a part of the plan. Nothing changes before all of it is here.</summary>
    private void ChangePlan(IReadOnlyList<string> fields)
    {
        if (Settings.Dedicated || _planLines.Add(fields) is not { } next || next == Plan) return;
        bool sameList = FollowsPlaylist && next.Playlist.On && next.Playlist.Entries.SequenceEqual(Plan.Playlist.Entries);
        Plan = next;
        if (!sameList) _playlistAt = Plan.Playlist.IndexOf(Setup.Map, Setup.Mode);
        SendPlan(null);
        // One of the two chooses the next map.
        if (Plan.Playlist.On && Setup.RandomMap) ApplySetup(Setup with { RandomMap = false }, announce: false);
    }

    /// <summary>After any new setup: its rules are remembered, and a map of the playlist makes the list go on from there.</summary>
    private void FollowSetup()
    {
        _kept = _kept.Remember(Setup);
        if (!FollowsPlaylist) return;
        int at = _playlistAt;
        if (Setup.RandomMap) Plan = Plan with { Playlist = Plan.Playlist.Turned(false) };
        else if (Plan.Playlist.IndexOf(Setup.Map, Setup.Mode, _playlistAt) is >= 0 and int found) _playlistAt = found;
        if (Setup.RandomMap || at != _playlistAt) SendPlan(null);
    }

    /// <summary>Sets up the next or an earlier map of the playlist. Maps this PC cannot play are passed over, and the lobby is told.</summary>
    private void StepPlaylist(int by)
    {
        var skipped = new List<PlaylistEntry>();
        int at = Plan.Playlist.Step(_playlistAt, by, CanPlay, skipped);
        foreach (PlaylistEntry entry in skipped.Distinct().Take(3)) Announce($"Skipped {entry.Map} ({LobbySetup.ModeName(entry.Mode)}): the host cannot play it.");
        if (at < 0)
        {
            Announce("The map playlist is over.");
            Plan = Plan with { Playlist = Plan.Playlist.Turned(false) };
            SendPlan(null);
            return;
        }

        _playlistAt = at;
        SendPlan(null);
        PlaylistEntry next = Plan.Playlist.Entries[at];
        ApplySetup(SetupOn(next.Map, next.Mode), announce: true);
    }

    private bool CanPlay(PlaylistEntry entry)
    {
        try
        {
            return !MapCatalog.IsMenuMap(entry.Map) && Maps.FindMap(entry.Map) is not null && HasMode(entry.Map, entry.Mode);
        }
        catch (Exception e) when (e is SvMapFormatException or IOException)
        {
            return false;
        }
    }

    /// <summary>To one player or all of them. Clients up to 0.8.185 ignore the lines.</summary>
    private void SendPlan(SessionPlayer? to)
    {
        if (Settings.Dedicated) return;
        foreach (string line in Plan.ToLines(_playlistAt)) Send(to, line);
    }
}
