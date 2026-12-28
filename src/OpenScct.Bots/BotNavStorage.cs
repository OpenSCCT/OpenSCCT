using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenScct.Bots;

/// <summary>
/// The bots' navigation on disk: the graphs this PC built (<see cref="AiNavCache.DefaultDirectory"/>) and the packs
/// downloaded into <c>bot-nav/</c> of the packs folder. All of it can be made or downloaded again.
/// </summary>
public static class BotNavStorage
{
    /// <summary>How much room the navigation files take.</summary>
    public static long Bytes(string cacheFolder, string packsFolder)
    {
        long total = 0;
        foreach (FileInfo file in Files(cacheFolder, packsFolder))
        {
            try { total += file.Length; }
            catch (IOException) { } // Gone since it was listed.
        }

        return total;
    }

    /// <summary>Deletes the navigation files and nothing else beside them. Returns how many are in use and stayed.</summary>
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
        // An empty cache folder means graphs are kept in memory only.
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
