using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using OpenScct.Launcher.Install;
using OpenScct.Launcher.Shell;
using OpenScct.Launcher.Update;

namespace OpenScct.Launcher.UI;

/// <summary>
/// One run of the launcher, from the command line to the closed window. Both starters use it and add what their system
/// does differently.
/// </summary>
public abstract class LauncherStarter
{
    /// <summary>
    /// A folder for a test run. Everything the launcher writes goes there, it takes no links, and it runs beside the
    /// player's launcher without meeting it.
    /// </summary>
    public const string RootVariable = "OPENSCCT_LAUNCHER_ROOT";

    private static readonly TimeSpan OldLauncherWait = TimeSpan.FromSeconds(10);

    private readonly Lock _gate = new();
    private readonly List<LauncherRequest> _early = [];
    private Action<LauncherRequest>? _receive;

    protected abstract LauncherPlatform Target { get; }

    /// <summary>Tells the player something while there is no window.</summary>
    protected abstract void Tell(string message);

    /// <summary>Makes website links open this exe. Returns the problem, or null.</summary>
    protected virtual string? RegisterLinks(string executable) => null;

    protected virtual bool IsLiveEditorBridge(int process) => false;

    /// <summary>Another launcher is asked to come to the front. Some systems allow that only when this process agrees.</summary>
    protected virtual void GiveWay() { }

    /// <summary>What a system must have for the window, for a launcher that could not open it.</summary>
    protected virtual string? CrashHint => null;

    protected virtual AppBuilder Configure(AppBuilder app) => app;

    /// <summary>The version of the starter's own assembly, as "0.9.28".</summary>
    public string Version => GetType().Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "dev";

    /// <returns>The exit code: 0 after a normal run or a handed over link, 1 after a problem, 2 for arguments nobody knows.</returns>
    public int Run(IReadOnlyList<string> args)
    {
        LauncherArguments start = LauncherArguments.Parse(args);
        if (start.Invalid)
        {
            Tell("This OpenSCCT link is not valid. Open the website and try the link again.");
            return 2;
        }

        string? test = Environment.GetEnvironmentVariable(RootVariable);
        if (test is not null && !Path.IsPathFullyQualified(test)) test = null;
        var layout = new LauncherLayout(test ?? LauncherLayout.GetDefaultRoot(Target), Target);
        string scope = test is null ? string.Empty : "." + Hash(layout.Root);

        string? executable = Environment.ProcessPath;
        if (executable is not null)
        {
            var swap = new LauncherSwap(executable, Target);
            // After an update the launcher before this one may still be closing.
            swap.CleanupAfterStart(start.AfterUpdate ? OldLauncherWait : TimeSpan.Zero);
            // ProcessPath keeps the name the process was started with.
            if (start.AfterUpdate) executable = swap.RenameToPlainName();
        }

        using var single = new LauncherLock(Target.IsLinux ? "OpenSCCT.Launcher." + Hash(layout.Root) : @"Local\OpenSCCT.Launcher" + scope);
        if (!single.Take(start.AfterUpdate ? OldLauncherWait : TimeSpan.Zero))
        {
            if (!start.AfterUpdate) return HandOver(start.Request ?? new LauncherRequest(LauncherRequestKind.Show), scope);
            Tell("The previous launcher is still closing. Open the launcher again in a moment.");
            return 1;
        }

        // From here on another start can hand over its link, also while this window is still being made.
        using var ending = new CancellationTokenSource();
        Task listening = LauncherLinks.ListenAsync(Receive, ending.Token, scope);
        Task<string?> links = test is null && executable is not null ? Task.Run(() => RegisterLinks(executable)) : Task.FromResult<string?>(null);
        using HttpClient http = CreateHttp();
        LauncherModel? model = null;
        try
        {
            return Configure(AppBuilder.Configure(() => new LauncherApp(() =>
            {
                var platform = new StarterPlatform(single);
                model = new LauncherModel(new LauncherHost
                {
                    Layout = layout,
                    Http = http,
                    Version = Version,
                    Executable = executable,
                    GameUserData = test is null ? null : Path.Combine(layout.Root, "user"),
                    StartProblem = links.GetAwaiter().GetResult(),
                    ThirdPartyNotices = ThirdPartyNotices.Text,
                    IsLiveEditorBridge = IsLiveEditorBridge,
                }, platform);
                var window = new LauncherWindow(model, platform);
                // The link waits until the launcher knows what is installed.
                window.Started += () => Connect(request => platform.Post(() => model.Open(request)), start.Request);
                return window;
            })).UsePlatformDetect()).StartWithClassicDesktopLifetime([]);
        }
        catch (Exception ex)
        {
            Tell(Report(layout.Root, ex) + (CrashHint is { } hint ? "\n" + hint : ""));
            return 1;
        }
        finally
        {
            ending.Cancel();
            listening.GetAwaiter().GetResult();
            model?.Dispose();
        }
    }

    private int HandOver(LauncherRequest request, string scope)
    {
        GiveWay();
        if (LauncherLinks.SendAsync(request, scope).GetAwaiter().GetResult()) return 0;
        Tell(request.Kind == LauncherRequestKind.Show
            ? "The launcher is open already but does not answer. Close it and open it again."
            : "The launcher that is open could not take this link. Close it, open the newest launcher and try the link again.");
        return 1;
    }

    private void Receive(LauncherRequest request)
    {
        lock (_gate)
        {
            if (_receive is null) _early.Add(request);
            else _receive(request);
        }
    }

    private void Connect(Action<LauncherRequest> receive, LauncherRequest? first)
    {
        lock (_gate)
        {
            if (first is not null) receive(first);
            foreach (LauncherRequest request in _early) receive(request);
            _early.Clear();
            _receive = receive;
        }
    }

    private static HttpClient CreateHttp() => new(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    })
    {
        // Covers the time to the headers of an answer. A download is read without this limit.
        Timeout = TimeSpan.FromSeconds(60),
    };

    private static string Hash(string root) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root)))[..20];

    /// <summary>Keeps the technical side of a crash in a file and returns what the player reads.</summary>
    private static string Report(string root, Exception problem)
    {
        string file = Path.Combine(root, "launcher-crash.txt");
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(file, DateTime.UtcNow.ToString("u") + Environment.NewLine + problem);
            return $"The launcher had to close: {problem.Message}\n\nDetails are in {file}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "The launcher had to close: " + problem.Message;
        }
    }

    /// <summary>The launcher that takes over waits for the lock, so it is given up before that one starts.</summary>
    private sealed class StarterPlatform(LauncherLock single) : AvaloniaPlatform
    {
        public override void Restart(string executable, IReadOnlyList<string> arguments)
        {
            single.Release();
            try { base.Restart(executable, arguments); }
            catch
            {
                single.Take(TimeSpan.Zero);
                throw;
            }
        }
    }
}

/// <summary>One launcher at a time for each account and install folder. Taken and given up on the same thread.</summary>
internal sealed class LauncherLock(string name) : IDisposable
{
    private readonly Mutex _mutex = new(false, name);
    private bool _held;

    public bool Take(TimeSpan wait)
    {
        if (_held) return true;
        try { _held = _mutex.WaitOne(wait); }
        catch (AbandonedMutexException)
        {
            // The launcher before this one ended without giving it up.
            _held = true;
        }

        return _held;
    }

    public void Release()
    {
        if (!_held) return;
        _held = false;
        _mutex.ReleaseMutex();
    }

    public void Dispose()
    {
        Release();
        _mutex.Dispose();
    }
}
