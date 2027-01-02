using System;
using System.IO;
using Godot;

namespace OpenScctGame.Options;

/// <summary>A library the player keeps in one file, such as the bot profiles. Smokes write no file.</summary>
/// <param name="words">What the library holds, as its messages say it.</param>
/// <param name="read">Reads the file: null when there is none, or a message about what it could not use.</param>
internal sealed class LibraryStore<T>(string filePath, string words, T examples, T empty, LibraryStore<T>.Reader read, Action<string, T> write)
    where T : class
{
    public delegate T? Reader(string path, out string? problem);

    private T? _current;

    /// <summary>Another program holds the file. It must not be replaced.</summary>
    private bool _keepFile;

    public T Current => _current ??= Load();

    /// <summary>Why the last read or write failed or what a read could not use, or null.</summary>
    public string? Problem { get; private set; }

    private string GlobalPath => ProjectSettings.GlobalizePath(filePath);

    /// <summary>Reads the file again before a change: another window of the game may have saved it.</summary>
    public T Reload()
    {
        if (!SettingsStore.Isolated) _current = null;
        return Current;
    }

    private T Load()
    {
        Problem = null;
        _keepFile = false;
        if (SettingsStore.Isolated) return examples;
        try
        {
            T? saved = read(GlobalPath, out string? problem);
            Report(problem);
            return saved ?? examples;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _keepFile = true;
            Report($"Your {words} could not be read. Changes cannot be saved now: {e.Message}");
            return empty;
        }
    }

    /// <summary>Saves the library. On failure, false with <see cref="Problem"/> and the old one stays.</summary>
    public bool Save(T library)
    {
        ArgumentNullException.ThrowIfNull(library);
        if (!SettingsStore.Isolated)
        {
            if (_keepFile) return false;
            try
            {
                write(GlobalPath, library);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Report($"Your {words} could not be saved: {e.Message}");
                return false;
            }
        }

        Problem = null;
        _current = library;
        return true;
    }

    private void Report(string? problem)
    {
        Problem = problem;
        if (problem is not null) GD.PushWarning(problem);
    }
}
