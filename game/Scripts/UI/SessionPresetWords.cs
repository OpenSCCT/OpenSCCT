using System;
using System.Collections.Generic;
using System.Globalization;
using OpenScct.Core;
using OpenScct.Server.Online;

namespace OpenScctGame.UI;

/// <summary>What Session presets and the playlist say (docs/MENUS.md), without Godot so it is tested alone.</summary>
public static class SessionPresetWords
{
    /// <param name="title">A map's name.</param>
    public static string Where(SessionPreset preset, Func<string, string> title)
    {
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentNullException.ThrowIfNull(title);
        return preset.HasMap ? LobbySetup.ModeName(preset.Setup.Mode) + ", " + title(preset.Setup.Map) : "Any map and mode";
    }

    /// <summary>The preset's setup, a line for each part.</summary>
    public static IReadOnlyList<string> Lines(SessionPreset preset, Func<string, string> title)
    {
        ArgumentNullException.ThrowIfNull(preset);
        LobbySetup s = preset.Setup;
        bool mercsOnly = preset.HasMap && s.Mode == EGameMode.GM_MercDeathMatch;
        var lines = new List<string>
        {
            Where(preset, title) + ".",
            (s.TimeLimit == 0 ? "No time limit" : Count(s.TimeLimit, "minute")) + ", " + Count(s.RespawnSeconds, "second") + " to respawn.",
            mercsOnly ? $"{Count(s.ScoreLimit, "kill")} to win. Mercenaries have {Lives(s.MercLives)}." : $"Spies have {Lives(s.SpyLives)}, mercenaries {Lives(s.MercLives)}.",
        };
        if (preset.HasMap && s.Mode == EGameMode.GM_DiskHunt) lines.Add($"{Count(s.DisksToWin, "disk")} to take of {s.Disks}.");
        if (preset.PlayersChosen) lines.Add($"Up to {s.MaxPlayers} players.");
        if (s.Bots != BotFill.Off) lines.Add(SessionDraft.Bots(s));
        if (preset.Bots.Customized.Count > 0) lines.Add(Count(preset.Bots.Customized.Count, "customized bot") + ".");
        if (s.Practice) lines.Add("Practice: endless lives, no stats.");
        if (s.Alternate.On) lines.Add($"Alternate rules: {Count(s.Alternate.SpyGadgetCount, "gadget")} for each spy, {s.Alternate.MercGadgetCount} for each mercenary.");
        if (s.Revenge) lines.Add("Return match with the sides swapped.");
        else if (s.GamesInARow > 1) lines.Add($"{s.GamesInARow} matches in a row.");
        if (s.RandomMap) lines.Add("A random map comes next.");
        if (preset.Plan.Playlist.Entries.Count > 0) lines.Add(Playlist(preset.Plan.Playlist) + (preset.Plan.Playlist.On ? "." : ", off."));
        if (!preset.Plan.KeepRules) lines.Add("Every map brings its own rules.");
        return lines;
    }

    /// <summary>"Map playlist of 5 maps".</summary>
    public static string Playlist(HostPlaylist playlist)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        return "Map playlist of " + Count(playlist.Entries.Count, "map");
    }

    /// <summary>The value of the playlist's row in the rules.</summary>
    public static string PlaylistValue(HostPlaylist playlist)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        return playlist.On ? Count(playlist.Entries.Count, "map") : "Off";
    }

    /// <summary>What an import did.</summary>
    public static string Tell(PresetImport result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var said = new List<string>
        {
            result.Added.Count switch { 0 => "No presets added.", 1 => $"\"{result.Added[0]}\" added.", int n => n + " presets added." },
        };
        if (result.Renamed > 0) said.Add(result.Renamed == 1 ? "One has a new name because you have a preset with its name." : result.Renamed + " have new names because you have presets with theirs.");
        if (result.Known > 0) said.Add(result.Known == 1 ? "One is in your presets already." : result.Known + " are in your presets already.");
        if (result.NoRoom > 0) said.Add($"{result.NoRoom} did not fit. {SessionPresetLibrary.MaxPresets} presets are the most.");
        return string.Join(' ', said);
    }

    internal static string Count(int n, string one) => string.Create(CultureInfo.InvariantCulture, $"{n} {one}{(n == 1 ? "" : "s")}");

    private static string Lives(int lives) => lives switch { 0 => "endless lives", 1 => "1 life", _ => string.Create(CultureInfo.InvariantCulture, $"{lives} lives") };
}
