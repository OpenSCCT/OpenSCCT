using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.Content;
using OpenScct.Launcher.Install;
using OpenScct.Launcher.Launch;
using OpenScct.Launcher.Settings;
using OpenScct.Launcher.Update;
using OpenScct.Launcher.Versioning;

namespace OpenScct.Launcher.Shell;

/// <summary>Installing, updating, playing and removing OpenSCCT.</summary>
internal sealed class GameFlow(ShellContext shell, GameFiles files, Requests requests) : ProductFlow(shell, LauncherProduct.Game, CheckList.Game)
{
    private (SemVersion Version, UpdateSize Size)? _size;
    private CancellationTokenSource? _sizing;
    private bool _tidied;
    private Task _measured = Task.CompletedTask;

    protected override SemVersion? Installed => Shell.Local.Game;

    public override SemVersion? Update => Shell.GameCheck is { Installable: true, Latest: { } latest } && Shell.Local.Game is { } installed
        && latest.Version > (Shell.Local.GamePending ?? installed) ? latest.Version : null;

    public BladeState Blade()
    {
        LocalState local = Shell.Local;
        UpdateCheck? check = Shell.GameCheck;
        SemVersion? newest = check is { Installable: true } ? check.Latest!.Version : null;
        return GameBlade.Create(
            new GameFacts(local.Game, local.GamePending, local.GameDamaged, local.Files, Update, newest, check is not null && newest is null ? check.NothingToInstall : null,
                _size is { } s && s.Version == Update ? s.Size : null, requests.Joining is not null, Shell.Index is null ? null : local.Maps.Count(m => m.State == MapState.UpdateAvailable)) { MapsToGet = local.Game is null ? 0 : local.Maps.Count(m => MapsModel.Missing(local, m)), WithoutBuild = check?.WithoutBuild, Instead = Instead },
            Now(),
            new GameActions(Install, GetFiles, () => Shell.Run(() => PlayAsync(check: true)), () => Shell.Run(() => PlayAsync(check: false)),
                () => Shell.ShowProgram(LauncherProduct.Game), () => _ = Shell.Checks.ReadAsync(CheckList.Game), () => Shell.ShowPage(LauncherPage.Maps),
                () => Shell.ShowNews(LauncherProduct.Game)) { UseNewest = UseNewest });
    }

    /// <summary>What can take the place of an installed version that is not published any more.</summary>
    private SemVersion? Instead => Shell.Local.GamePending is null && Shell.GameCheck?.InsteadOf(Shell.Local.Game) is { } other && GodotSteamContent.SupportsClient(other) ? other : null;

    // ---- install and update ----------------------------------------------------------------------------------------

    public override void Install() => Shell.Run(InstallAsync);

    public async Task InstallAsync()
    {
        await InstallAsync(repair: Shell.Local is { Game: not null, GameDamaged: true });
    }

    /// <summary>Settings: compares every program file with the published ones and replaces what differs.</summary>
    public void Repair() => Shell.Run(() => InstallAsync(repair: true));

    private async Task InstallAsync(bool repair)
    {
        SemVersion? before = Shell.Local.Game;
        string what = repair ? "The repair" : Shell.Local.Game is null ? "The install" : "The update";
        WorkResult? result = await Shell.WorkAsync(LauncherProduct.Game, repair ? "OpenSCCT is being repaired." : Shell.Local.Game is null ? "OpenSCCT is being installed." : "OpenSCCT is being updated.",
            new WorkStatus("Checking for updates", string.Empty), async work =>
            {
                await InstallProgramAsync(work, null, repair);
                if (Shell.Local.Files is not { Ready: true, Update: null }) await files.DownloadAsync(work);
            });
        await EndAsync(result, what, repair ? Repair : Install);
        // A version that waits for the game to close has said so already.
        if (repair && result?.End == WorkEnd.Done && Shell.Local is { GamePending: null, Game: { } now })
            Shell.Notices.Show(Severity.Info, now == before ? "OpenSCCT was checked, and its files are in order." : $"OpenSCCT {now} is installed.");
    }

