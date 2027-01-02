using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.Unreal;
using OpenScct.Launcher.Update;
using OpenScct.Launcher.Versioning;

namespace OpenScct.Launcher.Shell;

/// <summary>Installing, building, updating, playing and removing the Unreal build.</summary>
internal sealed class UnrealFlow(ShellContext shell, SteamFolder steam) : ProductFlow(shell, LauncherProduct.Unreal, CheckList.Unreal)
{
    /// <summary>A version became current whose game files have to be built, as soon as nothing else is at work.</summary>
    private bool _buildNext;

    protected override SemVersion? Installed => Shell.Local.Unreal?.Version;

    public override SemVersion? Update => Shell.UnrealCheck?.Latest is { } latest && Installed is { } installed
        && latest.Version > (Shell.Local.UnrealPending ?? installed) ? latest.Version : null;

    public BladeState Blade()
    {
        LocalState local = Shell.Local;
        SemVersion? newest = Shell.UnrealCheck?.Latest?.Version;
        return UnrealBlade.Create(
            new UnrealFacts(Installed, local.UnrealPending, local.UnrealDamaged, local.UnrealFilesReady, local.SteamSource is not null, Update, newest,
                Shell.UnrealCheck is { } check && newest is null ? check.NothingToInstall : null),
            Now(),
            new UnrealActions(Install, Build, () => Shell.Run(() => PlayAsync(check: true)), () => Shell.Run(() => PlayAsync(check: false)),
                () => Shell.ShowProgram(LauncherProduct.Unreal), () => _ = Shell.Checks.ReadAsync(CheckList.Unreal), () => Shell.ShowNews(LauncherProduct.Unreal)));
    }

    // ---- install and build -----------------------------------------------------------------------------------------

    public override void Install() => Shell.Run(() => InstallAsync(force: false));

    private async Task InstallAsync(bool force)
    {
        // Without the Steam copy the game cannot start, so it is found before anything is downloaded.
        if (!Shell.Local.UnrealFilesReady && Shell.Local.SteamSource is null && !await steam.ChooseAsync()) return;
        bool first = Shell.Local.Unreal is null;
        var outcome = UnrealInstallOutcome.AlreadyCurrent;
        WorkResult? result = await Shell.WorkAsync(LauncherProduct.Unreal, first ? "OpenSCCT Unreal is being installed." : "OpenSCCT Unreal is being updated.",
            new WorkStatus("Checking for updates", string.Empty), async work =>
            {
                if (force) await Shell.Unreal.ForceCloseAsync(work.Token);
                outcome = await InstallProgramAsync(work);
                if (outcome != UnrealInstallOutcome.WaitingForGameToClose && await Task.Run(Shell.Unreal.PrerequisiteProblem) is not null) await BuildAsync(work, rebuild: false);
            });
        if (Ended(result, first ? "The install" : "The update", Install, CloseIt(result)) && outcome == UnrealInstallOutcome.WaitingForGameToClose)
            Shell.Notices.Show(Severity.Info, $"OpenSCCT Unreal {Shell.Local.UnrealPending} is installed. It starts after you close the running game.", key: "unreal-pending");
    }

    private async Task<UnrealInstallOutcome> InstallProgramAsync(Work work)
    {
        if (Shell.UnrealCheck?.Latest is null || Shell.Checks.IsDue(CheckList.Unreal))
        {
            work.Phase("Checking for updates");
            await Shell.Checks.ReadAsync(CheckList.Unreal).WaitAsync(work.Token);
        }

        if (Shell.UnrealCheck is not { } check) throw new ShellException(Shell.Checks.Last(CheckList.Unreal)?.Problem ?? "No release of OpenSCCT Unreal was found. Try again later.");
        VersionedRelease? release = await Task.Run(() => Shell.Unreal.NextInstall(check));
        if (release is null)
        {
            if (Shell.Local.Unreal is not null && !Shell.Local.UnrealDamaged) return UnrealInstallOutcome.AlreadyCurrent;
            throw new ShellException(Shell.Local.UnrealDamaged ? "This version is not available any more. Try again when a newer one is out."
                : Shell.Checks.Last(CheckList.Unreal)?.Problem ?? check.NothingToInstall);
        }

        if (!UnrealService.SupportsSteamContent(release.Version)) throw new ShellException($"Version {UnrealService.MinimumSteamVersion} is not out yet. Try again later.");
        if (Shell.Local.UnrealDamaged && await Task.Run(() => Shell.Unreal.IsRunning)) throw new InUseException("Close OpenSCCT Unreal so that it can be repaired.");
        string version = release.Version.ToString();
        var progress = new Direct<UnrealProgress>(p =>
        {
            bool downloading = p.Phase.StartsWith("Downloading", StringComparison.Ordinal), checking = p.Phase.StartsWith("Checking", StringComparison.Ordinal);
            work.Report(new WorkStatus(downloading ? "Downloading " + version : checking ? "Checking installed files" : "Installing " + version,
                downloading && p.Total > 0 ? Wording.Progress(p.Received, p.Total, p.BytesPerSecond) : string.Empty,
                downloading && p.Total > 0 ? (double)p.Received / p.Total : null, p.CanCancel) { Received = downloading ? p.Received : 0, Total = downloading ? p.Total : 0 });
        });
        await Shell.SwitchesDoneAsync();
        return (await Task.Run(() => Shell.Unreal.InstallAsync(release, progress, work.Token), work.Token)).Outcome;
    }

