using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenScct.Bots;

/// <summary>
/// The bots' navigation files on disk, built on this PC or downloaded into <c>bot-nav/</c> of the packs folder. All of
/// them can be built or downloaded again.
/// </summary>
public static class BotNavStorage
{
    /// <summary>Size of the navigation files in bytes.</summary>
    public static long Bytes(string cacheFolder, string packsFolder)
    {
        long total = 0;
        foreach (FileInfo file in Files(cacheFolder, packsFolder))
        {
            try { total += file.Length; }
            catch (IOException) { } // Deleted since it was listed.
        }

        return total;
    }

    /// <summary>Deletes the navigation files. Returns how many stayed because they are in use.</summary>
    public static int Clear(string cacheFolder, string packsFolder)
    {
        int inUse = 0;
        foreach (FileInfo file in Files(cacheFolder, packsFolder))
        {
            try { file.Delete(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { inUse++; }
        }

        return inUse;
    }

    private static List<FileInfo> Files(string cacheFolder, string packsFolder)
    {
        var files = new List<FileInfo>();
        // An empty cache folder means a memory-only cache.
        if (cacheFolder.Length > 0) Add(cacheFolder, name => name.EndsWith(".svmnav", StringComparison.OrdinalIgnoreCase) ||
            (name.Contains(".svmnav", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)));
        if (packsFolder.Length > 0) Add(Path.Combine(packsFolder, "bot-nav"), name => name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        return files;

        void Add(string folder, Func<string, bool> wanted)
        {
            var directory = new DirectoryInfo(folder);
            if (directory.Exists) files.AddRange(directory.EnumerateFiles().Where(f => wanted(f.Name)));
        }
    }
}
