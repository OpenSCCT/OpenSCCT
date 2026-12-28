using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpenScct.Launcher.GitHub;
using OpenScct.Launcher.Install;
using OpenScct.Launcher.Launch;
using OpenScct.Launcher.Update;
using OpenScct.Maps;
using OpenScct.Project;

namespace OpenScct.Launcher.Linux;

internal sealed partial class MainWindow : Window
{
    private readonly LauncherController _model;
    private readonly bool _smoke;
    private readonly TextBlock _heading = Ui.Text("Install OpenSCCT", 26);
    private readonly TextBlock _installed = Ui.Text(string.Empty, 13, Ui.Muted);
    private readonly TextBlock _detail = Ui.Text(string.Empty, 14, Ui.Muted);
    private readonly TextBlock _status = Ui.Text(string.Empty, 13, Ui.Muted);
    private readonly TextBlock _notesTitle = Ui.Text("Latest release", 19);
    private readonly TextBlock _notes = Ui.Text("Check for updates to load the latest changes.", 14, Ui.Muted);
    private readonly ProgressBar _progress = new() { Minimum = 0, Maximum = 100, Height = 5, IsVisible = false };
    private readonly Button _main = Ui.Button("Install", primary: true);
    private readonly Button _rebuildSteam = Ui.Button("Build from Steam instead");
    private readonly Button _chooseSteam = Ui.Button("Choose Steam folder");
    private readonly TextBlock _sourcePath = Ui.Text(string.Empty, 13, Ui.Muted);
    private readonly Button _playCurrent = Ui.Button("Play current version");
    private readonly Button _check = Ui.Button("Check for updates");
    private readonly Button _maps = Ui.Button("Maps");
    private readonly Button _settings = Ui.Button("Settings");
    private readonly Button _launcher = Ui.Button("Update launcher");
    private readonly WrapPanel _godotSteps = new();
    private readonly Control _godotSourceNotice;
    private readonly Border _installActivity;
    private (bool Source, bool Client, bool Content)? _lastSteps;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool _closing;
    private bool _closed;
    private string? _pendingMap;
    private Action<string>? _selectMapInDialog;
    private bool _opened;

    public MainWindow(LauncherController model, bool smoke)
    {
        _model = model;
        _smoke = smoke;
        Title = "OpenSCCT Launcher";
        Width = 1120;
        Height = 735;
        MinWidth = 540;
        MinHeight = 420;
        Background = Ui.Background;
        FontFamily = new FontFamily("Inter, DejaVu Sans");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        using (Stream? icon = Assembly.GetExecutingAssembly().GetManifestResourceStream("OpenScct.Launcher.icon.ico"))
            if (icon is not null) Icon = new WindowIcon(icon);

        using (Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("OpenScct.Launcher.operation.jpg"))
            if (stream is not null) _artwork = new Bitmap(stream);
        Closed += (_, _) => _artwork?.Dispose();
        LoadIllustrations();

        _main.MinWidth = 150;
        _main.MinHeight = 46;
        _main.FontSize = 17;
        _main.HorizontalContentAlignment = HorizontalAlignment.Center;
        _playCurrent.FontSize = 12;
        _playCurrent.HorizontalAlignment = HorizontalAlignment.Right;
        _installActivity = Ui.Panel(Ui.Stack(_heading, _detail, _status, _progress, _playCurrent));
        _launcher.Content = "Updates";
        var changelog = Ui.Button("Release notes");
        changelog.Click += async (_, _) => await ShowNotesAsync();
        var release = Ui.Panel(Ui.Stack(Ui.Columns(_notesTitle, changelog), _notes));
        _chooseSteam.Click += async (_, _) => await ChooseSteamAsync();
        _rebuildSteam.Click += async (_, _) => await model.RunAsync("Building Steam content", model.BuildSteamContentAsync);
        _godotSourceNotice = SourceStrip("Where is your Steam installation?", "Godot builds its original Versus maps and assets from your installed copy.",
            Link("Steam store", "https://store.steampowered.com/app/13570/"));
        _godotPage = Ui.Stack(_godotSourceNotice,
            GameHero("Game", "Game versions · Godot Engine", "OpenSCCT", "Native Linux client for Spies vs. Mercs.", _main, _godotSteps),
            _installActivity,
            Card("Game files", "Downloaded from GitHub, or built from your Steam copy", _sourcePath, _installed,
                ButtonRow(_chooseSteam, _rebuildSteam, _check)),
            Card("Community maps", "Download additional maps. Build source maps with your local Steam assets.", _maps), release);
        _godotPage.Spacing = 13;
        InitializeLibrary();

        _main.Click += async (_, _) => await DoNextAsync();
        _playCurrent.Click += async (_, _) => await PlayAsync(true);
        _check.Click += async (_, _) => await model.RunAsync("Checking for updates", model.CheckAsync);
        _maps.Click += async (_, _) => await ShowMapsAsync();
        _launcher.Click += async (_, _) =>
        {
            if (model.LauncherStaged)
                await model.RunAsync("Restarting launcher", _ => { model.RestartLauncher(); return Task.CompletedTask; });
            else if (model.HasLauncherUpdate && !model.CanUpdateLauncher) OpenLink("https://github.com/OpenSCCT/OpenSCCT/releases/latest");
            else if (model.HasLauncherUpdate) await model.RunAsync("Updating launcher", model.StageLauncherAsync);
            else await model.RunAsync("Checking launcher updates", model.CheckAsync);
        };
        model.Changed += Refresh;
        model.GameStarted += () => WindowState = WindowState.Minimized;
        model.Restarted += Close;
        _timer.Tick += (_, _) => model.Tick();
        Opened += async (_, _) =>
        {
            try
            {
                await model.InitializeAsync(!smoke && _pendingMap is null);
                _opened = true;
                PresentMapReview();
                if (smoke) await RunUiSmokeAsync();
                else _timer.Start();
            }
            catch (Exception ex) { model.Report(ex.Message, true); }
        };
        Closing += async (_, e) =>
        {
            if (_closing || !model.Busy) return;
            e.Cancel = true;
            _closing = true;
            model.Cancel();
            await model.WaitForWorkAsync();
            Close();
        };
        Closed += (_, _) => { _closed = true; _timer.Stop(); model.Changed -= Refresh; };
        Refresh();
    }

