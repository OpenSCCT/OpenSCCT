using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.Editor;
using OpenScct.Launcher.GitHub;
using OpenScct.Launcher.Install;
using OpenScct.Launcher.Launch;
using OpenScct.Launcher.Retail;
using OpenScct.Launcher.Settings;
using OpenScct.Launcher.Shell;
using OpenScct.Launcher.Unreal;
using OpenScct.Launcher.Update;
using OpenScct.Launcher.Versioning;
using OpenScct.Maps;
using Xunit;

namespace OpenScct.Launcher.Tests;

/// <summary>A UI thread: what is posted to it runs when the test pumps it.</summary>
internal sealed class TestUi : SynchronizationContext, IDisposable
{
    private readonly BlockingCollection<Action> _posted = [];
    private readonly SynchronizationContext? _before = Current;

    public TestUi() => SetSynchronizationContext(this);

    public override void Post(SendOrPostCallback d, object? state) => _posted.Add(() => d(state));

    public void Post(Action action) => _posted.Add(action);

    /// <summary>Pumps until something holds. The limit is only reached when a test fails, and leaves room for a busy PC.</summary>
    public void Until(Func<bool> done, Func<string>? state = null)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            if (_posted.TryTake(out Action? action, 10)) action();
            if (clock.Elapsed > TimeSpan.FromSeconds(60)) throw new TimeoutException("This never happened. " + state?.Invoke());
        }
    }

    /// <summary>Pumps until the thread has had nothing to do for a moment, for what should not happen.</summary>
    public void Quiet(int milliseconds = 60)
    {
        while (_posted.TryTake(out Action? action, milliseconds)) action();
    }

    public void Dispose() => SetSynchronizationContext(_before);
}

/// <summary>A clock with timers that only moves when told to.</summary>
internal sealed class FakeTime : TimeProvider
{
    private readonly Lock _lock = new();
    private readonly List<Timer> _timers = [];
    private DateTimeOffset _now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() { lock (_lock) return _now; }

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => GetUtcNow().Ticks;

