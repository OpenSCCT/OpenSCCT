using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenScct.Launcher.Content;
using OpenScct.Launcher.Launch;
using OpenScct.Maps;

namespace OpenScct.Launcher.App;

/// <summary>
/// The Maps page: the extra maps of OpenSCCT-Content (docs/CONTENT-PACKS.md) as picture cards with search, filters and
/// a details panel. Downloads queue, so the player can keep browsing while they run.
/// </summary>
internal sealed class MapBrowser : TableLayoutPanel
{
    private enum MapFilter { All, Available, Downloaded, Updates }

    private const string AllCollections = "All collections";
    private const string AllModes = "All modes";
    private static readonly string[] SortNames = ["Sort by name", "Sort by collection", "Largest first", "Smallest first"];

    private readonly ContentStore _store;
    private readonly MapQueue _queue;
    private readonly Func<bool>? _sharedContentInUse;
    private readonly Func<bool>? _launcherBusy;
    private readonly MapPictures _pictures;
    private readonly MapGrid _grid;
    private readonly Label _title = Theme.Label("Maps", new Font("Segoe UI Semibold", 14.5f));
    private readonly TextBox _search = Theme.TextBox();
    private readonly SearchField _searchField;
    private readonly ChoiceButton _collection = new("Collection");
    private readonly ChoiceButton _mode = new("Mode");
    private readonly ChoiceButton _sort = new("Sort");
    private readonly Dictionary<MapFilter, Button> _chips = [];
    private readonly Button _updateAll = Theme.Button("Update all");
    private readonly Button _refresh = Theme.QuietButton("Refresh");
    private readonly Button _web = Theme.QuietButton("Open on GitHub");
    private readonly TableLayoutPanel _body = new() { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = new Padding(0) };
    private readonly TableLayoutPanel _details = Theme.Grid(Theme.Fill(), Theme.Auto());
    private readonly Panel _picture = new() { Height = 200, Margin = new Padding(0, 0, 0, 12) };
    private readonly Label _name = Theme.Wrapping(Theme.Label(string.Empty, Theme.PlayFont));
    private readonly Label _state = Theme.Wrapping(Theme.Label(string.Empty, Theme.Body, Theme.Muted));
    private readonly Label _facts = Theme.Wrapping(Theme.Label(string.Empty, Theme.Body, Theme.Muted));
    private readonly Button _download = Theme.Button("Download");
    private readonly Button _remove = Theme.Button("Remove");
    private readonly FlowLayoutPanel _actions;
    private readonly GreenProgressBar _progress = new();
    private readonly Label _status = Theme.Label(string.Empty, Theme.Small, Theme.Muted);
    private readonly Button _stop = Theme.Button("Stop");
    private readonly Button _resume = Theme.Button("Resume");

    private readonly CancellationTokenSource _closing = new();
    private bool _removing;
    private List<MapEntry> _all = [];
    private ContentIndex? _index;
    private long _indexAt;
    private double _currentFraction;
    private CancellationTokenSource? _work;
    private string? _requestedMap;
    private MapFilter _show;
    private ThemePalette _palette = ThemePalette.Game;
    private bool _loading;

    /// <summary>How old the list may be before the page asks for it again.</summary>
    private const long ListAge = 10 * 60 * 1000;

