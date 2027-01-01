using System;
using System.IO;

namespace OpenScct.Launcher.Update;

/// <summary>The free disk space check every install makes before it writes a build.</summary>
internal static class DiskSpace
{
    /// <summary>
    /// Throws <see cref="UpdateRejectedException"/> when the drive of <paramref name="path"/> has less than
    /// <paramref name="needed"/> bytes free. Skipped when the free space cannot be read.
    /// </summary>
    /// <param name="probe">Test hook: the free bytes of a path's drive, or null when unknown; null uses the drive's.</param>
    public static void Ensure(string path, long needed, Func<string, long?>? probe = null)
    {
        long? free = (probe ?? Free)(path);
        if (free is long bytes && bytes < needed)
        {
            throw new UpdateRejectedException(
                $"Not enough free disk space for this update: it needs {ByteSize.WholeMb(needed)} and {ByteSize.WholeMb(bytes)} is free.");
        }
    }

    private static long? Free(string path)
    {
        try
        {
            string? at = Measured(path, OperatingSystem.IsWindows());
            return string.IsNullOrEmpty(at) ? null : new DriveInfo(at).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// What to ask for the free space of <paramref name="path"/>: its drive on Windows. Elsewhere every path starts at "/",
    /// which may be another disk than the player's home, so the nearest folder that exists is asked instead.
    /// </summary>
    internal static string? Measured(string path, bool windows)
    {
        string full = Path.GetFullPath(path);
        if (windows)
        {
            return Path.GetPathRoot(full);
        }

        string? folder = full;
        while (folder is not null && !Directory.Exists(folder))
        {
            folder = Path.GetDirectoryName(folder);
        }

        return folder;
    }
}
