using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace OpenScct.Server.Online;

/// <summary>
/// The bot profile library's file. A write replaces it whole. A file that cannot be read, or that holds something this
/// version would lose, is copied aside before a new one takes its place.
/// </summary>
public sealed class BotProfileFile(string path)
{
    private const int Version = 1;
    private const long MaxBytes = 4 * 1024 * 1024;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public string FilePath { get; } = Path.GetFullPath(path);

    private sealed record Stored(int Version, List<StoredProfile?>? Profiles);

    private sealed record StoredProfile(string? Title, string? Bot);

    /// <summary>The library, or null when there is no file or it is unreadable (kept as a copy, named in <paramref name="problem"/>).</summary>
    public BotProfileLibrary? Load(out string? problem)
    {
        problem = null;
        if (!File.Exists(FilePath)) return null;
        try
        {
            if (new FileInfo(FilePath).Length <= MaxBytes && JsonSerializer.Deserialize<Stored>(File.ReadAllBytes(FilePath), Json) is { Version: Version, Profiles: { } stored })
            {
                SavedBotProfile[] profiles = stored.Select(p => BotProfile.Parse(p?.Bot) is { } bot ? new SavedBotProfile(p!.Title, bot) : null)
                    .OfType<SavedBotProfile>().ToArray();
                BotProfileLibrary library = BotProfileLibrary.From(profiles);
                if (library.Profiles.Count < stored.Count || !profiles.Select(p => p.Bot.ToText()).SequenceEqual(stored.Select(p => p!.Bot)))
                {
                    problem = "Some saved bot profiles use things this version of the game does not have. The file as it was is kept as " + SetAside(move: false) + ".";
                    Save(library); // So that the next start does not copy it again.
                }

                return library;
            }
        }
        catch (JsonException)
        {
            // Told below, like any other file that is not a library.
        }

        problem = "The bot profiles file is damaged or from another version of the game. It is kept as " + SetAside(move: true) + ".";
        return null;
    }

    public void Save(BotProfileLibrary library)
    {
        ArgumentNullException.ThrowIfNull(library);
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string temporary = FilePath + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, new Stored(Version, library.Profiles.Select(p => (StoredProfile?)new StoredProfile(p.Title, p.Bot.ToText())).ToList()), Json);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, FilePath, overwrite: true);
    }

    /// <summary>Copies the file beside itself, or moves it there when it is of no use; returns the new name.</summary>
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
