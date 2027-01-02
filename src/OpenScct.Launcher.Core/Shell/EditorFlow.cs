using System;
using System.IO;
using System.Threading.Tasks;
using OpenScct.Launcher.Editor;
using OpenScct.Launcher.Install;
using OpenScct.Launcher.Versioning;

namespace OpenScct.Launcher.Shell;

/// <summary>Installing, updating, opening and removing the Editor. It works with the game and its files, so those come first.</summary>
internal sealed class EditorFlow(ShellContext shell, GameFlow game, GameFiles files, Requests requests) : ProductFlow(shell, LauncherProduct.Editor, CheckList.Editor)
{
    protected override SemVersion? Installed => Shell.Local.Editor?.Version;

    public override SemVersion? Update => Shell.EditorCheck?.Latest is { } latest && Installed is { } installed && latest.Version > installed ? latest.Version : null;

    public BladeState Blade()
    {
        LocalState local = Shell.Local;
        SemVersion? newest = Shell.EditorCheck?.Latest?.Version;
        return EditorBlade.Create(
            new EditorFacts(Installed, local.EditorDamaged, local.EditorNeedsRecovery, local.EditorMissing is not null, Update, newest,
                Shell.EditorCheck is { } check && newest is null ? check.NothingToInstall : null),
            Now(),
            new EditorActions(Install, Finish, () => Shell.Run(() => OpenAsync(check: true)), () => Shell.Run(() => OpenAsync(check: false)),
                () => Shell.ShowProgram(LauncherProduct.Editor), () => _ = Shell.Checks.ReadAsync(CheckList.Editor), () => Shell.ShowNews(LauncherProduct.Editor)));
    }

    public override void Install() => Shell.Run(() => InstallAsync(force: false));

    private async Task InstallAsync(bool force)
    {
        bool first = Shell.Local.Editor is null;
        string? kept = null;
        bool usedGame = false;
        WorkResult? result = await Shell.WorkAsync(LauncherProduct.Editor, first ? "The Editor is being installed." : "The Editor is being updated.",
            new WorkStatus("Checking for updates", string.Empty), async work =>
            {
                // The updater is never closed: it may be in the middle of the files.
                await EnsureUpdaterDoneAsync();
                if (force) await CloseAsync();
                await EnsureClosedAsync();
                kept = await InstallProgramAsync(work);
                usedGame = work.UsesGame;
            }, usesGame: Shell.Local.EditorMissing is not null || first);
        if (Ended(result, first ? "The install" : "The update", Install, CloseIt(result)) && kept is not null)
            Shell.Notices.Show(Severity.Info, "The Editor was repaired. Its old folder is kept, with everything you saved in it.", new UiAction("Open folder", () => Shell.OpenFolder(kept)));
        if (result?.End == WorkEnd.Stopped && await Task.Run(() => Shell.Editor.UpdateInProgress))
            Shell.Notices.Show(Severity.Info, "The Editor’s updater is still finishing by itself. You can go on with the Editor when it is done.");
        // A link that came meanwhile had to wait for the game, which this work set up.
        if (usedGame) await requests.ContinueAsync(result?.End == WorkEnd.Done);
    }

    private async Task<string?> InstallProgramAsync(Work work)
    {
        if (Shell.EditorCheck?.Latest is null || Shell.Checks.IsDue(CheckList.Editor))
        {
            work.Phase("Checking for updates");
            await Shell.Checks.ReadAsync(CheckList.Editor).WaitAsync(work.Token);
        }

        EditorOffer? offer = Shell.EditorCheck?.Latest;
        EditorInstallation? installed = await Task.Run(Shell.Editor.Installed);
        if (installed is null && offer is null)
            throw new ShellException(Shell.Checks.Last(CheckList.Editor)?.Problem ?? Shell.EditorCheck?.NothingToInstall ?? "No release of the Editor was found. Try again later.");
        if ((offer?.Version ?? installed!.Version) < EditorService.MinimumSteamEditorVersion)
            throw new ShellException($"Editor {EditorService.MinimumSteamEditorVersion} is not out yet. Try again later.");
        // What speaks against the install is asked before hundreds of megabytes of game files are fetched for it.
        if (await Task.Run(() => Shell.Editor.InstallProblem(offer?.Version)) is { } refused) throw new ShellException(refused);

        await PrepareGameAsync(work, installed?.MinimumGameVersion);
        string? kept = null;
        if (offer is not null && (installed is null || offer.Version > installed.Version || Shell.Editor.NeedsRecovery))
        {
            var progress = new Direct<EditorProgress>(p => work.Report(Status(p)));
            kept = await Task.Run(() => Shell.Editor.InstallOrUpdateAsync(offer, progress, work.Token), work.Token);
        }

        // The new Editor can ask for a newer game than the one before.
        await PrepareGameAsync(work, (await Task.Run(Shell.Editor.Installed))?.MinimumGameVersion);
        return await Task.Run(Shell.Editor.PrerequisiteProblem) is { } problem ? throw new ShellException(problem) : kept;
    }

