using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenScct.Maps;

/// <summary>A downloaded map as <c>installed.json</c> keeps it.</summary>
public sealed class InstalledMap
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("commit")]
    public string Commit { get; set; } = string.Empty;

    [JsonPropertyName("fingerprint")]
    public string Fingerprint { get; set; } = string.Empty;

    [JsonPropertyName("codes")]
    public List<string> Codes { get; set; } = [];

    [JsonPropertyName("files")]
    public List<MapFile> Files { get; set; } = [];

    [JsonPropertyName("installedAt")]
    public DateTimeOffset InstalledAt { get; set; }

    /// <summary>
    /// Whether the packages the map imports were looked for when it was downloaded. The Maps window offers older
    /// downloads as an update.
    /// </summary>
    [JsonPropertyName("dependenciesChecked")]
    public bool DependenciesChecked { get; set; }

    /// <summary>Packages the map imports that neither the player's install nor the map repository has.</summary>
    [JsonPropertyName("missingPackages")]
    public List<string> MissingPackages { get; set; } = [];
}

/// <summary>
/// The maps a player downloaded from the SCCT-Maps repository, under <c>%LOCALAPPDATA%\OpenSCCT\maps</c>:
/// <code>
/// installed.json   the downloaded maps and the files each one brought
/// game\            their files, laid out like an install (Packages\Maps, Packages\Textures, ..., System\_PC_)
/// downloads\       files being downloaded
/// </code>
/// Older launchers wrote these files. Maps now come as content packs, so this only reads them.
/// </summary>
public sealed class MapLibrary
{
    public const string ManifestName = "installed.json";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public MapLibrary(string root)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        Root = Path.GetFullPath(root);
    }

    /// <summary>Where the launcher keeps downloaded maps: %LOCALAPPDATA%\OpenSCCT\maps.</summary>
    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenSCCT", "maps");

    public string Root { get; }

    /// <summary>The folder passed to the content builder as --addons.</summary>
    public string GameFolder => Path.Combine(Root, "game");

    public string DownloadsFolder => Path.Combine(Root, "downloads");

    public string ManifestPath => Path.Combine(Root, ManifestName);

    /// <summary>The downloaded maps, by name.</summary>
    public IReadOnlyList<InstalledMap> Installed()
    {
        try
        {
            if (File.Exists(ManifestPath))
            {
                List<InstalledMap> maps = JsonSerializer.Deserialize<List<InstalledMap>>(File.ReadAllText(ManifestPath), Json) ?? [];
                return maps.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Treated as none; the files stay.
        }

        return [];
    }

    public InstalledMap? Find(string id) => Installed().FirstOrDefault(m => m.Id == id);

    /// <summary>
    /// Changes when a map is downloaded, updated or removed, so the launcher knows to prepare the game files again.
    /// Empty when there are none.
    /// </summary>
    public string Fingerprint()
    {
        IReadOnlyList<InstalledMap> maps = Installed();
        return maps.Count == 0
            ? string.Empty
            : MapPaths.Fingerprint(maps.Select(m => m.Id + ":" + m.Fingerprint));
    }
}
