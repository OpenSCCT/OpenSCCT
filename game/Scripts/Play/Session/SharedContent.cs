using System;
using System.IO;
using OpenScct.Server;

namespace OpenScctGame.Play.Session;

/// <summary>
/// Finds the shared content packs (characters, render, fx, audio) for a map folder. Maps in <c>fixtures/</c> have no
/// shared folder beside them and use the checkout's <c>.content/shared</c>.
/// </summary>
public static class SharedContent
{
    /// <summary>
    /// The shared folder for <paramref name="mapFolder"/>: the configured content's, else <c>shared</c> two folders up,
    /// else the checkout's <c>.content/shared</c>. Null when none exists.
    /// </summary>
    public static string? FindRoot(string mapFolder)
    {
        ArgumentException.ThrowIfNullOrEmpty(mapFolder);
        if (ContentPaths.LocalBaseOnly) return ContentPaths.Shared;

        // A downloaded map can sit beside older shared packs. Use the content selected for this game, not that copy.
        if (ContentPaths.Root is { } root && Directory.Exists(Path.Combine(root, "shared")))
        {
            return Path.Combine(root, "shared");
        }

        string beside = Path.GetFullPath(Path.Combine(mapFolder, "..", "..", "shared"));
        // A checkout also has shared/ProjectLinks.cs. That source directory must
        // not hide the actual character/root-motion packs in .content/shared.
        if (Directory.Exists(Path.Combine(beside, "chars")) || Directory.Exists(Path.Combine(beside, "render")) ||
            Directory.Exists(Path.Combine(beside, "fx")) || Directory.Exists(Path.Combine(beside, "audio")))
        {
            return beside;
        }

        // A map shipped with an installed build: the content the launcher built.
        if (ContentPaths.Shared is { } content)
        {
            return content;
        }

        foreach (string start in new[] { mapFolder, AppContext.BaseDirectory })
        {
            if (MapCatalog.FindRepoRoot(start) is { } repo &&
                Path.Combine(repo, ".content", "shared") is { } shared && Directory.Exists(shared))
            {
                return shared;
            }
        }

        return null;
    }
}
