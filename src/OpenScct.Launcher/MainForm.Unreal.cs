using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenScct.Launcher.Unreal;
using OpenScct.Launcher.Content;
using OpenScct.Launcher.GitHub;
using OpenScct.Launcher.Update;
using OpenScct.Launcher.Versioning;

namespace OpenScct.Launcher.App;

/// <summary>
/// The Unreal tab: installs, updates and starts the packaged Unreal Engine build of OpenSCCT. The game reads the
/// local Steam conversion and can load additional maps.
/// </summary>
internal sealed partial class MainForm
{
    private UnrealService _unreal = null!;
    private UnrealCheck? _unrealCheck;
    private bool _unrealSetupFailed;
    private ProductStatus _unrealStatus = new(string.Empty, StatusKind.Normal);
    private readonly LibraryEntry _unrealTab = new LibraryEntry("UE", UnrealService.DisplayName, "Versus remake");

    internal void ShowEdition(string name)
    {
        if (name != "Unreal" || IsDisposed || Disposing) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(() => ShowEdition(name)); } catch (InvalidOperationException) { }
            return;
        }
        _page = LibraryPage.Games;
        SelectProduct(Product.Unreal);
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        if (Visible) Activate();
    }

    private Task SetUpUnrealContentAsync(CancellationToken cancel) => SetUpUnrealContentAsync(cancel, false);

    private async Task SetUpUnrealContentAsync(CancellationToken cancel, bool rebuild)
    {
        SetOperation("Building Unreal game files");
        SetStatus("Reading your Steam installation.", Theme.Muted);
        var info = _unreal.SetupInfo(_steamSource.Value, rebuild);
        info.ArgumentList.Add("--non-interactive");
        info.CreateNoWindow = true;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        using var setup = Process.Start(info) ?? throw new IOException("The Unreal setup tool could not start.");
        var errors = setup.StandardError.ReadToEndAsync();
        // The converter reports only completed jobs, and its last job runs for minutes after the others. Tick a clock for
        // the time since the last report each second, so the build never looks frozen.
        var started = Stopwatch.StartNew();
        TimeSpan since = TimeSpan.Zero;
        int done = 0, total = 0;
        string lastJob = string.Empty;
        bool finishing = false;
        void Show()
        {
            if (IsDisposed || _work is null || cancel.IsCancellationRequested) return;
            string clock = Clock(started.Elapsed - since);
            _progressText.Visible = true;
            _progressText.Text = total > 0 ? $"{done} of {total} jobs  ·  last finished: {lastJob}  ·  next running for {clock}"
                : $"Reading your Steam installation  ·  {clock}";
            bool lastUnit = total > 0 && done == total - 1;
            if (lastUnit != finishing)
            {
                finishing = lastUnit;
                SetStatus(lastUnit ? "Finishing the last job. This part can take several minutes." : "Converting the Steam game files.", Theme.Muted);
            }
        }
        using var tick = new System.Windows.Forms.Timer { Interval = 1000 };
        tick.Tick += (_, _) => Show();
        tick.Start();
        Show();
        try
        {
            while (await setup.StandardOutput.ReadLineAsync(cancel) is { } line)
            {
                // The bundled converter reports one line per completed job: "12/49  characters ...".
                var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length < 2) continue;
                var counts = fields[0].Split('/');
                if (counts.Length != 2 || !int.TryParse(counts[0], out int reportedDone) ||
                    !int.TryParse(counts[1], out int reportedTotal) || reportedTotal <= 0 || reportedDone < 0 || reportedDone > reportedTotal) continue;
                (done, total, lastJob, since) = (reportedDone, reportedTotal, fields[1], started.Elapsed);
                _progress.Visible = true;
                _progress.Fraction = (double)done / total;
                Show();
            }
            await setup.WaitForExitAsync(cancel);
        }
        catch (OperationCanceledException)
        {
            if (!setup.HasExited) setup.Kill(entireProcessTree: true);
            await setup.WaitForExitAsync();
            await errors;
            throw;
        }
        string error = (await errors).Trim();
        if (setup.ExitCode == 2) { SetStatus("Unreal setup cancelled.", Theme.Muted); return; }
        if (setup.ExitCode != 0) throw new IOException(error.Length > 0 ? error : "Unreal setup could not finish.");
        SetStatus("Unreal game files are ready.", Theme.Accent);
    }

    private void RefreshUnrealPanel(bool busy)
    {
        UnrealInstallation? installed = _unreal.Installed();
        string? setupProblem = installed is null ? null : _unreal.PlaySetupProblem(installed);
        string? prerequisite = _unreal.PrerequisiteProblem();
        SemVersion? pending = _unreal.Pending;
        VersionedRelease? latest = _unrealCheck?.Latest;
        bool update = installed is not null && latest is not null && latest.Version > (pending ?? installed.Version);
        // Only a feed read without a problem shows that nothing is published; a failed read keeps Install.
        bool unreleased = installed is null && _unrealCheck is { Latest: null, Feed.Problem: null };
        // The same version installs over its own damaged files; the built game files and map packs stay.
        bool damaged = installed is not null && UnrealService.Damage(installed) is not null;
        // An installed update waits for the running game to close; starting another copy cannot work until then.
        bool waiting = pending is not null && _unreal.IsRunning;

        _installedInfo.Text = installed is null ? "Unreal Engine build · not installed"
            : $"{UnrealService.DisplayName} " + installed.Version + (installed.OpenscctVersion is { Length: > 0 } core ? " · OpenSCCT " + core : string.Empty);

        if (busy)
        {
            _heading.Text = VisibleOperationTitle;
        }
        else if (unreleased)
        {
            _heading.Text = "Not released yet";
            _launchDetail.Text = "Check back later.";
        }
        else if (waiting && !update)
        {
            _heading.Text = "Update ready";
            _launchDetail.Text = $"Close {UnrealService.DisplayName} to finish the update.";
        }
        else if (installed is null)
        {
            _heading.Text = $"Set up {UnrealService.DisplayName}";
            _launchDetail.Text = "Early build of OpenSCCT on Unreal Engine. Windows only.";
        }
        else if (update)
        {
            _heading.Text = "Unreal update available";
            _launchDetail.Text = $"{UnrealService.DisplayName} {latest!.Version} is ready to download.";
        }
        else if (damaged)
        {
            _heading.Text = $"Repair {UnrealService.DisplayName}";
            _launchDetail.Text = UnrealService.Damage(installed)!;
        }
        else if (setupProblem is not null)
        {
            _heading.Text = "Unreal update required";
            _launchDetail.Text = setupProblem;
        }
        else if (prerequisite is not null)
        {
            _heading.Text = "Steam files needed";
            _launchDetail.Text = prerequisite;
        }
        else
        {
            _heading.Text = "Ready to play";
            _launchDetail.Text = _unrealCheck is null ? "Use Check for updates to look for a newer build." : "You're up to date.";
        }
        _launchDetail.Visible = !busy && VisibleStatus.Kind is not (StatusKind.Warning or StatusKind.Error);

        _main.Text = busy ? (_operationCanCancel ? "Cancel" : "Please wait")
            : unreleased ? "Check again"
            : waiting && !update ? "Waiting for game to close"
            : installed is null ? "Install"
            : damaged && !update ? "Repair"
            : _unrealSetupFailed ? "Retry update"
            : update ? "Update"
            : setupProblem is not null ? "Check for updates"
            : prerequisite is not null ? "Build game files"
            : "Play";
        bool waitingAction = !busy && !update && waiting;
        _main.Enabled = busy ? _operationCanCancel : !waitingAction;
        Theme.SetButtonEmphasis(_main, !busy && !waitingAction, Palette);
        _tips.SetToolTip(_main, null);
        _playCurrent.Text = "Use current version";
        _playCurrent.Visible = !busy && installed is not null && (update || _unrealSetupFailed) && setupProblem is null && prerequisite is null;
        _playCurrent.Enabled = !busy;
        _check.Visible = true;
    }

    private async Task CheckUnrealAsync(CancellationToken cancel)
    {
        SetOperation($"Checking {UnrealService.DisplayName} updates");
        _polls.Read(UnrealList);
        _unrealCheck = await _unreal.CheckAsync(_settings.UnrealIncludePrereleases, cancel);
        // An earlier failure is settled: the button offers what this check found.
        if (_unrealCheck.Feed.Problem is null) _unrealSetupFailed = false;
        RefreshReleasePreview();
        ShowCheckStatus(Product.Unreal, UnrealCheckStatus(_unrealCheck));
    }

    private static ProductStatus UnrealCheckStatus(UnrealCheck check) => new(
        check.Feed.Problem ?? (check.Latest is null ? UnrealService.NoReleaseMessage
            : check.UpdateAvailable ? $"An {UnrealService.DisplayName} update is available." : check.Installed is null ? string.Empty
            : $"{UnrealService.DisplayName} is up to date."),
        check.Feed.Problem is null ? StatusKind.Normal : StatusKind.Warning);

    private async Task DoUnrealActionAsync()
    {
        if (_work is not null) { if (_operationCanCancel) _work.Cancel(); return; }
        UnrealInstallation? installed = _unreal.Installed();
        if (installed is null && _unrealCheck is { Latest: null, Feed.Problem: null })
        {
            await RunAsync(CheckSelectedAsync);
            return;
        }
        bool update = installed is not null && _unrealCheck?.Latest is { } latest && latest.Version > (_unreal.Pending ?? installed.Version);
        if (installed is null || update || _unrealSetupFailed || UnrealService.Damage(installed) is not null)
        {
            await RunAsync(SetupOrUpdateUnrealAsync);
            return;
        }
        if (_unreal.PlaySetupProblem(installed) is not null)
        {
            await RunAsync(CheckSelectedAsync);
            return;
        }
        if (_unreal.PrerequisiteProblem() is not null)
        {
            await RunAsync(SetUpUnrealContentAsync);
            return;
        }
        if (_unreal.Pending is not null && _unreal.IsRunning)
        {
            // The update becomes current once the game closes (the pending timer switches it); nothing to start yet.
            SetStatus($"Close {UnrealService.DisplayName} to finish the update.", Theme.Muted);
            return;
        }
        await OpenUnrealAsync();
    }

    private async Task SetupOrUpdateUnrealAsync(CancellationToken cancel)
    {
        try
        {
            await SetupOrUpdateUnrealCoreAsync(cancel);
            if (!_closeAfterWork && _unreal.Installed() is { } installed && UnrealService.SetupProblem(installed) is null
                && !_unreal.IsRunning && _unreal.Pending is null)
            {
                if (_unreal.PrerequisiteProblem() is not null) await SetUpUnrealContentAsync(cancel);
            }
            _unrealSetupFailed = false;
        }
        catch (Exception ex) when ((ex is InvalidOperationException or IOException) && _unreal.IsRunning)
        {
            _unrealSetupFailed = true;
            SetStatus($"Close {UnrealService.DisplayName}, then retry. Downloads resume where they stopped.", Theme.Error, canForceClose: true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _unrealSetupFailed = true;
            throw;
        }
    }

    private async Task SetupOrUpdateUnrealCoreAsync(CancellationToken cancel)
    {
        await CheckUnrealAsync(cancel);
        UnrealInstallation? installed = _unreal.Installed();
        if (_unreal.NextInstall(_unrealCheck!) is not { } latest)
        {
            if (installed is null) throw new InvalidOperationException(UnrealService.NoReleaseMessage);
            if (UnrealService.Damage(installed) is { } damage)
                throw new InvalidOperationException(damage + " That version could not be found on GitHub. Check for updates later.");
            return;
        }
        if (!UnrealService.SupportsSteamContent(latest.Version))
            throw new InvalidOperationException($"{UnrealService.DisplayName} {UnrealService.MinimumSteamVersion} or later is required for Steam assets.");
        // Several gigabytes come only when they can be played afterwards.
        if (_unreal.SteamSourceProblem(_steamSource.Value) is { } source) throw new InvalidOperationException(source);

        SetOperation($"Installing {UnrealService.DisplayName}");
        SetStatus($"Downloading {UnrealService.DisplayName} {latest.Version}...", Theme.Muted);
        var progress = new Progress<UnrealProgress>(p =>
        {
            if (IsDisposed || _work is null) return;
            _operationCanCancel = p.CanCancel;
            SetOperation(p.Phase);
            _progress.Visible = p.Total > 0;
            _progress.Fraction = p.Total > 0 ? (double)p.Received / p.Total : 0;
            _progressText.Visible = true;
            string rate = p.BytesPerSecond > 0 ? $"  {Mb(p.BytesPerSecond)}/s" : string.Empty;
            _progressText.Text = p.Total > 0 ? $"{Mb(p.Received)} of {Mb(p.Total)}{rate}" : p.Phase;
            RefreshLocal();
        });
        UnrealInstallResult result = await _unreal.InstallAsync(latest, progress, cancel);
        _operationCanCancel = true;
        RefreshLocal();
        if (_closeAfterWork) return;
        string downloaded = result.DownloadedBytes is long bytes && bytes > 0 ? $" Downloaded {Mb(bytes)}." : string.Empty;
        SetStatus(result.Outcome switch
        {
            UnrealInstallOutcome.Installed => $"{UnrealService.DisplayName} {result.Version} is installed.{downloaded}",
            UnrealInstallOutcome.WaitingForGameToClose => $"{UnrealService.DisplayName} {result.Version} is ready and starts once you close the game.",
            _ => $"{UnrealService.DisplayName} {result.Version} is already installed.",
        }, Theme.Accent);
    }

    private async Task ForceCloseAndUpdateUnrealAsync()
    {
        if (_work is not null || !VisibleStatus.CanForceClose) return;
        if (MessageBox.Show(this,
            $"Force close {UnrealService.DisplayName}, then retry the update?\n\nProgress in a running match will be lost.",
            $"Force close {UnrealService.DisplayName}", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK)
            return;

        await RunAsync(async cancel =>
        {
            _operationCanCancel = false;
            SetOperation($"Closing {UnrealService.DisplayName}");
            RefreshLocal();
            try { await _unreal.ForceCloseAsync(cancel); }
            catch (Win32Exception ex)
            {
                SetStatus($"Could not check whether {UnrealService.DisplayName} is running: " + ex.Message, Theme.Warning, canForceClose: true);
                return;
            }
            finally { _operationCanCancel = true; }
            FinishUnrealSwitch();
            RefreshLocal();
            await SetupOrUpdateUnrealAsync(cancel);
        });
    }

    private async Task UninstallUnrealAsync()
    {
        if (_work is not null) return;
        if (_unreal.IsRunning)
        {
            SetStatus($"Close {UnrealService.DisplayName} before uninstalling it.", Theme.Warning);
            return;
        }
        if (MessageBox.Show(this,
            $"Uninstall {UnrealService.DisplayName}?\n\nThe OpenSCCT game, its maps, the editor and your game settings are kept.",
            $"Uninstall {UnrealService.DisplayName}", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK)
            return;
        bool removeMapPacks = MessageBox.Show(this,
            $"Also remove the map packs {UnrealService.DisplayName} downloaded?\n\nIf you keep them, they are used again when you reinstall.",
            $"Uninstall {UnrealService.DisplayName}", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

        await RunAsync(async cancel =>
        {
            SetOperation($"Uninstalling {UnrealService.DisplayName}");
            var progress = new Progress<UnrealProgress>(p =>
            {
                if (IsDisposed || _work is null) return;
                _operationCanCancel = p.CanCancel;
                SetOperation(p.Phase);
                RefreshLocal();
            });
            UnrealUninstallResult result = await _unreal.UninstallAsync(removeMapPacks, progress, cancel);
            _unrealSetupFailed = false;
            string status = result.Failures.Count > 0
                ? $"{UnrealService.DisplayName} was removed, but some files are in use and were kept: " + result.Failures[0]
                : removeMapPacks ? $"{UnrealService.DisplayName} and its map packs were uninstalled. The OpenSCCT game was kept."
                : $"{UnrealService.DisplayName} was uninstalled. Its map packs and the OpenSCCT game were kept.";
            SetStatus(status, result.Failures.Count > 0 ? Theme.Warning : Theme.Accent);
        });
    }

    /// <summary>Activates an installed update once OpenSCCT Unreal has closed.</summary>
    private void FinishUnrealSwitch()
    {
        try
        {
            if (_unreal.Pending is null) return;
            if (_unreal.FinishPendingSwitch())
                _unrealStatus = new($"Now on {UnrealService.DisplayName} {_unreal.Installed()?.Version}.", StatusKind.Success);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _unrealStatus = new($"Could not switch {UnrealService.DisplayName} versions yet: " + ex.Message, StatusKind.Warning);
        }
    }

    private async Task OpenUnrealAsync()
    {
        if (_work is not null || _maps.Busy) return;
        FinishUnrealSwitch();
        if (_unreal.VcRuntimeMissing() && _unreal.VcRuntimeInstaller() is { } installer)
        {
            if (MessageBox.Show(this, $"{UnrealService.DisplayName} needs the Microsoft Visual C++ runtime. Install it now?",
                UnrealService.DisplayName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                SetStatus($"{UnrealService.DisplayName} needs the Microsoft Visual C++ runtime to start.", Theme.Warning);
                return;
            }
            bool installed = false;
            await RunAsync(async cancel =>
            {
                _operationCanCancel = false;
                SetOperation("Installing the Visual C++ runtime");
                RefreshLocal();
                try
                {
                    using Process? process = Process.Start(installer);
                    if (process is not null) await process.WaitForExitAsync(cancel);
                    installed = process is not null && UnrealService.VcRuntimeInstalled(process.ExitCode) && !_unreal.VcRuntimeMissing();
                    if (!installed)
                        SetStatus("The Visual C++ runtime was not installed" + (process is null ? "." : $" (code {process.ExitCode}).") +
                            $" {UnrealService.DisplayName} cannot start without it.", Theme.Warning);
                }
                catch (Win32Exception ex)
                {
                    // Also raised when the Windows permission prompt is declined.
                    SetStatus("The Visual C++ runtime was not installed: " + ex.Message, Theme.Warning);
                }
            });
            if (!installed || IsDisposed || _closeAfterWork) return;
        }

        try
        {
            using Process? game = Process.Start(_unreal.StartInfo());
            if (game is null) throw new IOException($"{UnrealService.DisplayName} did not start.");
            SetStatus($"Started {UnrealService.DisplayName}.", Theme.Accent);
            WindowState = FormWindowState.Minimized;
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException)
        {
            SetStatus($"Could not start {UnrealService.DisplayName}: " + ex.Message, Theme.Error);
        }
    }
}
