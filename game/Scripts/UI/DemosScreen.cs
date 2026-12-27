using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using OpenScct.Net.Discovery;
using OpenScct.Server;
using OpenScctGame.Online;
using OpenScctGame.Play.Demo;
using LocalDemo = OpenScctGame.Play.Demo.DemoEntry;
using OnlineDemo = OpenScct.Net.Discovery.DemoEntry;

namespace OpenScctGame.UI;

/// <summary>Browse saved recordings and recent online rounds, then watch or keep them (docs/DEMOS.md).</summary>
public partial class DemosScreen : MenuPage
{
    internal IReadOnlyList<(LocalDemo Entry, bool Cached)>? PreviewLocal { get; init; }
    internal DemoListResponse? PreviewRecent { get; init; }

    private readonly List<(LocalDemo Entry, bool Cached)> _local = new();
    private readonly List<Button> _downloadButtons = new();
    private readonly CancellationTokenSource _lifetime = new();
    private GridContainer _cards = null!;
    private Label _status = null!;
    private LineEdit _search = null!;
    private OptionButton _mode = null!, _storage = null!, _order = null!;
    private ProgressBar _progress = null!;
    private Control _statusPanel = null!;
    private DemoListResponse? _online;
    private Task<DemoListResponse>? _listing;
    private string? _listingError, _localError;
    private bool _recentSelected;
    private ulong _protocol;
    private MapCatalog _maps = null!;

    private bool Previewing => AccountSettings.Isolated && (PreviewLocal is not null || PreviewRecent is not null || PreviewHistory is not null);
    protected override Vector2 ResponsiveReference => new(1600f, 900f);

    public static Button MenuButton(Node from) =>
        UiStyle.MenuButton("Demos", () => FrontEnd.ShowDemos(from.GetTree()), "Demos");

    public override void _Ready()
    {
        Name = "Demos";
        _protocol = OpenScct.Server.NetClasses.Create().ComputeProtocolHash();
        _maps = new MapCatalog([.. App.From(this).Options.MapRoots, .. MapImages.Default.Roots]);
        if (StartWithHistory) BuildLight();
        else BuildLibrary();
    }

    public override void _ExitTree()
    {
        _frame?.Release();
        _library?.Release();
        _lifetime.Cancel();
        _lifetime.Dispose();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        ProcessLight();
        if (_listing is { IsCompleted: true } listing)
        {
            _listing = null;
            if (listing.IsCompletedSuccessfully) { _online = listing.Result; _listingError = null; }
            else _listingError = AccountService.ErrorOf(listing);
            Render();
        }
        ProcessDownload();
        ProcessHistory();
    }

    private void ResetFilters()
    {
        _search.Text = string.Empty;
        _mode.Select(0);
        _storage.Select(0);
        _order.Select(0);
        Render();
    }

    private void Refresh()
    {
        ReadLocal();
        if (_historySelected) { ReadHistory(); LoadHistoryPage(0); Render(); return; }
        if (_recentSelected) LoadRecent(_online?.Page ?? 0);
        else Render();
    }

