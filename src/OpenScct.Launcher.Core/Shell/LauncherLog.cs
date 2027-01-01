using System;
using System.Globalization;
using System.IO;
using System.Threading;

namespace OpenScct.Launcher.Shell;

/// <summary>The technical side of what the player reads in plain words. Writing it never fails the launcher.</summary>
internal sealed class LauncherLog(string folder, TimeProvider time)
{
    private const long Limit = 1_000_000;
    private readonly Lock _gate = new();

    public string File { get; } = Path.Combine(folder, "launcher.log");

    public void Write(string what, Exception problem) => Write(what + ": " + problem);

    public void Write(string text)
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(folder);
                if (new FileInfo(File) is { Exists: true, Length: > Limit }) System.IO.File.Move(File, File + ".old", overwrite: true);
                System.IO.File.AppendAllText(File, time.GetUtcNow().ToString("yyyy-MM-dd HH:mm:ss'Z' ", CultureInfo.InvariantCulture) + text + Environment.NewLine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
            {
                // No log then.
            }
        }
    }
}
