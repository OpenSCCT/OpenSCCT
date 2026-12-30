using System;
using System.IO;
using Godot;
using OpenScct.Server.Online;

namespace OpenScctGame.Options;

/// <summary>
/// The player's session presets (docs/MENUS.md, "Session presets"), kept in <c>user://session-presets.json</c>. Smoke runs
/// keep them in memory only (<see cref="SettingsStore.Isolated"/>).
/// </summary>
public static class SessionPresetStore
{
    public const string FilePath = "user://session-presets.json";

    private static SessionPresetLibrary? _current;

    /// <summary>The file could not be opened (another program holds it), so it must not be replaced.</summary>
    private static bool _keepFile;

    public static SessionPresetLibrary Current => _current ??= Load();

    /// <summary>Why the last read or write failed or what a read could not use, or null.</summary>
    public static string? Problem { get; private set; }

    private static SessionPresetFile StoreFile => new(ProjectSettings.GlobalizePath(FilePath));

    /// <summary>Reads the file again, for a change to it: another window of the game may have saved since.</summary>
    public static SessionPresetLibrary Reload()
    {
        if (!SettingsStore.Isolated) _current = null;
        return Current;
    }

    private static SessionPresetLibrary Load()
    {
        Problem = null;
        _keepFile = false;
        if (SettingsStore.Isolated) return SessionPresetLibrary.Examples;
        try
        {
            SessionPresetLibrary? saved = StoreFile.Load(out string? problem);
            Report(problem);
            return saved ?? SessionPresetLibrary.Examples;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _keepFile = true;
            Report("Your session presets could not be read. Changes cannot be saved now: " + e.Message);
            return SessionPresetLibrary.Empty;
        }
    }

    /// <summary>Keeps the presets. False with <see cref="Problem"/> when they could not be written. The ones before stay then.</summary>
    public static bool Save(SessionPresetLibrary library)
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
                Report("Your session presets could not be saved: " + e.Message);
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
