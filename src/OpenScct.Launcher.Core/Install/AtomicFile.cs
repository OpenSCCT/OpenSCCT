using System;
using System.IO;
using System.Text;
using System.Threading;

namespace OpenScct.Launcher.Install;

/// <summary>Writes a small file so readers see either the old or the new content, never half of it.</summary>
public static class AtomicFile
{
    /// <summary>
    /// A rename that waits up to three seconds for a virus scanner, which reads every new file, to let go. Not for the UI
    /// thread.
    /// </summary>
    public static void MovePatiently(string from, string to, bool overwrite = false)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(from, to, overwrite);
                return;
            }
            catch (Exception ex) when (attempt < 30 && ex is (IOException or UnauthorizedAccessException) && ex is not (FileNotFoundException or DirectoryNotFoundException))
            {
                Thread.Sleep(100);
            }
        }
    }

    public static void WriteAllText(string path, string content) => WriteAllBytes(path, Encoding.UTF8.GetBytes(content));

    public static void WriteAllBytes(string path, byte[] content)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(content);
        string full = Path.GetFullPath(path);
        string dir = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(dir);
        string temp = Path.Combine(dir, "." + Path.GetFileName(full) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }

            // Same-volume rename: NTFS replaces the name in one step.
            File.Move(temp, full, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }
}
