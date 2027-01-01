using System;
using System.IO;
using System.Linq;
using OpenScct.Maps;
using OpenScct.Server.Online;
using OpenScctGame.Controls;

namespace OpenScctGame.Online;

/// <summary>
/// Maps an older launcher downloaded from the SCCT-Maps repository: where they are and where a hosted map came from
/// (docs/ONLINE.md). <see cref="ContentPacks"/> fetches today's packs.
/// </summary>
public static class MapDownloads
{
    /// <summary>The downloaded maps folder (the launcher's, or <c>--svm-map-downloads=</c>).</summary>
    public static string LibraryRoot { get; private set; } = MapLibrary.DefaultRoot;

    /// <summary>The player's original game folder (Packages, System).</summary>
    public static string GameRoot { get; private set; } = InputBindings.GameRoot(null);

    public static MapLibrary Library => new(LibraryRoot);

    /// <summary>Set once at start from the command line.</summary>
    public static void Configure(LaunchOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        LibraryRoot = string.IsNullOrWhiteSpace(options.MapsRoot) ? MapLibrary.DefaultRoot : Path.GetFullPath(options.MapsRoot);
        GameRoot = InputBindings.GameRoot(options.GameRoot);
    }

    /// <summary>The download <paramref name="map"/> came from. Null when the install has its own copy.</summary>
    public static MapSourceInfo? SourceOf(string map)
    {
        if (string.IsNullOrEmpty(map) || File.Exists(Path.Combine(GameRoot, "Packages", "Maps", map + ".sdc")))
        {
            return null;
        }

        InstalledMap? installed = Library.Installed()
            .FirstOrDefault(m => m.Codes.Any(c => string.Equals(c, map, StringComparison.OrdinalIgnoreCase)));
        return installed is { Commit.Length: 40 } ? new MapSourceInfo(installed.Id, installed.Commit, installed.Fingerprint) : null;
    }
}
