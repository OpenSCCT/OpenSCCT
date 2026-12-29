using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using OpenScct.Maps;
using OpenScct.Server;
using OpenScctGame.Online;

namespace OpenScctGame.UI;

/// <summary>
/// Maps and content in the "In the light" look (docs/MENUS.md): the groups of maps at the left, the maps, and the chosen one
/// with what can be done with it. Animation packs are the page's second part.
/// </summary>
public partial class ContentScreen
{
    /// <summary>Isolated runs: a list of maps and downloads that touch no server and no file.</summary>
    internal sealed class LightPreview
    {
        public ContentIndex? Index { get; set; }

        public string? Error { get; set; }

        public List<InstalledContent> Installed { get; } = [];

        /// <summary>The codes of maps with a newer version online, and of those in the converted game files.</summary>
        public HashSet<string> Old { get; } = [];

        public HashSet<string> InGame { get; } = [];

        public Dictionary<string, ContentPacks.DownloadJob> Jobs { get; } = [];

        public List<(string Name, string Folder)> Packs { get; } = [];

        public string Animations { get; set; } = string.Empty;

        public int Generation { get; set; }
    }

    private sealed record LightEntry(string Code, string Title, string Category, ContentMap? Map, InstalledContent? Pack, MapState State);

    private readonly List<(LightEntry Entry, LightLibraryRow Row)> _entries = [];
    private readonly List<LightValueRow> _groupRows = [];
    private readonly List<LightLibraryRow> _packRows = [];
    private LightLibraryFrame? _light;
    private HBoxContainer? _mapBody, _packBody;
    private VBoxContainer? _groupList, _mapSide, _mapList, _packSide, _packList;
    private LightScroll? _groupScroll, _mapScroll, _packScroll;
    private LightValueRow? _hereRow;
    private LightButton? _foldersRow, _refreshRow, _getMap, _stopMap, _removeMap, _openFolder, _usePack, _emptyMaps;
    private Label? _mapNote, _mapStatus, _packStatus;
    private LightDetailPanel? _mapPanel, _packPanel;
    private string _group = string.Empty, _chosenMap = string.Empty, _chosenPack = string.Empty, _jobStates = string.Empty;
    private bool _onlyHere, _folders;

    internal LightPreview? Preview { get; init; }

    private LightPreview? Fake => AccountSettings.Isolated ? Preview : null;

    private ContentIndex? LightIndex => Fake is { } p ? p.Index : ContentPacks.Index;

    private string? LightError => Fake is { } p ? p.Error : ContentPacks.IndexError;

    private int LightGeneration => Fake?.Generation ?? ContentPacks.Generation;

    private ContentPacks.DownloadJob? JobOf(string code) => Fake is { } p ? p.Jobs.GetValueOrDefault(code) : ContentPacks.Job(code);

    private void BuildLight()
    {
        BuildCanvas(responsive: true);
        _light = new LightLibraryFrame(this, PageCanvas, "Maps and content", [("MapsPart", "Maps", () => OpenPart(0)), ("AnimationsPart", "Animation packs", () => OpenPart(1))],
            FocusLight, ("Enter", "A", "Download"), ("Tab", string.Empty, "Next group"));
        _light.Groups = LightGroups;
        _light.List = () => _mapBody!.Visible ? (_mapScroll!, [.. _entries.Select(e => (Control)e.Row).Where(r => r.Visible)]) : (_packScroll!, _packRows);
        BuildMaps();
        BuildPacks();
        if (Fake is null) ContentPacks.RefreshIndex();
        FitLight();
        FillLight();
        OpenPart(0);
    }

