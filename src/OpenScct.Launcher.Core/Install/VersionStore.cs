using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using OpenScct.Launcher.Versioning;

namespace OpenScct.Launcher.Install;

/// <summary>
/// The installed game builds: one folder per version under versions\, a manifest naming the current and the
/// previous one. Installing never touches a version that is already there, so a running game keeps its files.
/// On Windows the current one is renamed to versions\current (<see cref="Settle"/>). A file in it names its version,
/// so an interrupted or refused rename leaves every build where this class still finds it.
/// </summary>
public sealed class VersionStore
{
    public static string GameExe => LauncherPlatform.Current.GameFileName;
    private string ExecutableName => _layout.Platform.GameFileName;
    private const string StagingPrefix = ".staging-";
    private const string TrashPrefix = ".trash-";
    private const string VersionMark = ".launcher-version";

    private readonly LauncherLayout _layout;
    private readonly TimeProvider _time;
    private readonly bool _keepPrevious;

    /// <param name="layout">Where the versions live.</param>
    /// <param name="time">The clock; the system's by default.</param>
    /// <param name="keepPrevious">Keep the previous version on disk for <see cref="Rollback"/>. Only a launcher that offers the rollback needs it.</param>
    public VersionStore(LauncherLayout layout, TimeProvider? time = null, bool keepPrevious = false)
    {
        ArgumentNullException.ThrowIfNull(layout);
        _layout = layout;
        _time = time ?? TimeProvider.System;
        _keepPrevious = keepPrevious;
    }

    public InstallManifest LoadManifest() => _lastManifest = InstallManifest.Load(_layout.Manifest);

    private InstallManifest? _lastManifest;

    /// <summary>
    /// The manifest for a question. While another program holds the file (a scanner, a backup) the last one read answers:
    /// the launcher asks all the time and must not fail over it. A change goes through <see cref="LoadManifest"/>, which
    /// does fail, so that nothing is overwritten.
    /// </summary>
    private InstallManifest ReadManifest()
    {
        try
        {
            return LoadManifest();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return _lastManifest ?? new InstallManifest();
        }
    }

    /// <summary>Every complete version folder, newest first.</summary>
    public IReadOnlyList<SemVersion> Installed()
    {
        if (!Directory.Exists(_layout.Versions))
        {
            return [];
        }

        var found = new List<SemVersion>();
        foreach (string dir in Directory.EnumerateDirectories(_layout.Versions))
        {
            string name = Path.GetFileName(dir);
            if (SemVersion.TryParse(name, out SemVersion? version)
                && string.Equals(version.ToString(), name, StringComparison.Ordinal)
                && !IsLink(dir)
                && File.Exists(Path.Combine(dir, ExecutableName)))
            {
                found.Add(version);
            }
        }

        if (InCurrentDir() is { } settled && !found.Contains(settled))
        {
            found.Add(settled);
        }

        found.Sort((a, b) => b.CompareTo(a));
        return found;
    }

    /// <summary>The version Play starts: the manifest's current if it is still complete, else the newest installed.</summary>
    public SemVersion? Current()
    {
        IReadOnlyList<SemVersion> installed = Installed();
        InstallManifest manifest = ReadManifest();
        if (SemVersion.TryParse(manifest.Current, out SemVersion? current) && installed.Contains(current))
        {
            return current;
        }

        return installed.Count > 0 ? installed[0] : null;
    }

    public SemVersion? Previous()
    {
        InstallManifest manifest = ReadManifest();
        return SemVersion.TryParse(manifest.Previous, out SemVersion? previous) && Installed().Contains(previous) ? previous : null;
    }

    public string ExePath(SemVersion version) => Path.Combine(DirOf(version), ExecutableName);

    /// <summary>Where <paramref name="version"/> is, or would be installed.</summary>
    public string DirOf(SemVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return InCurrentDir() == version ? _layout.CurrentDir : _layout.VersionDir(version.ToString());
    }

