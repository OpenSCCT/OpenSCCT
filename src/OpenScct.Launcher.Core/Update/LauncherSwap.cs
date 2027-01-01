using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace OpenScct.Launcher.Update;

/// <summary>
/// Replaces the launcher's own exe. Windows lets a running exe be renamed but not overwritten: the new one is staged as
/// <c>&lt;exe&gt;.new</c>, and on restart the running one becomes <c>&lt;exe&gt;.old</c>, which the new process
/// deletes. An interrupted swap is finished or undone at the next start.
/// </summary>
public sealed class LauncherSwap
{
    private readonly LauncherPlatform _platform;

    public LauncherSwap(string exePath, LauncherPlatform? platform = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(exePath);
        ExePath = Path.GetFullPath(exePath);
        _platform = platform ?? LauncherPlatform.Current;
    }

    public string ExePath { get; }

    public string NewPath => ExePath + ".new";

    public string OldPath => ExePath + ".old";

    public bool HasStaged => File.Exists(NewPath);

    /// <summary>Copies a verified download next to the exe. Throws when the launcher folder is not writable.</summary>
    public void Stage(string verifiedFile)
    {
        ArgumentException.ThrowIfNullOrEmpty(verifiedFile);
        string temp = NewPath + ".tmp";
        File.Copy(verifiedFile, temp, overwrite: true);
        _platform.MakeExecutable(temp);
        File.Move(temp, NewPath, overwrite: true);
    }

    /// <summary>
    /// Where the staged exe goes. An old versioned name (<c>OpenSCCT.Launcher-0.8.0-win-x64.exe</c>) becomes
    /// <c>OpenSCCT.Launcher.exe</c> unless that file exists. Any other name is kept.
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
    /// Renames this running exe to <see cref="TargetPath"/>, for an update done by an older launcher that kept a
    /// versioned name. Never throws. Returns the exe's path afterwards.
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
    /// Puts the staged exe in place and returns the path to start. Call <see cref="Undo"/> when it does not start.
    /// </summary>
    public string Swap()
    {
        if (!HasStaged)
        {
            throw new InvalidOperationException("No launcher update is staged.");
        }

        string target = TargetPath();
        if (File.Exists(OldPath))
        {
            File.Delete(OldPath);
        }

        LoadBundledAssemblies();
        File.Move(ExePath, OldPath);
        try
        {
            File.Move(NewPath, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            File.Move(OldPath, ExePath);
            throw;
        }

        return target;
    }

    /// <summary>
    /// Takes back a <see cref="Swap"/> whose new exe did not start, and stages that exe again for another try.
    /// </summary>
    public void Undo(string target)
    {
        ArgumentException.ThrowIfNullOrEmpty(target);
        if (!File.Exists(OldPath))
        {
            return;
        }

        File.Move(target, NewPath, overwrite: true);
        File.Move(OldPath, ExePath);
    }

    /// <summary>
    /// Loads every assembly this process can still need. A single-file exe reads them on first use from the path it was
    /// started from, so loads fail after the rename.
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
    /// Run at start: finishes an interrupted swap and removes the old exe once its process has exited. Never throws. A
    /// file that is still locked is removed on a later start.
    /// </summary>
    public void CleanupAfterStart(TimeSpan waitForOldProcess)
    {
        try
        {
            if (!File.Exists(ExePath) && File.Exists(NewPath))
            {
                File.Move(NewPath, ExePath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        // The old exe is this one's .old, or a versioned name's .old after an update to the plain name.
        string[] olds;
        try
        {
            olds = Directory.GetFiles(Path.GetDirectoryName(ExePath)!, ReleasePicker.LauncherPrefix + "*-" + _platform.RuntimeIdentifier + _platform.ExecutableSuffix + ".old");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            olds = [];
        }

        DateTime until = DateTime.UtcNow + waitForOldProcess;
        foreach (string old in olds.Append(OldPath).Distinct(_platform.PathComparer))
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
