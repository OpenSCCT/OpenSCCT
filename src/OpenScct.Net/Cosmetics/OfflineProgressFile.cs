using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace OpenScct.Net.Cosmetics;

/// <summary>
/// The offline record's file. Writes replace it whole, a reset first copies it aside, and a file that cannot be read
/// is copied aside before a new one takes its place, so no progress is ever thrown away.
/// </summary>
public sealed class OfflineProgressFile(string path)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public string FilePath { get; } = Path.GetFullPath(path);

    /// <summary>The record, or null when there is none yet or the file is unreadable (kept as a backup, named in <paramref name="problem"/>).</summary>
    public OfflineProgress? Load(out string? problem)
    {
        problem = null;
        if (!File.Exists(FilePath))
        {
            return null;
        }

        try
        {
            if (JsonSerializer.Deserialize<OfflineProgress>(File.ReadAllBytes(FilePath), Json) is { Version: OfflineProgress.CurrentVersion } record &&
                IsComplete(record))
            {
                return record;
            }

            problem = "The offline progress file is from another version of the game or damaged.";
        }
        catch (JsonException e)
        {
            problem = "The offline progress file is damaged: " + e.Message;
        }

        problem += " It was kept as " + Path.GetFileName(Backup("unreadable")) + ".";
        return null;
    }

    private static bool IsComplete(OfflineProgress r) =>
        r is { Stats: not null, Feats: not null, Maps: not null, Earned: not null, Recent: not null, Rounds: not null, FreeUnlocks: not null,
            Spy: not null, Merc: not null, Xp: >= 0, TotalXp: >= 0, Prestige: >= 0 and <= ProgressionK.MaxPrestige } &&
        r.Maps.All(m => m?.Map is not null) && !r.Rounds.Contains(null!) && !r.FreeUnlocks.Contains(null!) &&
        !r.Spy.Contains(null) && !r.Merc.Contains(null);

    public void Save(OfflineProgress record)
    {
        ArgumentNullException.ThrowIfNull(record);
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string temporary = FilePath + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, record, Json);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, FilePath, overwrite: true);
    }

    /// <summary>Copies the file beside itself under a new name; returns the copy's path.</summary>
    public string Backup(string reason)
    {
        string stem = Path.Combine(Path.GetDirectoryName(FilePath)!, Path.GetFileNameWithoutExtension(FilePath)) + "." + reason + "-" +
            DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string copy = stem + ".json";
        for (int n = 2; File.Exists(copy); n++)
        {
            copy = stem + "-" + n.ToString(CultureInfo.InvariantCulture) + ".json";
        }

        File.Copy(FilePath, copy);
        return copy;
    }

    /// <summary>
    /// Starts the record again after a backup: no progress, no offline unlocks, the retail look. The history is not
    /// counted a second time. Throws and changes nothing when the backup cannot be written.
    /// </summary>
    public OfflineProgress Reset(OfflineProgress current)
    {
        Save(current);
        Backup("before-reset");
        var fresh = new OfflineProgress { HistoryImported = true };
        Save(fresh);
        return fresh;
    }
}