    /// <summary>The version of the complete build in versions\current, or null.</summary>
    private SemVersion? InCurrentDir()
    {
        try
        {
            string mark = Path.Combine(_layout.CurrentDir, VersionMark);
            return File.Exists(mark) && File.Exists(Path.Combine(_layout.CurrentDir, ExecutableName))
                && SemVersion.TryParse(File.ReadAllText(mark).Trim(), out SemVersion? version) ? version : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Moves the current version to versions\current, and the build that was there back to its own folder. Only call it
    /// with no game running. When a file is in use the build stays where it is and starts from there; the next call
    /// tries again. The version's own folder becomes a link to versions\current, since released Editors look for the game
    /// there. Nothing happens on Linux, where no permission hangs on the path.
    /// </summary>
    public void Settle()
    {
        if (_layout.Platform.IsLinux || Current() is not { } version)
        {
            return;
        }

        string own = _layout.VersionDir(version.ToString());
        if (InCurrentDir() == version)
        {
            LinkToCurrentDir(own);
            return;
        }

        try
        {
            File.WriteAllText(Path.Combine(own, VersionMark), version.ToString());
            if (Directory.Exists(_layout.CurrentDir))
            {
                string aside = TrashDir("current");
                if (InCurrentDir() is { } old)
                {
                    string oldDir = _layout.VersionDir(old.ToString());
                    RemoveLink(oldDir);
                    aside = Directory.Exists(oldDir) ? aside : oldDir;
                }

                MoveDirectory(_layout.CurrentDir, aside);
            }

            MoveDirectory(own, _layout.CurrentDir);
            LinkToCurrentDir(own);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Both builds are complete wherever they are now, and the manifest names the one to start.
        }
    }

    private void LinkToCurrentDir(string dir)
    {
        if (!OperatingSystem.IsWindows() || Directory.Exists(dir))
        {
            return;
        }

        try
        {
            Junction.Create(dir, _layout.CurrentDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Only the Editor's Play needs the link. The next start tries again.
        }
    }

    /// <summary>Whether <paramref name="dir"/> is a link to versions\current, and so no build of its own.</summary>
    private bool IsLink(string dir) => !_layout.Platform.IsLinux && new DirectoryInfo(dir).LinkTarget is { } target
        && Path.TrimEndingDirectorySeparator(target).Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(_layout.CurrentDir)), _layout.Platform.PathComparison);

    private void RemoveLink(string dir)
    {
        if (IsLink(dir))
        {
            Directory.Delete(dir);
        }
    }

    /// <summary>A rename that waits a moment for a virus scanner to let go of a new build.</summary>
    private static void MoveDirectory(string from, string to, int retries = 5)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Move(from, to);
                return;
            }
            catch (Exception ex) when (attempt < retries && ex is (IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(100);
            }
        }
    }

    private string TrashDir(string name) => Path.Combine(_layout.Versions, TrashPrefix + name + "-" + Guid.NewGuid().ToString("N")[..8]);

    public bool IsInstalled(SemVersion version) => !IsLink(DirOf(version)) && File.Exists(ExePath(version));

    /// <summary>
    /// The exe of a version is there and files it cannot start without are not, such as after a virus scanner. Only known for
    /// a published build, which carries a record of itself.
    /// </summary>
    public bool IsDamaged(SemVersion version)
    {
        string folder = DirOf(version);
        return MissesFiles(folder) || File.Exists(Path.Combine(folder, "openscct-build.json")) && (!File.Exists(Path.Combine(folder, "OpenSCCT.pck"))
            || !Directory.EnumerateDirectories(folder, "data_OpenScctGame_*").Any(d => File.Exists(Path.Combine(d, "OpenScct.Game.dll"))));
    }

    /// <summary>The names of the program files of a build, written when it is installed. A build from an older launcher has none.</summary>
    private const string FileRecord = ".openscct-files";

    private static readonly string[] ProgramFiles = [".exe", ".dll", ".pck", ".so", ".json"];

    private static void RecordFiles(string folder) => File.WriteAllLines(Path.Combine(folder, FileRecord), Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
        .Where(f => ProgramFiles.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)).Select(f => Path.GetRelativePath(folder, f)));

    private static bool MissesFiles(string folder)
    {
        string record = Path.Combine(folder, FileRecord);
        try { return File.Exists(record) ? File.ReadLines(record).Any(f => f.Length > 0 && !File.Exists(Path.Combine(folder, f))) : MissesListedFiles(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// .NET lists the assemblies of a published program in its .deps.json and refuses to start without one of them. That
    /// list stands in for the record. Of the native files only those of the runtime itself count: the others serve debuggers
    /// or single features.
    /// </summary>
    private static bool MissesListedFiles(string folder)
    {
        string? data = Directory.Exists(folder) ? Directory.EnumerateDirectories(folder, "data_OpenScctGame_*").FirstOrDefault() : null;
        string? list = data is null ? null : Directory.EnumerateFiles(data, "*.deps.json").FirstOrDefault();
        if (list is null) return false;
        HashSet<string> there = Directory.EnumerateFiles(data!).Select(f => Path.GetFileName(f)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(list));
            JsonElement root = document.RootElement;
            return root.GetProperty("targets").GetProperty(root.GetProperty("runtimeTarget").GetProperty("name").GetString()!).EnumerateObject()
                .SelectMany(library => Names(library.Value, "runtime").Concat(Names(library.Value, "native").Where(n => RuntimeFiles.Contains(Path.GetFileNameWithoutExtension(n)))))
                .Any(name => !there.Contains(name));
        }
        // A list that makes no sense says nothing about the files.
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentNullException) { return false; }

        // A published program has all of them in one folder, whatever path the package had.
        static IEnumerable<string> Names(JsonElement library, string kind) =>
            library.TryGetProperty(kind, out JsonElement files) ? files.EnumerateObject().Select(f => f.Name[(f.Name.LastIndexOf('/') + 1)..]) : [];
    }

    private static readonly string[] RuntimeFiles = ["coreclr", "clrjit", "hostfxr", "hostpolicy", "libcoreclr", "libclrjit", "libhostfxr", "libhostpolicy", "libSystem.Native"];

    /// <summary>
    /// Extracts a downloaded build into its own folder next to the others. The zip is unpacked into a staging
    /// folder first and renamed into place in one step, so a version folder is either complete or absent.
    /// A zip with one top-level folder around the build is accepted. The new version is not made current here.
    /// </summary>
    public string InstallFromZip(string zipPath, SemVersion version)
    {
        ArgumentException.ThrowIfNullOrEmpty(zipPath);
        ArgumentNullException.ThrowIfNull(version);
        string target = _layout.VersionDir(version.ToString());
        if (IsInstalled(version))
        {
            return DirOf(version);
        }

        string staging = NewStagingDir(version);
        try
        {
            // ExtractToDirectory refuses entries that would land outside the folder.
            ZipFile.ExtractToDirectory(zipPath, staging);
            string payload = FindPayload(staging)
                ?? throw new InvalidDataException($"The build has no {ExecutableName} at its top level.");
            MoveIntoPlace(payload, version);
        }
        finally
        {
            DiscardStaging(staging);
        }

        return target;
    }

    /// <summary>A new, empty staging folder for <paramref name="version"/> beside the version folders (pruned if left behind).</summary>
    public string NewStagingDir(SemVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        Directory.CreateDirectory(_layout.Versions);
        string staging = Path.Combine(_layout.Versions, StagingPrefix + version + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(staging);
        return staging;
    }

    /// <summary>
    /// Renames a complete staged build (with <see cref="GameExe"/> at its top) to its version folder in one step.
    /// The new version is not made current here.
    /// </summary>
    public string CommitStaging(string staging, SemVersion version)
    {
        ArgumentException.ThrowIfNullOrEmpty(staging);
        ArgumentNullException.ThrowIfNull(version);
        if (!File.Exists(Path.Combine(staging, ExecutableName)))
        {
            throw new InvalidDataException($"The build has no {ExecutableName} at its top level.");
        }

        MoveIntoPlace(staging, version);
        return _layout.VersionDir(version.ToString());
    }

    /// <summary>Deletes a staging folder that was not committed (nothing when it is gone already).</summary>
    public void DiscardStaging(string staging)
    {
        if (Directory.Exists(staging))
        {
            TryDelete(staging);
        }
    }

    private void MoveIntoPlace(string payload, SemVersion version)
    {
        _layout.Platform.MakeExecutable(Path.Combine(payload, ExecutableName));
        RecordFiles(payload);
        string target = _layout.VersionDir(version.ToString());
        // An incomplete folder from an older launcher or a manual copy: set it aside, it is pruned later.
        SetAside(version);
        RemoveLink(target);
        // A scanner reads every new exe and DLL. Waiting three seconds beats losing a whole download.
        MoveDirectory(payload, target, retries: 30);
    }

    /// <summary>
    /// Renames <paramref name="version"/>'s folder to a leftover that the next <see cref="Prune"/> deletes, so the
    /// version counts as not installed and can be installed again. Nothing happens when the folder is not there.
    /// </summary>
    public void SetAside(SemVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        string target = DirOf(version);
        if (Directory.Exists(target))
        {
            MoveDirectory(target, TrashDir(version.ToString()));
        }
    }

    /// <summary>
    /// Makes <paramref name="version"/> current and keeps the one it replaces for rollback. Only call it with no game
    /// running: the build moves to versions\current (<see cref="Settle"/>).
    /// </summary>
    public void Activate(SemVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        if (!IsInstalled(version))
        {
            throw new InvalidOperationException($"Version {version} is not installed.");
        }

        InstallManifest manifest = LoadManifest();
        SemVersion? old = Current();
        if (old is not null && old == version)
        {
            // Current() falls back to the newest folder when the manifest names none: write the name down, or the
            // next install would become current on its own.
            string name = version.ToString();
            if (manifest.Current != name || manifest.Pending is not null)
            {
                manifest.Current = name;
                manifest.Pending = null;
                manifest.Save(_layout.Manifest);
            }

            Settle();
            return;
        }

        manifest.Previous = old?.ToString() ?? manifest.Previous;
        manifest.Current = version.ToString();
        manifest.Pending = null;
        manifest.SwitchedAt = _time.GetUtcNow();
        manifest.Save(_layout.Manifest);
        Settle();
    }

    /// <summary>
    /// Records an installed version that becomes current when the game is closed. Writes only a change: the launcher asks
    /// every few seconds for as long as the game runs.
    /// </summary>
    public void MarkPending(SemVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        SetPending(version.ToString());
    }

    /// <summary>The waiting version does not become current any more; the next <see cref="Prune"/> deletes it.</summary>
    public void ClearPending() => SetPending(null);

    private void SetPending(string? version)
    {
        InstallManifest manifest = LoadManifest();
        if (manifest.Pending != version)
        {
            manifest.Pending = version;
            manifest.Save(_layout.Manifest);
        }
    }

    /// <summary>The pending version if it is still installed and newer than the current one.</summary>
    public SemVersion? Pending()
    {
        InstallManifest manifest = ReadManifest();
        return SemVersion.TryParse(manifest.Pending, out SemVersion? pending) && IsInstalled(pending) && pending > Current() ? pending : null;
    }

    /// <summary>Switches back to the previous version; the current one becomes the new previous. False when there is none.</summary>
    public bool Rollback()
    {
        SemVersion? previous = Previous();
        SemVersion? current = Current();
        if (previous is null || current is null || previous == current)
        {
            return false;
        }

        var manifest = new InstallManifest
        {
            Current = previous.ToString(),
            Previous = current.ToString(),
            SwitchedAt = _time.GetUtcNow(),
        };
        manifest.Save(_layout.Manifest);
        Settle();
        return true;
    }

    /// <summary>
    /// Deletes version folders other than the current and the pending one, and leftovers of interrupted installs. The
    /// previous version stays only in a store that keeps it for a rollback.
    /// Folders in <paramref name="inUse"/> (a game is running from them) are kept. Returns what was deleted.
    /// </summary>
    public IReadOnlyList<string> Prune(IReadOnlyCollection<string> inUse)
    {
        ArgumentNullException.ThrowIfNull(inUse);
        if (!Directory.Exists(_layout.Versions))
        {
            return [];
        }

        var keep = new HashSet<string>(_layout.Platform.PathComparer);
        if (Current() is { } current)
        {
            keep.Add(current.ToString());
        }

        if (Pending() is { } pending)
        {
            keep.Add(pending.ToString());
        }

        if (_keepPrevious && Previous() is { } previous)
        {
            keep.Add(previous.ToString());
        }

        var inUseFull = new HashSet<string>(inUse.Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p))), _layout.Platform.PathComparer);
        var deleted = new List<string>();
        foreach (string dir in Directory.EnumerateDirectories(_layout.Versions))
        {
            string name = Path.GetFileName(dir);
            bool leftover = name.StartsWith(StagingPrefix, StringComparison.Ordinal) || name.StartsWith(TrashPrefix, StringComparison.Ordinal);
            bool oldVersion = SemVersion.TryParse(name, out _) && !keep.Contains(name);
            if ((!leftover && !oldVersion) || inUseFull.Contains(Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir))))
            {
                continue;
            }

            if (TryDelete(dir))
            {
                deleted.Add(dir);
            }
        }

        return deleted;
    }

    /// <summary>The version folder a running exe belongs to, or null when it is not one of ours.</summary>
    public string? VersionDirOf(string exePath)
    {
        string full = Path.GetFullPath(exePath), folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_layout.Versions));
        string versions = folder + Path.DirectorySeparatorChar;
        if (!full.StartsWith(versions, _layout.Platform.PathComparison))
        {
            // The system names the real file, and the user's folder can lie behind a link.
            versions = WithoutLinks(folder) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(versions, _layout.Platform.PathComparison))
            {
                return null;
            }
        }

        string rest = full[versions.Length..];
        int sep = rest.IndexOf(Path.DirectorySeparatorChar, StringComparison.Ordinal);
        return sep <= 0 ? null : Path.Combine(_layout.Versions, rest[..sep]);
    }

    private static string WithoutLinks(string folder)
    {
        string real = Path.GetPathRoot(folder)!;
        foreach (string part in folder[real.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            real = Path.Combine(real, part);
            try
            {
                real = Directory.ResolveLinkTarget(real, returnFinalTarget: true)?.FullName ?? real;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Not readable, so it is taken as it is.
            }
        }

        return Path.TrimEndingDirectorySeparator(real);
    }

    private string? FindPayload(string staging)
    {
        if (File.Exists(Path.Combine(staging, ExecutableName)))
        {
            return staging;
        }

        string[] dirs = Directory.GetDirectories(staging);
        string[] files = Directory.GetFiles(staging);
        if (dirs.Length == 1 && files.Length == 0 && File.Exists(Path.Combine(dirs[0], ExecutableName)))
        {
            return dirs[0];
        }

        return null;
    }

    private bool TryDelete(string dir)
    {
        try
        {
            SafeDelete.Tree(dir, _layout.Versions);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Files still open (an antivirus scan, a game we did not see): try again on the next prune.
            return false;
        }
    }
}
