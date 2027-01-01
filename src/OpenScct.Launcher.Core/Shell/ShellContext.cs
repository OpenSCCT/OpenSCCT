using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.Content;
using OpenScct.Launcher.Editor;
using OpenScct.Launcher.GitHub;
using OpenScct.Launcher.Install;
using OpenScct.Launcher.Launch;
using OpenScct.Launcher.Settings;
using OpenScct.Launcher.Unreal;
using OpenScct.Launcher.Update;
using OpenScct.Maps;

namespace OpenScct.Launcher.Shell;

[Flags]
internal enum Part { Blades = 1, Maps = 2, News = 4, Settings = 8, All = 15 }

/// <summary>What the parts of the launcher share: the services, the settings, what is known of the PC, and the gate. For the UI thread.</summary>
internal sealed class ShellContext : IDisposable
{
    /// <summary>A program that was started and is not seen yet counts as starting for this long.</summary>
    private static readonly TimeSpan StartWait = TimeSpan.FromSeconds(10);

    private static readonly string[] RetailNames = ["SCCT_Versus", "splintercell3"];

    private readonly Action<Part> _changed;
    private readonly IGameProcessProbe _games;
    private readonly SemaphoreSlim _switch = new(1, 1);
    private readonly Dictionary<LauncherProduct, long> _starting = [];
    private readonly GitHubRateLimit _limit;
    private readonly List<Action<LauncherSettings>> _unsaved = [];
    private volatile Content.ContentDownloadProgress? _mapProgress;
    private StartedProgram? _ps2;
    private int _reading;
    private Task _look = Task.CompletedTask;

    public ShellContext(LauncherHost host, ILauncherPlatform platform, Action<Part> changed)
    {
        (Host, Platform, _changed) = (host, platform, changed);
        Layout = host.Layout;
        GameUserData = host.GameUserData ?? LauncherLayout.GetGameUserData(Layout.Platform);
        Log = new LauncherLog(Layout.Root, host.Time);
        Settings = LauncherSettings.Load(Layout.Settings);
        _games = host.Games ?? new GameProcessProbe(Layout.Platform);
        var limit = new GitHubRateLimit();
        GitHub = new GitHubReleaseClient(host.Http, ReleaseSource.Official, Layout.Cache, host.Time, limit);
        Store = new VersionStore(Layout, keepPrevious: Layout.Platform.IsLinux);
        Updates = new UpdateService(Layout, Store, GitHub, host.Http, _games);
        host.SetUpUpdates?.Invoke(Updates);
        Editor = new EditorService(Layout, host.Http, limit, host.Time);
        host.SetUpEditor?.Invoke(Editor);
        _limit = limit;
        Unreal = OpenUnreal();
        Content = host.OpenContent?.Invoke(Layout) ?? new GodotSteamContent(Layout);
        Packs = host.OpenPacks?.Invoke(Layout, host.Http) ?? new ContentStore(Layout.Packs, host.Http);
        // Progress comes ten times a second and is shown in one place. A start or an end changes every button.
        Gate = new WorkGate(host.Time, platform.Post, whole => Invalidate(whole ? Part.Blades | Part.Maps | Part.Settings : Gate!.Current?.Owner is null ? Part.Maps : MapProgress is null ? Part.Blades : Part.Blades | Part.Maps));
        Notices = new Notices(() => Invalidate(0));
        Questions = new Questions(() => Invalidate(0));
        _ps2 = StartedProgram.Read(Ps2File);
        Local = new LocalState();
        Apply(ReadLocal());
    }

    private UnrealService OpenUnreal()
    {
        var unreal = new UnrealService(Layout, Host.Http, Settings.UnrealRepository, _limit, Host.Time);
        Host.SetUpUnreal?.Invoke(unreal);
        return unreal;
    }

    private string Ps2File => Path.Combine(Layout.Root, "ps2-running.json");

    public LauncherHost Host { get; }
    public ILauncherPlatform Platform { get; }
    public LauncherLayout Layout { get; }
    public string GameUserData { get; }
    public LauncherLog Log { get; }
    public GitHubReleaseClient GitHub { get; }
    public VersionStore Store { get; }
    public UpdateService Updates { get; }
    public EditorService Editor { get; }
    public UnrealService Unreal { get; private set; }
    public GodotSteamContent Content { get; }
    public ContentStore Packs { get; }
    public WorkGate Gate { get; }
    public Notices Notices { get; }
    public Questions Questions { get; }
    public TimeProvider Time => Host.Time;

    /// <summary>Never changed in place: a save puts a new copy here.</summary>
    public LauncherSettings Settings { get; private set; }

    public LocalState Local { get; private set; }
    public RunningState Running { get; private set; } = RunningState.None;

