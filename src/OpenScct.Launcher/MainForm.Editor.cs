using OpenScct.Launcher.Unreal;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenScct.Launcher.Editor;
using OpenScct.Launcher.GitHub;
using OpenScct.Launcher.Install;
using OpenScct.Launcher.Update;

namespace OpenScct.Launcher.App;

internal sealed partial class MainForm
{
    private const string EditorPage = "https://github.com/OpenSCCT/OpenSCCT-Editor";
    private EditorService _editor = null!;
    private EditorCheck? _editorCheck;
    /// <summary>The product tabs; each has its own panel copy, palette, status and release check.</summary>
    private enum Product { Game, Editor, Unreal, Ps2, Retail }
    private Product _selected;
    private Product _operationProduct;          // which product owns the running _work
    private bool _operationCanCancel = true;
    private bool _closeAfterWork;
    private bool _editorSetupFailed;
    private bool SelectedCheckOnStart => _selected switch
    {
        Product.Ps2 or Product.Retail => _settings.OriginalCheckOnStart,
        Product.Editor => _settings.EditorCheckOnStart,
        Product.Unreal => _settings.UnrealCheckOnStart,
        _ => _settings.CheckOnStart,
    };
    private readonly LibraryEntry _gameTab = new LibraryEntry("GD", "OpenSCCT", "Versus");
    private readonly LibraryEntry _editorTab = new LibraryEntry("ED", "OpenSCCT Editor", "Map authoring");
    private PictureBox _brandLogo = null!;
    private Label _brandSubtitle = null!;
    private enum StatusKind { Normal, Success, Warning, Error }
    private sealed record ProductStatus(string Text, StatusKind Kind, string? Path = null, bool CanForceClose = false);
    private ProductStatus _gameStatus = new(string.Empty, StatusKind.Normal);
    private ProductStatus _editorStatus = new(string.Empty, StatusKind.Normal);
    private ProductStatus _operationStatus = new(string.Empty, StatusKind.Normal);
    private ThemePalette Palette => _selected switch
    {
        Product.Editor => ThemePalette.Editor,
        Product.Unreal => ThemePalette.Unreal,
        _ => ThemePalette.Game,
    };
    private ReleaseInfo? SelectedRelease => _selected switch
    {
        Product.Ps2 or Product.Retail => null,
        Product.Editor => _editorCheck?.Latest?.Release.Release,
        Product.Unreal => _unrealCheck?.Latest?.Release,
        _ => _lastCheck?.Latest?.Release,
    };

    /// <summary>Whether the product's release feed was read in this session, so its notes can be shown.</summary>
    private bool HasChecked(Product product) => product switch
    {
        Product.Ps2 or Product.Retail => _lastCheck is not null,
        Product.Editor => _editorCheck is not null,
        Product.Unreal => _unrealCheck is not null,
        _ => _lastCheck is not null,
    };

    /// <summary>The saved tab; an unknown value opens the Game tab.</summary>
    private static Product ParseProduct(string? name) => name switch
    {
        "Editor" => Product.Editor,
        "Unreal" => Product.Unreal,
        _ => Product.Game,
    };

    // Kept for Web Join and the smoke harness, which choose between the Game and Editor tabs.
    private void SelectProduct(bool editor)
    {
        _page = LibraryPage.Games;
        SelectProduct(editor ? Product.Editor : Product.Game);
    }

