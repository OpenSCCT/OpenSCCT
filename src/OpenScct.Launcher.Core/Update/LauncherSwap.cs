using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using OpenScct.Launcher.Versioning;
using OpenScct.Launcher.Install;

namespace OpenScct.Launcher.Update;

/// <summary>
/// Replaces the launcher's own exe. The verified new exe is staged as <c>&lt;exe&gt;.new</c>. On restart the running exe
/// gets a second name, <c>&lt;exe&gt;.old</c>, the new one takes the first name and is started, and that new process
/// deletes the .old file. A running exe can lose a name on Windows too, as long as it keeps another. So there is a
/// launcher under the usual name at every moment. A disk without hard links needs two renames instead, and a swap cut
/// short between them is finished the next time the launcher starts. The staged exe's version is kept beside it
/// in <c>&lt;exe&gt;.new.version</c>.
/// </summary>
public sealed class LauncherSwap
{
    private readonly LauncherPlatform _platform;
    private string? _swappedVersion;

    public LauncherSwap(string exePath, LauncherPlatform? platform = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(exePath);
        ExePath = Path.GetFullPath(exePath);
        _platform = platform ?? LauncherPlatform.Current;
    }

    public string ExePath { get; }

    public string NewPath => ExePath + ".new";

    public string OldPath => ExePath + ".old";

    /// <summary>Another name for the old exe, for the rare case that <see cref="OldPath"/> is taken by a link that cannot go.</summary>
    private string SparePath => ExePath + ".old2";

    /// <summary>Off in tests, for a disk without hard links.</summary>
    internal bool UseLinks { get; set; } = true;

    public string VersionPath => NewPath + ".version";

    public bool HasStaged => File.Exists(NewPath);