    /// <summary>The last good answer of each list.</summary>
    public UpdateCheck? GameCheck { get; set; }
    public EditorCheck? EditorCheck { get; set; }
    public UnrealCheck? UnrealCheck { get; set; }
    public ContentIndex? Index { get; set; }

    /// <summary>Set once by the model.</summary>
    public CheckScheduler Checks { get; set; } = null!;

    /// <summary>The maps to download. Set once by the model.</summary>
    public MapQueue Queue { get; set; } = null!;

    /// <summary>Turns to a page. Set once by the model.</summary>
    public Action<LauncherPage> ShowPage { get; set; } = _ => { };

    /// <summary>Turns to the notes of a product. Set once by the model.</summary>
    public Action<LauncherProduct> ShowNews { get; set; } = _ => { };

    /// <summary>Makes running map downloads step aside. Set once by the model.</summary>
    public Func<Task> PauseMaps { get; set; } = () => Task.CompletedTask;

    /// <summary>Map downloads that step aside now go on after the next start, or not. Set once by the model.</summary>
    public Action<bool> KeepMapsGoing { get; set; } = _ => { };

    /// <summary>Settings that were locked at the start are read now. Set once by the model.</summary>
    public Action SettingsRead { get; set; } = () => { };

    /// <summary>Ends a download of the launcher itself, whose folder is about to go. Set once by the model.</summary>
    public Func<Task> StopSelfUpdate { get; set; } = () => Task.CompletedTask;

    public void Invalidate(Part parts) => _changed(parts);

    /// <summary>The blade is there. One that is turned off stays until its work has ended, which could not be stopped otherwise.</summary>
    public bool Shows(LauncherProduct product) => Wanted(product) || Gate.Current?.Owner == product;

    /// <summary>The player has the product turned on.</summary>
    public bool Wanted(LauncherProduct product) => product switch
    {
        LauncherProduct.Editor => Platform.IsWindows,
        LauncherProduct.Unreal => Platform.IsWindows && (Settings.ShowUnreal ?? (Local.Unreal is not null || Local.UnrealDamaged)),
        LauncherProduct.RetailPc => Settings.ShowRetail == true,
        LauncherProduct.Ps2 => Settings.ShowPs2 == true,
        _ => true,
    };

