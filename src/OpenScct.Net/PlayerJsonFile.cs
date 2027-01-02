using System;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace OpenScct.Net;

/// <summary>Writes the JSON files that hold a player's own data, and names the copies kept beside them.</summary>
public static class PlayerJsonFile
{
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>Replaces the file whole, so that a crash never leaves half a file.</summary>
    public static void Write<T>(string path, T content)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, content, Json);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>A free path beside the file for a copy of it, with the reason and the time in its name.</summary>
    public static string CopyPath(string path, string reason)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        string stem = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path)) + "." + reason + "-" +
            DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string copy = stem + ".json";
        for (int n = 2; File.Exists(copy); n++) copy = stem + "-" + n.ToString(CultureInfo.InvariantCulture) + ".json";
        return copy;
    }
}
