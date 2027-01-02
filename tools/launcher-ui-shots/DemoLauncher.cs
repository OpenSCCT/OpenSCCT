using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Threading;
using OpenScct.Launcher.Shell;

namespace OpenScct.LauncherShots;

internal enum Phase
{
    Missing, Checking, Ready, Update, UpdatePartly, FilesMissing, FilesUpdate, Downloading, Unpacking, Stopping, Waiting, Running, Failed, Damaged, Offline, Busy, Join, Long,
}

/// <summary>A launcher without a network or files. It has every state the window can show, and answers clicks well enough to try them.</summary>
internal sealed class DemoLauncher : ILauncher
{
    private static readonly string[] GameNotes =
    [
        "Poles on the Double Agent maps can be grabbed from every side and lead on to ledges, bars and cables.",
        "Dropped disks in Disk Hunt fall to the floor and go back to their place.",
        "Mercenary bots put a ticking bomb before everything else.",
        "Choose the colour of the HUD’s lines and text.",
        "Play your own music file in the menus.",
    ];

    private static readonly string[] EditorNotes =
    [
        "Spies can crawl through low passages. Place a crawlspace from the palette and fit its box to the passage.",
        "The Editor shows where the body goes.",
        "The map check says when a passage is too low, too narrow or blocked at an end.",
        "Crawling needs OpenSCCT 0.8.181.",
    ];

    private static readonly string[] UnrealNotes =
    [
        "The game now runs on Unreal Engine 5.9.",
        "DLSS and FSR use the plugins for 5.8, rebuilt for 5.9. If an upscaling option gives you trouble, turn it off in the graphics settings.",
        "The maps, characters and weapons were imported again. Mount Hospital uses its original textures.",
        "The new engine changes most files, so this update downloads nearly the whole game again.",
    ];

    private readonly List<DemoMap> _maps = DemoMap.All();
    private readonly Dictionary<string, bool> _on = new() { ["start"] = true, ["preview"] = false, ["close"] = false };
    private readonly int[] _choices = [0, 0, 0];
    private readonly DispatcherTimer? _timer;
    private LauncherPage _page = LauncherPage.Play;
    private LauncherProduct _selected = LauncherProduct.Game, _news = LauncherProduct.Game;
    private MapFilter _filter = MapFilter.All;
    private string? _wanted;
    private string _search = "";
    private bool _film = true;

