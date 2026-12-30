using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace OpenScct.Server.Online;

/// <summary>
/// The session presets' file, kept as <see cref="BotProfileFile"/> keeps the bot profiles: a write replaces it whole, and a
/// file that cannot be read, or that holds something this version would lose, is copied aside before a new one takes its place.
/// </summary>
public sealed class SessionPresetFile(string path)
{
    private const int Version = 1;
    private const long MaxBytes = 8 * 1024 * 1024;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public string FilePath { get; } = Path.GetFullPath(path);

    private sealed record Stored(int Version, List<string?>? Presets);

    /// <summary>The presets, or null when there is no file or it is unreadable (kept as a copy, named in <paramref name="problem"/>).</summary>
    public SessionPresetLibrary? Load(out string? problem)
    {
        problem = null;
        if (!File.Exists(FilePath)) return null;
        try
        {
            if (new FileInfo(FilePath).Length <= MaxBytes && JsonSerializer.Deserialize<Stored>(File.ReadAllBytes(FilePath), Json) is { Version: Version, Presets: { } stored })
            {
                SessionPresetLibrary library = SessionPresetLibrary.From(stored.Select(t => SessionPreset.Parse(t)).OfType<SessionPreset>());
                if (!library.Presets.Select(p => p.ToText()).SequenceEqual(stored))
                {
                    problem = "Some session presets use things this version of the game does not have. The file as it was is kept as " + SetAside(move: false) + ".";
                    Save(library); // So that the next start does not copy it again.
                }

                return library;
            }
        }
        catch (JsonException)
        {
            // Told below, like any other file that does not hold presets.
        }

        problem = "The session presets file is damaged or from another version of the game. It is kept as " + SetAside(move: true) + ".";
        return null;
    }

    public void Save(SessionPresetLibrary library)
    {
        ArgumentNullException.ThrowIfNull(library);
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string temporary = FilePath + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, new Stored(Version, [.. library.Presets.Select(p => p.ToText())]), Json);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, FilePath, overwrite: true);
    }

    /// <summary>Copies the file beside itself, or moves it there when it is of no use. Returns the new name.</summary>
    private string SetAside(bool move)
    {
        string stem = Path.Combine(Path.GetDirectoryName(FilePath)!, Path.GetFileNameWithoutExtension(FilePath)) + ".unreadable-" +
            DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string copy = stem + ".json";
        for (int n = 2; File.Exists(copy); n++) copy = stem + "-" + n.ToString(CultureInfo.InvariantCulture) + ".json";
        if (move) File.Move(FilePath, copy);
        else File.Copy(FilePath, copy);
        return Path.GetFileName(copy);
    }
}
