using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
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
    private readonly Func<bool>? _sharedContentInUse;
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

    private readonly CancellationTokenSource _closing = new();
    private readonly List<ContentMap> _queue = [];
    private bool _removing;
    private List<MapEntry> _all = [];
    private ContentIndex? _index;
    private ContentMap? _current;
    private double _currentFraction;
    private CancellationTokenSource? _work;
    private string? _requestedMap;
    private MapFilter _show;
    private ThemePalette _palette = ThemePalette.Game;
    private bool _loading;

    /// <param name="packs">Where downloaded content packs go (the game reads them from there).</param>
    /// <param name="sharedContentInUse">True while something reads or changes the shared map files.</param>
    public MapBrowser(HttpClient http, string packs, Func<bool>? sharedContentInUse = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        _store = new ContentStore(packs, http);
        _sharedContentInUse = sharedContentInUse;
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
        _stop.Visible = false;
        _stop.Margin = new Padding(0);
        var footer = Theme.Grid(Theme.Auto(), Theme.Fill(), Theme.Auto());
        footer.Margin = new Padding(0, 6, 0, 0);
        Theme.AddRow(footer, _status, _progress, _stop);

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
        _web.Click += (_, _) => OpenWeb();
        _body.SizeChanged += (_, _) => Adapt();
        Fill();
    }

    /// <summary>Raised when downloads start and when the last one has settled.</summary>
    public event EventHandler? BusyChanged;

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
        if (_index is null) _ = LoadIndexAsync();
        else SelectRequestedMap();
    }

    /// <summary>Selects the map a website link names, once the list is there. It never starts a download.</summary>
    public void ReviewMap(string code)
    {
        if (!WebMapRequest.IsValidCode(code)) return;
        _requestedMap = code;
        if (_index is not null) SelectRequestedMap();
    }

    /// <summary>Stops the running download and forgets the waiting ones.</summary>
    public void Stop()
    {
        if (_work is null) return;
        _queue.Clear();
        _work.Cancel();
        SetStatus("Stopping…", Theme.Muted);
        Rescan();
    }

    // ---- the list --------------------------------------------------------------------------------------------------

    private static bool IncludeMap(string code) => !SteamVersusMaps.Contains(code);

    /// <summary>Reads what is downloaded and pairs it with the catalogue.</summary>
    private void Rescan()
    {
        var packs = _store.Installed().Where(p => !p.IsShared && IncludeMap(p.Code)).ToDictionary(p => p.Code, StringComparer.OrdinalIgnoreCase);
        var all = new List<MapEntry>();
        foreach (ContentMap map in _index?.PlayableMaps().Where(m => IncludeMap(m.Code)) ?? [])
        {
            packs.Remove(map.Code, out InstalledContent? pack);
            all.Add(new MapEntry(map, pack, pack is null ? MapState.Available : _store.Has(map, pack) ? MapState.Downloaded : MapState.UpdateAvailable));
        }
        // Downloaded packs the catalogue no longer lists (or before it has loaded), so they can still be removed.
        all.AddRange(packs.Values.Select(p => new MapEntry(null, p, MapState.Unlisted)));
        _all = all;
        MarkActivity();
        FillPickers();
        Fill();
    }

    private void MarkActivity()
    {
        foreach (MapEntry entry in _all)
        {
            entry.Activity = entry.Map is null ? MapActivity.None
                : _current?.Code == entry.Code ? MapActivity.Installing
                : _queue.Any(m => m.Code == entry.Code) ? MapActivity.Queued : MapActivity.None;
            entry.Fraction = entry.Activity == MapActivity.Installing ? _currentFraction : 0;
        }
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
            { State: MapState.UpdateAvailable } => _palette.Warning,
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
            _index = index;
            _loading = false;
            if (!Busy) SetStatus(index.Problem ?? (index.FromOfflineCache ? "You are offline, so this is the last list that loaded." : string.Empty),
                index.Problem is null ? Theme.Muted : Theme.Warning);
            Rescan();
            SelectRequestedMap();
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (IsContentError(ex) || ex is OperationCanceledException)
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
        if (_removing || _work is { IsCancellationRequested: true } || (!Busy && !CanChangeContent())) return;
        List<ContentMap> maps = entries.Where(e => e.CanDownload).Select(e => e.Map!).ToList();
        if (maps.Count == 0) return;
        _queue.AddRange(maps);
        if (Busy)
        {
            MarkActivity();
            Fill();
        }
        else _ = DownloadQueueAsync();
    }

    private void Unqueue(string code)
    {
        _queue.RemoveAll(m => m.Code == code);
        MarkActivity();
        Fill();
    }

    private async Task DownloadQueueAsync()
    {
        int done = 0;
        string last = string.Empty, ready = string.Empty;
        var failed = new List<(string Title, string Reason)>();
        await RunAsync(async cancel =>
        {
            while (_queue.Count > 0)
            {
                cancel.ThrowIfCancellationRequested();
                await EnsureContentFreeAsync();
                if (_queue.Count == 0) break;
                ContentMap map = _queue[0];
                _queue.RemoveAt(0);
                _current = map;
                _currentFraction = 0;
                last = MapEntry.CleanTitle(map.DisplayTitle);
                Rescan();
                Progress<PackProgress> progress = Progress(map, last);
                try
                {
                    // Reading, hashing and moving files stay off the window's thread.
                    await Task.Run(() => _store.InstallMapAsync(map, ContentKind.Full, progress, cancel), cancel);
                    done++;
                    ready = last;
                }
                catch (Exception ex) when (IsContentError(ex) && !Offline(ex))
                {
                    // This map only: the others still come.
                    failed.Add((last, ex.Message));
                }
                _current = null;
            }
            string good = done == 0 ? string.Empty : (done == 1 ? ready + " is" : $"{done} maps are") + " downloaded and ready to play. ";
            if (failed.Count == 0) SetStatus(good.TrimEnd(), Theme.Accent);
            else SetStatus(good + (failed.Count == 1 ? failed[0].Title : string.Join(", ", failed.Select(f => f.Title))) +
                " could not be downloaded. " + string.Join(" ", failed.Select(f => f.Reason).Distinct()), Theme.Error);
        });
    }

    private Progress<PackProgress> Progress(ContentMap map, string title)
    {
        _progress.Fraction = 0;
        _progress.Visible = true;
        return new Progress<PackProgress>(p =>
        {
            // A report can still arrive after its map has finished.
            if (IsDisposed || !ReferenceEquals(_current, map) || _work is not { IsCancellationRequested: false }) return;
            _currentFraction = _progress.Fraction = p.Total > 0 ? (double)p.Received / p.Total : 1;
            MarkActivity();
            _grid.InvalidateEntry(map.Code);
            string waiting = _queue.Count > 0 ? $"  ·  {_queue.Count} waiting" : string.Empty;
            SetStatus((p.Extracting ? $"Installing {title}" : $"Downloading {title}: {Mb(p.Received)} of {Mb(p.Total)}") + waiting, Theme.Muted);
        });
    }

    private async Task RunAsync(Func<CancellationToken, Task> work)
    {
        if (_work is not null) return;
        _work = new CancellationTokenSource();
        _stop.Visible = true;
        BusyChanged?.Invoke(this, EventArgs.Empty);
        try
        {
            await work(_work.Token);
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed) SetStatus("Stopped.", Theme.Muted);
        }
        catch (Exception ex) when (IsContentError(ex))
        {
            if (!IsDisposed) SetStatus((_current is { } map ? MapEntry.CleanTitle(map.DisplayTitle) + " could not be downloaded. " : string.Empty) + ex.Message, Theme.Error);
        }
        finally
        {
            _work.Dispose();
            _work = null;
            _current = null;
            _queue.Clear();
            if (!IsDisposed)
            {
                _progress.Visible = false;
                _stop.Visible = false;
                Rescan();
            }
        }
        BusyChanged?.Invoke(this, EventArgs.Empty);
    }

    private static bool IsContentError(Exception ex) => ex is HttpRequestException or IOException or UnauthorizedAccessException
        or InvalidDataException or InvalidOperationException or System.Text.Json.JsonException;

    /// <summary>No server was reached, so the next map would fail the same way.</summary>
    private static bool Offline(Exception ex) => (ex as HttpRequestException ?? ex.InnerException as HttpRequestException) is { StatusCode: null };

    private async Task RemoveSelectedAsync()
    {
        if (Busy || _removing || !CanChangeContent()) return;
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

    private const string ContentBusyMessage = "Close any running OpenSCCT game, editor or editor tools before changing shared map files.";

    private bool CanChangeContent()
    {
        if (_sharedContentInUse?.Invoke() != true) return true;
        SetStatus(ContentBusyMessage, Theme.Warning);
        return false;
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
            _closing.Cancel();
            _work?.Cancel();
            _pictures.Dispose();
        }
        base.Dispose(disposing);
    }
}
