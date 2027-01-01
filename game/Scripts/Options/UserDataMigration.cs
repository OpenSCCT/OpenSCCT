using System.IO;

namespace OpenScctGame.Options;

/// <summary>Copies the player's files from app_userdata/SvmGame while the new folder has no settings.</summary>
public static class UserDataMigration
{
    public const string OldFolderName = "SvmGame";

    private static readonly string[] Files =
        ["settings.json", "settings.cfg", "online.cfg", "svm_keys_spy.ini", "svm_keys_merc.ini"];

    /// <summary>Copies the old files on the first run under the new name. Returns how many.</summary>
    public static int Run(string current)
    {
        string? parent = Path.GetDirectoryName(current.TrimEnd('/', '\\'));
        if (parent is null)
        {
            return 0;
        }

        return CopyOnce(Path.Combine(parent, OldFolderName), current);
    }

    /// <summary>The copy without Godot, for tests.</summary>
    public static int CopyOnce(string oldFolder, string newFolder)
    {
        if (!Directory.Exists(oldFolder) || File.Exists(Path.Combine(newFolder, "settings.json")))
        {
            return 0;
        }

        Directory.CreateDirectory(newFolder);
        int copied = 0;
        foreach (string name in Files)
        {
            string from = Path.Combine(oldFolder, name);
            string to = Path.Combine(newFolder, name);
            // Without saved settings the files here are only defaults a run wrote. Replace them.
            if (File.Exists(from))
            {
                File.Copy(from, to, overwrite: true);
                copied++;
            }
        }

        return copied;
    }
}