    private void ReadLocal()
    {
        _local.Clear();
        _localError = Previewing ? PreviewLocalError : null;
        if (Previewing) { if (PreviewLocal is { } preview) _local.AddRange(preview); return; }
        try
        {
            Directory.CreateDirectory(DemoLibrary.SavedFolder);
            var saved = DemoLibrary.List(DemoLibrary.SavedFolder);
            var names = new HashSet<string>(saved.Select(e => e.FileName), StringComparer.OrdinalIgnoreCase);
            _local.AddRange(saved.Select(e => (e, false)));
            _local.AddRange(DemoLibrary.List(DemoLibrary.CacheFolder).Where(e => !names.Contains(e.FileName)).Select(e => (e, true)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _localError = "Could not read the demos folder: " + e.Message; }
    }

    private void LoadRecent(int page)
    {
        if (Previewing && PreviewPages is { } pages) _online = pages(page);
        if (Previewing || _listing is not null) { Render(); return; }
        _listingError = null;
        if (AccountService.HasMaster && AccountSettings.Current.SignedIn)
        {
            CancellationToken token = _lifetime.Token;
            _listing = AccountService.Call(client => client.DemosAsync(page, token));
        }
        Render();
    }

    private void Render()
    {
        if (_library is null) RenderLight();
        else RenderLibrary();
    }

    private bool Matches(string mode, params string[] text)
    {
        if (_mode.Selected > 0 && !string.Equals(_mode.GetItemText(_mode.Selected), mode, StringComparison.OrdinalIgnoreCase)) return false;
        string query = _search.Text.Trim();
        return query.Length == 0 || mode.Contains(query, StringComparison.OrdinalIgnoreCase) || text.Any(t => t.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    private void Keep(LocalDemo entry)
    {
        try { DemoLibrary.Keep(entry.Path); ShowStatus("Saved " + MapTitle(entry.Header.Map) + " to your library."); ReadLocal(); Render(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ShowError("Could not keep the demo: " + e.Message); }
    }

    private string MapTitle(string map) => string.IsNullOrWhiteSpace(map) ? "Unknown map" : MapTitles.Of(_maps, map);

    private void ConfirmDelete(LocalDemo entry)
    {
        Control? previousFocus = GetViewport().GuiGetFocusOwner();
        string when = entry.Recorded.ToLocalTime().ToString("dd MMM yyyy · HH:mm", CultureInfo.InvariantCulture);
        ConfirmBox.Open(this, new ConfirmBox
        {
            Name = "DeleteDemoConfirmation", YesCaption = "Delete", NoCaption = "Cancel",
            Question = LightDeleteQuestion(entry),
            Yes = () => Delete(entry),
            No = () => { if (GodotObject.IsInstanceValid(previousFocus)) previousFocus!.GrabFocus(); },
        });
    }

    private void Delete(LocalDemo entry)
    {
        try
        {
            DemoLibrary.Delete(entry.Path);
            _local.RemoveAll(item => string.Equals(item.Entry.Path, entry.Path, StringComparison.OrdinalIgnoreCase));
            Render();
            FocusDemo();
            ShowStatus("Deleted " + MapTitle(entry.Header.Map) + " from this computer.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowError("Could not delete the demo: " + e.Message);
        }
    }

    private void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(DemoLibrary.SavedFolder);
            Error result = OS.ShellOpen(DemoLibrary.SavedFolder);
            if (result != Error.Ok) ShowError("Could not open the demos folder: " + result);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ShowError("Could not open the demos folder: " + e.Message); }
    }

    public void ShowStatus(string text)
    {
        _status.Text = text;
        _statusPanel.Visible = text.Length > 0;
    }

    public void ShowError(string text)
    {
        ShowStatus(text);
    }

    private void Empty(string title, string message, string? action = null, Action? pressed = null, bool reset = false)
    {
        var card = Card(_cards, "EmptyDemos");
        Text(card, "EmptyTitle", title, 20);
        Text(card, "EmptyMessage", message, 15, dim: true);
        if (reset) ActionButton(Actions(card), "Reset filters", ResetFilters, "ResetEmptyFilters");
        else if (action is not null && pressed is not null) ActionButton(Actions(card), action, pressed, "EmptyAction");
    }

    private static VBoxContainer Card(Container parent, string name)
    {
        var panel = new PanelContainer { Name = name, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var style = (StyleBox)UiStyle.MenuPanelBox().Duplicate();
        style.ContentMarginLeft = style.ContentMarginRight = 14f;
        style.ContentMarginTop = style.ContentMarginBottom = 12f;
        panel.AddThemeStyleboxOverride("panel", style);
        parent.AddChild(panel);
        var column = new VBoxContainer { Name = "Column", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 6);
        panel.AddChild(column);
        return column;
    }

    private static Label Text(Container parent, string name, string text, int size, bool dim = false)
    {
        var label = new Label { Name = name, Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, Modulate = dim ? UiStyle.Dim : UiStyle.Text, MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size);
        parent.AddChild(label);
        return label;
    }

    private static HFlowContainer Actions(Container parent)
    {
        var flow = new HFlowContainer { Name = "Actions" };
        flow.AddThemeConstantOverride("h_separation", 8);
        parent.AddChild(flow);
        return flow;
    }

    private static Button ActionButton(Container parent, string text, Action action, string name)
    {
        Button button = UiStyle.MenuButton(text, action, name);
        button.CustomMinimumSize = new Vector2(0, 36);
        button.AddThemeFontSizeOverride("font_size", 15);
        parent.AddChild(button);
        return button;
    }

    private OptionButton Choice(Container parent, string name, string tooltip, string[] choices)
    {
        var option = new OptionButton { Name = name, TooltipText = tooltip, CustomMinimumSize = new Vector2(166, 36) };
        option.AddThemeFontSizeOverride("font_size", 14);
        foreach (string choice in choices) option.AddItem(choice);
        option.ItemSelected += _ => Render();
        parent.AddChild(option);
        return option;
    }

    private static void Clear(Node parent)
    {
        foreach (Node child in parent.GetChildren()) { parent.RemoveChild(child); child.QueueFree(); }
    }

    private static string LocalMode(LocalDemo entry) => Play.Demo.DemoPlayer.ModeKey(entry.Header.GameOptions) switch
    {
        "DiskHunt" => "Disk Hunt", "MercDeathMatch" => "Merc Deathmatch", var mode => mode,
    };
    private static string ModeName(int mode) => mode switch
    {
        1 => "Extraction", 2 => "Sabotage", 3 => "Neutralization", 4 => "Disk Hunt", 6 => "Deathmatch", 7 => "Merc Deathmatch", _ => "Story",
    };
    private static string Duration(TimeSpan span) => span.TotalHours >= 1
        ? string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}")
        : string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalMinutes}:{span.Seconds:00}");
    private static string Bytes(long bytes) => bytes >= 1024 * 1024
        ? string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024d * 1024d):0.0} MB")
        : string.Create(CultureInfo.InvariantCulture, $"{Math.Max(1, bytes / 1024)} KB");
}