    public void Advance(TimeSpan time)
    {
        DateTimeOffset end = GetUtcNow() + time;
        while (true)
        {
            Timer? next;
            lock (_lock)
            {
                next = _timers.Where(t => t.Due <= end).MinBy(t => t.Due);
                _now = next?.Due ?? end;
                if (next is not null) next.Due = next.Period > TimeSpan.Zero ? next.Due + next.Period : DateTimeOffset.MaxValue;
            }

            if (next is null) return;
            next.Run();
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new Timer(this, () => callback(state));
        timer.Change(dueTime, period);
        lock (_lock) _timers.Add(timer);
        return timer;
    }

    private sealed class Timer(FakeTime time, Action run) : ITimer
    {
        public DateTimeOffset Due { get; set; } = DateTimeOffset.MaxValue;
        public TimeSpan Period { get; private set; }
        public Action Run { get; } = run;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (time._lock) (Due, Period) = (dueTime < TimeSpan.Zero ? DateTimeOffset.MaxValue : time._now + dueTime, period);
            return true;
        }

        public void Dispose() { lock (time._lock) time._timers.Remove(this); }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

internal sealed class FakePlatform(TestUi ui) : ILauncherPlatform
{
    public bool IsWindows { get; set; } = true;
    public List<string> Done { get; } = [];
    public Func<string?> Folder { get; set; } = () => null;
    public Func<string?> FileChosen { get; set; } = () => null;
    public IReadOnlyList<string> Screens { get; set; } = ["1: Left", "2: Right"];
    public Exception? RestartProblem { get; set; }
    public (string Exe, IReadOnlyList<string> Arguments)? Restarted { get; private set; }

    public void Post(Action action) => ui.Post(action);
    public Task<string?> PickFolderAsync(string title, string? start) => Task.FromResult(Folder());
    public Task<string?> PickFileAsync(string title, FileKind kind) => Task.FromResult(FileChosen());
    public void OpenLink(string url) => Done.Add("link " + url);
    public void OpenFolder(string path) => Done.Add("folder " + path);
    public void OpenFile(string path) => Done.Add("file " + path);
    public IReadOnlyList<string> Monitors() => Screens;
    public void BringToFront() => Done.Add("front");
    public void Minimise() => Done.Add("minimise");
    public void Close() => Done.Add("close");
    public void Restart(string executable) => Restart(executable, []);

    public void Restart(string executable, IReadOnlyList<string> arguments)
    {
        if (RestartProblem is not null) throw RestartProblem;
        Restarted = (executable, arguments);
    }
}

/// <summary>Programs that only exist as entries in a list.</summary>
internal sealed class FakePrograms(FakeGames games) : IPrograms
{
    private int _next = 100;

    public List<ProcessStartInfo> Started { get; } = [];
    public ConcurrentDictionary<int, string> Running { get; } = new();
    public Exception? StartProblem { get; set; }
    public List<int> Shown { get; } = [];
    public Func<ProcessStartInfo, Action<string>, CancellationToken, Task<(int, string)>> Console { get; set; } = (_, _, _) => Task.FromResult((0, string.Empty));
    public Func<int> Installer { get; set; } = () => 0;

    public int? Start(ProcessStartInfo info)
    {
        if (StartProblem is not null) throw StartProblem;
        Started.Add(info);
        int id = _next++;
        string name = Path.GetFileNameWithoutExtension(info.FileName);
        if (name == "OpenSCCT") games.Games.Add(new RunningGame(id, info.FileName));
        else Running[id] = name;
        return id;
    }

    public IReadOnlyList<int> Find(IReadOnlyList<string> names, string? folder = null) => Running.Where(r => names.Contains(r.Value)).Select(r => r.Key).Order().ToList();

    public DateTime? StartTime(int process) => Running.ContainsKey(process) ? new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc).AddMinutes(process) : null;

    public bool Show(IReadOnlyList<int> processes)
    {
        Shown.AddRange(processes);
        return true;
    }

    public Task<(int ExitCode, string Errors)> RunAsync(ProcessStartInfo info, Action<string> line, CancellationToken cancel) => Console(info, line, cancel);

    public Task<int> RunInstallerAsync(ProcessStartInfo info) => Task.FromResult(Installer());
}

/// <summary>A launcher with a folder of its own, fake servers for every list, and fake programs.</summary>
internal sealed class ShellFixture : IDisposable
{
    private readonly Lock _serving = new();
    private readonly Dictionary<string, byte[]> _assets = [];
    private readonly List<ReleaseInfo> _releases = [];
    private readonly HttpClient _http;
    private LauncherModel? _model;
    private long _id = 1;

    public ShellFixture(LauncherPlatform? platform = null)
    {
        Ui = new TestUi();
        Content = new ContentFixture(platform ?? LauncherPlatform.WindowsX64);
        Platform = new FakePlatform(Ui) { IsWindows = platform is not { IsLinux: true } };
        Programs = new FakePrograms(Games);
        Unreal = new UnrealServiceTests.FakeGitHub();
        Editor = new EditorServiceTests.ReleaseFixture();
        _http = new HttpClient(new Server(this));
    }

    public TestUi Ui { get; }
    public FakeTime Time { get; } = new();
    public FakePlatform Platform { get; }
    public FakeGames Games { get; } = new();
    public FakePrograms Programs { get; }
    public ContentFixture Content { get; }
    public LauncherLayout Layout => Content.Layout;
    public UnrealServiceTests.FakeGitHub Unreal { get; }
    public EditorServiceTests.ReleaseFixture Editor { get; }
    public ConcurrentQueue<string> Asked { get; } = [];

    /// <summary>Sent in place of the usual answer, by address, when it is not null.</summary>
    public Func<string, CancellationToken, Task<HttpResponseMessage?>>? Before { get; set; }
    public bool Offline { get; set; }
    public bool EditorRuns { get; set; }

