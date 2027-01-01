using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace OpenScct.Launcher.Shell;

/// <summary>What the window needs from the launcher. Every member is called on the UI thread, and <see cref="Changed"/> is raised there.</summary>
public interface ILauncher
{
    LauncherState State { get; }

    event Action? Changed;

    /// <summary>Called once, after the first frame is on screen. Starts checks without blocking Play.</summary>
    void Start();

    void ShowPage(LauncherPage page);

    void SelectProduct(LauncherProduct product);

    void SetMapFilter(MapFilter filter);

    void SetMapSearch(string text);

    void SetFilmPlaying(bool playing);

    /// <summary>The window came to the front.</summary>
    void Activated();

    /// <summary>
    /// The player closes the window. True lets it close. False keeps it open while a question is asked or work stops;
    /// the launcher then closes it with <see cref="ILauncherPlatform.Close"/>.
    /// </summary>
    bool RequestClose();

    /// <summary>Windows signs out or shuts down. Work stops where it is and goes on at the next start. The window closes at once.</summary>
    void SystemClosing() { }

    /// <summary>A website link or another start of the launcher.</summary>
    void Open(LauncherRequest request);
}

public enum LauncherRequestKind { Show, Join, Map, UnrealEdition }

public sealed record LauncherRequest(LauncherRequestKind Kind, string? Value = null);

public sealed record FileKind(string Name, IReadOnlyList<string> Patterns);

/// <summary>What the launcher needs from the window and the system. Each host supplies one.</summary>
public interface ILauncherPlatform
{
    bool IsWindows { get; }

    /// <summary>Runs the action on the UI thread, later.</summary>
    void Post(Action action);

    Task<string?> PickFolderAsync(string title, string? start);

    Task<string?> PickFileAsync(string title, FileKind kind);

    void OpenLink(string url);

    void OpenFolder(string path);

    /// <summary>Opens a text file in the program the player has for it. Without one of its own, a platform shows the folder of the file.</summary>
    void OpenFile(string path) => OpenFolder(System.IO.Path.GetDirectoryName(path)!);

    /// <summary>The monitors in the order the game numbers them.</summary>
    IReadOnlyList<string> Monitors();

    void BringToFront();

    void Minimise();

    void Close();

    /// <summary>Closes this launcher and starts the one at the path.</summary>
    void Restart(string executable);

    /// <summary>The same with arguments for the new launcher. It throws when that one does not start, and stays open then.</summary>
    void Restart(string executable, IReadOnlyList<string> arguments) => Restart(executable);
}
