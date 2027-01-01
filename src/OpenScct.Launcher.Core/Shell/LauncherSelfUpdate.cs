using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.Update;
using OpenScct.Launcher.Versioning;

namespace OpenScct.Launcher.Shell;

/// <summary>
/// The launcher's own update: fetched beside everything else, used at a restart. It has its own line in the footer and
/// its own failure, and never touches the state of a product.
/// </summary>
internal sealed class LauncherSelfUpdate(ShellContext shell, Requests requests, Action<bool> closing) : IDisposable
{
    /// <summary>The window closes at once after a restart. Later than this, something keeps it open.</summary>
    private static readonly TimeSpan CloseWait = TimeSpan.FromSeconds(30);

    private readonly LauncherSwap? _swap = shell.Host.Executable is { } exe ? new LauncherSwap(exe, shell.Layout.Platform) : null;
    private CancellationTokenSource? _stop;
    private Task _staging = Task.CompletedTask;
    private LauncherStep _step;
    private string? _offered, _failed;
    private SemVersion? _refused;
    private double? _progress;

    private bool Staging => !_staging.IsCompleted;

    public LauncherOwnState State()
    {
        string version = shell.Host.Version;
        if (Staging) return new LauncherOwnState(version, $"Downloading launcher {_offered}" + (_progress is { } p ? $", {(int)(p * 100)}%" : string.Empty));
        if (_step == LauncherStep.Restart) return new LauncherOwnState(version, _failed ?? $"Launcher {_offered} is ready", new UiAction("Restart to finish", () => shell.Run(RestartAsync)));
        if (_failed is not null) return new LauncherOwnState(version, _failed, new UiAction(Wording.TryAgain, Download));
        return _step switch
        {
            LauncherStep.Download => new LauncherOwnState(version, $"Launcher {_offered} is out", new UiAction(Wording.Update, Download)),
            LauncherStep.DownloadByHand => new LauncherOwnState(version, $"Launcher {_offered} is out. This folder cannot be changed.",
                new UiAction("Open the download page", () => shell.OpenLink(OpenScct.Project.ProjectLinks.Repository + "/releases"), Icon: ActionIcon.Link)),
            _ => new LauncherOwnState(version),
        };
    }

    /// <summary>Throws away a download that is older than this launcher, such as after the player replaced it by hand.</summary>
    public async Task StartAsync()
    {
        if (_swap is null) return;
        SemVersion.TryParse(shell.Host.Version, out SemVersion? running);
        await Task.Run(() => _swap.DiscardStale(running));
        await LookAsync();
    }

    private async Task LookAsync()
    {
        UpdateCheck? check = shell.GameCheck;
        (LauncherStep step, SemVersion? staged) = await Task.Run(() => (LauncherUpdate.Next(check, _swap), _swap?.StagedVersion()));
        _step = step;
        _offered = (step == LauncherStep.Restart ? staged : check?.LatestLauncher)?.ToString();
        shell.Invalidate(0);
    }

    /// <summary>The release list was read.</summary>
    public async Task CheckedAsync()
    {
        if (Staging) return;
        await LookAsync();
        if (_step != LauncherStep.Download) return;
        // A download that was refused is not fetched again every ten minutes.
        if (shell.Settings.CheckOnStart && shell.GameCheck?.LatestLauncher != _refused && !Staging) Download();
    }

    private void Download()
    {
        if (Staging || _swap is null || shell.GameCheck?.Latest is not { } release) return;
        _stop?.Dispose();
        _stop = new CancellationTokenSource();
        (_failed, _progress) = (null, null);
        _staging = StageAsync(release, _swap, _stop.Token);
        shell.Invalidate(0);
    }

    private async Task StageAsync(VersionedRelease release, LauncherSwap swap, CancellationToken cancel)
    {
        int shown = -1;
        var progress = new Direct<DownloadProgress>(p =>
        {
            int now = p.Total > 0 ? (int)(p.Received * 100 / p.Total) : -1;
            if (Interlocked.Exchange(ref shown, now) == now) return;
            shell.Platform.Post(() => { _progress = now < 0 ? null : now / 100d; shell.Invalidate(0); });
        });
        try
        {
            await Task.Run(() => shell.Updates.StageLauncherAsync(release, swap, progress, cancel), cancel);
            _refused = null;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception ex)
        {
            shell.Log.Write("The launcher could not be updated", ex);
            _failed = "The launcher was not updated. " + Problems.Text(ex);
            if (!Problems.IsConnection(ex)) _refused = ReleasePicker.LauncherVersion(release, shell.Layout.Platform);
        }

        // The state follows once this task counts as done.
        shell.Platform.Post(() => shell.Run(LookAsync));
    }

    public async Task StopAsync()
    {
        _stop?.Cancel();
        await _staging;
    }

    private async Task RestartAsync()
    {
        if (_swap is null) return;
        LauncherSwap swap = _swap;
        string? target = null;
        // Nothing else may begin between the swap and the end of this launcher.
        WorkResult? result = await shell.WorkAsync(null, "The launcher is being restarted.", new WorkStatus("Restarting the launcher", string.Empty, CanCancel: false), async _ =>
        {
            target = await Task.Run(swap.Swap);
            shell.KeepMapsGoing(true);
            closing(true);
            shell.Platform.Restart(target, LauncherArguments.ForRestart(requests.Open));
            await Task.Delay(CloseWait, shell.Time);
        }, ofLauncher: true);
        if (result is null) return;
        closing(false);
        shell.KeepMapsGoing(false);
        if (result.Problem is null) _failed = "The new launcher has started. Close this one.";
        else
        {
            try { if (target is not null) await Task.Run(() => swap.Undo(target)); }
            catch (Exception undo) when (undo is IOException or UnauthorizedAccessException) { shell.Log.Write("The launcher could not be put back", undo); }
            _failed = "The new launcher did not start. Try again.";
        }

        await LookAsync();
    }

    public void Dispose()
    {
        _stop?.Cancel();
    }
}
