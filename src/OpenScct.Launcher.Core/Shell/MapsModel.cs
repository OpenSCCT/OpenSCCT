using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using OpenScct.Launcher.Content;
using OpenScct.Launcher.Versioning;
using OpenScct.Maps;

namespace OpenScct.Launcher.Shell;

/// <summary>The Maps page: the list with its filters, the one download queue, and removal.</summary>
internal sealed class MapsModel
{
    private const string InUse = "Close the game and the Editor to change maps.";
    private const string AnyCollection = "All collections", AnyMode = "All modes";
    private static readonly string[] Orders = ["Name", "Collection", "Largest first", "Smallest first", "Not installed first"];

    /// <summary>A question comes before more than this is downloaded in one go.</summary>
    private const long AskAbove = 1_000_000_000;

    private readonly ShellContext _shell;
    private MapFilter _filter;
    private string _search = string.Empty, _collection = AnyCollection, _mode = AnyMode;
    private int _order;
    private string? _wanted;

    /// <summary>Downloads stepped aside and go on by themselves.</summary>
    private bool _paused;

    public MapsModel(ShellContext shell)
    {
        _shell = shell;
        shell.Queue = new MapQueue(shell.Packs, Path.Combine(shell.Layout.Cache, "map-queue.json"), FilesInUse) { Describe = Problems.Text };
        shell.Queue.Changed += () => shell.Platform.Post(() => shell.Invalidate(Part.Maps));
        shell.Gate.Freed += Continue;
        shell.PauseMaps = PauseAsync;
        shell.KeepMapsGoing = KeepGoing;
        if (!File.Exists(GoOn)) return;
        _paused = true;
        KeepGoing(false);
    }

    /// <summary>Left by a launcher that restarted itself in the middle of a download.</summary>
    private string GoOn => Path.Combine(_shell.Layout.Cache, "maps-go-on");

    private void KeepGoing(bool on)
    {
        try
        {
            if (!on) File.Delete(GoOn);
            else if (_paused && _shell.Queue.Left > 0) File.WriteAllText(GoOn, string.Empty);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _shell.Log.Write("The map downloads have to be resumed by hand", ex); }
    }

    /// <summary>Why map files cannot be changed, or null. Asked from any thread.</summary>
    private string? FilesInUse() =>
        _shell.Updates.OwnGameRunning || _shell.Platform.IsWindows && (_shell.Unreal.IsRunning || _shell.Editor.SharedContentInUse(_shell.Host.IsLiveEditorBridge)) ? InUse
        : _shell.Updates.GameRunning ? Wording.OtherCopy + " Close it to change maps." : null;

    // ---- the list --------------------------------------------------------------------------------------------------

    public void SetFilter(MapFilter filter) => Look(() => _filter = filter);

    public void SetSearch(string text) => Look(() => _search = text ?? string.Empty);

    /// <summary>The player looks for something else now, so the map of a link loses its mark.</summary>
    private void Look(Action change)
    {
        change();
        Unmark();
        _shell.Invalidate(Part.Maps);
    }

    /// <summary>The map of a link was used, or its page was left.</summary>
    public void Unmark()
    {
        if (_wanted is null) return;
        _wanted = null;
        _shell.Invalidate(Part.Maps);
    }

    public MapsState State()
    {
        IReadOnlyList<MapListing> all = _shell.Local.Maps;
        Dictionary<string, MapQueueItem> queue = _shell.Queue.Items.ToDictionary(i => i.Code, StringComparer.OrdinalIgnoreCase);
        int installed = all.Count(m => m.Pack is not null), updates = all.Count(m => m.State == MapState.UpdateAvailable);
        IReadOnlyList<MapListing> shown = Visible(all);
        bool reading = _shell.Checks.IsRunning(CheckList.Maps);
        Work? work = _shell.Gate.Current is { Owner: null, OfLauncher: false } own ? own : null;
        return new MapsState(_filter, _search, all.Count, installed, updates, shown.Select(m => Card(m, queue.GetValueOrDefault(m.Code))).ToList(), Choices(all), Actions(all, shown, queue, reading),
            work is null ? null : new WorkState(work.Status.Title, work.Stopping ? "Stopping" : work.Status.Detail, work.Status.Fraction,
                work.Stopping || !work.Status.CanCancel ? null : new UiAction(Wording.Cancel, () => { _paused = false; work.Cancel(); }, Icon: ActionIcon.Cancel), work.Stopping),
            Message(all, shown, reading), _shell.Index is null && reading) { Highlight = _wanted };
    }

