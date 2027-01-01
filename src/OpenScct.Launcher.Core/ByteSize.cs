using System.Globalization;

namespace OpenScct.Launcher;

/// <summary>Sizes and speeds as both launchers show them: decimal megabytes, as GitHub and most download pages count.</summary>
public static class ByteSize
{
    public const double Megabyte = 1_000_000;

    /// <summary>"12.3 MB".</summary>
    public static string Mb(double bytes) => (bytes / Megabyte).ToString("0.0", CultureInfo.CurrentCulture) + " MB";

    /// <summary>"12 MB", for sizes where a decimal only distracts.</summary>
    public static string WholeMb(double bytes) => (bytes / Megabyte).ToString("0", CultureInfo.CurrentCulture) + " MB";

    /// <summary>"128.0 MB of 304.0 MB  12.0 MB/s"; the speed only when it is known, the total only when there is one.</summary>
    public static string Progress(long received, long total, double bytesPerSecond) =>
        (total > 0 ? $"{Mb(received)} of {Mb(total)}" : Mb(received)) + (bytesPerSecond > 0 ? $"  {Mb(bytesPerSecond)}/s" : string.Empty);
}
