using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace OpenScct.Maps;

/// <summary>Takes packs over from another store folder, so that an update downloads only what has changed.</summary>
public sealed partial class ContentStore
{
    /// <summary>
    /// Installs a map from <paramref name="from"/> when that store has it as the index does now. Every file is checked
    /// against the map's manifest, as after a download. False, with nothing changed, when it has to be downloaded.
    /// </summary>
    /// <param name="copyFile">Copies or links a file: source, then target.</param>
    public bool TryAdoptMap(ContentStore from, ContentMap map, Action<string, string> copyFile, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(copyFile);
        if (!ContentIndex.IsSafeCode(map.Code) || from.InstalledMap(map.Code) is not { } entry || !from.Has(map, entry)) return false;
        return Adopt("adopted-" + map.Code, stage =>
        {
            CopyTree(new DirectoryInfo(Path.Combine(from.SvMapRoot, entry.Code)), stage, copyFile, cancel);
            VerifyMap(stage, requireAll: true);
            PublishMap(stage, entry);
        });
    }

    /// <summary>The same for a shared pack. Its files carry no checksums of their own, so each of its contents must be there.</summary>
    public bool TryAdoptShared(ContentStore from, ContentSharedPack pack, Action<string, string> copyFile, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(pack);
        ArgumentNullException.ThrowIfNull(copyFile);
        if (pack.Contents.Count == 0 || !from.HasSharedFiles(pack)) return false;
        return Adopt("adopted-shared-" + pack.Id, stage =>
        {
            Directory.CreateDirectory(stage);
            foreach (string name in pack.Contents)
            {
                MapPaths.ValidateRelative(name);
                string source = Path.Combine(from.SharedRoot, name);
                if (Directory.Exists(source)) CopyTree(new DirectoryInfo(source), Path.Combine(stage, name), copyFile, cancel);
                else copyFile(source, Path.Combine(stage, name));
            }

            PublishShared(stage, pack);
        });
    }

    /// <summary><see cref="HasShared"/>, and everything the pack installs is still in the folder.</summary>
    public bool HasSharedFiles(ContentSharedPack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        return HasShared(pack) && pack.Contents.All(name =>
        {
            string path = Path.Combine(SharedRoot, name);
            return File.Exists(path) || Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any();
        });
    }

    private bool Adopt(string name, Action<string> fill)
    {
        string stage = Staging(name);
        try
        {
            fill(stage);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or JsonException
            && !IsDiskFull(e))
        {
            return false; // Damaged or in use: a download replaces it.
        }
        finally
        {
            TryDeleteDirectory(stage);
        }
    }

    private static void CopyTree(DirectoryInfo from, string to, Action<string, string> copyFile, CancellationToken cancel)
    {
        Directory.CreateDirectory(to);
        foreach (FileSystemInfo entry in from.EnumerateFileSystemInfos())
        {
            cancel.ThrowIfCancellationRequested();
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException($"{entry.Name} is a link.");
            string target = Path.Combine(to, entry.Name);
            if (entry is DirectoryInfo folder) CopyTree(folder, target, copyFile, cancel);
            else copyFile(entry.FullName, target);
        }
    }
}