    private IReadOnlyList<MapListing> Visible(IReadOnlyList<MapListing> all)
    {
        string search = _search.Trim();
        IEnumerable<MapListing> shown = all.Where(m => _filter switch { MapFilter.Installed => m.Pack is not null, MapFilter.Updates => m.State == MapState.UpdateAvailable, _ => true }
            && (_collection == AnyCollection || Collection(m) == _collection)
            && (_mode == AnyMode || m.Map?.Modes.Any(mode => ModeName(mode) == _mode) == true)
            && (search.Length == 0 || m.Title.Contains(search, StringComparison.CurrentCultureIgnoreCase) || m.Code.Contains(search, StringComparison.OrdinalIgnoreCase)
                || Collection(m).Contains(search, StringComparison.CurrentCultureIgnoreCase)));
        IOrderedEnumerable<MapListing> ordered = _order switch
        {
            1 => shown.OrderBy(Collection, StringComparer.CurrentCultureIgnoreCase),
            2 => shown.OrderByDescending(SizeOf),
            3 => shown.OrderBy(SizeOf),
            4 => shown.OrderBy(m => m.Pack is not null),
            _ => shown.OrderBy(m => 0),
        };
        return ordered.ThenBy(m => m.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(m => m.Code, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static long SizeOf(MapListing map) => map.Map?.DownloadSize() ?? 0;

    private SemVersion? Needs(MapListing map) => MapListing.Needs(map.Map, _shell.Local.Game);

    /// <summary>What "Download all" takes of some maps: what is not here, runs, and can be built on this PC.</summary>
    private bool Missing(MapListing map) => Missing(_shell.Local, map);

    public static bool Missing(LocalState local, MapListing map) => map is { State: MapState.Available, Map: { } entry } && MapListing.Needs(entry, local.Game) is null && (entry.SteamRecipe is null || local.SteamSource is not null);

    private MapCard Card(MapListing map, MapQueueItem? queued)
    {
        string size = Wording.Size(SizeOf(map));
        var more = new List<UiAction>();
        string? needs = Needs(map) is { } minimum ? $"Needs OpenSCCT {minimum}" : null;
        (MapCardState state, string status, UiAction main) = (queued?.State, map.State) switch
        {
            (MapQueueState.Waiting, _) => (MapCardState.Waiting, "Waiting", Stop()),
            (MapQueueState.Installing, _) => (MapCardState.Working, $"{(int)(Fraction() * 100)}%", Stop()),
            (MapQueueState.Failed, _) => (MapCardState.Failed, "Failed", new UiAction(Wording.TryAgain, () => Download([map]), Enabled: needs is null)),
            (_, MapState.Available) => (MapCardState.Available, needs ?? size, new UiAction("Download", () => Download([map]), Enabled: needs is null)),
            (_, MapState.UpdateAvailable) => (MapCardState.UpdateAvailable, needs ?? "Update, " + size, new UiAction(Wording.Update, () => Download([map]), Style: ActionStyle.Primary, Enabled: needs is null)),
            _ => (MapCardState.Installed, "Installed", new UiAction("Remove", () => Remove(map))),
        };
        if (queued?.State == MapQueueState.Failed) more.Add(new UiAction("Take out of the list of downloads", () => _shell.Queue.Remove(map.Code)));
        if (needs is not null) more.Add(new UiAction("Update OpenSCCT", () => _shell.ShowPage(LauncherPage.Play)));
        if (map.Pack is not null && queued is null && map.State == MapState.UpdateAvailable) more.Add(new UiAction("Remove", () => Remove(map)));
        more.Add(new UiAction("Open on GitHub", () => _shell.OpenLink(ContentStore.WebUrl), Icon: ActionIcon.Link));
        return new MapCard(map.Code, map.Title, status, state, state == MapCardState.Working ? Fraction() : 0, Use(main), more.ConvertAll(Use)) { Detail = Detail(map, queued?.Problem, needs) };

        UiAction Use(UiAction action) => !map.Code.Equals(_wanted, StringComparison.OrdinalIgnoreCase) ? action : action with { Run = () => { Unmark(); action.Run(); } };
        UiAction Stop() => new(Wording.Cancel, () => _shell.Queue.Remove(map.Code), Icon: ActionIcon.Cancel);
    }

    private double Fraction() => Math.Clamp(_shell.MapProgress?.ItemFraction ?? 0, 0, 1);

    private static string Detail(MapListing map, string? problem, string? needs)
    {
        var lines = new List<string>();
        if (problem is not null) lines.Add("The download failed. " + problem);
        if (needs is not null) lines.Add(needs);
        lines.Add("Collection: " + Collection(map));
        if (map.Map is { } entry)
        {
            lines.Add("Modes: " + string.Join(", ", entry.Modes.Select(ModeName)));
            lines.Add("Bots: " + (entry.BotNavigation is null ? "not supported" : "supported"));
            lines.Add("Size: " + Wording.Size(entry.DownloadSize()) + (entry.SteamRecipe is null ? string.Empty : ", built with your Steam copy"));
            if (entry.Version.Length > 0) lines.Add("Version: " + entry.Version);
        }
        else lines.Add("No longer in the map list");

        lines.Add("Map code: " + map.Code);
        if (map.Pack is { } pack) lines.Add("Downloaded: " + pack.InstalledAt.ToLocalTime().ToString("d", CultureInfo.CurrentCulture));
        return string.Join('\n', lines);
    }

    /// <summary>The group a player knows a map by. The catalogue files every extra PC map under "stock".</summary>
    internal static string Collection(MapListing map) => ContentIndex.ListedCategory(map.Map?.Category ?? map.Pack!.Id.Split('/')[0]) switch
    {
        "stock" when map.Title.StartsWith("Enhanced ", StringComparison.Ordinal) || map.Title.EndsWith(" 3v3", StringComparison.Ordinal) => "Enhanced",
        "stock" when map.Title.StartsWith("Phoenix's ", StringComparison.Ordinal) => "Phoenix",
        "stock" when map.Title.StartsWith("UMP ", StringComparison.Ordinal) => "UMP",
        "stock" when map.Title.StartsWith("Snake ", StringComparison.Ordinal) => "Snake",
        "stock" => "PC maps",
        "enhanced" => "Enhanced",
        "community" => "Community",
        "recovered" => "Recovered",
        "ports" when MapFamilies.IsDoubleAgent(map.Code) => "Double Agent",
        "ports" when map.Code.EndsWith('P') => "PlayStation 2",
        "ports" => "Other ports",
        _ => "Other",
    };

    /// <summary>"MercDeathmatch" as "Merc Deathmatch".</summary>
    internal static string ModeName(string mode) => string.Concat(mode.Select((c, i) => i > 0 && char.IsUpper(c) && char.IsLower(mode[i - 1]) ? " " + c : c.ToString()));

    private IReadOnlyList<UiChoice> Choices(IReadOnlyList<MapListing> all)
    {
        string[] collections = [AnyCollection, .. all.Select(Collection).Distinct().Order(StringComparer.CurrentCultureIgnoreCase)];
        string[] modes = [AnyMode, .. all.SelectMany(m => m.Map?.Modes ?? []).Select(ModeName).Distinct().Order(StringComparer.CurrentCultureIgnoreCase)];
        // A choice whose maps are gone would leave the list empty for no visible reason.
        if (!collections.Contains(_collection)) _collection = AnyCollection;
        if (!modes.Contains(_mode)) _mode = AnyMode;
        return
        [
            new UiChoice("Collection", collections, Array.IndexOf(collections, _collection), i => Look(() => _collection = collections[i])),
            new UiChoice("Mode", modes, Array.IndexOf(modes, _mode), i => Look(() => _mode = modes[i])),
            new UiChoice("Order", Orders, _order, i => Look(() => _order = i)),
        ];
    }

    private IReadOnlyList<UiAction> Actions(IReadOnlyList<MapListing> all, IReadOnlyList<MapListing> shown, Dictionary<string, MapQueueItem> queue, bool reading)
    {
        int queued = queue.Count;
        var actions = new List<UiAction>();
        List<MapListing> updates = all.Where(m => m.State == MapState.UpdateAvailable && Needs(m) is null && !queue.ContainsKey(m.Code)).ToList();
        List<MapListing> missing = shown.Where(m => Missing(m) && !queue.ContainsKey(m.Code)).ToList();
        if (queued > 0 && !_shell.Queue.Running)
            actions.Add(new UiAction(Wording.Resume, () => _shell.Run(RunAsync), Wording.Maps(queued), Style: ActionStyle.Primary, Enabled: _shell.Busy is null));
        if (updates.Count > 0) actions.Add(new UiAction("Update all", () => Download(updates), Wording.Maps(updates.Count), Style: ActionStyle.Primary));
        if (missing.Count > 0) actions.Add(new UiAction("Download all", () => _shell.Run(() => DownloadAllAsync(missing)), $"{Wording.Maps(missing.Count)}, {Wording.Size(missing.Sum(SizeOf))}"));
        if (queued > 0) actions.Add(new UiAction("Cancel all", CancelAll, Icon: ActionIcon.Cancel));
        actions.Add(new UiAction("Reload", () => _ = _shell.Checks.ReadAsync(CheckList.Maps), Enabled: !reading));
        actions.Add(new UiAction("Open on GitHub", () => _shell.OpenLink(ContentStore.WebUrl), Icon: ActionIcon.Link));
        return actions;
    }

    private UiMessage? Message(IReadOnlyList<MapListing> all, IReadOnlyList<MapListing> shown, bool reading)
    {
        var reload = new UiAction(Wording.TryAgain, () => _ = _shell.Checks.ReadAsync(CheckList.Maps), Enabled: !reading);
        if (_shell.Busy is { } busy && _shell.Gate.Current?.Owner is not null) return new UiMessage(Severity.Info, busy + " Maps you add are downloaded after that.");
        if (_shell.Checks.Last(CheckList.Maps)?.Problem is { } problem) return new UiMessage(Severity.Warning, _shell.Index is null ? "The map list has not loaded. " + problem : problem + " This is the last list that loaded.", reload);
        if (_shell.Index is { Problem: { } partly }) return new UiMessage(Severity.Warning, partly);
        if (_shell.Index is null && !reading) return new UiMessage(Severity.Info, "The map list has not been loaded.", reload with { Text = "Load" });
        if (_paused && _shell.Running.UsesMaps) return new UiMessage(Severity.Info, _shell.Running.OnlyOthers ? Wording.OtherCopy + " Downloads go on after you close it." : "Downloads go on after you close the game.");
        return shown.Count == 0 && all.Count > 0 ? new UiMessage(Severity.Info, _filter == MapFilter.All || _search.Length > 0 ? "No map matches."
            : all.All(m => m.Pack is null) ? "No maps are downloaded yet." : _filter == MapFilter.Updates ? "All maps are up to date." : "No map matches.") : null;
    }

    // ---- downloads -------------------------------------------------------------------------------------------------

    private async Task DownloadAllAsync(IReadOnlyList<MapListing> maps)
    {
        long size = maps.Sum(SizeOf);
        if (size > AskAbove && !await _shell.Questions.ConfirmAsync($"Download {Wording.Maps(maps.Count)}?", $"They are {Wording.Size(size)} to download. You can go on with other things, and stop at any time.", "Download", ActionStyle.Primary)) return;
        // Some can have come or gone while the question was open.
        HashSet<string> wanted = maps.Select(m => m.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Download(_shell.Local.Maps.Where(m => wanted.Contains(m.Code) && Missing(m)).ToList());
    }

    private void Download(IReadOnlyList<MapListing> maps)
    {
        _shell.Queue.Add(maps.Where(m => Needs(m) is null).Select(m => m.Map).OfType<ContentMap>());
        _shell.Notices.Clear("maps");
        // Behind other work they wait, and start when it is done.
        if (_shell.Gate.Busy || _shell.MakingRoom) _paused |= !_shell.Queue.Running;
        else _shell.Run(RunAsync);
    }

    private void CancelAll()
    {
        _paused = false;
        _shell.Queue.Clear();
        if (_shell.Gate.Current is { Owner: null, CanPause: true } work) work.Cancel();
        // The one at work is given up too.
        foreach (MapQueueItem item in _shell.Queue.Items) _shell.Queue.Remove(item.Code);
    }

    private async Task RunAsync()
    {
        if (_shell.Gate.Busy || _shell.MakingRoom || _shell.Queue.Running) return;
        _paused = false;
        MapQueueResult? ended = null;
        WorkResult? result = await _shell.Gate.RunAsync(new Work(_shell.Gate, null, "Maps are being downloaded.", new WorkStatus("Downloading maps", string.Empty)) { CanPause = true }, async work =>
        {
            ContentIndex index = _shell.Index is { FromOfflineCache: false } known && !_shell.Checks.IsDue(CheckList.Maps) ? known
                : await Task.Run(() => _shell.Packs.FetchIndexAsync(work.Token), work.Token);
            if (index.FromOfflineCache) throw new ShellException("The map list could not be reached. Check your internet connection.");
            _shell.Index = index;
            var progress = new Direct<ContentDownloadProgress>(p =>
            {
                _shell.MapProgress = p;
                work.Report(new WorkStatus(p.Count > 1 ? $"Downloading map {p.Number} of {p.Count}" : "Downloading " + p.Title,
                    p.Total > 0 ? Wording.Progress(p.Received, p.Total, p.BytesPerSecond) : p.Title, p.Total > 0 ? p.Fraction : null) { Received = p.Received, Total = p.Total });
            });
            ended = await _shell.Queue.RunAsync(index, progress, work.Token);
        }, _shell.RefreshLocalAsync);
        if (result is null) return;
        _shell.MapProgress = null;
        if (result is { End: WorkEnd.Failed, Problem: { } problem })
        {
            _shell.Log.Write("Maps could not be downloaded", problem);
            _shell.Notices.Show(Severity.Error, "The download stopped. " + Problems.Text(problem), new UiAction(Wording.Resume, () => _shell.Run(RunAsync)), "maps");
            return;
        }

        if (ended is null) return;
        if (ended.End == MapQueueEnd.InUse) _paused = true;
        // Downloads that step aside say nothing. After a stop the player hears what had finished.
        if (ended.End == MapQueueEnd.Stopped && _paused || ended.Installed.Count == 0 && (ended.Success || ended.End == MapQueueEnd.Stopped)) return;
        // What is left and failed can be tried again from here, on any page.
        UiAction? again = ended.Left > 0 && ended.End is not (MapQueueEnd.InUse or MapQueueEnd.Stopped) ? new UiAction(ended.End == MapQueueEnd.Done ? Wording.TryAgain : Wording.Resume, () => _shell.Run(RunAsync)) : null;
        _shell.Notices.Show(ended.Success || ended.End == MapQueueEnd.Stopped ? Severity.Info : Severity.Warning, Summary(ended), again, "maps");
    }

    internal static string Summary(MapQueueResult result)
    {
        var text = new List<string>();
        if (result.Installed.Count > 0) text.Add(result.Installed.Count == 1 ? $"{result.Installed[0]} is installed." : $"{result.Installed.Count} maps are installed.");
        if (result.Failed.Count > 0) text.Add($"{Wording.List(result.Failed.Select(f => f.Title).Take(3).ToList())}{(result.Failed.Count > 3 ? " and others" : string.Empty)} could not be downloaded. {result.Failed[0].Problem}");
        string? end = result.End switch
        {
            MapQueueEnd.Offline => Problems.Lost,
            MapQueueEnd.DiskFull or MapQueueEnd.InUse => result.Problem,
            _ => null,
        };
        if (end is not null) text.Add(end);
        if (result.End != MapQueueEnd.Done && result.Left > 0) text.Add(Wording.Maps(result.Left) + (result.Left == 1 ? " is" : " are") + " still waiting.");
        return string.Join(' ', text);
    }

    private async Task PauseAsync()
    {
        if (_shell.Gate.Current is not { CanPause: true } work) return;
        _paused = true;
        work.Cancel();
        await _shell.Gate.IdleAsync();
    }

    /// <summary>Goes on with downloads that stepped aside, once nothing is in their way. Ask as often as you like.</summary>
    public void Continue()
    {
        if (!MayContinue) return;
        if (_shell.Queue.Left == 0) _paused = false;
        else _shell.Run(async () =>
        {
            // The Editor's own tools are only seen by a longer look.
            if (await Task.Run(FilesInUse) is null && MayContinue) await RunAsync();
        });
    }

    private bool MayContinue => _paused && !_shell.Gate.Busy && !_shell.MakingRoom && !_shell.Running.UsesMaps && !_shell.IsAnyStarting;

    // ---- remove ----------------------------------------------------------------------------------------------------

    private void Remove(MapListing map) => _shell.Run(async () =>
    {
        if (!await _shell.Questions.ConfirmAsync($"Remove {map.Title}?", "The map is deleted from this PC. " + (map.Map is null ? "It is not in the map list any more, so it cannot be downloaded again." : "You can download it again at any time."), "Remove")) return;
        WorkResult? result = await _shell.WorkAsync(null, "A map is being removed.", new WorkStatus("Removing " + map.Title, string.Empty, CanCancel: false), _ => Task.Run(() =>
        {
            if (FilesInUse() is { } reason) throw new ShellException(reason);
            _shell.Packs.RemoveMap(map.Code);
        }));
        if (result?.End == WorkEnd.Done) _shell.Notices.Show(Severity.Info, $"{map.Title} was removed.", key: "maps");
        else if (result?.Problem is { } problem) _shell.Notices.Show(Severity.Error, $"{map.Title} was not removed. {Problems.Text(problem)}", new UiAction(Wording.TryAgain, () => Remove(map)), "maps");
    });

    // ---- links -----------------------------------------------------------------------------------------------------

    /// <summary>Turns to the page and finds the map of a link. The list may have to load first.</summary>
    public void Find(string code)
    {
        (_filter, _collection, _mode, _search, _wanted) = (MapFilter.All, AnyCollection, AnyMode, code, code);
        _shell.ShowPage(LauncherPage.Maps);
        _shell.Invalidate(Part.Maps);
        _shell.Run(async () =>
        {
            if (_shell.Index is null)
            {
                await _shell.Checks.ReadAsync(CheckList.Maps);
                await _shell.RefreshLocalAsync();
            }

            if (_shell.Local.Maps.Any(m => m.Code.Equals(code, StringComparison.OrdinalIgnoreCase)) || _wanted != code) return;
            (_search, _wanted) = (string.Empty, null);
            _shell.Invalidate(Part.Maps);
            _shell.Notices.Show(Severity.Info, SteamVersusMaps.Contains(code) ? $"The map {code} comes with the game files, so there is nothing to download."
                : _shell.Index is null ? "The map list has not loaded. Try the link again later." : $"The map {code} is not in the map list.", key: "maps");
        });
    }
}