    /// <summary>Runs the converter that comes with the build. Cancelling keeps what was built before.</summary>
    private async Task BuildAsync(Work work, bool rebuild)
    {
        const string title = "Building game files";
        work.Phase(title, "Reading the Steam copy");
        ProcessStartInfo info = await Task.Run(() => Shell.Unreal.SetupInfo(Shell.Local.SteamSource, rebuild), work.Token);
        info.ArgumentList.Add("--non-interactive");
        var clock = new StepClock(Shell, work, title);
        using ITimer tick = clock.Start();
        (int code, string errors) = await Task.Run(() => Shell.Host.Programs.RunAsync(info, line =>
        {
            // One line for each finished step: "12/49  characters ...".
            string[] fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string[] counts = fields.Length < 2 ? [] : fields[0].Split('/');
            if (counts.Length == 2 && int.TryParse(counts[0], out int done) && int.TryParse(counts[1], out int total) && total > 0 && done >= 0 && done <= total) clock.Step(done, total, fields[1]);
        }, work.Token), work.Token);
        if (code == 0) return;
        Shell.Log.Write($"The Unreal converter ended with {code}: {errors}");
        throw new ShellException(code == 2 ? "The build was stopped."
            : "The game files could not be built from your Steam copy. Let Steam verify the files of Chaos Theory, then try again. Details are in the launcher's log.");
    }

    private void Build() => Shell.Run(async () =>
    {
        if (Shell.Local.SteamSource is null && !await steam.ChooseAsync()) return;
        WorkResult? result = await Shell.WorkAsync(LauncherProduct.Unreal, "The Unreal game files are being built.", new WorkStatus("Building game files", string.Empty), w => BuildAsync(w, rebuild: false));
        Ended(result, "The build", Build);
    });

    /// <summary>Settings: everything once more.</summary>
    public void Rebuild() => Shell.Run(async () =>
    {
        if (!await Shell.Questions.ConfirmAsync("Build the Unreal game files again?", "This takes several minutes. The files you have stay in use until it is done.", "Build", ActionStyle.Primary)) return;
        if (Shell.Local.SteamSource is null && !await steam.ChooseAsync()) return;
        RebuildNow();
    });

    private void RebuildNow() => Shell.Run(async () =>
    {
        WorkResult? result = await Shell.WorkAsync(LauncherProduct.Unreal, "The Unreal game files are being built.", new WorkStatus("Building game files", string.Empty), async w =>
        {
            if (await Task.Run(() => Shell.Unreal.IsRunning)) throw new ShellException("Close OpenSCCT Unreal first.");
            await BuildAsync(w, rebuild: true);
        });
        Tell(result, "The Unreal game files are ready.", "The build", RebuildNow);
    });

    private UiAction? CloseIt(WorkResult? result) => result?.Problem is not InUseException ? null : new UiAction("Close it for me", () => Shell.Run(async () =>
    {
        if (await Shell.Questions.ConfirmAsync("Close OpenSCCT Unreal?", "The running game ends at once.", "Close the game")) await InstallAsync(force: true);
    }), "The running game ends");

    /// <summary>A waiting version becomes current once the game has closed. Its files are then built, when they have to be.</summary>
    public override async Task FinishPendingAsync()
    {
        if (!Shell.SettingsLocked && Shell.Local.UnrealPending is { } pending && Free()) await FinishAsync(pending);
        if (!_buildNext || Shell.Busy is not null) return;
        _buildNext = false;
        if (Shell.Local is { Unreal: not null, UnrealFilesReady: false, UnrealDamaged: false, SteamSource: not null }) Build();
    }