    public void QueueJoin(string id)
    {
        _model.QueueJoin(id);
        ShowPage("Games", "Game");
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    public void QueueMapReview(string code)
    {
        if (!WebMapRequest.IsValidCode(code) || _closed) return;
        _pendingMap = code;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (_opened) Activate();
        PresentMapReview();
    }

    private void PresentMapReview()
    {
        if (!_opened || _closed || _pendingMap is not { } code) return;
        if (_selectMapInDialog is { } select)
        {
            _pendingMap = null;
            select(code);
            return;
        }
        if (_model.Busy) return;
        if (OwnedWindows.LastOrDefault() is { } other)
        {
            other.Closed -= ResumeAfterDialog;
            other.Closed += ResumeAfterDialog;
            return;
        }
        _pendingMap = null;
        ShowPage("Mods", "Game");
        _ = ShowMapsAsync(code);
    }

    private void ResumeAfterDialog(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(PresentMapReview);

    private void Refresh()
    {
        if (_closed) return;
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(Refresh); return; }
        if (_model.PendingJoin is not null && _lastJoin != _model.PendingJoin)
        {
            _lastJoin = _model.PendingJoin;
            ShowPage("Games", "Game");
        }
        else if (_model.PendingJoin is null) _lastJoin = null;
        if (_pendingMap is not null && !_model.Busy) Dispatcher.UIThread.Post(PresentMapReview);
        LauncherAction next = _model.Next;
        string? current = _model.Store.Current()?.ToString();
        _heading.Text = _model.Busy ? _model.Operation : next switch
        {
            LauncherAction.ChooseSteam => "Locate Chaos Theory",
            LauncherAction.Install => "Install OpenSCCT",
            LauncherAction.Update => _model.ClientUpdateRequired ? "Update OpenSCCT" : "An update is available",
            LauncherAction.FinishInstall => "Finish setting up",
            LauncherAction.Waiting => "Update ready to finish",
            _ => "Ready to play",
        };
        _installed.Text = current is null ? "Native Linux · 64-bit" : "Installed version " + current;
        _detail.Text = next switch
        {
            LauncherAction.ChooseSteam => "Install Chaos Theory in Steam, then choose its installation folder.",
            LauncherAction.Install => "Install the native client and download its game content from GitHub.",
            LauncherAction.Update => _model.ClientUpdateRequired ? "Update the client to play."
                : "Only changed game files are downloaded. Your settings and saves are kept.",
            LauncherAction.FinishInstall => "Download the original Versus maps and game assets from GitHub.",
            LauncherAction.Waiting => "Close the running game to activate the new build.",
            LauncherAction.Play => _model.PendingJoin is null ? "Your installation is ready. You can also play offline." : "A website Join request is waiting.",
            _ => "You can stop and continue later. Completed downloads are kept.",
        };
        _main.Content = next switch
        {
            LauncherAction.ChooseSteam => "Choose Steam folder",
            LauncherAction.Install => "Install",
            LauncherAction.Update => "Update",
            LauncherAction.FinishInstall => "Download game files",
            LauncherAction.Cancel => "Stop",
            LauncherAction.Waiting => "Waiting for game",
            _ => _model.PendingJoin is null ? "PLAY" : "JOIN SESSION",
        };
        _main.IsEnabled = next != LauncherAction.Waiting;
        _sourcePath.Text = _model.SteamSource is { } steam ? "Steam copy: " + steam : "From OpenSCCT-Content on GitHub";
        _chooseSteam.IsEnabled = !_model.Busy && !_model.GameRunning;
        _chooseSteam.IsVisible = next != LauncherAction.ChooseSteam;
        _rebuildSteam.IsVisible = _model.SteamSource is not null && _model.Store.Current() is not null && !_model.ClientUpdateRequired;
        _rebuildSteam.IsEnabled = !_model.Busy && !_model.GameRunning;
        if (_editionStates.TryGetValue("Game", out TextBlock? state))
        {
            state.Text = GodotStatus();
            _editionLights["Game"].Background = _model.Playable ? Ui.Accent : Pending;
        }
        var steps = (current is not null && !_model.ClientUpdateRequired, _model.ContentReady, _model.Playable);
        if (_lastSteps != steps)
        {
            Milestones(_godotSteps, ("Client installed", steps.Item1), ("Game files downloaded", steps.Item2), ("Ready to play", steps.Item3));
            _lastSteps = steps;
        }
        _godotSourceNotice.IsVisible = !steps.Item1 && !steps.Item3;
        _installActivity.IsVisible = _model.Busy || _model.IsError || next is LauncherAction.Update or LauncherAction.Waiting
            || !string.IsNullOrWhiteSpace(_model.Status);
        _status.Text = _model.Status;
        _status.Foreground = _model.IsError ? Ui.Error : Ui.Muted;
        _status.IsVisible = !string.IsNullOrWhiteSpace(_model.Status);
        _progress.IsVisible = _model.Busy;
        _progress.IsIndeterminate = _model.Progress is null;
        _progress.Value = (_model.Progress ?? 0) * 100;
        _playCurrent.IsVisible = !_model.Busy && _model.Playable && next == LauncherAction.Update;
        _check.IsEnabled = _maps.IsEnabled = _settings.IsEnabled = !_model.Busy;
        bool hasLauncherUpdate = _model.HasLauncherUpdate;
        bool writableLauncher = hasLauncherUpdate && _model.CanUpdateLauncher;
        
        _launcher.Content = _model.LauncherStaged ? "Restart to finish" : hasLauncherUpdate ? (writableLauncher ? "Update launcher" : "Download update") : "Updates";
        _launcher.IsEnabled = !_model.Busy;
        ToolTip.SetTip(_launcher, _model.LauncherStaged ? "A new launcher is ready. Restart when you are ready."
            : !hasLauncherUpdate ? "OpenSCCT Launcher " + _model.LauncherVersion
            : writableLauncher ? "Launcher " + _model.Check?.LatestLauncher + " is available."
            : "A launcher update is available. Download it from Releases; this folder is read only.");
        if (_model.Check?.Latest is { } latest)
        {
            _notesTitle.Text = latest.Release.Name ?? "OpenSCCT " + latest.Version;
            var highlights = ReleaseNotesPreview.Create(latest.Release.Body);
            _notes.Text = highlights.Count > 0 ? string.Join("\n\n", highlights.Select(h => "•  " + h)) : "No release notes were published for this version.";
        }
    }

    private async Task DoNextAsync()
    {
        switch (_model.Next)
        {
            case LauncherAction.ChooseSteam: await ChooseSteamAsync(); break;
            case LauncherAction.Cancel: _model.Cancel(); break;
            case LauncherAction.Install:
            case LauncherAction.Update: await _model.RunAsync("Installing OpenSCCT", _model.InstallAsync); break;
            case LauncherAction.FinishInstall: await _model.RunAsync("Downloading game content", _model.InstallContentAsync); break;
            case LauncherAction.Play: await PlayAsync(false); break;
        }
    }

    private async Task ChooseSteamAsync()
    {
        string? folder = await PickFolder("Choose Splinter Cell Chaos Theory from your Steam library");
        if (folder is null) return;
        try { _model.SelectSteam(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { _model.Report(ex.Message, true); }
    }

    private Task PlayAsync(bool current) => _model.RunAsync("Starting OpenSCCT", cancel => _model.PlayAsync(current, ChooseUpdateAsync, cancel));

    private async Task<PlayUpdateChoice> ChooseUpdateAsync(UpdateCheck check)
    {
        int choice = await Ui.ChooseAsync(this, "OpenSCCT update available", "Version " + check.Latest?.Version
            + " is available. Update now, or play your installed version and update later.", "Update now", "Play current version", "Cancel");
        return choice == 0 ? PlayUpdateChoice.Update : choice == 1 ? PlayUpdateChoice.PlayCurrent : PlayUpdateChoice.Cancel;
    }

    private Task ShowNotesAsync() => Ui.ShowTextAsync(this, _model.Check?.Latest?.Release.Name ?? "Release notes",
        _model.Check?.Latest?.Release.Body ?? "No cached release notes yet. Check for updates to load them.",
        "Website changelog", () => OpenLink(ProjectLinks.Website + "/changelog#game-latest"));

    private Control SettingsPage()
    {
        var startup = new CheckBox { Content = "Check for updates when the launcher starts", IsChecked = _model.Settings.CheckOnStart };
        var previews = new CheckBox { Content = "Include preview releases", IsChecked = _model.Settings.IncludePrereleases };
        var data = Ui.Button("Open installation folder");
        data.Click += (_, _) => OpenFolder(_model.Layout.Root);
        var saves = Ui.Button("Open game settings and saves");
        saves.Click += (_, _) => OpenFolder(LauncherLayout.GetGameUserData(LauncherPlatform.LinuxX64));
        var rollback = Ui.Button("Use previous game build");
        rollback.IsEnabled = _model.Store.Previous() is not null && !_model.GameRunning;
        var reset = Ui.Button("Reset installation…");
        reset.IsEnabled = !_model.GameRunning;
        rollback.Click += async (_, _) =>
        {
            if (await Ui.ChooseAsync(this, "Use previous build", "Switch back to the previous installed game version?", "Switch version", "Cancel") != 0) return;
            await _model.RunAsync("Switching version", _ => { _model.Rollback(); return Task.CompletedTask; });
            ShowPage("Games", "Game");
        };
        reset.Click += async (_, _) =>
        {
            if (await Ui.ChooseAsync(this, "Reset installation", "Remove installed Godot builds, built content and downloaded maps? You can rebuild the original maps from Steam.", "Reset installation", "Cancel") != 0) return;
            try { _model.Reset(); ShowPage("Games", "Game"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            { _model.Report(ex.Message, true); }
        };
        var save = Ui.Button("Save", true);
        save.Click += async (_, _) =>
        {
            try
            {
                _model.SaveSettings(startup.IsChecked == true, previews.IsChecked == true);
                SetFeedback("Launcher settings saved.");
                if (!_smoke) await _model.RunAsync("Checking for updates", _model.CheckAsync);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { SetFeedback(ex.Message, true); }
        };
        var title = Ui.Text("Launcher settings", 28);
        title.FontWeight = FontWeight.Bold;
        return Ui.Stack(title,
            Card("Godot updates", "Choose which game releases this launcher checks.", startup, previews, save),
            Card("Files and saves", _model.Layout.Root, ButtonRow(data, saves)),
            Card("Installation recovery", "Switch to a previous game build, or remove the installed builds and content. Reset keeps player settings, bindings and saves.",
                ButtonRow(rollback, reset)),
            ButtonRow(Link("Website", ProjectLinks.Website)));
    }

    private async Task ShowHelpAsync()
    {
        var context = new ReportContext
        {
            Source = ReportSource.Launcher,
            Version = _model.LauncherVersion?.ToString(),
            LauncherVersion = _model.LauncherVersion?.ToString(),
            InstalledGameVersion = _model.Store.Current()?.ToString() ?? "not installed",
            Platform = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
        };
        var detail = new TextBox { Text = ProjectLinks.EnvironmentDetails(context), IsReadOnly = true, AcceptsReturn = true, MinHeight = 110 };
        var link = new TextBox { IsReadOnly = true, PlaceholderText = "Selected link" };
        var status = Ui.Text(string.Empty, 12, Ui.Muted);
        var items = Ui.Stack(Ui.Text("Help and contributions", 22));
        foreach (var pair in new[]
        {
            ("Suggest a feature", ProjectDestination.FeatureRequest),
            ("Documentation", ProjectDestination.Documentation), ("Existing issues", ProjectDestination.Issues),
            ("Contributing", ProjectDestination.Contributing), ("Pull requests", ProjectDestination.PullRequests),
        })
        {
            var button = Ui.Button(pair.Item1);
            button.Click += (_, _) => { link.Text = ProjectLinks.Url(pair.Item2, context); OpenLink(link.Text); };
            items.Children.Add(button);
        }
        items.Children.Add(link);
        items.Children.Add(detail);
        items.Children.Add(status);
        var licenses = Ui.Button("Third-party notices");
        items.Children.Add(licenses);
        var dialog = Ui.Dialog("OpenSCCT help", items, 600, 600);
        var copy = Ui.Button("Copy details");
        var close = Ui.Button("Close");
        Ui.SetButtons(dialog, copy, close);
        licenses.Click += async (_, _) =>
        {
            Assembly assembly = Assembly.GetExecutingAssembly();
            var notices = new System.Text.StringBuilder();
            foreach (string name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("OpenScct.Launcher.Licenses.", StringComparison.Ordinal)).Order())
            {
                using Stream stream = assembly.GetManifestResourceStream(name)!;
                using var reader = new StreamReader(stream);
                notices.AppendLine(name["OpenScct.Launcher.Licenses.".Length..]).AppendLine().AppendLine(await reader.ReadToEndAsync()).AppendLine();
            }
            await Ui.ShowTextAsync(dialog, "Third-party notices", notices.ToString());
        };
        copy.Click += async (_, _) =>
        {
            try
            {
                if (dialog.Clipboard is not { } clipboard) throw new InvalidOperationException("No clipboard available.");
                await clipboard.SetTextAsync(detail.Text);
                status.Text = "Details copied.";
            }
            catch (Exception) { status.Text = "Select and copy the details manually."; }
        };
        close.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(this);
    }

    private Task ShowMapsAsync() => ShowMapsAsync(null);

    private async Task ShowMapsAsync(string? requestedCode)
    {
        var review = Ui.Text("", 14, Ui.Accent);
        review.IsVisible = false;
        var search = new TextBox { PlaceholderText = "Search maps by name or category" };
        var rows = new StackPanel { Spacing = 6 };
        var description = Ui.Text("Loading maps…", 13, Ui.Muted);
        var content = Ui.Stack(review, search, description, rows);
        var dialog = Ui.Dialog("Community maps", content, 700, 570);
        var download = Ui.Button("Download / update", true);
        var remove = Ui.Button("Remove");
        var stop = Ui.Button("Stop");
        var refresh = Ui.Button("Refresh");
        var close = Ui.Button("Close");
        Ui.SetButtons(dialog, download, remove, stop, refresh, close);
        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ContentIndex? index = null;
        bool closed = false;
        void SelectMap(string code)
        {
            requestedCode = code;
            search.Text = code;
            review.IsVisible = true;
            review.Text = "Looking up " + code + " in the community catalogue…";
            selected.Clear();
            Fill();
            dialog.Activate();
        }
        _selectMapInDialog = SelectMap;
        void RefreshState()
        {
            if (closed) return;
            var maps = index?.PlayableMaps().Where(m => !SteamVersusMaps.Contains(m.Code)).ToList() ?? [];
            description.Text = _model.Status;
            description.Foreground = _model.IsError ? Ui.Error : Ui.Muted;
            bool mutable = !_model.Busy && !_model.GameRunning;
            download.IsEnabled = mutable && maps.Any(m => selected.Contains(m.Code) && !_model.Packs.Has(m));
            remove.IsEnabled = mutable && selected.Any(code => _model.Packs.InstalledMap(code) is not null);
            refresh.IsEnabled = !_model.Busy;
            stop.IsVisible = _model.Busy;
            foreach (Control row in rows.Children) row.IsEnabled = !_model.Busy;
        }
        void Fill()
        {
            if (closed) return;
            rows.Children.Clear();
            string query = search.Text?.Trim() ?? string.Empty;
            var installed = _model.Packs.Installed().Where(p => !p.IsShared && !SteamVersusMaps.Contains(p.Code)).ToDictionary(p => p.Code, StringComparer.OrdinalIgnoreCase);
            var maps = index?.PlayableMaps().Where(m => !SteamVersusMaps.Contains(m.Code)).ToList() ?? [];
            if (index is not null && requestedCode is { } request)
            {
                ContentMap? match = maps.FirstOrDefault(m => m.Code.Equals(request, StringComparison.OrdinalIgnoreCase));
                if (match is not null) selected.Add(match.Code);
                review.Text = match is null ? request + " is unavailable in the community catalogue."
                    : "Review " + match.DisplayTitle + " before downloading.";
                review.IsVisible = true;
                requestedCode = null;
            }
            foreach (ContentMap map in maps)
            {
                installed.Remove(map.Code);
                if (query.Length > 0 && !(map.DisplayTitle + " " + map.Category + " " + map.Code).Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
                string state = _model.Packs.Has(map) ? "Installed" : _model.Packs.InstalledMap(map.Code) is null ? LauncherController.Size(map.DownloadSize()) : "Update available";
                if (map.SteamRecipe is not null && !_model.Packs.Has(map)) state += " (build from Steam)";
                AddRow(map.Code, map.DisplayTitle + "  ·  " + map.Category + "  ·  " + state);
            }
            foreach (InstalledContent pack in installed.Values)
                if (query.Length == 0 || pack.Code.Contains(query, StringComparison.OrdinalIgnoreCase)) AddRow(pack.Code, pack.Code + "  ·  Downloaded (not listed)");
            RefreshState();
        }
        void AddRow(string code, string text)
        {
            var row = new CheckBox { Content = Ui.Text(text, 13), IsChecked = selected.Contains(code), IsEnabled = !_model.Busy };
            row.IsCheckedChanged += (_, _) => { if (row.IsChecked == true) selected.Add(code); else selected.Remove(code); RefreshState(); };
            rows.Children.Add(row);
        }
        async Task Load()
        {
            await _model.RunAsync("Loading maps", async cancel => index = await _model.LoadMapsAsync(cancel));
            Fill();
        }
        search.TextChanged += (_, _) => Fill();
        _model.Changed += RefreshState;
        dialog.Opened += async (_, _) =>
        {
            if (requestedCode is { } initial) SelectMap(initial);
            if (_smoke)
            {
                index = new ContentIndex { Maps = [SmokeMap("AQU03", "Aquarius", "stock"),
                    SmokeMap("Community", "Community map", "community")] }.Downloads();
                _model.Report("Select maps to download, update or remove.");
                Fill();
            }
            else await Load();
        };
        download.Click += async (_, _) =>
        {
            ContentMap[] maps = index?.PlayableMaps().Where(m => !SteamVersusMaps.Contains(m.Code) && selected.Contains(m.Code) && !_model.Packs.Has(m)).ToArray() ?? [];
            await _model.RunAsync("Downloading maps", cancel => _model.DownloadMapsAsync(maps, cancel));
            Fill();
        };
        remove.Click += async (_, _) =>
        {
            string[] codes = selected.Where(c => _model.Packs.InstalledMap(c) is not null).ToArray();
            if (await Ui.ChooseAsync(dialog, "Remove maps", $"Remove {codes.Length} downloaded map(s)?", "Remove", "Cancel") != 0) return;
            try { _model.RemoveMaps(codes); } catch (Exception ex) { _model.Report(ex.Message, true); }
            Fill();
        };
        refresh.Click += async (_, _) => await Load();
        stop.Click += (_, _) => _model.Cancel();
        close.Click += (_, _) => dialog.Close();
        dialog.Closed += (_, _) => { closed = true; _selectMapInDialog = null; _model.Changed -= RefreshState; };
        await dialog.ShowDialog(this);
    }

    private void OpenFolder(string path)
    {
        try { Directory.CreateDirectory(path); Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { SetFeedback("Could not open the folder: " + ex.Message, true); }
    }

    private void OpenLink(string? link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("https" or "http")) return;
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { SetFeedback("Could not open the browser. Copy this link: " + link + "\n" + ex.Message, true); }
    }

    private async Task RunUiSmokeAsync()
    {
        try
        {
            await Task.Delay(200);
            RequirePage("Games", "Game");
            SaveSmokeImage("launcher-desktop");
            Width = 1000;
            Height = 650;
            await Task.Delay(160);
            if (!_sidebar.Children.OfType<TextBlock>().Select(label => label.Text).SequenceEqual(["GAME VERSIONS", "EXPERIMENTAL"]))
                throw new InvalidOperationException("The edition library did not show the Game versions and Experimental groups.");
            _editionButtons["Unreal"].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            _games.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            RequirePage("Games", "Unreal");
            await Task.Delay(100);
            SaveSmokeImage("launcher-unreal");
            _editionButtons["Game"].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            RequirePage("Games", "Game");
            await Task.Delay(100);
            SaveSmokeImage("launcher-install");
            _mods.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            RequirePage("Mods", "Game");
            _games.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Width = 560;
            Height = 430;
            _model.Report("Install OpenSCCT to download its game files from GitHub.");
            await Task.Delay(200);
            if (_main.Bounds.Width <= 0 || _main.Bounds.Height <= 0 || _main.Content?.ToString() is not ("Install" or "Download game files"))
                throw new InvalidOperationException("The install action was not laid out.");
            SaveSmokeImage("launcher-compact");
            _settings.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            RequirePage("Settings", "Game");
            await Task.Delay(150);
            SaveSmokeImage("launcher-settings");
            ShowPage("Games", "Game");
            QueueMapReview("Community");
            await Task.Delay(150);
            RequirePage("Mods", "Game");
            Window mapsWindow = OwnedWindows.Single();
            var mapRows = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(mapsWindow).OfType<CheckBox>().ToArray();
            if (!mapRows.Any(row => row.IsChecked == true) || _model.Packs.InstalledMap("Community") is not null)
                throw new InvalidOperationException("The website map was not selected for review.");
            QueueMapReview("MissingCode");
            await Task.Delay(80);
            if (OwnedWindows.Count != 1 || Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(mapsWindow).OfType<CheckBox>().Any(row => row.IsChecked == true))
                throw new InvalidOperationException("An unavailable website map was selected.");
            QueueMapReview("Community");
            await Task.Delay(80);
            SaveSmokeImage("launcher-maps", mapsWindow);
            mapsWindow.Close();
            ShowPage("Games", "Game");
            Task busy = _model.RunAsync("Downloading OpenSCCT", cancel => Task.Delay(System.Threading.Timeout.Infinite, cancel));
            await Task.Delay(100);
            if (_main.Content?.ToString() != "Stop" || _settings.IsEnabled || _maps.IsEnabled)
                throw new InvalidOperationException("Busy controls did not expose Stop or protect settings and maps.");
            SaveSmokeImage("launcher-progress");
            _model.Cancel();
            await busy;
            Console.WriteLine("Linux launcher UI smoke passed: edition navigation, PS2 and PC mod views, Windows Unreal availability, Godot GitHub setup, compact layout, settings, maps and progress controls.");
            (Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Shutdown(0);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Linux launcher UI smoke failed: " + ex);
            (Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Shutdown(1);
        }
    }

    private static ContentMap SmokeMap(string code, string title, string category)
    {
        var download = new ContentDownload("https://fixture.invalid/map", 64 * 1024 * 1024, new string('0', 64));
        return new ContentMap { Id = category + "/" + code, Code = code, Title = title, Category = category,
            Modes = ["Deathmatch"], Full = download, Sim = download, Distribution = new ContentDistribution(
                "community-authored", "Fixture", "CC0-1.0", "https://example.test/fixture", download.Sha256, download.Sha256) };
    }

    private void SaveSmokeImage(string name, Window? window = null)
    {
        string? directory = Environment.GetEnvironmentVariable("OPENSCCT_LAUNCHER_SMOKE_OUTPUT");
        if (string.IsNullOrEmpty(directory)) return;
        Directory.CreateDirectory(directory);
        window ??= this;
        using var image = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96));
        image.Render(window);
        image.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}

internal static class Ui
{
    public static readonly IBrush Background = Brush.Parse("#101410");
    public static readonly IBrush Primary = Brush.Parse("#EDF0E8");
    public static readonly IBrush Edge = Brush.Parse("#333C31");
    public static readonly IBrush Surface = Brush.Parse("#1D231E");
    public static readonly IBrush Accent = Brush.Parse("#B9DE79");
    public static readonly IBrush Muted = Brush.Parse("#B1BBAE");
    public static readonly IBrush Error = Brush.Parse("#FFB29F");
    public static TextBlock Text(string text, double size = 14, IBrush? color = null) => new()
    { Text = text, FontSize = size, Foreground = color ?? Primary, TextWrapping = TextWrapping.Wrap };
    public static Button Button(string text, bool primary = false)
    {
        var button = new Button { Content = text, Padding = new Thickness(12, 8), MinHeight = 34, CornerRadius = new CornerRadius(6),
            Background = Brush.Parse("#2A322A"), BorderBrush = Edge, BorderThickness = new Thickness(1), Foreground = Primary };
        if (primary) { button.Background = Accent; button.Foreground = Background; button.FontWeight = FontWeight.SemiBold; }
        return button;
    }
    public static StackPanel Row(double spacing, params Control[] controls)
    {
        var row = Stack(controls);
        row.Orientation = Orientation.Horizontal;
        row.Spacing = spacing;
        row.VerticalAlignment = VerticalAlignment.Center;
        return row;
    }

    public static StackPanel Stack(params Control[] controls)
    {
        var stack = new StackPanel { Spacing = 9 };
        foreach (Control control in controls) stack.Children.Add(control);
        return stack;
    }
    public static Border Panel(Control child) => new() { Child = child, Padding = new Thickness(18, 15), Background = Surface, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10) };
    public static Grid Columns(Control left, Control right)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 16 };
        grid.Children.Add(left);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        return grid;
    }
    public static Window Dialog(string title, Control content, double width = 540, double height = 330)
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Margin = new Thickness(20), RowSpacing = 16 };
        grid.Children.Add(new ScrollViewer { Content = content, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        return new Window { Title = title, Width = width, Height = height, MinWidth = 420, MinHeight = 260, Background = Background,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = grid };
    }
    public static void SetButtons(Window dialog, params Button[] buttons)
    {
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Orientation = Orientation.Horizontal };
        foreach (Button button in buttons) { button.Margin = new Thickness(6, 2); row.Children.Add(button); }
        Grid.SetRow(row, 1);
        ((Grid)dialog.Content!).Children.Add(row);
    }
    public static async Task<int> ChooseAsync(Window owner, string title, string text, params string[] choices)
    {
        var dialog = Dialog(title, Text(text, 16), 570, 280);
        Button[] buttons = choices.Select((choice, i) =>
        {
            var button = Button(choice, i == 0);
            button.Click += (_, _) => dialog.Close(i + 1);
            return button;
        }).ToArray();
        SetButtons(dialog, buttons);
        return await dialog.ShowDialog<int>(owner) - 1;
    }
    public static async Task ShowTextAsync(Window owner, string title, string text, string? linkText = null, Action? link = null)
    {
        var box = new TextBox { Text = text, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0) };
        var dialog = Dialog(title, box, 660, 520);
        var close = Button("Close");
        close.Click += (_, _) => dialog.Close();
        if (linkText is not null && link is not null)
        {
            var button = Button(linkText);
            button.Click += (_, _) => link();
            SetButtons(dialog, button, close);
        }
        else SetButtons(dialog, close);
        await dialog.ShowDialog(owner);
    }
}
