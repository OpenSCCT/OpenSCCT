using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;

namespace OpenScct.Launcher.Shell;

/// <summary>Starting, finding and showing other programs. Tests replace it.</summary>
internal interface IPrograms
{
    /// <summary>Starts a program. Returns its process id, or null when the system starts it some other way, such as through Steam.</summary>
    int? Start(ProcessStartInfo info);

    /// <summary>The running programs with one of the names, those under <paramref name="folder"/> only when it is given.</summary>
    IReadOnlyList<int> Find(IReadOnlyList<string> names, string? folder = null);

    /// <summary>Brings the window of one of the programs to the front. False when none could be shown.</summary>
    bool Show(IReadOnlyList<int> processes);

    /// <summary>Runs a console program to its end. Cancelling ends it with everything it started.</summary>
    Task<(int ExitCode, string Errors)> RunAsync(ProcessStartInfo info, Action<string> line, CancellationToken cancel);

    /// <summary>Runs a program with a window of its own, such as an installer, and returns its exit code.</summary>
    Task<int> RunInstallerAsync(ProcessStartInfo info);
}

internal sealed class SystemPrograms : IPrograms
{
    public int? Start(ProcessStartInfo info)
    {
        using Process? process = Process.Start(info);
        if (process is not null) return process.Id;
        return info.UseShellExecute ? null : throw new IOException("The program did not start.");
    }

    public IReadOnlyList<int> Find(IReadOnlyList<string> names, string? folder = null)
    {
        string? root = folder is null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        var found = new List<int>();
        foreach (Process process in names.SelectMany(Process.GetProcessesByName))
        {
            using (process)
            {
                if (process.Id == Environment.ProcessId) continue;
                if (root is null || PathOf(process)?.StartsWith(root, StringComparison.OrdinalIgnoreCase) != false) found.Add(process.Id);
            }
        }

        return found;
    }

    private static string? PathOf(Process process)
    {
        try { return process.MainModule?.FileName; }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException) { return null; }
    }

    public bool Show(IReadOnlyList<int> processes)
    {
        if (!OperatingSystem.IsWindows()) return false;
        foreach (int id in processes)
        {
            try
            {
                using Process process = Process.GetProcessById(id);
                if (process.MainWindowHandle is var window && window != 0 && Front(window)) return true;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                // It has just ended.
            }
        }

        return false;
    }

    [SupportedOSPlatform("windows")]
    private static bool Front(nint window)
    {
        const int restore = 9;
        if (IsIconic(window)) ShowWindow(window, restore);
        return SetForegroundWindow(window);
    }

    public async Task<(int ExitCode, string Errors)> RunAsync(ProcessStartInfo info, Action<string> line, CancellationToken cancel)
    {
        info.CreateNoWindow = true;
        info.RedirectStandardOutput = info.RedirectStandardError = true;
        using Process process = Process.Start(info) ?? throw new IOException("The program did not start.");
        Task<string> errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            while (await process.StandardOutput.ReadLineAsync(cancel).ConfigureAwait(false) is { } text) line(text);
            await process.WaitForExitAsync(cancel).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { /* It has just ended. */ }
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        return (process.ExitCode, (await errors.ConfigureAwait(false)).Trim());
    }

    public async Task<int> RunInstallerAsync(ProcessStartInfo info)
    {
        using Process process = Process.Start(info) ?? throw new IOException("The installer did not start.");
        await process.WaitForExitAsync().ConfigureAwait(false);
        return process.ExitCode;
    }

    [DllImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint window, int command);

    [DllImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint window);
}