    private async Task FinishAsync(SemVersion pending)
    {
        if (await DropPreviewAsync(pending, Shell.Unreal.DiscardWaitingPreview, Free, "unreal-pending") || Shell.Running.Unreal.Count > 0) return;
        try
        {
            if (!await Shell.SwitchAsync(Shell.Unreal.FinishPendingSwitch, Free)) return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Shell.Log.Write("The waiting Unreal version could not be switched to yet", ex);
            return;
        }

        Shell.Notices.Clear("unreal-pending");
        await Shell.RefreshLocalAsync();
        _buildNext = true;
    }

    private bool Free() => Shell.Gate.Current?.Owner != LauncherProduct.Unreal;

    // ---- play ------------------------------------------------------------------------------------------------------

    private async Task PlayAsync(bool check)
    {
        if (!await MayStartAsync(check, Wording.PlayOld)) return;
        if (Shell.Local.UnrealRuntimeMissing && !(await InstallRuntimeAsync() && await IsFreeAsync())) return;
        await Shell.LaunchAsync(LauncherProduct.Unreal, Shell.Unreal.StartInfo);
        await Shell.RefreshLocalAsync();
    }

    private async Task<bool> InstallRuntimeAsync()
    {
        if (!await Shell.Questions.ConfirmAsync("Install the Visual C++ runtime?", "OpenSCCT Unreal needs this Microsoft component to start. It comes with the game. Windows asks for your permission.", Wording.Install, ActionStyle.Primary)) return false;
        WorkResult? result = await Shell.WorkAsync(LauncherProduct.Unreal, "The Visual C++ runtime is being installed.", new WorkStatus("Installing Visual C++", "Follow the Windows prompt", CanCancel: false), async _ =>
        {
            ProcessStartInfo installer = await Task.Run(Shell.Unreal.VcRuntimeInstaller) ?? throw new ShellException("The installer is missing. Repair OpenSCCT Unreal.");
            int code = await Shell.Host.Programs.RunInstallerAsync(installer);
            if (UnrealService.VcRuntimeInstalled(code)) return;
            Shell.Log.Write($"The Visual C++ installer ended with {code}");
            throw new ShellException("The Visual C++ runtime was not installed. Allow it at the Windows prompt, then try again.");
        });
        return Ended(result, "The install", () => Shell.Run(() => PlayAsync(check: false)));
    }

    // ---- remove ----------------------------------------------------------------------------------------------------

    public void Remove() => Shell.Run(async () =>
    {
        // Asked of the disk now: what is there decides what may be deleted.
        bool packs = await Task.Run(() => Shell.Unreal.HasMapPacks);
        Chosen chosen = await Shell.Questions.AskAsync("Remove OpenSCCT Unreal?", "The game and the files built for it are deleted. Your settings are kept.",
            [new Answer("Remove OpenSCCT Unreal", ActionStyle.Danger), new Answer(Wording.Cancel)], packs ? "Keep downloaded maps" : null, packs ? "You do not have to download them again later" : null, on: packs);
        if (chosen.Index == 0) RemoveNow(packs && !chosen.Option);
    });

    private void RemoveNow(bool maps) => Shell.Run(async () =>
    {
        WorkResult? result = await Shell.WorkAsync(LauncherProduct.Unreal, "OpenSCCT Unreal is being removed.", new WorkStatus("Removing OpenSCCT Unreal", string.Empty, CanCancel: false), async work =>
        {
            if (await Task.Run(() => Shell.Unreal.IsRunning)) throw new ShellException("Close OpenSCCT Unreal first.");
            UnrealUninstallResult removed = await Task.Run(() => Shell.Unreal.UninstallAsync(maps, null, work.Token), work.Token);
            if (removed.Failures.Count == 0) return;
            Shell.Log.Write("Not removed: " + string.Join(", ", removed.Failures));
            throw new ShellException("Some files are in use and were kept. Close programs that may use them, then try again.");
        });
        if (result?.End == WorkEnd.Done)
        {
            Failure = null;
            // The blade stays until the player turns it off.
            if (Shell.Settings.ShowUnreal is null) Shell.Save(s => s.ShowUnreal = true, quiet: true);
        }

        Tell(result, "OpenSCCT Unreal was removed.", "The removal", () => RemoveNow(maps));
    });
}