    /// <summary>Only ever by the player's choice: the newest published version in place of a newer one that was withdrawn.</summary>
    private void UseNewest() => Shell.Run(async () =>
    {
        if (Instead is not { } other) return;
        string editor = Shell.Local.Editor?.MinimumGameVersion is { } needed && needed > other ? $" The Editor needs version {needed} or later and does not open until then." : string.Empty;
        if (await Shell.Questions.ConfirmAsync($"Use version {other}?", $"Version {Shell.Local.Game} is not published any more. Version {other} takes its place. Your settings, saves and maps are kept." + editor,
            $"Use version {other}", ActionStyle.Primary)) UseNewestNow();
    });

    private void UseNewestNow() => Shell.Run(async () =>
    {
        WorkResult? result = await Shell.WorkAsync(LauncherProduct.Game, "OpenSCCT is being changed.", new WorkStatus("Checking for updates", string.Empty), async work =>
        {
            await InstallProgramAsync(work, null, back: true);
            if (Shell.Local.Files is not { Ready: true, Update: null }) await files.DownloadAsync(work);
        });
        await EndAsync(result, "The change", UseNewestNow);
        if (result?.End == WorkEnd.Done) Shell.Notices.Show(Severity.Info, $"OpenSCCT {Shell.Local.Game} is in use now.");
    });

    public void GetFiles() => Shell.Run(async () =>
    {
        WorkResult? result = await Shell.WorkAsync(LauncherProduct.Game, "The game files are being downloaded.", new WorkStatus("Downloading game files", string.Empty), w => files.DownloadAsync(w));
        await EndAsync(result, "The download", GetFiles);
    });

    private async Task EndAsync(WorkResult? result, string what, Action retry)
    {
        if (result is null) return;
        bool done = Ended(result, what, retry);
        if (result.End != WorkEnd.Done)
        {
            // Until the files are measured again, what the bar showed is the best figure.
            if (Update is { } update && result.Last is { Total: > 0 } last) _size = (update, new UpdateSize(last.Total, last.Received));
        }
        else if (Shell.Local.GamePending is { } pending)
        {
            Shell.Notices.Show(Severity.Info, $"OpenSCCT {pending} is installed. It starts after you close the running game.", key: "pending");
        }

        await requests.ContinueAsync(done);
    }