    /// <param name="store">Where downloaded content packs go (the game reads them from there).</param>
    /// <param name="queue">The downloads into <paramref name="store"/>; the first game file download adds to them too.</param>
    /// <param name="sharedContentInUse">True while a program reads the shared map files. Asked on any thread.</param>
    /// <param name="launcherBusy">True while the launcher itself installs or removes something.</param>
    public MapBrowser(ContentStore store, MapQueue queue, Func<bool>? sharedContentInUse = null, Func<bool>? launcherBusy = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(queue);
        (_store, _queue, _sharedContentInUse, _launcherBusy) = (store, queue, sharedContentInUse, launcherBusy);
        _pictures = new MapPictures(_store.SvMapRoot);
        _grid = new MapGrid(_pictures) { Name = "MapGrid", Dock = DockStyle.Fill, Margin = new Padding(0) };
        Name = "MapBrowser";
        Dock = DockStyle.Fill;
        Margin = new Padding(0);
        BackColor = Theme.Background;
        ColumnCount = 1;
        ColumnStyles.Add(Theme.Fill());

        _title.UseMnemonic = false;
        _title.Margin = new Padding(0, 8, 0, 8);
        _title.Anchor = AnchorStyles.Left;
        var header = Theme.Grid(Theme.Fill(), Theme.Auto());
        FlowLayoutPanel links = Theme.Flow(false, _refresh, _web);
        links.Anchor = AnchorStyles.Right;
        Theme.AddRow(header, _title, links);

        _search.Name = "MapSearch";
        _search.AccessibleName = "Search maps";
        _searchField = new SearchField(_search, "Search by name or code")
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom, Margin = new Padding(0, 0, 8, 0), Size = new Size(120, 34),
        };
        _collection.SetItems(AllCollections);
        _mode.SetItems(AllModes);
        _sort.SetItems(SortNames);
        _sort.Margin = new Padding(0);
        var filters = Theme.Grid(Theme.Fill(), Theme.Auto(), Theme.Auto(), Theme.Auto());
        Theme.AddRow(filters, _searchField, _collection, _mode, _sort);

        FlowLayoutPanel chips = Theme.Flow();
        chips.WrapContents = true;
        chips.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        chips.Margin = new Padding(0, 10, 0, 10);
        foreach (MapFilter show in Enum.GetValues<MapFilter>())
        {
            Button chip = Theme.Button(string.Empty);
            chip.Margin = new Padding(0, 0, 6, 0);
            chip.Click += (_, _) => { _show = show; _grid.ScrollToTop(); Fill(); };
            _chips[show] = chip;
            chips.Controls.Add(chip);
        }
        _updateAll.Margin = new Padding(6, 0, 0, 0);
        _updateAll.Visible = false;
        chips.Controls.Add(_updateAll);

        _details.Name = "MapDetails";
        _details.BackColor = Theme.Panel;
        _details.Padding = new Padding(14);
        _details.Margin = new Padding(14, 0, 0, 0);
        _details.AutoSize = false;
        _details.Dock = DockStyle.Fill;
        _picture.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _picture.Paint += (_, e) =>
        {
            if (_grid.Selected is not [var entry]) return;
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            MapGrid.PaintPicture(e.Graphics, _picture.ClientRectangle, _pictures.Get(entry.Code), entry.Title, _palette);
        };
        _picture.Resize += (_, _) => _picture.Invalidate();
        LibraryVisuals.Round(_picture, 10);
        _name.UseMnemonic = _state.UseMnemonic = _facts.UseMnemonic = _status.UseMnemonic = false;
        _name.Margin = new Padding(0);
        _state.Margin = new Padding(0, 4, 0, 0);
        _facts.Margin = new Padding(0, 12, 0, 0);
        _download.Margin = new Padding(0, 0, 8, 0);
        _remove.Margin = new Padding(0);
        _actions = Theme.Flow(false, _download, _remove);
        _actions.Margin = new Padding(0, 14, 0, 0);
        foreach (Control row in new Control[] { _picture, _name, _state, _facts, _actions }) Theme.AddRow(_details, row);
        foreach (Control row in new Control[] { _picture, _name, _state, _facts, _actions }) _details.SetColumnSpan(row, 2);