    /// <summary>Runs an action of the player. What nobody expected is logged and told, and never ends the launcher.</summary>
    public async void Run(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex)
        {
            Log.Write("An action failed", ex);
            Notices.Show(Severity.Error, Problems.Text(ex));
        }
    }

    public Action Act(Func<Task> action) => () => Run(action);

    // ---- settings --------------------------------------------------------------------------------------------------

    /// <summary>Changes the settings and saves them. What could not be saved is not changed either.</summary>
    public bool Save(Action<LauncherSettings> edit, bool quiet = false)
    {
        ReadSettingsAgain();
        LauncherSettings next = Settings.Copy();
        edit(next);
        try { next.Save(Layout.Settings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("The settings could not be saved", ex);
            if (quiet)
            {
                if (SettingsLocked) _unsaved.Add(edit);
                Settings = next;
            }
            else Notices.Show(Severity.Error, "Your change could not be saved. " + Problems.Text(ex));
            Invalidate(Part.Settings);
            return quiet;
        }

        Settings = next;
        Invalidate(Part.All);
        return true;
    }

    /// <summary>Another program holds the settings, so what the player wants is not known yet. The standard ones stand in, and nothing is deleted because of them.</summary>
    public bool SettingsLocked => Settings is { Unread: true, Damaged: false };

    /// <summary>
    /// The settings were locked when the launcher started. They are read as soon as that is possible, and everything that was
    /// made from the standard ones is made again before the window sees any of it.
    /// </summary>
    public void ReadSettingsAgain()
    {
        if (!SettingsLocked || LauncherSettings.Load(Layout.Settings, wait: false) is not { } read || read is { Unread: true, Damaged: false }) return;
        LauncherSettings before = Settings;
        Settings = read;
        Notices.Clear(SettingsNotice);
        TellUnreadSettings();
        if (_unsaved.Count > 0)
        {
            Action<LauncherSettings>[] edits = [.. _unsaved];
            _unsaved.Clear();
            Save(s => { foreach (Action<LauncherSettings> edit in edits) edit(s); }, quiet: true);
        }

        bool moved = read.UnrealRepository != before.UnrealRepository;
        if (moved) Unreal = OpenUnreal();
        if (moved || read.IncludePrereleases != before.IncludePrereleases) ForgetReleases();
        // A look that is under way began with the standard settings.
        _reading++;
        Apply(ReadLocal());
        SettingsRead();
        Invalidate(Part.All);
    }

    /// <summary>The last answers were for another choice. Without them nothing wrong is offered.</summary>
    public void ForgetReleases()
    {
        (GameCheck, EditorCheck, UnrealCheck) = (null, null, null);
        foreach (CheckList list in new[] { CheckList.Game, CheckList.Editor, CheckList.Unreal }) Checks.Forget(list);
        Invalidate(Part.All);
    }

    public void TellUnreadSettings()
    {
        if (!Settings.Unread) return;
        Notices.Show(Severity.Warning, Settings.Damaged ? "Your settings could not be read, so the launcher starts with the standard ones. The old file is kept in the launcher folder."
            : "Your settings could not be read, because another program uses the file. The standard ones are used until it lets go.",
            Settings.Damaged ? new UiAction("Open folder", () => OpenFolder(Layout.Root)) : null, SettingsNotice);
    }

    private const string SettingsNotice = "settings";

    // ---- what is on the PC -----------------------------------------------------------------------------------------

    private (LocalState? State, Exception? Problem) ReadLocal()
    {
        try { return (LocalState.Read(this), null); }
        catch (Exception ex)
        {
            Log.Write("The installed files could not be read", ex);
            return (null, ex);
        }
    }

    private void Apply((LocalState? State, Exception? Problem) read)
    {
        const string key = "files";
        if (read.State is { } state)
        {
            Local = state;
            Notices.Clear(key);
        }
        else Notices.Show(Severity.Error, "The installed files could not be read. " + Problems.Text(read.Problem!), new UiAction(Wording.TryAgain, Act(RefreshLocalAsync)), key);
    }

    /// <summary>Looks at the disk again. Of several looks at once only the newest counts, and all callers wait for it.</summary>
    public async Task RefreshLocalAsync()
    {
        Task look = _look = LookAsync();
        await look;
        while (_look != look) await (look = _look);
    }

    private async Task LookAsync()
    {
        int reading = ++_reading;
        var read = await Task.Run(ReadLocal);
        if (reading != _reading) return;
        Apply(read);
        Invalidate(Part.All);
    }

    /// <summary>Looks for running programs. True when something changed.</summary>
    public async Task<bool> RefreshRunningAsync()
    {
        StartedProgram? ps2 = _ps2;
        string? emulator = Local.Ps2.EmulatorPath;
        bool editor = Platform.IsWindows && Local.Editor is not null, unreal = Platform.IsWindows && Local.Unreal is not null, retail = Shows(LauncherProduct.RetailPc);
        RunningState next = await Task.Run(() =>
        {
            ILookup<bool, int> games = _games.Running().ToLookup(Updates.IsOwn, g => g.ProcessId);
            return new RunningState(games[true].ToList(),
                editor ? Host.Programs.Find([Path.GetFileNameWithoutExtension(EditorService.ExeName)], Layout.Editor) : [],
                unreal ? Host.Programs.Find(UnrealService.ProcessNames, Layout.Unreal) : [],
                retail ? Host.Programs.Find(RetailNames) : [],
                // PCSX2 may run another game: only the one started here counts.
                ps2 is not null && emulator is not null && Host.Programs.Find([Path.GetFileNameWithoutExtension(emulator)]).Contains(ps2.Id) && ps2.IsStill(Host.Programs) ? [ps2.Id] : []) { Others = games[false].ToList() };
        });
        foreach (LauncherProduct product in _starting.Keys.Where(p => next.Of(p).Count > 0 || Time.GetElapsedTime(_starting[p]) >= StartWait).ToList())
        {
            _starting.Remove(product);
            Invalidate(Part.Blades);
        }

        if (next.Same(Running)) return false;
        Running = next;
        Invalidate(Part.Blades | Part.Maps | Part.Settings);
        return true;
    }

    public bool IsAnyStarting => _starting.Count > 0;

    public bool IsStarting(LauncherProduct product) => _starting.ContainsKey(product);

    /// <summary>
    /// A switch of versions is never done twice at once: the timer and Play both finish a waiting update. Only short changes
    /// go through here. An install is kept apart by the gate, and nothing may wait for one.
    /// </summary>
    public async Task<T> SwitchAsync<T>(Func<T> change)
    {
        await _switch.WaitAsync();
        try { return await Task.Run(change); }
        finally { _switch.Release(); }
    }

    /// <param name="may">Asked when it is this change's turn. Without it nothing is changed, and the result is empty.</param>
    public async Task<T?> SwitchAsync<T>(Func<T> change, Func<bool> may)
    {
        await _switch.WaitAsync();
        try { return may() ? await Task.Run(change) : default; }
        finally { _switch.Release(); }
    }

    /// <summary>Waits for a switch that began before the gate closed. Call at the start of an install.</summary>
    public Task SwitchesDoneAsync() => SwitchAsync(() => true);

    // ---- work and programs -----------------------------------------------------------------------------------------

    /// <summary>Runs work through the gate, map downloads making room for it. Null when other work is on, which is then named.</summary>
    /// <param name="cause">What is going on, for the buttons that have to wait: "OpenSCCT is being updated."</param>
    public async Task<WorkResult?> WorkAsync(LauncherProduct? owner, string cause, WorkStatus first, Func<Work, Task> body, bool usesGame = false, bool ofLauncher = false, bool removesGame = false)
    {
        if (Gate.Current is { CanPause: true })
        {
            // The gate is open for a moment. That moment is for this work.
            MakingRoom = true;
            try { await PauseMaps(); }
            finally { MakingRoom = false; }
        }

        WorkResult? result = await Gate.RunAsync(new Work(Gate, owner, cause, first) { UsesGame = usesGame || owner == LauncherProduct.Game, OfLauncher = ofLauncher, RemovesGame = removesGame }, body, RefreshLocalAsync);
        if (result is null) Notices.Show(Severity.Info, Gate.Current!.Cause + " Try again when that is done.");
        else if (result is { End: WorkEnd.Failed, Problem: { } problem }) Log.Write(result.Last.Title, problem);
        return result;
    }

    /// <summary>Map downloads step aside for other work, which begins next.</summary>
    public bool MakingRoom { get; private set; }

    /// <summary>The download of the map at work, whatever started it.</summary>
    public Content.ContentDownloadProgress? MapProgress { get => _mapProgress; set => _mapProgress = value; }

    /// <summary>Why files cannot be changed now, or null. Map downloads make room.</summary>
    public string? Busy => Gate.Current is { CanPause: false } work ? work.Cause : null;

    /// <summary>Why a product cannot be started now, or null.</summary>
    public string? BusyFor(LauncherProduct product) => Gate.Current is { CanPause: false } work
        && (work.OfLauncher || work.Owner == product || product is LauncherProduct.Game or LauncherProduct.Editor && (work.UsesGame || work.Owner is null)
            || product == LauncherProduct.Unreal && work.Owner is null) ? work.Cause : null;

    /// <summary>Starts a program and steps aside for it. The launcher stays open for work that runs or waits for the program to close.</summary>
    public async Task<bool> LaunchAsync(LauncherProduct product, Func<ProcessStartInfo> create)
    {
        if (IsStarting(product)) return false;
        _starting[product] = Time.GetTimestamp();
        Invalidate(Part.Blades);
        bool downloads = Gate.Current is { CanPause: true };
        try
        {
            if (downloads) await PauseMaps();
            // The last moment to ask: every step before this one took time.
            if (BusyFor(product) is { } busy)
            {
                _starting.Remove(product);
                Invalidate(Part.Blades);
                Notices.Show(Severity.Info, busy);
                return false;
            }

            int? id = await Task.Run(() => Host.Programs.Start(create()));
            if (product == LauncherProduct.Ps2 && id is { } started) _ps2 = StartedProgram.Keep(Ps2File, started, Host.Programs);
        }
        catch (Exception ex)
        {
            _starting.Remove(product);
            Invalidate(Part.Blades);
            Log.Write(Wording.Name(product) + " could not be started", ex);
            Notices.Show(Severity.Error, $"{Wording.Name(product)} could not be started. {Problems.Text(ex)}");
            return false;
        }

        Notices.Clear();
        await RefreshRunningAsync();
        if (Settings.CloseOnPlay && product != LauncherProduct.Editor && !Gate.Busy && !downloads) Platform.Close();
        else Platform.Minimise();
        return true;
    }

    public void ShowProgram(LauncherProduct product) => Run(async () =>
    {
        IReadOnlyList<int> running = Running.Of(product);
        if (!await Task.Run(() => Host.Programs.Show(running))) Notices.Show(Severity.Info, $"{Wording.Name(product)} is running. Switch to its window.");
    });

    public void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Platform.OpenFolder(folder);
        }
        catch (Exception ex)
        {
            Log.Write("A folder could not be opened", ex);
            Notices.Show(Severity.Warning, "The folder could not be opened.");
        }
    }

    public void OpenFile(string file)
    {
        try { Platform.OpenFile(file); }
        catch (Exception ex)
        {
            Log.Write("A file could not be opened", ex);
            Notices.Show(Severity.Warning, "The file could not be opened. It is " + file);
        }
    }

    public void OpenLink(string url)
    {
        try { Platform.OpenLink(url); }
        catch (Exception ex)
        {
            Log.Write("A link could not be opened", ex);
            Notices.Show(Severity.Warning, "Your browser could not be opened. The address is " + url);
        }
    }

    public void Dispose()
    {
        Checks.Dispose();
        _switch.Dispose();
    }
}
