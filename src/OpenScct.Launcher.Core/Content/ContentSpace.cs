using System;
using System.IO;
using OpenScct.Launcher.Update;

namespace OpenScct.Launcher.Content;

/// <summary>A download would not fit on the disk. Nothing was fetched.</summary>
public sealed class ContentSpaceException(string message) : IOException(message);

/// <summary>Room for an archive and for its files beside it, before the download starts.</summary>
internal static class ContentSpace
{
    /// <summary>Unpacked maps take about 1.8 times their archive, the shared packs about 1.1 times.</summary>
    private const double MapGrowth = 2, SharedGrowth = 1.25;

    public static long Map(long size) => (long)(size * MapGrowth);

    public static long Shared(long size) => (long)(size * SharedGrowth);

    /// <param name="needed">Bytes the disk must take.</param>
    /// <param name="what">What needs them, as the message starts: "The map Aquarius".</param>
    /// <param name="probe">Test hook: the free bytes of a path's drive.</param>
    public static void Ensure(string folder, long needed, string what, Func<string, long?>? probe = null)
    {
        long? free = null;
        try
        {
            DiskSpace.Ensure(folder, needed, path => free = (probe ?? Free)(path));
        }
        catch (UpdateRejectedException)
        {
            throw new ContentSpaceException($"{what} needs about {Mb(needed)} of free disk space, and {Mb(free ?? 0)} is free. " +
                "Free some space and continue. Everything downloaded so far is kept.");
        }
    }

    private static string Mb(long bytes) => ByteSize.WholeMb(Math.Ceiling(bytes / ByteSize.Megabyte) * ByteSize.Megabyte);

    private static long? Free(string folder)
    {
        try
        {
            string? at = Path.GetFullPath(folder);
            while (at is not null && !Directory.Exists(at)) at = Path.GetDirectoryName(at);
            return at is null ? null : new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(at)! : at).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null; // A network share, for example: the download finds out.
        }
    }
}