    public DemoLauncher(bool moving = false)
    {
        if (moving) _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(160), DispatcherPriority.Background, (_, _) => Tick());
        State = Build();
    }

    public LauncherState State { get; private set; }

    public event Action? Changed;

    public Phase Phase { get; set; } = Phase.Ready;

    public double Progress { get; set; } = 0.48;

    public HashSet<LauncherProduct> Extra { get; } = new();

    public UiMessage? Notice { get; set; }

    public QuestionState? Question { get; set; }

    public LauncherOwnState Own { get; set; } = new("0.9.28");

    public UiMessage? MapMessage { get; set; }

    public WorkState? MapWork { get; set; }

    public bool MapsLoading { get; set; }

    public bool NewsLoading { get; set; }

    public UiMessage? NewsMessage { get; set; }

    public bool LongTexts { get; set; }

    /// <summary>The eight cards of the approved picture only.</summary>
    public bool FewMaps { get; set; }

    public int Started { get; private set; }

    public int Answered { get; private set; } = -1;

    public int MainClicks { get; private set; }

    public IReadOnlyList<DemoMap> Maps => _maps;

    public void Start() => Started++;

    public void ShowPage(LauncherPage page)
    {
        if (page == LauncherPage.News && _page != LauncherPage.News) _news = _selected is LauncherProduct.Editor or LauncherProduct.Unreal ? _selected : LauncherProduct.Game;
        _page = page;
        Refresh();
    }

    public void SelectProduct(LauncherProduct product) { _selected = product; Refresh(); }

    public void SetMapFilter(MapFilter filter) { _filter = filter; Refresh(); }

    public void SetMapSearch(string text) { _search = text; Refresh(); }

    public void SetFilmPlaying(bool playing) { _film = playing; Refresh(); }

    public void Activated() { }

    public bool RequestClose() => true;

    public void Open(LauncherRequest request)
    {
        if (request.Kind != LauncherRequestKind.Map) return;
        _wanted = request.Value;
        ShowPage(LauncherPage.Maps);
    }

    public void Refresh()
    {
        State = Build();
        Changed?.Invoke();
    }

    public void Ask(params (string Text, ActionStyle Style)[] answers)
    {
        Question = new QuestionState("Remove the game?", "This deletes OpenSCCT, its maps and its game files from this PC. 1,480 MB becomes free. Your settings and demos stay.",
            answers.Select((a, i) => new UiAction(a.Text, () => Answer(i), Style: a.Style)).ToList(), new ToggleRow("Keep the map packs", "412 MB", true, _ => { }));
    }

    public void Answer(int index)
    {
        Answered = index;
        Question = null;
        Refresh();
    }

    private void Tick()
    {
        bool changed = false;
        if (Phase == Phase.Downloading)
        {
            changed = true;
            Progress += 0.01;
            if (Progress >= 1) { Phase = Phase.Ready; Progress = 0; }
        }

        DemoMap? map = _maps.Find(m => m.State == MapCardState.Working) ?? _maps.Find(m => m.State == MapCardState.Waiting);
        if (map is not null)
        {
            changed = true;
            map.State = MapCardState.Working;
            map.Progress += 0.03;
            if (map.Progress >= 1) { map.State = MapCardState.Installed; map.Progress = 0; }
        }

        if (changed) Refresh();
    }

    private void Go(Phase phase) { MainClicks++; Phase = phase; Refresh(); }

    private LauncherState Build() => new(_page, _selected, Blades(), BuildMaps(), BuildNews(), BuildSettings(), Own, _film, Notice, Question);

    private List<BladeState> Blades()
    {
        var blades = new List<BladeState> { Game(), Other(LauncherProduct.Editor, "OpenSCCT Editor", "Ready to open", "Version 0.2.55", "Open", "0.2.55") };
        if (Extra.Contains(LauncherProduct.Unreal)) blades.Add(Other(LauncherProduct.Unreal, "OpenSCCT Unreal", "Not installed", "Version 0.1.17", "Install", "0.1.17"));
        if (Extra.Contains(LauncherProduct.RetailPc)) blades.Add(Other(LauncherProduct.RetailPc, "Chaos Theory PC", "Found in Steam", "Versus and campaign", "Play Versus", null));
        if (Extra.Contains(LauncherProduct.Ps2)) blades.Add(Other(LauncherProduct.Ps2, "Chaos Theory PS2", "No disc chosen", "Runs in PCSX2", "Choose disc", null));
        return blades;
    }

    private BladeState Other(LauncherProduct product, string name, string heading, string detail, string action, string? version) =>
        new(product, name, heading, heading, detail, Severity.Info, new UiAction(action, () => MainClicks++),
            version is null ? [] : [new UiAction("What’s new", () => ShowPage(LauncherPage.News), version, ActionIcon.Open)]);

    private BladeState Game()
    {
        int mb = (int)Math.Round(48 * Progress);
        UiAction maps = new("Maps", () => ShowPage(LauncherPage.Maps), _maps.Any(m => m.State == MapCardState.UpdateAvailable) ? "1 map update" : "Maps are up to date", ActionIcon.Open);
        UiAction news = new("What’s new", () => ShowPage(LauncherPage.News), "0.8.188", ActionIcon.Open);
        UiAction old = new("Play without updating", () => Go(Phase.Running), "0.8.187", ActionIcon.Play);
        UiAction cancel = new("Cancel", () => Go(Phase.UpdatePartly), Icon: ActionIcon.Cancel);
        List<UiAction> links = [maps, news], withOld = [old, maps, news];

        BladeState Make(string shortly, string heading, string detail, string button, Phase next, List<UiAction>? beside = null, Severity severity = Severity.Info,
            WorkState? work = null, bool running = false, bool enabled = true) =>
            new(LauncherProduct.Game, "OpenSCCT", shortly, heading, detail, severity, new UiAction(button, () => Go(next), Style: ActionStyle.Primary, Enabled: enabled), beside ?? links, work, running);

        return Phase switch
        {
            Phase.Missing => Make("Not installed", "OpenSCCT isn’t installed", "Version 0.8.188", "Install", Phase.Downloading),
            Phase.Checking => Make("Ready to play", "Ready to play", "Version 0.8.187. Checking for updates.", "Play", Phase.Running),
            Phase.Ready => Make("Ready to play", "Ready to play", "Version 0.8.188", "Play", Phase.Running),
            Phase.Update => Make("Update ready", "Update 0.8.188 is ready", "48 MB to download", "Update", Phase.Downloading, withOld),
            Phase.UpdatePartly => Make("Update ready", "Update 0.8.188 is ready", $"{mb} of 48 MB is already here", "Update", Phase.Downloading, withOld),
            Phase.FilesMissing => Make("Game files missing", "The game files are missing", "912 MB to download", "Download game files", Phase.Downloading),
            Phase.FilesUpdate => Make("New game files", "New game files are ready", "18 MB to download", "Update game files", Phase.Downloading, [old with { Detail = "0.8.188" }, maps, news]),
            Phase.Downloading => Make($"Downloading {(int)(Progress * 100)}%", "", "", "Update", Phase.Downloading, work: new WorkState("Downloading 0.8.188", $"{mb} of 48 MB, 12 MB/s", Progress, cancel)),
            Phase.Unpacking => Make("Installing", "", "", "Update", Phase.Downloading, work: new WorkState("Unpacking 0.8.188", "This takes a moment", null, cancel)),
            Phase.Stopping => Make("Stopping", "", "", "Update", Phase.Downloading, work: new WorkState("Downloading 0.8.188", $"{mb} of 48 MB, 12 MB/s", Progress, cancel, true)),
            Phase.Waiting => Make("Waiting for the game", "Version 0.8.188 is installed", "It starts once you close the game.", "Waiting for the game to close", Phase.Ready, running: true, enabled: false),
            Phase.Running => Make("Running", "OpenSCCT is running", "Updates wait until you close it", "Show game", Phase.Ready, running: true),
            Phase.Failed => Make("Download stopped", "The download stopped", $"The connection was lost. {mb} of 48 MB is kept.", "Resume", Phase.Downloading, withOld, Severity.Error),
            Phase.Damaged => Make("Needs repair", "OpenSCCT is damaged", "3 files are missing or changed. The repair downloads only those.", "Repair", Phase.Downloading, severity: Severity.Error),
            Phase.Offline => Make("Ready to play", "No connection to GitHub", "Version 0.8.187 works offline.", "Play", Phase.Running, severity: Severity.Warning),
            Phase.Busy => Make("Ready to play", "GitHub allows no more checks for now", "The next check runs at 21:40.", "Play", Phase.Running, severity: Severity.Warning),
            Phase.Join => Make("Ready to join", "Ready to join a session", "Museum, 3 of 4 players", "Join session", Phase.Running, [new UiAction("Don’t join", () => Go(Phase.Ready), Icon: ActionIcon.Cancel), maps, news]),
            _ => Make("Herunterladen wurde unterbrochen", "Die Aktualisierung konnte nicht heruntergeladen werden",
                "Die Verbindung zum Server wurde unterbrochen, während die Aktualisierung heruntergeladen wurde. 23 von 48 MB sind bereits vorhanden und bleiben erhalten. Der Zugriff auf C:\\Users\\Benutzer\\AppData\\Local\\OpenSCCT\\versions\\0.8.188\\OpenScctGame.Content.Characters.dll wurde verweigert.",
                "Herunterladen der Aktualisierung fortsetzen", Phase.Downloading,
                [new UiAction("Ohne Aktualisierung weiterspielen", () => { }, "Version 0.8.187-preview.12", ActionIcon.Play), maps with { Text = "Kartenverwaltung", Detail = "14 Kartenaktualisierungen verfügbar" }, news with { Text = "Neuigkeiten in dieser Version" }], Severity.Error),
        };
    }

    private MapsState BuildMaps()
    {
        IEnumerable<DemoMap> pass = FewMaps ? _maps.Take(8) : _maps;
        if (MapsLoading) pass = [];
        pass = pass.Where(m => _filter switch { MapFilter.Installed => m.State == MapCardState.Installed, MapFilter.Updates => m.State == MapCardState.UpdateAvailable, _ => true })
            .Where(m => m.Title.Contains(_search, StringComparison.OrdinalIgnoreCase));
        int updates = _maps.Count(m => m.State == MapCardState.UpdateAvailable);
        List<UiChoice> choices = FewMaps ? [] :
        [
            new("Collection", ["All", "Double Agent", "Pandora Tomorrow", "Enhanced", "Community"], _choices[0], i => Choose(0, i)),
            new("Mode", ["All", "Story", "Disk Hunt", "Deathmatch"], _choices[1], i => Choose(1, i)),
            new("Order", ["Name", "Newest", "Size"], _choices[2], i => Choose(2, i)),
        ];
        List<UiAction> actions = updates > 0 && !FewMaps ? [new UiAction("Update all", () => { }, "34 MB", Style: ActionStyle.Primary)] : [];
        return new MapsState(_filter, _search, 181, _maps.Count(m => m.State == MapCardState.Installed), updates, pass.Select(Card).ToList(), choices, actions, MapWork, MapMessage, MapsLoading) { Highlight = _wanted };
    }

    private void Choose(int which, int option) { _choices[which] = option; Refresh(); }

    private MapCard Card(DemoMap map)
    {
        (string say, string act) = map.State switch
        {
            MapCardState.Available => ($"{map.Size} MB", "Download"),
            MapCardState.UpdateAvailable => ($"Update, {map.Size} MB", "Update"),
            MapCardState.Installed => ("Installed", "Remove"),
            MapCardState.Waiting => ("Waiting", "Cancel"),
            MapCardState.Working => ($"{(int)(map.Progress * 100)}%", "Cancel"),
            _ => (LongTexts ? "Herunterladen fehlgeschlagen, Verbindung unterbrochen" : "Download stopped", LongTexts ? "Fortsetzen" : "Resume"),
        };
        string title = LongTexts && map.Code.Length % 2 == 1 ? map.Title + " Donaudampfschifffahrtsgesellschaft Erweiterte Ausgabe" : map.Title;
        return new MapCard(map.Code, title, say, map.State, map.Progress, new UiAction(act, () =>
        {
            map.State = map.State is MapCardState.Available or MapCardState.UpdateAvailable or MapCardState.Failed ? MapCardState.Waiting : MapCardState.Available;
            map.Progress = 0;
            Refresh();
        }), [new UiAction("Show on GitHub", () => { }, Icon: ActionIcon.Link), new UiAction("Open the map folder", () => { })]) { Detail = $"{map.Title}\n{map.Size} MB, Story and Deathmatch" };
    }

    /// <summary>The notes of the newest releases in this repository, read the way the launcher reads them.</summary>
    private static List<NewsEntry> RealNotes()
    {
        string folder = Path.Combine(Program.Root(), "docs", "releases");
        return new[] { ("0.8.188", "1 January 2027"), ("0.8.187", "31 December 2026") }.Select((r, i) => new NewsEntry(r.Item1, r.Item2, i == 1,
            OpenScct.Launcher.GitHub.ReleaseNotesPreview.ForLauncher(File.ReadAllText(Path.Combine(folder, r.Item1 + ".md"))).Select(n => new NewsItem(n.Text, n.Heading, n.Bullet, n.Marked)).ToList())).ToList();
    }

    private NewsState BuildNews()
    {
        List<(LauncherProduct Product, string Name, string Version, string[] Notes)> logs = [(LauncherProduct.Game, "OpenSCCT", "0.8.188", GameNotes), (LauncherProduct.Editor, "OpenSCCT Editor", "0.2.55", EditorNotes)];
        if (Extra.Contains(LauncherProduct.Unreal)) logs.Add((LauncherProduct.Unreal, "OpenSCCT Unreal", "0.1.17", UnrealNotes));
        var chosen = logs.Find(l => l.Product == _news);
        if (chosen.Notes is null) chosen = logs[0];
        List<NewsEntry> entries = NewsLoading || NewsMessage is not null ? [] : chosen.Product == LauncherProduct.Game && !LongTexts ? RealNotes() : [new NewsEntry(chosen.Version, null, false, chosen.Notes.Select(n => new NewsItem(n, Bullet: true)).ToList())];
        if (LongTexts)
        {
            entries = [new NewsEntry("0.8.188", "1 January 2027", false, [new NewsItem("Maps", true), .. GameNotes.Select(n => new NewsItem(n)), new NewsItem("Fixes", true), new NewsItem(string.Concat(Enumerable.Repeat("Aktualisierungsbenachrichtigungseinstellungen werden gespeichert. ", 5)))]),
                new NewsEntry("0.8.187", "31 December 2026", true, GameNotes.Reverse().Select(n => new NewsItem(n)).ToList())];
        }

        return new NewsState(logs.Select(l => new NewsTab(l.Product, l.Name, l.Product == chosen.Product, () => { _news = l.Product; Refresh(); })).ToList(), entries,
            LongTexts ? new UiAction("All releases", () => { }, Icon: ActionIcon.Link) : null, NewsMessage, NewsLoading);
    }

    private List<SettingsSection> BuildSettings()
    {
        ToggleRow Toggle(string key, string name) => new(name, null, _on[key], on => { _on[key] = on; Refresh(); });
        ToggleRow Game(LauncherProduct product, string name, string about) => new(name, about, Extra.Contains(product), on => { if (on) Extra.Add(product); else Extra.Remove(product); Refresh(); });
        string more = LongTexts ? " und benachrichtigen, sobald eine neue Vorabversion verfügbar ist" : "";
        List<SettingRow> launcher = [Toggle("start", "Check for updates when the launcher opens" + more), Toggle("preview", "Offer preview versions"), Toggle("close", "Close the launcher when the game starts")];
        if (LongTexts) launcher.Add(new ChoiceRow("Monitor", "The screen the game opens on", new UiChoice("Monitor", ["1: 3840 x 2160 (primary)", "2: 1920 x 1080"], 0, _ => { })));
        List<SettingsSection> sections =
        [
            new("Launcher", 0, launcher),
            new("Game files", 0, [Do("Open the game folder"), Do("Download game files again"), Do("Remove the game")]),
            new("Extra games", 1,
            [
                Game(LauncherProduct.Unreal, "OpenSCCT Unreal", "OpenSCCT in Unreal Engine 5.9"), Game(LauncherProduct.RetailPc, "Chaos Theory PC", "The original game from Steam"),
                Game(LauncherProduct.Ps2, "Chaos Theory PS2", "The original game, played in PCSX2"),
            ], "Games you turn on appear on the Play page."),
        ];
        if (LongTexts && Extra.Contains(LauncherProduct.Ps2))
            sections.Add(new("Chaos Theory PS2", 1, [new ActionRow("Disc image", "C:\\Users\\Player\\Games\\PlayStation 2\\Splinter Cell Chaos Theory (Europe) (En,Fr,De,Es,It).iso", new UiAction("Choose", () => { })), Do("Remove PCSX2") with { Action = new UiAction("Remove PCSX2", () => { }, Enabled: false) }]));
        // The real launcher has rows that come and go, and rows that share a name.
        if (Extra.Contains(LauncherProduct.Unreal)) sections.Add(new("OpenSCCT Unreal", 1, [Do("Open the folder"), Do("Open the folder")]));
        if (Extra.Contains(LauncherProduct.RetailPc)) sections.Add(new("Chaos Theory PC", 1, [Do("Open the folder")]));
        return sections;
        ActionRow Do(string name) => new(name, null, new UiAction(name, () => { if (name.StartsWith("Remove", StringComparison.Ordinal)) { Ask(("Remove", ActionStyle.Danger), ("Keep the game", ActionStyle.Plain)); Refresh(); } }));
    }
}