    private void BuildMaps()
    {
        _mapBody = new HBoxContainer { Name = "MapLibrary" };
        _light!.Add(_mapBody);
        var nav = new VBoxContainer { Name = "MapNav" };
        _mapBody.AddChild(nav);
        _light.Column = nav;
        _groupList = new VBoxContainer { Name = "Groups", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _groupScroll = new LightScroll("GroupScroll", _groupList);
        nav.AddChild(_groupScroll);
        _hereRow = new LightValueRow("DownloadedOnly", () =>
        {
            _onlyHere = !_onlyHere;
            FilterMaps();
        });
        nav.AddChild(_hereRow);
        _foldersRow = new LightButton("Folders", () =>
        {
            _folders = true;
            ShowMap();
            _openFolder!.GrabFocus();
        }, UiLight.Slate) { Text = "Folders", Alignment = HorizontalAlignment.Left };
        nav.AddChild(_foldersRow);
        _refreshRow = new LightButton("Refresh", () =>
        {
            TellMaps(string.Empty);
            if (Fake is null) ContentPacks.RefreshIndex(force: true);
            FillLight();
        }, UiLight.Slate) { Text = "Refresh", Alignment = HorizontalAlignment.Left };
        nav.AddChild(_refreshRow);

        _mapSide = new VBoxContainer { Name = "MapSide", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _mapBody.AddChild(_mapSide);
        _search = new LineEdit { Name = "Search", PlaceholderText = "Search maps", AccessibilityName = "Search maps", ClearButtonEnabled = true, TooltipText = "Search by map name or code" };
        UiLight.StyleField(_search);
        _search.TextChanged += _ => FilterMaps();
        _mapSide.AddChild(_search);
        _mapList = new VBoxContainer { Name = "MapRows", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _mapScroll = new LightScroll("MapScroll", _mapList);
        _mapSide.AddChild(_mapScroll);
        _mapNote = Words("MapsNote", UiLight.Note);
        _mapSide.AddChild(_mapNote);
        _emptyMaps = new LightButton("ShowAllMaps", () =>
        {
            _search.Text = _group = string.Empty;
            _onlyHere = false;
            FilterMaps();
            FocusLight();
        }, UiLight.Slate) { Text = "Show all maps", SizeFlagsHorizontal = SizeFlags.ShrinkBegin, Visible = false };
        _mapSide.AddChild(_emptyMaps);
        _mapStatus = Words("Status", UiLight.Text);
        _mapStatus.Visible = false;
        _mapSide.AddChild(_mapStatus);

        _mapPanel = new LightDetailPanel("MapPanel");
        _getMap = _mapPanel.Add(0, "Download", "Download", GetMap);
        _stopMap = _mapPanel.Add(0, "Stop", "Stop", () => JobOf(_chosenMap)?.Cancel());
        _removeMap = _mapPanel.Add(0, "Remove", "Remove", () =>
        {
            if (ChosenMap() is { } entry) AskRemoveLight(entry);
        });
        _openFolder = _mapPanel.Add(1, "OpenFolder", "Open the maps folder", () =>
        {
            string? problem = OpenMapsFolder();
            if (problem is not null) TellMaps(problem);
        });
        _mapBody.AddChild(_mapPanel);
    }

    private static Label Words(string name, Color colour)
    {
        Label label = UiLight.Label(name, string.Empty, 17, colour, colour == UiLight.Text ? UiLight.Semi : null);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return label;
    }

    private void OpenPart(int part)
    {
        _light!.Show(part);
        _mapBody!.Visible = part == 0;
        _packBody!.Visible = part == 1;
        if (part == 1) FillPacks();
        ShowEnter();
        FocusLight();
    }

    // ---- the maps ---------------------------------------------------------------------------------------------------

    private MapState LightState(ContentStore? store, ContentMap? map, InstalledContent? pack)
    {
        if (Fake is not { } fake) return StateOf(store!, map, pack);
        return map is null ? MapState.Unlisted : pack is not null ? fake.Old.Contains(map.Code) ? MapState.UpdateAvailable : MapState.Downloaded
            : fake.InGame.Contains(map.Code) ? MapState.InGame : MapState.Available;
    }

    /// <summary>Reads the list and the folders again. The rows stay while the maps are the same ones.</summary>
    private void FillLight()
    {
        _shownIndex = LightIndex;
        _shownError = LightError;
        _generation = LightGeneration;
        ContentStore? store = Fake is null ? ContentPacks.Store : null;
        LightEntry[] entries = [.. Catalogue(_shownIndex, Fake?.Installed ?? store!.Installed()).Select(r =>
            new LightEntry(r.Map?.Code ?? r.Pack!.Code, MenuSessions.Spoken(r.Map?.DisplayTitle ?? r.Pack!.Code), GroupName(CategoryOf(r.Map, r.Pack)), r.Map, r.Pack, LightState(store, r.Map, r.Pack)))];
        if (entries.Select(e => e.Code).SequenceEqual(_entries.Select(e => e.Entry.Code)))
        {
            for (int i = 0; i < entries.Length; i++) _entries[i] = (entries[i], _entries[i].Row);
        }
        else
        {
            bool had = _entries.Any(e => e.Row.HasFocus());
            foreach ((_, LightLibraryRow old) in _entries)
            {
                _mapList!.RemoveChild(old);
                old.QueueFree();
            }

            _entries.Clear();
            foreach (LightEntry entry in entries)
            {
                string code = entry.Code;
                var row = new LightLibraryRow("Map" + _entries.Count, code, () => ChooseMap(code), GetMap, picture: false);
                if (_light!.Size is { } size) row.Fit(size);
                _entries.Add((entry, row));
                _mapList!.AddChild(row);
            }

            FilterMaps();
            if (had) FocusLight();
            return;
        }

        FilterMaps();
    }

    private static string GroupName(string category) => category switch
    {
        "" => "Other",
        "stock" => MapFamilies.ChaosTheoryName,
        "enhanced" => MapFamilies.EnhancedName,
        MapFamilies.DoubleAgent => "SCDA",
        _ => char.ToUpperInvariant(category[0]) + category[1..],
    };

    private void FilterMaps()
    {
        string query = _search!.Text.Trim();
        bool Wanted(LightEntry e) => (!_onlyHere || e.State != MapState.Available) &&
            (query.Length == 0 || e.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) || e.Code.Contains(query, StringComparison.OrdinalIgnoreCase));
        LightEntry[] found = [.. _entries.Select(e => e.Entry).Where(Wanted)];
        ShowGroups(found);
        foreach ((LightEntry entry, LightLibraryRow row) in _entries)
        {
            ShowRow(entry, row);
            row.Visible = Wanted(entry) && (_group.Length == 0 || entry.Category == _group);
        }

        LightEntry[] shown = [.. _entries.Where(e => e.Row.Visible).Select(e => e.Entry)];
        if (!shown.Any(e => e.Code == _chosenMap)) _chosenMap = shown.FirstOrDefault()?.Code ?? string.Empty;
        _mapScroll!.Visible = shown.Length > 0;
        _hereRow!.Set("Show", _onlyHere ? "On this PC" : "All maps");
        _jobStates = JobStates();
        bool filtered = shown.Length == 0 && _entries.Count > 0, offline = _shownIndex is null && _shownError is not null, loading = _shownIndex is null && !offline;
        if (!filtered && _emptyMaps!.HasFocus()) FocusLight();
        _emptyMaps!.Visible = filtered;
        int get = _shownIndex is { } index ? index.PlayableMaps().Count(m => ContentPacks.CanDownloadMap(m.Code)) : 0, have = _entries.Count(e => e.Entry.Pack is not null && e.Entry.Map is not null);
        _mapNote!.Text = filtered ? "No map matches."
            : loading ? "Loading the list of maps…"
            : offline ? $"The list of maps did not load: {_shownError}. " + (_entries.Count > 0 ? "These maps are on this PC. " : string.Empty) + "Select Refresh to try again."
            : string.Create(CultureInfo.InvariantCulture, $"{have} of {get} extra maps are on this PC.") + (_shownIndex!.Problem is { } problem ? " " + problem : string.Empty) +
                (_shownIndex.FromOfflineCache ? " The list is from an earlier visit." : string.Empty);
        _refreshRow!.Text = loading ? "Refreshing…" : "Refresh";
        ShowMap();
    }

    private void ShowGroups(LightEntry[] found)
    {
        (string Name, int Count)[] groups = [(string.Empty, found.Length), .. _entries.Select(e => e.Entry.Category).Distinct().Select(c => (c, found.Count(e => e.Category == c)))];
        while (_groupRows.Count < groups.Length)
        {
            LightValueRow? row = null;
            row = new LightValueRow("Group" + _groupRows.Count, () =>
            {
                _group = row!.GetMeta("group").AsString();
                _mapScroll!.ScrollVertical = 0;
                FilterMaps();
            });
            _groupRows.Add(row);
            _groupList!.AddChild(row);
        }

        for (int i = 0; i < _groupRows.Count; i++)
        {
            _groupRows[i].Visible = i < groups.Length;
            if (i >= groups.Length) continue;
            _groupRows[i].SetMeta("group", groups[i].Name);
            _groupRows[i].Set(groups[i].Name.Length == 0 ? "All" : groups[i].Name, groups[i].Count.ToString("N0", CultureInfo.InvariantCulture));
            if (_light!.Size is { } size) FitGroup(_groupRows[i], size == PlayRowSize.Compact);
            _groupRows[i].Mark(groups[i].Name == _group ? LightEdge.Left : LightEdge.None);
        }
    }

    // The compact column has no room for the longest name on one line.
    private static void FitGroup(LightValueRow row, bool compact) =>
        row.Fit(compact, compact && row.GetMeta("group", string.Empty).AsString() == MapFamilies.EnhancedName);

    private void ShowRow(LightEntry entry, LightLibraryRow row)
    {
        ContentPacks.DownloadJob? job = JobOf(entry.Code);
        string size = entry.Map is { } map ? Mb(map.DownloadSize()) : string.Empty;
        if (job is { Running: true }) row.Set(entry.Title, job.DescribeBrief(), job.Total > 0 ? string.Create(CultureInfo.InvariantCulture, $"{Math.Floor(job.Fraction * 100):0}%") : string.Empty, string.Empty, (float)job.Fraction);
        else row.Set(entry.Title, entry.Category, job?.Error is { } error ? error == "stopped" ? "Stopped" : "Failed" : entry.State switch
        {
            MapState.Downloaded or MapState.Unlisted => "On this PC",
            MapState.UpdateAvailable => "Update ready",
            MapState.InGame => "Game files",
            _ => string.Empty,
        }, size);
    }

    private LightEntry? ChosenMap() => _entries.Select(e => e.Entry).FirstOrDefault(e => e.Code == _chosenMap);

    private void ChooseMap(string code)
    {
        if (_chosenMap == code && !_folders) return;
        _chosenMap = code;
        _folders = false;
        ShowMap();
    }

    private bool CanGet(LightEntry entry) => entry.Map is { } map && !ContentPacks.NeedsNativeLauncher(map) && JobOf(entry.Code)?.Running != true &&
        entry.State is MapState.Available or MapState.UpdateAvailable;

    private void ShowEnter()
    {
        bool use = _packBody!.Visible ? _chosenPack != AnimationsInUse : !_folders && ChosenMap() is { } entry && CanGet(entry);
        _light!.Keys.Rename("Enter", _packBody.Visible ? "Use" : "Download");
        _light.Keys.Unused = use ? string.Empty : "Enter";
    }

    private void ShowMap()
    {
        foreach ((LightEntry e, LightLibraryRow row) in _entries) row.Mark(!_folders && e.Code == _chosenMap ? LightEdge.Left : LightEdge.None);
        _foldersRow!.Mark(_folders ? LightEdge.Left : LightEdge.None);
        LightEntry? entry = ChosenMap();
        ShowEnter();
        _mapPanel!.Visible = _folders || entry is not null;
        if (_folders)
        {
            _mapPanel.Show("Folders", string.Empty, null, [], $"Extra maps are kept beside the maps that came with your game files.\n\nExtra maps:\n{Slashes(ContentPaths.PacksFolder)}\n\nGame files:\n{Slashes(ContentPaths.Root)}");
            _mapPanel.Progress(string.Empty, null);
        }
        else if (entry is not null)
        {
            ContentPacks.DownloadJob? job = JobOf(entry.Code);
            bool steam = entry.Map is { } m && ContentPacks.NeedsNativeLauncher(m);
            string note = job is { Running: false, Error: { } error } && error != "stopped" ? $"The download failed: {error}" : entry.State switch
            {
                MapState.Downloaded => "It is ready to play.",
                MapState.UpdateAvailable => "Everyone in a session needs the same version.",
                MapState.InGame => "It came with your game files.",
                MapState.Unlisted => LightIndex is null ? "It is ready to play." : "The online list no longer has it.",
                _ when steam => "Build this map in the OpenSCCT launcher.",
                _ when entry.Map!.SteamRecipe is not null => "It is built from your own Steam copy of the game.",
                _ => "Download it to host it, join it or explore it.",
            };
            // The picture comes with the map.
            Texture2D? picture = Pictured(entry) ? MapImages.Wide(null, entry.Code) : null;
            _mapPanel.Show(entry.Title, string.Empty, picture,
            [
                ("Group", entry.Category), ("Modes", string.Join(", ", (entry.Map?.Modes ?? []).Select(SpokenMode))), ("Size", entry.Map is { } map ? Mb(map.DownloadSize()) : string.Empty),
                ("Version", entry.Map?.Version is { Length: > 0 } version ? version : entry.Pack?.Version ?? string.Empty), ("Code", entry.Code),
                ("Added", entry.Pack is { } pack ? pack.InstalledAt.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture) : string.Empty),
            ], note);
            ShowProgress(entry, job);
        }

        _mapPanel.Offer(() =>
        {
            ContentPacks.DownloadJob? job = entry is null ? null : JobOf(entry.Code);
            bool running = job is { Running: true };
            _getMap!.Visible = !_folders && entry is not null && CanGet(entry);
            _getMap.Text = job?.Error is not null ? "Try again" : entry?.State == MapState.UpdateAvailable ? "Update" : entry?.Map?.SteamRecipe is not null ? "Build from Steam" : "Download";
            _stopMap!.Visible = !_folders && running;
            _removeMap!.Visible = !_folders && entry?.Pack is not null && !running;
            _openFolder!.Visible = _folders;
            // The button that replaces the one just pressed must not take a second press.
            foreach (LightButton button in new[] { _getMap, _stopMap, _removeMap }) button.Target((entry?.Code ?? string.Empty) + JobState(job));
        }, _entries.FirstOrDefault(e => e.Entry.Code == _chosenMap).Row);
    }

    /// <summary>A path that breaks into lines at its folders.</summary>
    internal static string Slashes(string? path) => (path ?? "None are installed").Replace('\\', '/');

    private static bool Pictured(LightEntry entry) => entry.State is not MapState.Available;

    private static string SpokenMode(string mode) => mode switch { "DiskHunt" => "Disk Hunt", "MercDeathmatch" or "MercDeathMatch" => "Merc Deathmatch", _ => mode };

    private void ShowProgress(LightEntry entry, ContentPacks.DownloadJob? job) => _mapPanel!.Progress(job is { Running: true } ? job.DescribeBrief()
        : job?.Error is { } error ? error == "stopped" ? "Stopped" : "Failed" : entry.State switch
        {
            MapState.Downloaded or MapState.Unlisted => "On this PC",
            MapState.UpdateAvailable => "Update ready",
            MapState.InGame => "In your game files",
            _ => "Not on this PC",
        }, job is { Running: true } ? (float)job.Fraction : null);

    private void GetMap()
    {
        if (_folders || ChosenMap() is not { Map: { } map } entry || !CanGet(entry)) return;
        if (Fake is { } fake) fake.Jobs[entry.Code] = new ContentPacks.DownloadJob(map);
        else ContentPacks.Download(map);
        TellMaps(string.Empty);
        FilterMaps();
    }

    private void AskRemoveLight(LightEntry entry) => ConfirmBox.Open(this, new ConfirmBox
    {
        Name = "ConfirmRemove",
        Question = $"Remove {entry.Title} from this PC?",
        NoCaption = "Cancel",
        YesCaption = "Remove",
        Yes = () =>
        {
            try
            {
                if (Fake is { } fake) fake.Installed.RemoveAll(i => i.Code == entry.Code);
                else ContentPacks.Remove(entry.Code);
                TellMaps($"{entry.Title} is removed.");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                TellMaps($"{entry.Title} could not be removed: {e.Message}");
            }

            FillLight();
            FocusLight();
        },
        No = () => _removeMap!.GrabFocus(),
    });

    /// <summary>Opens the folder of the extra maps. Returns what went wrong, or null.</summary>
    private string? OpenMapsFolder()
    {
        if (Fake is not null) return null;
        try
        {
            Directory.CreateDirectory(ContentPaths.PacksFolder);
            Error opened = OS.ShellOpen(ContentPaths.PacksFolder);
            return opened == Error.Ok ? null : "The folder did not open: " + opened;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "The folder did not open: " + e.Message;
        }
    }

    private void TellMaps(string text)
    {
        _mapStatus!.Text = text;
        _mapStatus.Visible = text.Length > 0;
    }

    private string JobStates() => string.Join("|", _entries.Select(e => JobState(JobOf(e.Entry.Code))));

    private void ProcessLight()
    {
        FitLight();
        if (!ReferenceEquals(LightIndex, _shownIndex) || LightError != _shownError || LightGeneration != _generation || JobStates() != _jobStates) FillLight();
        foreach ((LightEntry entry, LightLibraryRow row) in _entries)
        {
            if (JobOf(entry.Code) is not { Running: true } job) continue;
            ShowRow(entry, row);
            if (entry.Code == _chosenMap && !_folders) ShowProgress(entry, job);
        }

        _light!.Process();
        RefreshCatalog();
    }

    // ---- animation packs --------------------------------------------------------------------------------------------

    private string AnimationsInUse => Fake?.Animations ?? SelectedAnimations;

    private void BuildPacks()
    {
        _packBody = new HBoxContainer { Name = "AnimationPacks", Visible = false };
        _light!.Add(_packBody);
        _packSide = new VBoxContainer { Name = "PackSide", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _packBody.AddChild(_packSide);
        _packList = new VBoxContainer { Name = "PackRows", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _packScroll = new LightScroll("PackScroll", _packList);
        _packSide.AddChild(_packScroll);
        _packStatus = Words("PackStatus", UiLight.Text);
        _packStatus.Visible = false;
        _packSide.AddChild(_packStatus);
        _packPanel = new LightDetailPanel("PackPanel");
        _usePack = _packPanel.Add(0, "UsePack", "Use for new sessions", UsePack);
        _packPanel.Add(1, "ImportAnimations", "Import a pack", () => ImportAnimations(TellPacks, name =>
        {
            FillPacks();
            TellPacks($"{name} is imported.");
        }));
        _packBody.AddChild(_packPanel);
    }

    private void FillPacks()
    {
        bool had = _packRows.Any(r => r.HasFocus());
        foreach (LightLibraryRow old in _packRows)
        {
            _packList!.RemoveChild(old);
            old.QueueFree();
        }

        _packRows.Clear();
        (string Name, string Folder)[] packs = [("Stock animations", string.Empty), .. Fake?.Packs ?? InstalledAnimations()];
        if (!packs.Any(p => p.Folder == _chosenPack) || _packRows.Count == 0) _chosenPack = packs.Any(p => p.Folder == AnimationsInUse) ? AnimationsInUse : string.Empty;
        foreach ((string name, string folder) in packs)
        {
            var row = new LightLibraryRow("Pack" + _packRows.Count, folder, () => ChoosePack(folder), UsePack, picture: false);
            row.Set(name, folder.Length == 0 ? "The game’s own movements" : "Imported", folder == AnimationsInUse ? "In use" : string.Empty, string.Empty);
            if (_light!.Size is { } size) row.Fit(size);
            _packRows.Add(row);
            _packList!.AddChild(row);
        }

        ShowPack();
        if (had) FocusLight();
    }

    private void ChoosePack(string folder)
    {
        if (_chosenPack == folder) return;
        _chosenPack = folder;
        ShowPack();
    }

    private void ShowPack()
    {
        foreach (LightLibraryRow row in _packRows) row.Mark(row.Key == _chosenPack ? LightEdge.Left : LightEdge.None);
        LightLibraryRow? chosen = _packRows.FirstOrDefault(r => r.Key == _chosenPack);
        bool used = _chosenPack == AnimationsInUse;
        _packPanel!.Show(chosen?.Title ?? string.Empty, used ? "In use for new sessions" : "Not in use", null, [],
            "The host and every player need the same pack. Animations that belong to a map are used before those of the pack.");
        _packPanel.Offer(() => _usePack!.Visible = !used, chosen);
        ShowEnter();
    }

    private void UsePack()
    {
        if (_chosenPack == AnimationsInUse) return;
        string answer = "Selected for new sessions.";
        if (Fake is { } fake) fake.Animations = _chosenPack;
        else answer = SelectAnimations(_chosenPack);
        foreach (LightLibraryRow row in _packRows) row.Set(row.Title, row.Key.Length == 0 ? "The game’s own movements" : "Imported", row.Key == AnimationsInUse ? "In use" : string.Empty, string.Empty);
        ShowPack();
        TellPacks(answer);
    }

    private void TellPacks(string text)
    {
        _packStatus!.Text = text;
        _packStatus.Visible = text.Length > 0;
    }

    // ---- layout and keys --------------------------------------------------------------------------------------------

    private void FocusLight()
    {
        Control? row = _packBody!.Visible ? _packRows.FirstOrDefault(r => r.Key == _chosenPack) : _entries.FirstOrDefault(e => e.Entry.Code == _chosenMap && e.Row.Visible).Row;
        (row ?? (_emptyMaps!.IsVisibleInTree() ? _emptyMaps : _light!.Current)).GrabFocus();
    }

    private IEnumerable<(Control Entry, Control[] Parts)> LightGroups()
    {
        if (_packBody!.Visible)
        {
            if (_packRows.FirstOrDefault(r => r.Key == _chosenPack) is { } pack) yield return (pack, [_packScroll!]);
            if (_packPanel!.Entry is { } use) yield return (use, [_packPanel]);
            yield break;
        }

        if (_groupRows.Count > 0) yield return (_groupRows.FirstOrDefault(r => r.Visible && r.GetMeta("group").AsString() == _group) ?? _groupRows[0], [_groupScroll!]);
        yield return (_hereRow!, [_hereRow!, _foldersRow!, _refreshRow!]);
        yield return (_search!, [_search!]);
        if (_entries.FirstOrDefault(e => e.Entry.Code == _chosenMap).Row is { } row) yield return (row, [_mapScroll!]);
        yield return (_emptyMaps!, [_emptyMaps!]);
        if (_mapPanel!.Entry is { } action) yield return (action, [_mapPanel]);
    }

    private void FitLight()
    {
        bool changed = _light!.Fit(LayoutSize);
        PlayRowSize size = _light.Size!.Value;
        _mapPanel!.Fit(size, LayoutSize.Y);
        _packPanel!.Fit(size, LayoutSize.Y);
        // There are no filters here, so the panel takes their room and the rows stay short.
        var wide = new Vector2(MathF.Floor((LayoutSize.X - (2f * UiLight.Edge(size == PlayRowSize.Compact, LayoutSize))) * 0.4f), 0f);
        if (_packPanel.CustomMinimumSize != wide) _packPanel.CustomMinimumSize = wide;
        if (!changed) return;
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        foreach (HBoxContainer body in new[] { _mapBody!, _packBody! }) body.AddThemeConstantOverride("separation", compact ? 10 : 28);
        var nav = (VBoxContainer)_groupScroll!.GetParent();
        nav.CustomMinimumSize = new Vector2(compact ? 172f : 282f, 0f); // Room for "Chaos Theory - Enhanced" and a count of two digits.
        foreach (VBoxContainer list in new[] { nav, _groupList! }) list.AddThemeConstantOverride("separation", compact ? 2 : 4);
        foreach (LightValueRow row in _groupRows) FitGroup(row, compact);
        _hereRow!.Fit(compact);
        foreach (LightButton button in new[] { _foldersRow!, _refreshRow!, _emptyMaps! }) LightCareerFrame.FitButton(button, compact);
        foreach (VBoxContainer side in new[] { _mapSide!, _packSide! }) side.AddThemeConstantOverride("separation", compact ? 6 : 12);
        foreach (VBoxContainer list in new[] { _mapList!, _packList! }) list.AddThemeConstantOverride("separation", compact ? 4 : 6);
        _search!.CustomMinimumSize = new Vector2(0f, compact ? 36f : 46f);
        _search.AddThemeFontSizeOverride("font_size", compact ? 15 : 18);
        foreach (Label label in new[] { _mapNote!, _mapStatus!, _packStatus! }) label.AddThemeFontSizeOverride("font_size", compact ? 13 : medium ? 15 : 17);
        foreach (LightLibraryRow row in _entries.Select(e => e.Row).Concat(_packRows)) row.Fit(size);
    }

    public override void _Input(InputEvent @event) => _light?.Input(@event);

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (_light is { } light) light.Escape(@event);
        else base._UnhandledKeyInput(@event);
    }
}