    /// <summary>Called whenever the launcher asks whether the Editor runs, off the UI thread.</summary>
    public Action? EditorAsked { get; set; }
    public bool UnrealRuns { get; set; }
    public bool RuntimeMissing { get; set; }
    public RetailInstallation? Steam { get; set; }
    public string? Executable { get; set; }
    public string? StartProblem { get; set; }
    public Func<string, Task<bool>> SendToGame { get; set; } = _ => Task.FromResult(false);

    /// <summary>The oldest game a map asks for, by its code.</summary>
    public Dictionary<string, string> MinimumGame { get; } = [];

    /// <summary>The size the list names for every map, in place of the real one.</summary>
    public long? MapSize { get; init; }

    public string UserData => Content.Dir.Combine("user");

    public LauncherModel Model => _model ??= new LauncherModel(new LauncherHost
    {
        Layout = Layout, Http = _http, Version = "0.9.28", Executable = Executable, GameUserData = UserData, StartProblem = StartProblem,
        Desktop = Content.Dir.Combine("desktop"), ThirdPartyNotices = () => "licences",
        FindSteam = () => Steam, Time = Time, Games = Games, Programs = Programs, SendToGame = id => SendToGame(id),
        SetUpEditor = e => (e.RunningOverride, e.ProbeOverride, e.Downloader) = (_ => { EditorAsked?.Invoke(); return EditorRuns; }, (_, _, _) => Task.CompletedTask, Quick()),
        SetUpUnreal = u => (u.RunningOverride, u.VcRuntimeOverride, u.ProcessesOverride) = (() => UnrealRuns, () => RuntimeMissing, () => []),
        SetUpUpdates = u => u.Downloader = Quick(),
        OpenPacks = (layout, http) => new ContentStore(layout.Packs, http) { RetryDelay = TimeSpan.Zero },
        OpenContent = _ => Content.NewContent(),
    }, Platform);

    public LauncherState State => Model.State;

    /// <summary>The launcher closes, and another one opens in the same folder.</summary>
    public void Restart()
    {
        Model.Dispose();
        _model = null;
        Model.Start();
    }

    private ResumableDownloader Quick() => new(_http, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(1));

    public static ShellFixture Playable(string version = "0.8.170")
    {
        var shell = new ShellFixture();
        shell.HaveGame(version);
        shell.HaveFiles();
        return shell;
    }

    /// <summary>Holds back the answers to addresses with a word in them until the task ends.</summary>
    public static TaskCompletionSource Hold(ShellFixture shell, string part)
    {
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        shell.Before = async (url, cancel) =>
        {
            if (url.Contains(part, StringComparison.Ordinal)) await go.Task.WaitAsync(cancel);
            return null;
        };
        return go;
    }

    // ---- what there is ---------------------------------------------------------------------------------------------

    /// <param name="launcher">The launcher the release carries, or null.</param>
    public void Release(string version, string? launcher = null, bool preview = false, string? notes = null, bool build = true, bool badLauncher = false)
    {
        var release = new ReleaseInfo { Id = _id++, TagName = "v" + version, Prerelease = preview, Body = notes, PublishedAt = Time.GetUtcNow() };
        if (build) Add(ReleasePicker.GameAssetName(SemVersion.Parse(version), Layout.Platform), Builds.GameZip(version), true);
        if (launcher is not null)
        {
            string name = ReleasePicker.LauncherAssetName(SemVersion.Parse(launcher), Layout.Platform);
            Add(name, System.Text.Encoding.UTF8.GetBytes("launcher " + launcher), !badLauncher);
        }

        lock (_serving) _releases.Insert(0, release);

        void Add(string name, byte[] data, bool good)
        {
            foreach ((string file, byte[] bytes) in new[] { (name, data), (name + ".sha256", System.Text.Encoding.UTF8.GetBytes((good ? Builds.Sha256(data) : new string('0', 64)) + "  " + name)) })
            {
                _assets[file] = bytes;
                release.Assets.Add(new ReleaseAsset { Id = _id++, Name = file, Size = bytes.Length, State = "uploaded", Url = "https://api.github.com/assets/" + file });
            }
        }
    }