/// <summary>A map of the demo.</summary>
internal sealed class DemoMap(string code, string title, int size, MapCardState state)
{
    public string Code { get; } = code;

    public string Title { get; } = title;

    public int Size { get; } = size;

    public MapCardState State { get; set; } = state;

    public double Progress { get; set; }

    public static List<DemoMap> All()
    {
        List<DemoMap> maps =
        [
            new("SCDA_KIN01", "Kinshasa", 42, MapCardState.Available), new("SCDA_MOTG4", "Motorway 90", 64, MapCardState.Available), new("SCDA_DWG", "Dawn Waves", 36, MapCardState.Installed),
            new("SCDA_SLHG7", "Slaughterhouse", 54, MapCardState.Available), new("SCDA_USSG8", "USS Wisdom", 33, MapCardState.Installed), new("SCDA_BOSG2", "Boss House", 38, MapCardState.Available),
            new("SCDA_REDG6", "Red Diamond", 34, MapCardState.UpdateAvailable), new("SCDA_NSA01", "Secret Base", 31, MapCardState.Available),
        ];
        string[] codes =
        [
            "ABK27", "AHQ06", "APAR01", "AQUAD", "AQUAE", "AQUAT", "ARG01", "ATH05", "BANKD", "BANKP", "BNK11B", "CALYD", "CHU01", "CINEE", "CINES", "CINEU", "CLARD", "CLUBD", "CLUBE", "CLUBS", "CPUSS", "CRY01",
            "NOPIC1", "CSI01", "CSP11", "DDMUS", "DEFTD", "DIM01", "DOC14", "EDE64", "FACTD", "FACTE", "GHOSS", "HELI02", "HORIZON", "HOTEL2", "NOPIC2", "KRAUE", "MAP17", "MISSD", "MOOND", "MOUNE", "MUSED", "NNY02",
            "OFFSD", "OIL33", "ORPHD", "ORPHE", "PANAD", "POLAD", "POLAE", "PRISD", "PYROD", "RED1", "RIVED", "SANCD", "SCH04", "SHADD", "SHIPD", "SKYSD", "SLAUS", "SQU13", "STATD", "STEED", "STROD", "SUB18", "TERMD",
            "TOWER1", "USDOJO", "VERTE", "VERTU", "VERTX",
        ];
        for (int i = 0; maps.Count < 181; i++)
        {
            string code = codes[i % codes.Length];
            bool again = i >= codes.Length;
            maps.Add(new(again ? $"{code}_{i / codes.Length + 1}" : code, $"Map {code}{(again ? $" {i / codes.Length + 1}" : "")}", 12 + i * 7 % 60, i % 5 == 0 ? MapCardState.Installed : MapCardState.Available));
        }

        return maps;
    }
}