    /// <summary>Downloads and installs the newest version. Also a step of the Editor's setup.</summary>
    /// <param name="repair">Build the installed version again when nothing newer is out.</param>
    /// <param name="atLeast">The oldest version that will do, or null. Without one, the installed version is replaced whenever a newer one is known.</param>
    /// <param name="back">Replace a version that is not published any more with the newest one that is.</param>
    public async Task InstallProgramAsync(Work work, SemVersion? atLeast, bool repair = false, bool back = false)
    {
        // A failed look for updates is no reason to stop when the last list will do.
        if (Shell.GameCheck is not { Installable: true } || Shell.Checks.IsDue(CheckList.Game))
        {
            work.Phase("Checking for updates");
            await Shell.Checks.ReadAsync(CheckList.Game).WaitAsync(work.Token);
        }

        if (Shell.GameCheck is not { Installable: true, Latest: { } latest })
            throw new ShellException(Shell.Checks.Last(CheckList.Game)?.Problem ?? Shell.GameCheck?.NothingToInstall ?? "No release of OpenSCCT was found. Try again later.");
        if (atLeast is not null && latest.Version < atLeast) throw new ShellException($"OpenSCCT {atLeast} is not out yet. Try again later.");
        SemVersion? current = await Task.Run(Shell.Store.Current);
        if (repair && latest.Version < current)
        {
            // Such as an installed preview while previews are not offered: it is mended with its own files.
            latest = Shell.GameCheck.ReleaseOf(current) ?? throw new ShellException($"Version {current} is not published any more, so it cannot be repaired.");
        }

        if (back && Shell.GameCheck.InsteadOf(current) != latest.Version) throw new ShellException("The version to change to is not the newest one any more. Nothing was changed.");
        repair &= latest.Version == current;
        if (!repair && !back && current is not null && latest.Version <= current) return;

        _sizing?.Cancel();
        await _measured.WaitAsync(work.Token);
        if (back && Shell.Updates.OwnGameRunning) throw new ShellException("Close OpenSCCT first.");
        if (repair && Shell.Updates.OwnGameRunning) throw new ShellException("Close OpenSCCT so that it can be repaired.");
        string title = $"Downloading {latest.Version}";
        var phases = new Direct<UpdatePhase>(p => work.Phase(p switch
        {
            UpdatePhase.CheckingFiles => "Checking installed files",
            UpdatePhase.Downloading => title,
            _ => $"Installing {latest.Version}",
        }, canCancel: p != UpdatePhase.Activating));
        var bytes = new Direct<DownloadProgress>(p => work.Report(s => s.Title != title ? s : s with
        {
            Detail = Wording.Progress(p.Received, p.Total, p.BytesPerSecond), Fraction = p.Total > 0 ? (double)p.Received / p.Total : null, Received = p.Received, Total = p.Total,
        }));
        await Shell.SwitchesDoneAsync();
        await Task.Run(() => Shell.Updates.InstallAsync(latest, bytes, work.Token, phases, repair), work.Token);
        await Shell.RefreshLocalAsync();
        if (back && Shell.Local.Game != latest.Version) throw new ShellException("Close OpenSCCT, then try again.");
    }

    /// <summary>A check has ended: a failure it settles goes, and a new update is measured.</summary>
    public override void Checked()
    {
        if (Shell.Local.Files is { Ready: true, Update: null }) base.Checked();
        if (Update is not { } update || _size?.Version == update || Shell.Gate.Busy || Shell.GameCheck?.Latest is not { } release) return;
        _sizing?.Cancel();
        _sizing = new CancellationTokenSource();
        _measured = MeasureAsync(release, _sizing.Token);
    }