    /// <summary>Installs versions one after another. The last one is in use.</summary>
    public void HaveGame(params string[] versions)
    {
        var store = new VersionStore(Layout, keepPrevious: Layout.Platform.IsLinux);
        foreach (string version in versions)
        {
            string folder = Layout.VersionDir(version);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, Layout.Platform.GameFileName), version);
            store.Activate(SemVersion.Parse(version));
        }
    }

    /// <summary>A complete set of game files.</summary>
    public void HaveFiles()
    {
        string id = Guid.NewGuid().ToString("N"), content = Path.Combine(Layout.Content, SteamContentInstall.BuildsDirectory, id);
        foreach (string name in SteamContentInstall.RequiredFiles())
        {
            string file = Path.Combine(content, name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "{}");
        }

        File.WriteAllText(Path.Combine(Layout.Content, SteamContentInstall.PointerFile), JsonSerializer.Serialize(new { format = SteamContentInstall.Format, build = id }));
    }

    /// <summary>A Steam copy that game files can be built from.</summary>
    public void HaveSteam()
    {
        string game = Content.Dir.Combine("library", "steamapps", "common", "Chaos Theory");
        foreach (string file in new[] { "Versus/System/SCCT_Versus.exe", "Versus/Packages/Maps/Entry.sdc", "System/splintercell3.exe", "Data/Maps/map.bin" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(game, file))!);
            File.WriteAllText(Path.Combine(game, file), "fixture");
        }

        File.WriteAllText(Content.Dir.Combine("library", "steamapps", "appmanifest_13570.acf"), "\"installdir\"\t\"Chaos Theory\"");
        Steam = RetailGame.Inspect(game);
    }

    public void HaveEnhanced(string folder)
    {
        foreach (string file in new[] { "System/SCCT_Versus.exe", "System/Reloaded.Core.dll", "Packages/Maps/Entry.sdc" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, file))!);
            File.WriteAllText(Path.Combine(folder, file), "fixture");
        }
    }

    public void Settings(Action<LauncherSettings> change)
    {
        LauncherSettings settings = LauncherSettings.Load(Layout.Settings);
        change(settings);
        settings.Save(Layout.Settings);
    }

    /// <summary>Starts a game outside the launcher.</summary>
    public void RunGame(int id = 7) => Games.Games.Add(new RunningGame(id, Path.Combine(Layout.Versions, "current", "OpenSCCT.exe")));

    // ---- what the player does --------------------------------------------------------------------------------------

    /// <summary>Starts the launcher and waits for its first checks.</summary>
    public ShellFixture Start()
    {
        Model.Start();
        LauncherSettings settings = LauncherSettings.Load(Layout.Settings);
        if (settings.CheckOnStart) Until(() => Checked(CheckList.Game) && Checked(CheckList.Maps));
        Ui.Quiet();
        return this;
    }

    /// <summary>A list was read, and no read of it is on.</summary>
    public bool Checked(CheckList list) => Model.Shell.Checks.Last(list) is not null && !Model.Shell.Checks.IsRunning(list);

    public void Until(Func<bool> done) => Ui.Until(done, Describe);

    /// <summary>Lets time go by in seconds, as the launcher sees it.</summary>
    public void Pass(double seconds)
    {
        for (double gone = 0; gone < seconds; gone++)
        {
            Time.Advance(TimeSpan.FromSeconds(1));
            Ui.Quiet(0);
        }

        Ui.Quiet();
    }

    public BladeState Blade(LauncherProduct product = LauncherProduct.Game) => State.Blades.Single(b => b.Product == product);

    public MapCard Map(string code) => State.Maps.Cards.Single(c => c.Code == code);

    public void Press(UiAction? action)
    {
        Assert.NotNull(action);
        Assert.True(action.Enabled, action.Text + " is not enabled. " + Describe());
        action.Run();
    }

    /// <summary>Presses a button of a blade by its text.</summary>
    public void Press(string text, LauncherProduct product = LauncherProduct.Game)
    {
        BladeState blade = Blade(product);
        Press(new[] { blade.Main }.Concat(blade.Links).Append(blade.Work?.Cancel).FirstOrDefault(a => a?.Text == text));
    }

    public void Answer(string text)
    {
        Until(() => State.Question is not null);
        Press(State.Question!.Answers.Single(a => a.Text == text));
    }

    public SettingRow Row(string name) => State.Settings.SelectMany(s => s.Rows).Single(r => r.Name == name);

    public void Switch(string name, bool on) => ((ToggleRow)Row(name)).Set(on);

    public string Describe()
    {
        LauncherState state = State;
        return string.Join(" | ", state.Blades.Select(b => $"{b.Heading}: {b.Detail} [{b.Main.Text}] {b.Work?.Title}")) + $" | notice: {state.Notice?.Text} | question: {state.Question?.Title} | maps: {state.Maps.Work?.Title}"
            + (File.Exists(Path.Combine(Layout.Root, "launcher.log")) ? "\n" + File.ReadAllText(Path.Combine(Layout.Root, "launcher.log")) : string.Empty);
    }

    public int Count(string part) => Asked.Count(a => a.Contains(part, StringComparison.Ordinal));

    // ---- the servers -----------------------------------------------------------------------------------------------

    private string Index()
    {
        static object? Download(ContentDownload? d, long? size = null) => d is null ? null : new { url = d.Url, size = size ?? d.Size, sha256 = d.Sha256 };
        ContentIndex index = Content.Index();
        return JsonSerializer.Serialize(new
        {
            format = ContentIndex.Format, formatVersion = 1,
            shared = index.Shared.Select(s => new { id = s.Id, title = s.Title, version = s.Version, contents = s.Contents, download = Download(s.Download) }),
            maps = index.Maps.Select(m => new
            {
                id = m.Id, code = m.Code, title = m.Title, category = m.Category, version = m.Version, modes = m.Modes, full = Download(m.Full, MapSize), sim = Download(m.Sim, MapSize),
                minimumGame = MinimumGame.GetValueOrDefault(m.Code),
            }),
        });
    }

    private HttpResponseMessage Serve(HttpRequestMessage request)
    {
        string url = request.RequestUri!.ToString(), name = url[(url.LastIndexOf('/') + 1)..];
        lock (_serving)
        {
            if (url == ContentStore.IndexUrl) return Builds.Text(Index());
            if (url.StartsWith("https://example.test/", StringComparison.Ordinal)) return Content.Respond(request);
            if (url.Contains("OpenSCCT-Unreal", StringComparison.Ordinal)) return Unreal.Respond(request);
            if (url.Contains("OpenSCCT-Editor", StringComparison.Ordinal)) return Editor.Respond(request);
            if (url.Contains("/releases?", StringComparison.Ordinal)) return Builds.Text(JsonSerializer.Serialize(_releases));
            return _assets.TryGetValue(name, out byte[]? data) ? Builds.Ranged(data, request) : new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
        }
    }

    private sealed class Server(ShellFixture shell) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.ToString();
            shell.Asked.Enqueue(url);
            await Task.Yield();
            if (shell.Before is { } before && await before(url, cancellationToken) is { } answer) return answer;
            return shell.Offline ? throw new HttpRequestException("No such host is known.") : shell.Serve(request);
        }
    }

    public void Dispose()
    {
        _model?.Dispose();
        Ui.Quiet(5);
        Ui.Dispose();
        _http.Dispose();
        Content.Dispose();
    }
}