        _body.ColumnStyles.Add(Theme.Fill());
        _body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 270));
        _body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _body.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
        _body.Controls.Add(_grid, 0, 0);
        _body.Controls.Add(_details, 1, 0);

        _progress.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _progress.Margin = new Padding(12, 0, 12, 0);
        _progress.Visible = false;
        _status.Name = "MapStatus";
        _status.AccessibleRole = AccessibleRole.Alert;
        _status.Anchor = AnchorStyles.Left;
        _status.Margin = new Padding(0, 6, 0, 6);
        _stop.Visible = _resume.Visible = false;
        _stop.Margin = _resume.Margin = new Padding(0);
        var footer = Theme.Grid(Theme.Auto(), Theme.Fill(), Theme.Auto());
        footer.Margin = new Padding(0, 6, 0, 0);
        FlowLayoutPanel run = Theme.Flow(false, _resume, _stop);
        run.Margin = new Padding(0);
        Theme.AddRow(footer, _status, _progress, run);

        void Row(Control c, RowStyle style)
        {
            RowStyles.Add(style);
            Controls.Add(c, 0, RowCount++);
        }
        RowCount = 0;
        Row(header, new RowStyle(SizeType.AutoSize));
        Row(filters, new RowStyle(SizeType.AutoSize));
        Row(chips, new RowStyle(SizeType.AutoSize));
        Row(_body, new RowStyle(SizeType.Percent, 100));
        Row(footer, new RowStyle(SizeType.AutoSize));

        _search.TextChanged += (_, _) => { _grid.ScrollToTop(); Fill(); };
        foreach (ChoiceButton picker in new[] { _collection, _mode, _sort })
            picker.Changed += (_, _) => { _grid.ScrollToTop(); Fill(); };
        _grid.SelectionChanged += (_, _) => RefreshDetails();
        _grid.Activated += entry =>
        {
            if (entry.Activity == MapActivity.Queued) Unqueue(entry.Code);
            else Enqueue([entry]);
        };
        _download.Click += (_, _) => Enqueue(_grid.Selected);
        _remove.Click += async (_, _) => await RemoveSelectedAsync();
        _updateAll.Click += (_, _) => Enqueue(_all.Where(e => e.State == MapState.UpdateAvailable));
        _refresh.Click += async (_, _) => await LoadIndexAsync();
        _stop.Click += (_, _) => Stop();
        _resume.Click += async (_, _) => await ResumeAsync();
        _queue.Changed += OnQueueChanged;
        _web.Click += (_, _) => OpenWeb();
        _body.SizeChanged += (_, _) => Adapt();
        Fill();
    }

    /// <summary>Raised when downloads start and when the last one has settled.</summary>
    public event EventHandler? BusyChanged;

    /// <summary>Raised when the list has loaded or the downloaded maps have changed.</summary>
    public event EventHandler? ListChanged;

    /// <summary>The newest list that loaded, or null.</summary>
    public ContentIndex? Index => _index;

    /// <summary>Downloaded maps with a newer copy in the list.</summary>
    public int UpdateCount { get; private set; }

    /// <summary>Map files are being downloaded or installed. Loading the list does not count.</summary>
    public bool Busy => _work is not null;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Heading { get => _title.Text; set => _title.Text = value; }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public ThemePalette Palette
    {
        get => _palette;
        set { _palette = _searchField.Palette = _grid.Palette = _collection.Palette = _mode.Palette = _sort.Palette = value; RefreshChips(); RefreshDetails(); }
    }

    /// <summary>The page came into view: picks up maps added or removed elsewhere and loads the list once.</summary>
    public void Open()
    {
        Rescan();
        if (_index is null || Environment.TickCount64 - _indexAt > ListAge) _ = LoadIndexAsync();
        if (_index is not null) SelectRequestedMap();
    }

    /// <summary>
    /// Loads the list for an update check, unless it has just been loaded. Being offline is no failure of the check.
    /// </summary>
    public Task CheckAsync() => _index is { FromOfflineCache: false } && Environment.TickCount64 - _indexAt < ListAge / 10 ? Task.CompletedTask : LoadIndexAsync();

    /// <summary>Takes over a list that was loaded elsewhere.</summary>
    public void SetIndex(ContentIndex index)
    {
        (_index, _indexAt) = (index, Environment.TickCount64);
        Rescan();
    }

    /// <summary>Selects the map a website link names, once the list is there. It never starts a download.</summary>
    public void ReviewMap(string code)
    {
        if (!WebMapRequest.IsValidCode(code)) return;
        _requestedMap = code;
        if (_index is not null) SelectRequestedMap();
    }

    /// <summary>Stops the running download. It and the waiting ones stay in the queue.</summary>
    public void Stop()
    {
        if (_work is null) return;
        _work.Cancel();
        SetStatus("Stopping…", Theme.Muted);
    }

    // ---- the list --------------------------------------------------------------------------------------------------

    /// <summary>Reads what is downloaded and pairs it with the catalogue.</summary>
    public void Rescan()
    {
        _all = MapListing.Read(_index, _store).Select(m => new MapEntry(m)).ToList();
        UpdateCount = _index is { FromOfflineCache: false } ? _all.Count(e => e.State == MapState.UpdateAvailable) : 0;
        MarkActivity();
        FillPickers();
        Fill();
        ListChanged?.Invoke(this, EventArgs.Empty);
    }

    private void MarkActivity()
    {
        var items = _queue.Items.ToDictionary(i => i.Code, StringComparer.OrdinalIgnoreCase);
        foreach (MapEntry entry in _all)
        {
            MapQueueItem? item = items.GetValueOrDefault(entry.Code);
            entry.Activity = item?.State switch { MapQueueState.Installing => MapActivity.Installing, MapQueueState.Waiting => MapActivity.Queued, _ => MapActivity.None };
            entry.Problem = item?.Problem;
            entry.Fraction = entry.Activity == MapActivity.Installing ? _currentFraction : 0;
        }

        int left = items.Count;
        _resume.Visible = left > 0 && !Busy && !_queue.Running;
        _resume.Text = $"Resume ({left})";
    }

    private void FillPickers()
    {
        static string[] Names(string all, IEnumerable<string> names) => [all, .. names.Distinct().Order(StringComparer.CurrentCulture)];
        _collection.SetItems(Names(AllCollections, _all.Select(e => e.Collection)));
        _mode.SetItems(Names(AllModes, _all.SelectMany(e => e.Map?.Modes ?? []).Select(ModeName)));
    }

    /// <summary>"MercDeathmatch" as "Merc Deathmatch".</summary>
    private static string ModeName(string mode) =>
        string.Concat(mode.Select((c, i) => i > 0 && char.IsUpper(c) && char.IsLower(mode[i - 1]) ? " " + c : c.ToString()));

    private bool Matches(MapEntry entry, MapFilter show) => show switch
    {
        MapFilter.Available => entry.State == MapState.Available,
        MapFilter.Downloaded => entry.State != MapState.Available,
        MapFilter.Updates => entry.State == MapState.UpdateAvailable,
        _ => true,
    };

    private void Fill()
    {
        // The last update was installed while only updates were shown.
        if (_show == MapFilter.Updates && !_all.Any(e => Matches(e, MapFilter.Updates))) _show = MapFilter.All;
        IEnumerable<MapEntry> shown = _all.Where(e => Matches(e, _show));
        string query = _search.Text.Trim();
        if (query.Length > 0)
            shown = shown.Where(e => e.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                || e.Code.Contains(query, StringComparison.OrdinalIgnoreCase) || e.Collection.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                || e.Map?.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true);
        if (_collection.Index > 0) shown = shown.Where(e => e.Collection == _collection.Value);
        if (_mode.Index > 0) shown = shown.Where(e => e.Map?.Modes.Any(m => ModeName(m) == _mode.Value) == true);
        IOrderedEnumerable<MapEntry> sorted = _sort.Index switch
        {
            1 => shown.OrderBy(e => e.Collection, StringComparer.CurrentCulture),
            2 => shown.OrderByDescending(e => e.Size),
            3 => shown.OrderBy(e => e.Size),
            _ => shown.OrderBy(e => 0),
        };
        _grid.SetEntries(sorted.ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(e => e.Code, StringComparer.Ordinal).ToList(),
            _loading && _all.Count == 0 ? "Loading the map list…"
            : _all.Count == 0 ? "The map list has not loaded. Check your connection and choose Refresh."
            : "No maps match your search and filters.");
        RefreshChips();
    }

    private void RefreshChips()
    {
        foreach ((MapFilter show, Button chip) in _chips)
        {
            int count = _all.Count(e => Matches(e, show));
            chip.Text = show switch
            {
                MapFilter.Available => "Not downloaded",
                MapFilter.Downloaded => "Downloaded",
                MapFilter.Updates => "Updates",
                _ => "All",
            } + "  " + count.ToString(CultureInfo.CurrentCulture);
            chip.Visible = show != MapFilter.Updates || count > 0;
            Theme.SetButtonEmphasis(chip, show == _show, _palette);
        }
        _updateAll.Visible = _all.Any(e => e.State == MapState.UpdateAvailable && e.Activity == MapActivity.None);
        _refresh.Enabled = !_loading;
    }

    private void SelectRequestedMap()
    {
        if (_requestedMap is not { } code) return;
        _requestedMap = null;
        _show = MapFilter.All;
        _collection.Choose(0);
        _mode.Choose(0);
        _search.Clear();
        Fill();
        if (_grid.Select(code)) _grid.Focus();
        else if (SteamVersusMaps.Contains(code)) SetStatus($"Map {code} comes with the game files, so it needs no download here.", Theme.Muted);
        else SetStatus($"Map {code} is unavailable in the community catalogue.", Theme.Warning);
    }

    // ---- details ---------------------------------------------------------------------------------------------------

    private void RefreshDetails()
    {
        IReadOnlyList<MapEntry> selected = _grid.Selected;
        MapEntry? one = selected.Count == 1 ? selected[0] : null;
        _details.SuspendLayout();
        _picture.Invalidate();
        int downloadable = selected.Count(e => e.CanDownload);
        _name.Text = one?.Title ?? (selected.Count == 0 ? "Choose a map" : $"{selected.Count} maps selected");
        _state.Text = one is not null ? one.StatusText
            : selected.Count == 0 ? "Select a card to see its modes and size. Hold Ctrl or Shift to select several."
            : downloadable > 0 ? $"{downloadable} to download, {Mb(selected.Where(e => e.CanDownload).Sum(e => e.Size))}" : "All downloaded";
        _state.ForeColor = one switch
        {
            { Activity: not MapActivity.None } or { State: MapState.Downloaded } => _palette.Accent,
            { State: MapState.UpdateAvailable } or { Problem: not null } => _palette.Warning,
            _ => _palette.Muted,
        };
        _facts.Text = one is null ? string.Empty : Describe(one);
        _facts.Visible = one is not null && !_narrow;
        _download.Text = selected.Any(e => e.CanDownload) && selected.Where(e => e.CanDownload).All(e => e.State == MapState.UpdateAvailable) ? "Update"
            : selected.Any(e => e.Map?.SteamRecipe is not null) ? "Download and build" : "Download";
        _download.Visible = downloadable > 0;
        Theme.SetButtonEmphasis(_download, true, _palette);
        _remove.Visible = selected.Any(e => e.Pack is not null);
        _remove.Enabled = !Busy;
        _details.ResumeLayout(true);
        Adapt();
    }

    private static string Describe(MapEntry entry)
    {
        var lines = new List<string> { "Collection: " + entry.Collection };
        if (entry.Map is { } map)
        {
            lines.Add("Modes: " + string.Join(", ", map.Modes.Select(ModeName)));
            lines.Add("Bots: " + (map.BotNavigation is null ? "not supported" : "supported"));
            lines.Add("Size: " + Mb(entry.Size) + (map.SteamRecipe is null ? string.Empty : ", built with your Steam copy"));
            if (map.Version.Length > 0) lines.Add("Version: " + map.Version);
        }
        lines.Add("Map code: " + entry.Code);
        if (entry.Problem is { } problem) lines.Add("Download failed: " + problem);
        if (entry.Pack is { } pack) lines.Add("Downloaded: " + pack.InstalledAt.ToLocalTime().ToString("d", CultureInfo.CurrentCulture));
        return string.Join("\n", lines);
    }

    private bool _narrow;
    private bool _adapting;

    /// <summary>In a narrow window the details become a strip under the cards, without the picture and the facts.</summary>
    private void Adapt()
    {
        if (Width < 2 || IsDisposed || _adapting) return;
        _adapting = true;
        bool narrow = Width < LogicalToDeviceUnits(700);
        if (narrow != _narrow)
        {
            _narrow = narrow;
            _body.SetCellPosition(_details, narrow ? new TableLayoutPanelCellPosition(0, 1) : new TableLayoutPanelCellPosition(1, 0));
            _details.Margin = narrow ? new Padding(0, LogicalToDeviceUnits(8), 0, 0) : new Padding(LogicalToDeviceUnits(12), 0, 0, 0);
            _details.Padding = new Padding(LogicalToDeviceUnits(narrow ? 10 : 14));
            _sort.Visible = !narrow;
            foreach (Control row in new Control[] { _name, _state }) _details.SetColumnSpan(row, narrow ? 1 : 2);
            _details.SetCellPosition(_actions, narrow ? new TableLayoutPanelCellPosition(1, 1) : new TableLayoutPanelCellPosition(0, 4));
            _details.SetColumnSpan(_actions, narrow ? 1 : 2);
            _details.SetRowSpan(_actions, narrow ? 2 : 1);
            _actions.Margin = new Padding(0, narrow ? 0 : LogicalToDeviceUnits(14), 0, 0);
            RefreshDetails();
        }
        int width = narrow ? _body.Width : LogicalToDeviceUnits(270);
        bool strip = narrow && _grid.Selected.Count > 0;
        _details.Visible = !narrow || strip;
        _body.ColumnStyles[1].Width = narrow ? 0 : width;
        int inner = width - _details.Margin.Horizontal - _details.Padding.Horizontal;
        int rows = _details.Padding.Vertical;
        int Tall(Control row, int width) => row.GetPreferredSize(new Size(width, 0)).Height + row.Margin.Vertical;
        int buttons = _actions.GetPreferredSize(Size.Empty).Width + _actions.Margin.Horizontal;
        rows += narrow ? Math.Max(Tall(_name, inner - buttons) + Tall(_state, inner - buttons), Tall(_actions, 0))
            : Tall(_name, inner) + Tall(_state, inner) + Tall(_facts, inner) + Tall(_actions, 0);
        _body.RowStyles[1].Height = strip ? rows + _details.Margin.Vertical : 0;
        // The picture takes the room the text and buttons leave, so the panel never needs a scroll bar.
        int room = _body.Height - rows - _picture.Margin.Vertical;
        _picture.Height = Math.Clamp(room, 1, inner > 0 ? inner : 1);
        _picture.Visible = !narrow && _grid.Selected.Count == 1 && room >= LogicalToDeviceUnits(80);
        _adapting = false;
        PerformLayout();
    }

    // ---- the work --------------------------------------------------------------------------------------------------

    private async Task LoadIndexAsync()
    {
        if (_loading) return;
        _loading = true;
        if (!Busy) SetStatus("Loading the map list…", Theme.Muted);
        Fill();
        try
        {
            ContentIndex index = await _store.FetchIndexAsync(_closing.Token);
            if (IsDisposed) return;
            (_index, _indexAt) = (index, Environment.TickCount64);
            _loading = false;
            if (!Busy) SetStatus(index.Problem ?? (index.FromOfflineCache ? "You are offline, so this is the last list that loaded." : string.Empty),
                index.Problem is null ? Theme.Muted : Theme.Warning);
            Rescan();
            SelectRequestedMap();
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException)
        {
            if (!IsDisposed) SetStatus(ex.Message, Theme.Error);
        }
        finally
        {
            _loading = false;
            if (!IsDisposed) Fill();
        }
    }

    private void Enqueue(IEnumerable<MapEntry> entries)
    {
        if (_removing || _work is { IsCancellationRequested: true } || (!_queue.Running && !CanChangeContent())) return;
        if (_queue.Add(entries.Where(e => e.CanDownload).Select(e => e.Map!)) > 0 && !_queue.Running) _ = DownloadQueueAsync();
    }

    private void Unqueue(string code) => _queue.Remove(code);

    private async Task ResumeAsync()
    {
        if (Busy || _removing || _queue.Running || !CanChangeContent()) return;
        if (_index is not { FromOfflineCache: false }) await LoadIndexAsync();
        if (IsDisposed || _index is null || Busy || _queue.Running) return;
        await DownloadQueueAsync();
    }

    /// <summary>The queue reports from its own thread.</summary>
    private void OnQueueChanged()
    {
        if (!IsHandleCreated || IsDisposed || Disposing) return;
        try { BeginInvoke(() => { if (!IsDisposed && !Disposing) Rescan(); }); }
        catch (InvalidOperationException) { /* The window has just closed. */ }
    }

    private async Task DownloadQueueAsync()
    {
        if (_work is not null || _index is not { } index) return;
        _work = new CancellationTokenSource();
        _stop.Visible = true;
        _currentFraction = _progress.Fraction = 0;
        _progress.Visible = true;
        Rescan();
        BusyChanged?.Invoke(this, EventArgs.Empty);
        MapQueueResult result;
        try
        {
            using var progress = new UiProgress<ContentDownloadProgress>(ShowProgress);
            result = await _queue.RunAsync(index, progress, _work.Token);
        }
        finally
        {
            _work.Dispose();
            _work = null;
            if (!IsDisposed)
            {
                _progress.Visible = _stop.Visible = false;
                Rescan();
            }
        }
        if (!IsDisposed)
            SetStatus(result.Summary, result.Success ? Theme.Accent : result.End == MapQueueEnd.Stopped ? Theme.Muted : result.End == MapQueueEnd.InUse ? Theme.Warning : Theme.Error);
        BusyChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowProgress(ContentDownloadProgress p)
    {
        if (IsDisposed || _work is not { IsCancellationRequested: false }) return;
        (_progress.Fraction, _currentFraction) = (p.Fraction, p.ItemFraction);
        SetStatus($"{p.Heading}  ·  {Mb(p.Received)} of {Mb(p.Total)}" + (p.BytesPerSecond > 0 ? $"  ·  {Mb((long)p.BytesPerSecond)}/s" : string.Empty), Theme.Muted);
        if (_queue.Items.FirstOrDefault(i => i.State == MapQueueState.Installing) is not { } item) return;
        MarkActivity();
        _grid.InvalidateEntry(item.Code);
    }

    private async Task RemoveSelectedAsync()
    {
        if (Busy || _removing || _queue.Running || !CanChangeContent()) return;
        List<MapEntry> entries = _grid.Selected.Where(e => e.Pack is not null).ToList();
        if (entries.Count == 0) return;
        string what = entries.Count == 1 ? entries[0].Title : $"{entries.Count} maps";
        if (MessageBox.Show(FindForm(), $"Delete {what} from this PC?", "Remove maps", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        _removing = true;
        SetStatus($"Removing {what}…", Theme.Muted);
        try
        {
            await EnsureContentFreeAsync();
            await Task.Run(() =>
            {
                foreach (MapEntry entry in entries) _store.RemoveMap(entry.Pack!.Code);
            });
            foreach (MapEntry entry in entries) _queue.Remove(entry.Code);
            if (IsDisposed) return;
            SetStatus($"Removed {what}.", Theme.Accent);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (IsDisposed) return;
            SetStatus("Could not remove: " + ex.Message, Theme.Error);
        }
        finally
        {
            _removing = false;
        }
        Rescan();
    }

    private void OpenWeb()
    {
        try
        {
            Process.Start(new ProcessStartInfo(ContentStore.WebUrl) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            SetStatus("Could not open the browser: " + ex.Message, Theme.Warning);
        }
    }

    private void SetStatus(string text, Color color)
    {
        if (_status.Text != text) _status.Text = text;
        _status.ForeColor = Theme.Map(color, _palette);
    }

    internal const string ContentBusyMessage = "Close any running OpenSCCT game, editor or editor tools before changing shared map files.";

    private bool CanChangeContent()
    {
        string? reason = _launcherBusy?.Invoke() == true ? "The launcher is busy with another download or update. Wait for it to finish, then try again."
            : _sharedContentInUse?.Invoke() == true ? ContentBusyMessage : null;
        if (reason is not null) SetStatus(reason, Theme.Warning);
        return reason is null;
    }

    /// <summary>Looks at the running programs, which takes a moment, without holding up the window.</summary>
    private async Task EnsureContentFreeAsync()
    {
        if (_sharedContentInUse is { } inUse && await Task.Run(inUse)) throw new IOException(ContentBusyMessage);
    }

    internal static string Mb(long bytes) => (bytes / (1024.0 * 1024.0)).ToString(bytes < 10 * 1024 * 1024 ? "0.0" : "0", CultureInfo.CurrentCulture) + " MB";

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _queue.Changed -= OnQueueChanged;
            _closing.Cancel();
            _work?.Cancel();
            _pictures.Dispose();
        }
        base.Dispose(disposing);
    }
}