    private void SelectProduct(Product product)
    {
        _selected = product;
        _detailsKey = null;
        _settings.SelectedProduct = product.ToString();
        try { _settings.Save(_layout.Settings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus("Could not remember the selected tab: " + ex.Message, Theme.Warning);
        }
        ApplyProductTheme();
        RefreshReleasePreview();
        RefreshLocal();
        if (_webJoinReady && SelectedCheckOnStart && !HasChecked(product) && _work is null && !_maps.Busy)
            _ = RunAsync(CheckSelectedAsync);
    }

    private void ApplyProductTheme()
    {
        Theme.Apply(this, Palette);
        Theme.SetButtonEmphasis(_gameTab, _selected == Product.Game, Palette);
        Theme.SetButtonEmphasis(_editorTab, _selected == Product.Editor, Palette);
        Theme.SetButtonEmphasis(_unrealTab, _selected == Product.Unreal, Palette);
        if (_brandLogo is null) return;
        // The Unreal build has no icon of its own yet: its logo is the game's in the Unreal accent, and the
        // window keeps the game's icon.
        bool editor = _selected == Product.Editor;
        Image? old = _brandLogo.Image;
        if (_selected == Product.Unreal)
        {
            _brandLogo.Image = Theme.LoadTintedLogo(64, ThemePalette.Unreal.Accent);
        }
        else
        {
            using Icon icon = editor ? Theme.LoadEditorIcon(64) : Theme.LoadIcon(64);
            _brandLogo.Image = icon.ToBitmap();
        }
        old?.Dispose();
        Icon?.Dispose();
        Icon = editor ? Theme.LoadEditorIcon(32) : Theme.LoadIcon(32);
        SetProductCopy(_selected);
        _tips.SetToolTip(_website, _selected switch
        {
            Product.Editor => "Visit the OpenSCCT Editor project.",
            Product.Unreal => $"See the {UnrealService.DisplayName} releases.",
            _ => "Visit the OpenSCCT website.",
        });
        _settingsButton.AccessibleName = _selected switch
        {
            Product.Editor => "Editor settings",
            Product.Unreal => "Unreal settings",
            _ => "Game settings",
        };
        _tips.SetToolTip(_settingsButton, _settingsButton.AccessibleName);
    }

    private void SetProductCopy(Product product)
    {
        (_brandSubtitle.Text, _website.Text) = product switch
        {
            Product.Ps2 => ("PlayStation 2  /  2005", "Website"),
            Product.Retail => ("Windows PC  /  2005", "Website"),
            Product.Editor => ("Map authoring", "Editor website"),
            Product.Unreal => ("Experimental · Unreal Engine · Versus", "Unreal releases"),
            _ => ("Game versions · Godot · Versus", "Website"),
        };
    }

    private void RefreshEditorPanel(bool busy)
    {
        EditorInstallation? installed = _editor.Installed();
        string? prerequisite = _editor.PrerequisiteProblem();
        bool update = installed is not null && _editorCheck?.Latest is { } latest && latest.Version > installed.Version;
        bool recover = _editor.NeedsRecovery;
        bool oldEditor = installed is not null && !EditorService.SupportsSteamContent(installed.Version);
        _installedInfo.Text = installed is null ? "Optional map editor · Shares your installed game files" : "Editor " + installed.Version;
        bool damaged = _editor.Damaged;
        _heading.Text = busy ? VisibleOperationTitle : recover ? "Recover editor update" : damaged ? "Repair OpenSCCT Editor" : installed is null ? "Set up OpenSCCT Editor"
            : prerequisite is not null ? "Finish editor setup" : update ? "Editor update available" : "Ready to create";
        _launchDetail.Text = recover ? "An interrupted editor update needs recovery. Your project files are kept."
            : damaged ? "Editor files are missing. A repair installs the editor again and keeps the old folder with your files."
            : installed is null
            ? "Install the editor and download its maps and assets from GitHub."
            : prerequisite ?? (update ? $"Editor {_editorCheck!.Latest!.Version} is ready to download." : "Create, edit, and test your maps.");
        _launchDetail.Visible = !busy && VisibleStatus.Kind is not (StatusKind.Warning or StatusKind.Error);
        _main.Text = busy ? (_operationCanCancel ? "Cancel" : "Please wait")
            : recover ? "Recover Editor" : damaged ? "Repair Editor" : oldEditor ? (update ? "Update Editor" : "Check for updates") : installed is null || prerequisite is not null ? "Set up Editor"
            : _editorSetupFailed ? "Retry update" : update ? "Update Editor" : "Open Editor";
        _main.Enabled = !busy || _operationCanCancel;
        Theme.SetButtonEmphasis(_main, !busy, Palette);
        _playCurrent.Text = "Use current version";
        _playCurrent.Visible = !busy && !recover && installed is not null && (update || _editorSetupFailed) && prerequisite is null;
        _playCurrent.Enabled = !busy;
        _check.Visible = true;
    }

    private string VisibleOperationTitle => _work is not null && _operationProduct != _selected
        ? _operationProduct + " · " + _operationTitle : _operationTitle;
    private ProductStatus VisibleStatus => _work is not null ? _operationStatus : _selected switch
    {
        Product.Ps2 => _ps2ActionStatus,
        Product.Retail => _retailActionStatus,
        Product.Editor => _editorStatus,
        Product.Unreal => _unrealStatus,
        _ => _gameStatus,
    };

    private void RenderProductStatus()
    {
        ProductStatus state = VisibleStatus;
        _status.Text = state.Text;
        _status.Visible = state.Text.Length > 0;
        _forceClose.Text = _selected == Product.Game ? "Force close all…" : "Force close and retry…";
        _forceClose.Visible = _work is null && state.CanForceClose;
        _status.ForeColor = state.Kind switch
        {
            StatusKind.Success => Palette.Accent,
            StatusKind.Warning => Palette.Warning,
            StatusKind.Error => Palette.Error,
            _ => Palette.Muted,
        };
        _status.Links.Clear();
        int at = state.Path is null ? -1 : state.Text.IndexOf(state.Path, StringComparison.Ordinal);
        if (at >= 0) _status.Links.Add(at, state.Path!.Length, state.Path);
    }

    private async Task CheckSelectedAsync(CancellationToken cancel)
    {
        if (_operationProduct == Product.Game)
        {
            await CheckAsync(cancel);
            await _maps.CheckAsync();
            // Load the other changelog too so the shared window already fits when the user switches.
            // This is only release metadata, never an editor package download.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            _polls.Read(EditorList);
            try { _editorCheck = await _editor.CheckAsync(_settings.EditorIncludePrereleases, timeout.Token); }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { }
            catch (Exception ex) when (ex is IOException or System.Net.Http.HttpRequestException or UnauthorizedAccessException)
            { /* Optional prefetch must not replace either product's operation status. */ }
            RefreshReleasePreview();
            return;
        }
        await CheckLauncherAsync(cancel);
        if (_operationProduct == Product.Unreal) await CheckUnrealAsync(cancel);
        else if (_operationProduct == Product.Editor)
        {
            await _maps.CheckAsync();
            await CheckEditorAsync(cancel);
        }
    }

    /// <summary>The launcher's own updates always come from the game repository, even for editor-only or Unreal-only users.</summary>
    private async Task CheckLauncherAsync(CancellationToken cancel)
    {
        SetOperation("Checking launcher updates");
        _polls.Read(GameList);
        var game = await _service.CheckAsync(_settings.IncludePrereleases, _launcherVersion, cancel);
        ShowReleaseCheck(game);
        if (LauncherUpdate.Next(game, _swap) == LauncherStep.Download)
        {
            try { await UpdateLauncherAsync(cancel); }
            catch (Exception ex) when (!RunProblem.IsStop(ex, cancel) && RunProblem.From(ex) is not null)
            { SetStatus("Launcher update could not be downloaded: " + RunProblem.From(ex)!.Message, Theme.Warning); }
        }
    }

    private async Task CheckEditorAsync(CancellationToken cancel)
    {
        SetOperation("Checking editor updates");
        _polls.Read(EditorList);
        _editorCheck = await _editor.CheckAsync(_settings.EditorIncludePrereleases, cancel);
        // An earlier failure is settled: the button offers what this check found.
        if (_editorCheck.Feed.Problem is null) _editorSetupFailed = false;
        RefreshReleasePreview();
        ShowCheckStatus(Product.Editor, EditorCheckStatus(_editorCheck));
    }

    private static ProductStatus EditorCheckStatus(EditorCheck check) => new(
        check.Feed.Problem ?? (check.Latest is null ? "No compatible editor release is available yet."
            : check.UpdateAvailable ? "An editor update is available." : "Editor is up to date."),
        check.Feed.Problem is null ? StatusKind.Normal : StatusKind.Warning);

    private async Task DoEditorActionAsync()
    {
        if (_work is not null) { if (_operationCanCancel) _work.Cancel(); return; }
        if (_editor.NeedsRecovery)
        {
            await RunAsync(async cancel =>
            {
                SetOperation("Recovering editor update");
                _operationCanCancel = false;
                RefreshLocal();
                await _editor.RecoverAsync(null, cancel);
                SetStatus("Editor recovered. Your project files were kept.", Theme.Accent);
            });
            return;
        }
        if (_editor.Installed() is { } legacy && !EditorService.SupportsSteamContent(legacy.Version)
            && !EditorService.SupportsSteamContent(_editorCheck?.Latest?.Version))
        { await RunAsync(CheckSelectedAsync); return; }
        if (!_editorSetupFailed && _editor.Installed() is not null && _editor.PrerequisiteProblem() is null
            && !(_editorCheck?.Latest is { } latest && latest.Version > _editor.Installed()!.Version))
        { OpenEditor(); return; }
        await RunAsync(SetupOrUpdateEditorAsync);
    }

    private async Task SetupOrUpdateEditorAsync(CancellationToken cancel)
    {
        try
        {
            await SetupOrUpdateEditorCoreAsync(cancel);
            _editorSetupFailed = false;
        }
        catch (Exception ex) when ((ex is InvalidOperationException or IOException) && _editor.IsRunning)
        {
            _editorSetupFailed = true;
            if (_editor.UpdateInProgress)
                SetStatus("Wait for the editor updater to finish before trying again.", Theme.Warning);
            else
                SetStatus("Save your work and close the editor and its command-line tools, then retry. Downloads will resume where they stopped.",
                    Theme.Error, canForceClose: true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _editorSetupFailed = true;
            throw;
        }
    }

    private async Task ForceCloseAndUpdateEditorAsync()
    {
        if (_work is not null || !VisibleStatus.CanForceClose) return;
        if (MessageBox.Show(this,
            "Force close the installed editor and its command-line tools, then retry editor setup or update?\n\nUnsaved work will be lost.",
            "Force close OpenSCCT Editor", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK)
            return;

        await RunAsync(async cancel =>
        {
            _operationCanCancel = false;
            SetOperation("Closing editor processes");
            RefreshLocal();
            try { await InstallReset.ForceCloseEditorProcessesAsync(_layout); }
            catch (Win32Exception ex)
            {
                SetStatus("Could not check running editor processes: " + ex.Message, Theme.Warning, canForceClose: true);
                return;
            }
            finally { _operationCanCancel = true; }
            RefreshLocal();
            await SetupOrUpdateEditorAsync(cancel);
        });
    }

    private async Task SetupOrUpdateEditorCoreAsync(CancellationToken cancel)
    {
        if (_editor.IsRunning) throw new InvalidOperationException("Save your work and close the editor and its command-line tools before setup or updating.");
        await CheckEditorAsync(cancel);
        if (!EditorService.SupportsSteamContent(_editor.Installed()?.Version) && !EditorService.SupportsSteamContent(_editorCheck?.Latest?.Version))
            throw new InvalidOperationException("No launcher-compatible editor package is available. Try checking for updates later.");
        // Before gigabytes of game files come for an editor that cannot be put in its folder.
        if (_editor.InstallProblem() is { } refused) throw new InvalidOperationException(refused);
        string? kept = null;
        if (_editor.PrerequisiteProblem() is not null)
        {
            await EnsureSteamContentAsync(cancel, _editor.Installed()?.MinimumGameVersion);
        }
        if (_editorCheck?.Latest is { } offer && (_editor.Installed() is not { } installed || offer.Version > installed.Version))
        {
            SetOperation("Installing editor");
            var progress = new Progress<EditorProgress>(p =>
            {
                if (IsDisposed || _work is null) return;
                _operationCanCancel = p.CanCancel;
                SetOperation(p.Phase);
                _progress.Visible = p.Total > 0;
                _progress.Fraction = p.Total > 0 ? (double)p.Received / p.Total : 0;
                _progressText.Visible = true;
                _progressText.Text = p.Total > 0 ? $"{Mb(p.Received)} of {Mb(p.Total)}" : p.Phase;
                RefreshLocal();
            });
            kept = await _editor.InstallOrUpdateAsync(offer, progress, cancel);
        }
        // A new editor can raise its minimum game requirement independently of the installed editor.
        _operationCanCancel = true;
        RefreshLocal();
        if (_closeAfterWork) return;
        if (_editor.PrerequisiteProblem() is not null) await EnsureSteamContentAsync(cancel, _editor.Installed()?.MinimumGameVersion);
        if (_editor.PrerequisiteProblem() is { } problem) throw new InvalidOperationException(problem);
        SetStatus("Editor is ready. Choose Open Editor to start creating." + (kept is null ? string.Empty : " The damaged folder is kept in " + kept), Theme.Accent, kept);
    }

    private bool EditorUsesSharedContent() => _editor.SharedContentInUse(EditorLiveBridge.IsLiveMcpProcess);

    private async Task UninstallEditorAsync(CancellationToken cancel)
    {
        SetOperation("Uninstalling editor");
        var progress = new Progress<EditorProgress>(p =>
        {
            if (IsDisposed || _work is null) return;
            _operationCanCancel = p.CanCancel;
            SetOperation(p.Phase);
            RefreshLocal();
        });
        try
        {
            EditorUninstallResult result = await _editor.UninstallAsync(progress, cancel);
            _editorCheck = null;
            string status = result.Failures.Count > 0
                ? "Editor removed from the launcher, but some files could not be deleted."
                : "Editor uninstalled. Your projects, settings, game and shared assets were kept.";
            if (result.Failures.Count > 0) status += " " + result.Failures[0];
            if (result.RetainedPath is { } kept) status += " Files kept in " + kept;
            SetStatus(status, result.Failures.Count > 0 ? Theme.Warning : Theme.Accent, result.RetainedPath);
        }
        catch (OperationCanceledException)
        {
            SetStatus("Editor uninstall cancelled.", Theme.Muted);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        {
            SetStatus("Could not uninstall editor: " + ex.Message, Theme.Error);
        }
    }

    private void OpenEditor()
    {
        if (_work is not null || _maps.Busy) return;
        try
        {
            if (_editor.PrerequisiteProblem() is { } problem) throw new InvalidOperationException(problem);
            using Process? process = Process.Start(_editor.StartInfo());
            if (process is null) throw new IOException("The editor process did not start.");
            SetStatus("Started OpenSCCT Editor.", Theme.Accent);
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException)
        { SetStatus("Could not start the editor: " + ex.Message, Theme.Error); }
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        if (_editor is null || _unreal is null || _mainLayout is null || IsDisposed) return;
        if (_work is null) FinishUnrealSwitch();
        RefreshLocal();
        _ = PollUpdatesAsync();
    }
}
