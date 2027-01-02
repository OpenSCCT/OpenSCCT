using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace OpenScct.Net.Cosmetics;

/// <summary>
/// The offline record's file. Writes replace it whole. A reset, or a file that cannot be read, is copied aside first so
/// no progress is lost.
/// </summary>
public sealed class OfflineProgressFile(string path)
{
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
            if (JsonSerializer.Deserialize<OfflineProgress>(File.ReadAllBytes(FilePath), PlayerJsonFile.Json) is { Version: OfflineProgress.CurrentVersion } record &&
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
        PlayerJsonFile.Write(FilePath, record);
    }

    /// <summary>Copies the file beside itself under a new name; returns the copy's path.</summary>
    public string Backup(string reason)
    {
        string copy = PlayerJsonFile.CopyPath(FilePath, reason);
        File.Copy(FilePath, copy);
        return copy;
    }

    /// <summary>
    /// Starts the record again after a backup: no progress, no offline unlocks, the retail look. The history is not
    /// counted again. Throws and changes nothing when the backup cannot be written.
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
