using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OpenScct.Launcher.Settings;
using OpenScct.Launcher.Shell;

namespace OpenScct.Launcher.UI;

/// <summary>What the launcher needs from the window and the system. A host overrides what its system does differently.</summary>
public class AvaloniaPlatform : ILauncherPlatform
{
    /// <summary>Set by the window. Calls before that do nothing.</summary>
    public LauncherWindow? Window { get; internal set; }

    public virtual bool IsWindows => OperatingSystem.IsWindows();

    public virtual void Post(Action action) => Dispatcher.UIThread.Post(action);

    public virtual async Task<string?> PickFolderAsync(string title, string? start)
    {
        if (Window is not { } window) return null;
        IStorageFolder? from = start is { Length: > 0 } && Directory.Exists(start) ? await window.StorageProvider.TryGetFolderFromPathAsync(start) : null;
        IReadOnlyList<IStorageFolder> picked = await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, SuggestedStartLocation = from });
        return picked.Count == 0 ? null : picked[0].TryGetLocalPath();
    }

    public virtual async Task<string?> PickFileAsync(string title, FileKind kind)
    {
        ArgumentNullException.ThrowIfNull(kind);
        if (Window is not { } window) return null;
        IReadOnlyList<IStorageFile> picked = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            FileTypeFilter = [new FilePickerFileType(kind.Name) { Patterns = kind.Patterns }, FilePickerFileTypes.All],
        });
        return picked.Count == 0 ? null : picked[0].TryGetLocalPath();
    }

    public virtual void OpenLink(string url)
    {
        // Web pages only. Anything else could start a program.
        if (Uri.TryCreate(url, UriKind.Absolute, out Uri? page) && (page.Scheme == Uri.UriSchemeHttps || page.Scheme == Uri.UriSchemeHttp)) Open(page.AbsoluteUri);
    }

    public virtual void OpenFile(string path)
    {
        // Text files only, for the same reason.
        if (path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) && File.Exists(path)) Open(Path.GetFullPath(path));
    }

    public virtual void OpenFolder(string path)
    {
        if (Directory.Exists(path)) Open(Path.GetFullPath(path));
    }

    /// <summary>The primary monitor first and the others from left to right, as the game numbers them.</summary>
    public virtual IReadOnlyList<string> Monitors()
    {
        if (Window is not { } window) return [];
        IReadOnlyList<Screen> screens = window.Screens.All;
        return GameMonitorSettings.Order(screens.Select(s => (s.IsPrimary, s.Bounds.X, s.Bounds.Y)).ToList())
            .Select((at, i) => $"{i + 1}: {screens[at].Bounds.Width} x {screens[at].Bounds.Height}{(screens[at].IsPrimary ? " (primary)" : "")}").ToList();
    }

    public virtual void BringToFront()
    {
        if (Window is not { } window) return;
        if (!window.IsVisible) window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    public virtual void Minimise()
    {
        if (Window is { } window) window.WindowState = WindowState.Minimized;
    }

    public virtual void Close() => Window?.CloseNow();

    public void Restart(string executable) => Restart(executable, [LauncherArguments.AfterUpdateFlag]);

    /// <summary>Starts the other launcher and closes this one. A launcher that does not start throws, and this one stays open.</summary>
    public virtual void Restart(string executable, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(executable) ?? "" };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using Process? next = Process.Start(start);
        Close();
    }

    private static void Open(string target)
    {
        try
        {
            using Process? process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            // No program is set for it. The launcher has nothing better to offer.
        }
    }
}
