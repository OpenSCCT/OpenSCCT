using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenScct.Launcher.Content;

public enum GameFilesSource
{
    None,

    /// <summary>Downloaded from OpenSCCT-Content, which can have newer files later.</summary>
    GitHub,

    /// <summary>Built from the player's Steam copy. Nothing replaces these files unless the player asks for it.</summary>
    Steam,
}

/// <summary>A download that was stopped. It goes on where it was.</summary>
/// <param name="Done">Packs and maps already complete, of <paramref name="Total"/>.</param>
/// <param name="Missing">The titles still to come; empty while the map list is not known.</param>
/// <param name="BytesLeft">What is still to be downloaded, or null while the map list is not known.</param>
public sealed record UnfinishedGameFiles(int Done, int Total, IReadOnlyList<string> Missing, long? BytesLeft);

/// <summary>Packs and base maps that OpenSCCT-Content has newer than the player.</summary>
public sealed record GameFilesUpdate(IReadOnlyList<string> Titles, long Bytes);

/// <summary>The state of the base game files, for a page or a button to show.</summary>
public sealed record GameFilesStatus(GameFilesSource Source, string? Root, string? SteamFolder, string? BuiltWith,
    UnfinishedGameFiles? Unfinished, GameFilesUpdate? Update)
{
    /// <summary>A complete set is there: the game can start, whatever else is going on.</summary>
    public bool Ready => Root is not null;
}

public enum GameFilesAction { ChooseSteamFolder, BuildFromSteam }

/// <summary>What the card about the game files says, and what its button does.</summary>
public sealed record GameFilesCard(string Heading, string Detail, string Button, GameFilesAction Action)
{
    /// <param name="steamFolder">The Steam copy the player chose or that was found, or null.</param>
    /// <param name="canBuild">The installed game has the converter.</param>
    public static GameFilesCard For(GameFilesStatus status, string? steamFolder, bool canBuild)
    {
        ArgumentNullException.ThrowIfNull(status);
        string? name = steamFolder is null ? null : Path.GetFileName(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(steamFolder)));
        bool build = steamFolder is not null && canBuild;
        string button = build ? status.Source == GameFilesSource.Steam ? "Rebuild from Steam" : "Build from Steam" : "Choose Steam folder";
        GameFilesAction action = build ? GameFilesAction.BuildFromSteam : GameFilesAction.ChooseSteamFolder;
        if (status.Source == GameFilesSource.Steam)
        {
            string built = status.BuiltWith is { Length: > 0 } and not "current" ? $"Built with version {status.BuiltWith}" : "Built on this PC";
            return new("Game files from your Steam copy", $"{built}. Updates from GitHub do not replace them. You can download the GitHub files in Settings instead.", button, action);
        }

        string detail = status switch
        {
            { Unfinished: { } u, Ready: false } => $"{u.Done} of {u.Total} downloads are complete. The rest continues where it stopped.",
            { Update: { } update } => $"{update.Titles.Count} of the game files have changed on GitHub.",
            { Ready: true } => "Maps, characters and sounds were downloaded from OpenSCCT-Content.",
            _ => "Maps, characters and sounds download from OpenSCCT-Content.",
        };
        string steam = name is null ? " To build them from your own Steam copy instead, choose its folder first."
            : canBuild ? $" You can build them from your Steam copy ({name}) instead."
            : $" Your Steam copy ({name}) was found. You can build from it once the game is installed.";
        return new("Game files from GitHub", detail + steam, button, action);
    }
}
