using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.Editor;
using OpenScct.Launcher.GitHub;
using OpenScct.Launcher.Unreal;
using OpenScct.Launcher.Update;
using OpenScct.Launcher.Versioning;
using OpenScct.Maps;

namespace OpenScct.Launcher.Shell;

/// <summary>The launcher behind the window. It connects the parts and builds one state from them. Lives on the UI thread.</summary>
public sealed class LauncherModel : ILauncher, IDisposable
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    /// <summary>Running programs are looked for every so many seconds.</summary>
    private const int ProbeEvery = 3;

    private readonly ShellContext _shell;
    private readonly Requests _requests;
    private readonly GameFlow _game;
    private readonly EditorFlow _editor;
    private readonly UnrealFlow _unreal;
    private readonly RetailFlow _retail;
    private readonly Ps2Flow _ps2;
    private readonly MapsModel _maps;
    private readonly NewsModel _news;
    private readonly SettingsModel _settings;
    private readonly LauncherSelfUpdate _self;
    private LauncherPage _page;
    private LauncherProduct _selected;
    private LauncherState? _state;
    private Part _dirty = Part.All;
    private bool _posted, _ready, _started, _probing, _closing, _closeAsked, _disposed;
    private int _seconds;
    private ITimer? _timer;

    public LauncherModel(LauncherHost host, ILauncherPlatform platform)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(platform);
        _shell = new ShellContext(host, platform, Invalidate);
        _requests = new Requests(_shell);
        _shell.Checks = new CheckScheduler(host.Time, list => Reads(_shell, list), () => _shell.Settings.CheckOnStart, ReadAsync, () => Invalidate(Part.All));
        _maps = new MapsModel(_shell);
        var steam = new SteamFolder(_shell);
        var files = new GameFiles(_shell);
        _game = new GameFlow(_shell, files, _requests);
        _editor = new EditorFlow(_shell, _game, files, _requests);
        _unreal = new UnrealFlow(_shell, steam);
        _retail = new RetailFlow(_shell);
        _ps2 = new Ps2Flow(_shell);
        _news = new NewsModel(_shell);
        _settings = new SettingsModel(_shell, _game, _editor, _unreal, _retail, _ps2, steam);
        _self = new LauncherSelfUpdate(_shell, _requests, closing => _closing = closing);
        _shell.ShowPage = ShowPage;
        _shell.ShowNews = product => { SelectProduct(product); ShowPage(LauncherPage.News); };
        _shell.StopSelfUpdate = _self.StopAsync;
        (_requests.Play, _requests.Select, _requests.FindMap) = (_game.PlayAsync, SelectProduct, _maps.Find);
        _shell.SettingsRead = () => _selected = LastSelected();
        _selected = LastSelected();
        _ready = true;
    }

    private LauncherProduct LastSelected() => _shell.Settings.SelectedProduct switch
    {
        "Retail" => LauncherProduct.RetailPc,
        { } name when Enum.TryParse(name, out LauncherProduct saved) && Enum.IsDefined(saved) => saved,
        _ => LauncherProduct.Game,
    };

    public event Action? Changed;

    /// <summary>For tests.</summary>
    internal ShellContext Shell => _shell;

    /// <summary>A list that is read for what is on the Play page. Nobody waits for the releases of a hidden product.</summary>
    internal static bool Reads(ShellContext shell, CheckList list) => list switch
    {
        CheckList.Editor => shell.Shows(LauncherProduct.Editor),
        CheckList.Unreal => shell.Shows(LauncherProduct.Unreal),
        _ => true,
    };

    // ---- the state -------------------------------------------------------------------------------------------------

    public LauncherState State
    {
        get
        {
            if (_state is not null && _dirty == 0) return _state;
            Part dirty = _state is null ? Part.All : _dirty;
            _dirty = 0;
            LauncherProduct selected = _shell.Shows(_selected) ? _selected : LauncherProduct.Game;
            return _state = new LauncherState(_page, selected,
                dirty.HasFlag(Part.Blades) ? Blades() : _state!.Blades,
                dirty.HasFlag(Part.Maps) ? _maps.State() : _state!.Maps,
                dirty.HasFlag(Part.News) ? _news.State() : _state!.News,
                dirty.HasFlag(Part.Settings) ? _settings.State() : _state!.Settings,
                _self.State(), _shell.Settings.FilmPlaying, _shell.Notices.Current, _shell.Questions.Current);
        }
    }

    private List<BladeState> Blades()
    {
        var blades = new List<BladeState> { _game.Blade() };
        if (_shell.Shows(LauncherProduct.Editor)) blades.Add(_editor.Blade());
        if (_shell.Shows(LauncherProduct.Unreal)) blades.Add(_unreal.Blade());
        if (_shell.Shows(LauncherProduct.RetailPc)) blades.Add(_retail.Blade());
        if (_shell.Shows(LauncherProduct.Ps2)) blades.Add(_ps2.Blade());
        return blades;
    }

    /// <summary>Several changes in one go reach the window as one.</summary>
    private void Invalidate(Part parts)
    {
        _dirty |= parts;
        if (_state is not null && parts == 0)
        {
            _state = _state with
            {
                Page = _page, Selected = _shell.Shows(_selected) ? _selected : LauncherProduct.Game, Launcher = _self.State(), FilmPlaying = _shell.Settings.FilmPlaying,
                Notice = _shell.Notices.Current, Question = _shell.Questions.Current,
            };
        }

        if (_posted || !_ready || _disposed) return;
        _posted = true;
        _shell.Platform.Post(() =>
        {
            _posted = false;
            if (_disposed) return;
            _requests.Reword();
            Changed?.Invoke();
            _requests.Next();
        });
    }

    // ---- the window ------------------------------------------------------------------------------------------------

    public void Start()
    {
        if (_started) return;
        _started = true;
        if (_shell.Host.StartProblem is { } problem) _shell.Notices.Show(Severity.Warning, problem, key: "start");
        _shell.TellUnreadSettings();
        _shell.Run(async () =>
        {
            await _shell.RefreshRunningAsync();
            await _game.TidyAsync();
            await _unreal.FinishPendingAsync();
            await _shell.RefreshLocalAsync();
            _timer = _shell.Time.CreateTimer(_ => _shell.Platform.Post(Tick), null, Second, Second);
            _shell.Checks.Start();
            await _self.StartAsync();
            await _shell.Content.CleanAsync();
        });
    }

    public void ShowPage(LauncherPage page)
    {
        _page = page;
        if (page != LauncherPage.Maps) _maps.Unmark();
        if (page == LauncherPage.News) _news.Select(_selected);
        // The list is asked for here, so it is read even when the launcher does not check by itself.
        if (page == LauncherPage.Maps && _shell.Checks.IsDue(CheckList.Maps)) _ = _shell.Checks.ReadAsync(CheckList.Maps);
        Invalidate(0);
    }

    public void SelectProduct(LauncherProduct product)
    {
        _selected = _shell.Shows(product) ? product : LauncherProduct.Game;
        string name = _selected == LauncherProduct.RetailPc ? "Retail" : _selected.ToString();
        // A full or read-only disk is no reason to speak up here. What locked settings name is not known, so the choice counts in any case.
        if (_shell.SettingsLocked || _shell.Settings.SelectedProduct != name) _shell.Save(s => s.SelectedProduct = name, quiet: true);
        Invalidate(0);
    }

    public void SetMapFilter(MapFilter filter) => _maps.SetFilter(filter);

    public void SetMapSearch(string text) => _maps.SetSearch(text);

    public void SetFilmPlaying(bool playing) => _shell.Save(s => s.FilmPlaying = playing, quiet: true);

    public void Activated()
    {
        if (!_started) return;
        _shell.Run(async () =>
        {
            await _shell.RefreshLocalAsync();
            await LookAroundAsync();
        });
    }

    public void Open(LauncherRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        _requests.Add(request);
    }

    // ---- time ------------------------------------------------------------------------------------------------------

    private void Tick()
    {
        if (_disposed) return;
        _shell.Gate.Current?.Show();
        if (_seconds++ % ProbeEvery == 0) _shell.Run(LookAroundAsync);
    }

    /// <summary>What closed, what can go on, and what is due to be read.</summary>
    private async Task LookAroundAsync()
    {
        if (_probing) return;
        _probing = true;
        try
        {
            _shell.ReadSettingsAgain();
            await _shell.RefreshRunningAsync();
            await _game.TidyAsync();
            await _game.FinishPendingAsync();
            await _unreal.FinishPendingAsync();
            _maps.Continue();
            _shell.Checks.Tick();
        }
        finally { _probing = false; }
    }

    /// <summary>Reads one list. The game's preview setting is the one the player sees, so it counts for every product.</summary>
    private async Task<CheckOutcome> ReadAsync(CheckList list, CancellationToken cancel)
    {
        try
        {
            switch (list)
            {
                case CheckList.Editor:
                {
                    bool previews = _shell.Settings.IncludePrereleases;
                    EditorCheck check = await Task.Run(() => _shell.Editor.CheckAsync(previews, cancel), cancel);
                    if (Keeps(check.Feed, _shell.EditorCheck)) _shell.EditorCheck = check;
                    _editor.Checked();
                    return Outcome(check.Feed);
                }

                case CheckList.Unreal:
                {
                    bool previews = _shell.Settings.IncludePrereleases;
                    UnrealCheck check = await Task.Run(() => _shell.Unreal.CheckAsync(previews, cancel), cancel);
                    if (Keeps(check.Feed, _shell.UnrealCheck)) _shell.UnrealCheck = check;
                    _unreal.Checked();
                    return Outcome(check.Feed);
                }

                case CheckList.Maps:
                {
                    ContentIndex index = await Task.Run(() => _shell.Packs.FetchIndexAsync(cancel), cancel);
                    if (!index.FromOfflineCache || _shell.Index is null) _shell.Index = index;
                    await _shell.RefreshLocalAsync();
                    return new CheckOutcome(index.FromOfflineCache ? "GitHub could not be reached. Check your internet connection." : null);
                }

                default:
                {
                    bool previews = _shell.Settings.IncludePrereleases;
                    SemVersion.TryParse(_shell.Host.Version, out SemVersion? launcher);
                    UpdateCheck check = await Task.Run(() => _shell.Updates.CheckAsync(previews, launcher, cancel), cancel);
                    if (Keeps(check.Feed, _shell.GameCheck)) _shell.GameCheck = check;
                    _game.Checked();
                    _shell.Run(_self.CheckedAsync);
                    return Outcome(check.Feed);
                }
            }
        }
        catch (Exception ex)
        {
            if (!cancel.IsCancellationRequested) _shell.Log.Write($"The {list} list could not be read", ex);
            return new CheckOutcome(ex is IOException && list == CheckList.Maps ? "GitHub could not be reached. Check your internet connection." : Problems.Text(ex));
        }

        // A failed look does not take back what an earlier one found.
        static bool Keeps(ReleaseFeed feed, object? last) => feed.Problem is null || last is null;
    }

    private static CheckOutcome Outcome(ReleaseFeed feed) => new(Problems.Text(feed), feed.RateLimitReset);

    // ---- closing ---------------------------------------------------------------------------------------------------

    public bool RequestClose()
    {
        if (_closing || !_shell.Gate.Busy)
        {
            Dispose();
            return true;
        }

        if (!_closeAsked)
        {
            _closeAsked = true;
            _shell.Run(AskToCloseAsync);
        }

        return false;
    }

    private async Task AskToCloseAsync()
    {
        try
        {
            if (_shell.Gate.Current is not { } work) return;
            bool stops = work.Status.CanCancel;
            Chosen chosen = await _shell.Questions.AskAsync(stops ? "Stop and close the launcher?" : "Close the launcher after this step?",
                work.Cause + (stops ? " What is downloaded is kept, and you can go on later." : " This step cannot be stopped. The launcher closes right after it."),
                [new Answer(stops ? "Stop and close" : "Close after this step", ActionStyle.Danger), new Answer("Keep going")]);
            if (chosen.Index != 0) return;
            // A step that cannot be stopped can have begun meanwhile. Then the launcher waits for it.
            while (_shell.Gate.Current is { } now)
            {
                now.Cancel();
                await Task.WhenAny(_shell.Gate.IdleAsync(), Task.Delay(Second, _shell.Time));
            }

            _closing = true;
            _shell.Platform.Close();
        }
        finally { _closeAsked = false; }
    }

    public void SystemClosing()
    {
        _closing = true;
        _shell.Gate.Current?.Cancel();
        Dispose();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer?.Dispose();
        _self.Dispose();
        _shell.Dispose();
    }
}
