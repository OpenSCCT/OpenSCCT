using System;
using System.IO;
using Godot;
using OpenScct.Server.Online;

namespace OpenScctGame.Options;

/// <summary>The saved bot profiles (docs/MENUS.md) in <c>user://bot-profiles.json</c>. Smokes write no file.</summary>
public static class BotProfileStore
{
    public const string FilePath = "user://bot-profiles.json";

    private static BotProfileLibrary? _current;

    /// <summary>Another program holds the file. It must not be replaced.</summary>
    private static bool _keepFile;

    public static BotProfileLibrary Current => _current ??= Load();

    /// <summary>Why the last read or write failed or what a read could not use, or null.</summary>
    public static string? Problem { get; private set; }

    private static BotProfileFile StoreFile => new(ProjectSettings.GlobalizePath(FilePath));

    /// <summary>Reads the file again before an edit: another window of the game may have saved it.</summary>
    public static BotProfileLibrary Reload()
    {
        if (!SettingsStore.Isolated) _current = null;
        return Current;
    }

    private static BotProfileLibrary Load()
    {
        Problem = null;
        _keepFile = false;
        if (SettingsStore.Isolated) return BotProfileLibrary.Examples;
        try
        {
            BotProfileLibrary? saved = StoreFile.Load(out string? problem);
            Report(problem);
            return saved ?? BotProfileLibrary.Examples;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _keepFile = true;
            Report("Your bot profiles could not be read. Changes cannot be saved now: " + e.Message);
            return BotProfileLibrary.Empty;
        }
    }

    /// <summary>Saves the library. On failure, false with <see cref="Problem"/> and the old one stays.</summary>
    public static bool Save(BotProfileLibrary library)
    {
        ArgumentNullException.ThrowIfNull(library);
        if (!SettingsStore.Isolated)
        {
            if (_keepFile) return false;
            try
            {
                StoreFile.Save(library);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Report("Your bot profiles could not be saved: " + e.Message);
                return false;
            }
        }

        Problem = null;
        _current = library;
        return true;
    }

    private static void Report(string? problem)
    {
        Problem = problem;
        if (problem is not null) GD.PushWarning(problem);
    }
}