    /// <summary>The staged launcher's version, or null when there is none or nothing says which it is.</summary>
    public SemVersion? StagedVersion()
    {
        if (!HasStaged)
        {
            return null;
        }

        if (SemVersion.TryParse(ReadVersion(), out SemVersion? version))
        {
            return version;
        }

        // Staged by a launcher that did not write the version down yet. A Windows exe says it itself.
        try
        {
            return SemVersion.TryParse(FileVersionInfo.GetVersionInfo(NewPath).ProductVersion, out version) ? version : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Deletes a staged launcher that is not newer than the running one: the player replaced the exe by hand, and a restart
    /// into the staged one would be a step back. One of unknown version goes too; the next check stages it again if it is
    /// newer. Call at start. Never throws.
    /// </summary>
    public void DiscardStale(SemVersion? running)
    {
        if (running is null || !HasStaged || StagedVersion() > running)
        {
            return;
        }

        try
        {
            File.Delete(NewPath);
            File.Delete(VersionPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A scanner holds it: the next start tries again.
        }
    }

    private string? ReadVersion()
    {
        try
        {
            return File.Exists(VersionPath) ? File.ReadAllText(VersionPath).Trim() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Copies a verified download next to the exe, over one staged earlier. Throws when the launcher folder is not writable.
    /// </summary>
    public void Stage(string verifiedFile, SemVersion? version = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(verifiedFile);
        string temp = NewPath + ".tmp";
        File.Copy(verifiedFile, temp, overwrite: true);
        _platform.MakeExecutable(temp);
        // Without the old version's name first: a stop in between leaves an unknown version, never a wrong one.
        File.Delete(VersionPath);
        AtomicFile.MovePatiently(temp, NewPath, overwrite: true);
        if (version is not null)
        {
            File.WriteAllText(VersionPath, version.ToString());
        }
    }

    /// <summary>
    /// Where the staged exe goes. A launcher still under an old versioned name (<c>OpenSCCT.Launcher-0.8.0-win-x64.exe</c>)
    /// takes the plain name <c>OpenSCCT.Launcher.exe</c>; any other name (a player's own, or the plain one) is kept, as
    /// is the old name when a file already has the plain one.
    /// </summary>
    public string TargetPath()
    {
        string name = Path.GetFileName(ExePath);
        bool versionedName = name.StartsWith(ReleasePicker.LauncherPrefix, StringComparison.OrdinalIgnoreCase)
            && name.EndsWith("-" + _platform.RuntimeIdentifier + _platform.ExecutableSuffix, StringComparison.OrdinalIgnoreCase);
        if (!versionedName)
        {
            return ExePath;
        }

        string target = Path.Combine(Path.GetDirectoryName(ExePath)!, _platform.LauncherFileName);
        return File.Exists(target) ? ExePath : target;
    }

    /// <summary>
    /// Run by a launcher just started after an update: renames its own exe (Windows allows renaming a running exe) to
    /// <see cref="TargetPath"/>, for an update done by an older launcher that kept a versioned name. Never throws;
    /// returns the exe's path afterwards (unchanged when the name stays).
    /// </summary>
    public string RenameToPlainName()
    {
        string target = TargetPath();
        if (string.Equals(target, ExePath, StringComparison.OrdinalIgnoreCase))
        {
            return ExePath;
        }

        try
        {
            LoadBundledAssemblies();
            File.Move(ExePath, target);
            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ExePath;
        }
    }

    /// <summary>
    /// Puts the staged exe in place, under <see cref="TargetPath"/>. Returns the path to start; the
    /// caller starts it and exits, or calls <see cref="Undo"/> when it does not start.
    /// </summary>
    public string Swap()
    {
        if (!HasStaged)
        {
            throw new InvalidOperationException("No launcher update is staged.");
        }

        string target = TargetPath();
        File.Delete(OldPath);
        File.Delete(SparePath);
        LoadBundledAssemblies();
        _swappedVersion = ReadVersion();
        if (!UseLinks || !Replace(target))
        {
            // Only where one step is not possible, such as a disk without hard links: a crash between these two renames
            // leaves no launcher under its usual name. Nothing can then start and repair it, so the player has to rename
            // the .new or the .old file.
            string aside = File.Exists(OldPath) ? SparePath : OldPath;
            AtomicFile.MovePatiently(ExePath, aside);
            try
            {
                AtomicFile.MovePatiently(NewPath, target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AtomicFile.MovePatiently(aside, ExePath);
                throw;
            }
        }

        TryDelete(VersionPath);
        return target;
    }

    /// <summary>
    /// Puts the staged exe at <paramref name="target"/> in one step and keeps the old one as <see cref="OldPath"/>. False
    /// when this disk or system cannot do it. The launcher is then still under its own name.
    /// </summary>
    private bool Replace(string target)
    {
        try
        {
            File.CreateHardLink(OldPath, ExePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }

        try
        {
            AtomicFile.MovePatiently(NewPath, target, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // An older Windows can refuse to take any name from a running exe, this one too. It goes at the next start.
            TryDelete(OldPath);
            return false;
        }

        // A launcher with an old versioned name leaves that name behind. Until now it could still be started.
        if (!string.Equals(ExePath, target, StringComparison.OrdinalIgnoreCase))
        {
            TryDelete(ExePath);
        }

        return true;
    }

    /// <summary>
    /// Takes back a <see cref="Swap"/> whose new exe (<paramref name="target"/>) did not start: this launcher gets its
    /// name back and the new exe is staged again, so the player can try once more.
    /// </summary>
    public void Undo(string target)
    {
        ArgumentException.ThrowIfNullOrEmpty(target);
        if (!File.Exists(OldPath))
        {
            return;
        }

        try
        {
            // The new exe gets its staged name back first, then the old one takes its place in one step.
            File.Delete(NewPath);
            File.CreateHardLink(NewPath, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            AtomicFile.MovePatiently(target, NewPath, overwrite: true);
        }

        AtomicFile.MovePatiently(OldPath, ExePath, overwrite: true);
        if (!string.Equals(target, ExePath, StringComparison.OrdinalIgnoreCase))
        {
            TryDelete(target);
        }

        if (_swappedVersion is not null)
        {
            File.WriteAllText(VersionPath, _swappedVersion);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A version file is rewritten with the next staged exe. An exe left over goes at the next start.
        }
    }

    /// <summary>
    /// Loads every assembly this process can still need. A single-file exe reads them on first use from the path it was
    /// started from. After a rename that path is another file or none, and each later load fails.
    /// </summary>
    private static void LoadBundledAssemblies()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var waiting = new Queue<Assembly>(AppDomain.CurrentDomain.GetAssemblies());
        while (waiting.TryDequeue(out Assembly? assembly))
        {
            foreach (AssemblyName name in assembly.GetReferencedAssemblies())
            {
                if (!seen.Add(name.FullName))
                {
                    continue;
                }

                try
                {
                    waiting.Enqueue(Assembly.Load(name));
                }
                catch (Exception ex) when (ex is IOException or BadImageFormatException)
                {
                    // An optional reference that is not shipped: nothing can use it later either.
                }
            }
        }
    }

    /// <summary>
    /// Run at start: finishes a swap that stopped half-way and removes the old exe once the process
    /// that ran it has exited. Never throws; a file still locked is removed on a later start.
    /// </summary>
    public void CleanupAfterStart(TimeSpan waitForOldProcess)
    {
        try
        {
            if (!File.Exists(ExePath) && File.Exists(NewPath))
            {
                File.Move(NewPath, ExePath);
                TryDelete(VersionPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        // The old exe is this one's .old, or, after an update that renamed a versioned launcher to the plain name, the
        // versioned name's .old in the same folder.
        string[] olds;
        try
        {
            olds = Directory.GetFiles(Path.GetDirectoryName(ExePath)!, ReleasePicker.LauncherPrefix + "*-" + _platform.RuntimeIdentifier + _platform.ExecutableSuffix + ".old*");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            olds = [];
        }

        DateTime until = DateTime.UtcNow + waitForOldProcess;
        foreach (string old in olds.Append(OldPath).Append(SparePath).Distinct(_platform.PathComparer))
        {
            while (File.Exists(old))
            {
                try
                {
                    File.Delete(old);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (DateTime.UtcNow >= until)
                    {
                        return;
                    }

                    Thread.Sleep(200);
                }
            }
        }
    }

    /// <summary>Whether the launcher can replace itself where it is (not under a read-only Program Files folder).</summary>
    public bool CanWriteFolder()
    {
        string probe = Path.Combine(Path.GetDirectoryName(ExePath)!, ".write-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