    private async Task MeasureAsync(VersionedRelease release, CancellationToken cancel)
    {
        try
        {
            UpdateSize size = await Task.Run(() => Shell.Updates.DownloadSizeAsync(release, cancel), cancel);
            if (cancel.IsCancellationRequested) return;
            _size = (release.Version, size);
            Shell.Invalidate(Part.Blades);
        }
        catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or UpdateRejectedException)
        {
            // The size is only a help. The install says what is wrong.
            if (!cancel.IsCancellationRequested) Shell.Log.Write("The update could not be measured", ex);
        }
    }

    /// <summary>
    /// The housekeeping of a launcher start, done once: a waiting version, an unwanted preview and leftovers. It follows the
    /// settings, so it waits until they are read.
    /// </summary>
    public async Task TidyAsync()
    {
        if (_tidied || Shell.Settings.Unread) return;
        bool done = false;
        string? unfinished = await Shell.SwitchAsync(() =>
        {
            done = true;
            return Shell.Updates.Start(Shell.Settings.IncludePrereleases);
        }, Free);
        if (!done) return;
        _tidied = true;
        if (unfinished is not null) Shell.Log.Write(unfinished);
        await Shell.RefreshLocalAsync();
        if (Shell.Local.GamePending is null) Shell.Notices.Clear("pending");
    }

    /// <summary>A waiting version becomes current once the game has closed.</summary>
    public override async Task FinishPendingAsync()
    {
        if (Shell.SettingsLocked || Shell.Local.GamePending is not { } pending || !Free()) return;
        if (await DropPreviewAsync(pending, Shell.Updates.DiscardWaitingPreview, Free, "pending") || Shell.Running.Game.Count > 0) return;
        try
        {
            if (await Shell.SwitchAsync(Shell.Updates.TryFinishPending, Free) != InstallOutcome.Activated) return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Shell.Log.Write("The waiting version could not be switched to yet", ex);
            return;
        }

        Shell.Notices.Clear("pending");
        await Shell.RefreshLocalAsync();
    }

    private bool Free() => Shell.Gate.Current is not { UsesGame: true };

    // ---- play ------------------------------------------------------------------------------------------------------

    /// <param name="check">Look for an update first, when the last look is old. Never for longer than five seconds.</param>
    public async Task PlayAsync(bool check)
    {
        await Shell.RefreshRunningAsync();
        if (requests.Joining is not null && Shell.Running.Game.Count > 0)
        {
            await requests.ContinueAsync(true);
            return;
        }

        if (!await MayStartAsync(check, Wording.PlayOld)) return;
        string? join = requests.Joining;
        if (await StartAsync(join) && join is not null) requests.Joined(join);
    }

    private async Task<bool> StartAsync(string? join)
    {
        (SemVersion? version, string? content) = await Task.Run(() => (Shell.Store.Current(), Shell.Content.ActiveRoot()));
        if (version is null || content is null || !GodotSteamContent.SupportsClient(version) || await Task.Run(() => Shell.Store.IsDamaged(version)))
        {
            // Something was deleted since the last look. The blade then says what to do.
            await Shell.RefreshLocalAsync();
            return false;
        }

        if (join is not null && version < WebJoinRequest.MinimumGameVersion) join = null;
        return await Shell.LaunchAsync(LauncherProduct.Game, () => GameStart.Create(Shell.Store.ExePath(version),
            join is null ? null : [WebJoinRequest.GameArgumentPrefix + join], GameRendererSettings.Load(Shell.GameUserData), content));
    }

    // ---- remove and go back ----------------------------------------------------------------------------------------

    public void Remove() => Shell.Run(async () =>
    {
        if (await Shell.Questions.ConfirmAsync("Remove OpenSCCT?",
            "The game, its maps and everything downloaded for it are deleted from this PC. Your settings and saves, the Editor and OpenSCCT Unreal are kept.", "Remove the game"))
            await RemoveAsync(force: false);
    });

    private async Task RemoveAsync(bool force)
    {
        bool others = false;
        WorkResult? result = await Shell.WorkAsync(LauncherProduct.Game, "OpenSCCT is being removed.", new WorkStatus("Removing OpenSCCT", string.Empty, CanCancel: false), async _ =>
        {
            _sizing?.Cancel();
            await _measured;
            await Shell.StopSelfUpdate();
            if (force)
            {
                await InstallReset.ForceCloseProcessesAsync(Shell.Layout);
                await Shell.Unreal.ForceCloseAsync(CancellationToken.None);
            }

            await Shell.RefreshRunningAsync();
            others = Shell.Running.Others.Count > 0;
            if (Shell.Running.UsesMaps || await Task.Run(() => Shell.Platform.IsWindows && Shell.Editor.IsRunning)) throw new InUseException();
            Shell.Queue.Clear();
            IReadOnlyList<string> left = await Shell.SwitchAsync(() => InstallReset.Run(Shell.Layout, Shell.Host.Executable));
            if (left.Count > 0)
            {
                Shell.Log.Write("Not removed: " + string.Join(", ", left));
                throw new ShellException("Some files are in use and were kept. Close programs that may use them, then remove the game again.");
            }
        }, removesGame: true);
        if (result is null) return;
        (Failure, _size) = (null, null);
        if (result.End == WorkEnd.Done) Shell.Notices.Show(Severity.Info, "OpenSCCT was removed.");
        // It uses the same files, and only the player can close it.
        else if (result.Problem is InUseException && others) Shell.Notices.Show(Severity.Warning, Wording.OtherCopy + " Close it, then remove OpenSCCT again.");
        else if (result.Problem is InUseException)
        {
            UiAction? close = Shell.Platform.IsWindows ? new UiAction("Close them", () => Shell.Run(async () =>
            {
                if (await Shell.Questions.ConfirmAsync("Close the running programs?", "OpenSCCT, OpenSCCT Unreal and the Editor are closed at once. What is not saved there is lost.", "Close them"))
                    await RemoveAsync(force: true);
            }), Style: ActionStyle.Danger) : null;
            Shell.Notices.Show(Severity.Warning, "Close the game and the Editor, then remove OpenSCCT again.", close);
        }
        else Shell.Notices.Show(Severity.Error, "OpenSCCT was not removed completely. " + Problems.Text(result.Problem!), new UiAction(Wording.TryAgain, () => Shell.Run(() => RemoveAsync(false))));
        Shell.Checks.Forget(CheckList.Maps);
        Shell.Checks.Tick();
    }

    /// <summary>Linux keeps the version before.</summary>
    public void GoBack() => Shell.Run(async () =>
    {
        if (Shell.Local.GamePrevious is not { } previous) return;
        if (!await Shell.Questions.ConfirmAsync($"Go back to version {previous}?", $"Version {Shell.Local.Game} stays on this PC. You can update again at any time.", "Go back", ActionStyle.Primary)) return;
        WorkResult? result = await Shell.WorkAsync(LauncherProduct.Game, "OpenSCCT is being changed.", new WorkStatus("Changing the version", string.Empty, CanCancel: false), async _ =>
        {
            await Shell.RefreshRunningAsync();
            if (Shell.Running.Game.Count > 0) throw new ShellException("Close OpenSCCT first.");
            if (!await Shell.SwitchAsync(Shell.Updates.Rollback)) throw new ShellException("The version before is not on this PC any more.");
        });
        if (result?.End == WorkEnd.Done)
        {
            Failure = null;
            Shell.Invalidate(Part.Blades);
            Shell.Notices.Show(Severity.Info, $"OpenSCCT {Shell.Local.Game} is in use now.");
        }
        else if (result?.Problem is { } problem) Shell.Notices.Show(Severity.Warning, Problems.Text(problem));
        await requests.ContinueAsync(result?.End == WorkEnd.Done);
    });

    /// <summary>Settings: the files once more, or from the Steam copy.</summary>
    public void DownloadAgain() => Shell.Run(async () =>
    {
        if (!await Shell.Questions.ConfirmAsync("Download the game files again?", "All maps, characters and sounds are downloaded once more. The files you have stay in use until that is done.", "Download", ActionStyle.Primary)) return;
        await FilesAsync("The download", w => files.DownloadAsync(w, again: true), DownloadAgainNow);
    });

    private void DownloadAgainNow() => Shell.Run(() => FilesAsync("The download", w => files.DownloadAsync(w, again: true), DownloadAgainNow));

    public void BuildFromSteam() => Shell.Run(async () =>
    {
        if (!await Shell.Questions.ConfirmAsync("Build the game files from your Steam copy?", "This takes several minutes. The files you have stay in use until it is done. Downloaded updates do not replace files you built.", "Build", ActionStyle.Primary)) return;
        await FilesAsync("The build", files.BuildAsync, BuildNow);
    });

    private void BuildNow() => Shell.Run(() => FilesAsync("The build", files.BuildAsync, BuildNow));

    private async Task FilesAsync(string what, Func<Work, Task> body, Action retry)
    {
        WorkResult? result = await Shell.WorkAsync(LauncherProduct.Game, "The game files are being changed.", new WorkStatus("Preparing game files", string.Empty), body);
        Tell(result, "The game files are ready.", what, retry);
        if (result is not null) await requests.ContinueAsync(result.End == WorkEnd.Done);
    }
}

/// <summary>A program holds the files that are to be changed.</summary>
internal sealed class InUseException(string message = "A program uses the files.") : Exception(message);
