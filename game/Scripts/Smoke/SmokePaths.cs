using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using OpenScct.Server;

namespace OpenScctGame.Smoke;

/// <summary>
/// Finds the checkout's tracked files and its local/ folder, in the editor and in an export. An export's
/// <c>res://..</c> is not the checkout, so look for the folder above the exe or assembly that holds OpenSCCT.slnx.
/// </summary>
public static class SmokePaths
{
    private static readonly Lazy<string?> Repo = new(FindRepo);

    /// <summary>The checkout root, or null when the build is not inside one.</summary>
    public static string? RepoRoot => Repo.Value;

    /// <summary>
    /// A tracked file (<paramref name="relative"/>, e.g. fixtures/testrange/stations.json). Outside a checkout, the
    /// copy next to the exe (tools/ci/godot-smoke.ps1 -Export). The checkout's path when neither exists.
    /// </summary>
    public static string Tracked(string relative)
    {
        ArgumentException.ThrowIfNullOrEmpty(relative);
        var candidates = new List<string>();
        if (RepoRoot is { } repo)
        {
            candidates.Add(Path.Combine(repo, relative));
        }

        candidates.Add(Path.Combine(ExecutableDir, relative));
        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate) || Directory.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return Path.GetFullPath(candidates[0]);
    }

    /// <summary>A path under the checkout's local/ folder (next to the exe when the build is not in a checkout).</summary>
    public static string Local(params string[] parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        string root = RepoRoot ?? ExecutableDir;
        return Path.GetFullPath(Path.Combine([root, "local", .. parts]));
    }

    private static string ExecutableDir => Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".";

    private static string? FindRepo()
    {
        if (!OS.HasFeature("template"))
        {
            // The editor run: the project is the checkout's game/ folder.
            string fromProject = Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), ".."));
            if (File.Exists(Path.Combine(fromProject, "OpenSCCT.slnx")))
            {
                return fromProject;
            }
        }

        return MapCatalog.FindRepoRoot(ExecutableDir) ?? MapCatalog.FindRepoRoot(AppContext.BaseDirectory);
    }
}