    private async Task PrepareGameAsync(Work work, SemVersion? asked)
    {
        SemVersion minimum = asked > EditorService.MinimumGameVersion ? asked : EditorService.MinimumGameVersion;
        if (await Task.Run(Shell.Store.Current) is not { } current || current < minimum)
        {
            work.UsesGame = true;
            await game.InstallProgramAsync(work, minimum);
            if (await Task.Run(Shell.Store.Current) is not { } now || now < minimum) throw new ShellException("OpenSCCT was updated for the Editor. Close the running game, then try again.");
        }

        if (await Task.Run(Shell.Content.ActiveRoot) is not null) return;
        work.UsesGame = true;
        await files.DownloadAsync(work);
    }

    private static WorkStatus Status(EditorProgress p)
    {
        string title = p.Phase switch
        {
            "Downloading editor" or "Downloading editor update" => "Downloading the Editor",
            "Verifying editor" => "Checking the download",
            "Checking editor startup" => "Testing the Editor",
            "Recovering editor update" => "Finishing the update",
            "Stopping editor update" => "Downloading the Editor",
            "Installing editor update" or "Editor installed" or "Editor recovered" => "Installing the Editor",
            _ => "Removing the Editor",
        };
        return new WorkStatus(title, p.Total > 0 ? Wording.Progress(p.Received, p.Total, p.BytesPerSecond) : string.Empty, p.Total > 0 ? (double)p.Received / p.Total : null, p.CanCancel)
        {
            Received = p.Received, Total = p.Total, WhileStopping = p.Phase == "Stopping editor update" ? "The Editor’s updater is still finishing" : null,
        };
    }

    private void Finish() => Shell.Run(async () =>
    {
        WorkResult? result = await Shell.WorkAsync(LauncherProduct.Editor, "The Editor is being repaired.", new WorkStatus("Finishing the update", string.Empty), async work =>
        {
            await EnsureClosedAsync();
            await Task.Run(() => Shell.Editor.RecoverAsync(new Direct<EditorProgress>(p => work.Report(Status(p))), work.Token), work.Token);
        });
        Ended(result, "The repair", Finish, CloseIt(result));
    });

    // ---- open ------------------------------------------------------------------------------------------------------

    private async Task OpenAsync(bool check)
    {
        if (await MayStartAsync(check, Wording.OpenOld)) await Shell.LaunchAsync(LauncherProduct.Editor, Shell.Editor.StartInfo);
        await Shell.RefreshLocalAsync();
    }

    // ---- the running Editor ----------------------------------------------------------------------------------------

    private async Task EnsureUpdaterDoneAsync()
    {
        if (await Task.Run(() => Shell.Editor.UpdateInProgress)) throw new ShellException("The Editor’s updater is still finishing. Try again when it is done.");
    }

    private async Task EnsureClosedAsync()
    {
        await EnsureUpdaterDoneAsync();
        if (await Task.Run(() => Shell.Editor.IsRunning)) throw new InUseException("Save your work and close the Editor and its command line tools, then try again.");
    }

    private async Task CloseAsync() => await InstallReset.ForceCloseEditorProcessesAsync(Shell.Layout);

    private UiAction? CloseIt(WorkResult? result) => result?.Problem is not InUseException ? null : new UiAction("Close it for me", () => Shell.Run(async () =>
    {
        if (await Shell.Questions.ConfirmAsync("Close the Editor?", "It is closed at once. Work you have not saved is lost.", "Close the Editor")) await InstallAsync(force: true);
    }), "Unsaved work is lost");

    // ---- remove ----------------------------------------------------------------------------------------------------

    public void Remove() => Shell.Run(async () =>
    {
        if (await Shell.Questions.ConfirmAsync("Remove the Editor?", "The program files are deleted. Your projects, and files you changed or added in its folder, are kept.", "Remove the Editor")) RemoveNow();
    });

    private void RemoveNow() => Shell.Run(async () =>
    {
        EditorUninstallResult? removed = null;
        WorkResult? result = await Shell.WorkAsync(LauncherProduct.Editor, "The Editor is being removed.", new WorkStatus("Removing the Editor", string.Empty), async work =>
        {
            await EnsureClosedAsync();
            removed = await Task.Run(() => Shell.Editor.UninstallAsync(new Direct<EditorProgress>(p => work.Report(Status(p))), work.Token, setAside: true), work.Token);
        });
        if (result?.End == WorkEnd.Done) Failure = null;
        if (removed is { Failures.Count: > 0 }) Shell.Log.Write("Not removed: " + string.Join(", ", removed.Failures));
        string? folder = removed?.RetainedPath;
        Tell(result, "The Editor was removed.", "The removal", RemoveNow);
        if (result?.End == WorkEnd.Done && folder is not null)
            Shell.Notices.Show(Severity.Info, removed!.Whole ? "The Editor was removed. Its list of files was damaged, so its whole folder is kept." : "The Editor was removed. Files you changed or added are kept.", new UiAction("Open folder", () => Shell.OpenFolder(folder)));
    });
}
