using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using OpenScct.Launcher.Install;
using OpenScct.Launcher.Settings;
using OpenScct.Launcher.Unreal;

namespace OpenScct.Launcher.Shell;

/// <summary>The Settings page. Every change is saved at once.</summary>
internal sealed class SettingsModel(ShellContext shell, GameFlow game, EditorFlow editor, UnrealFlow unreal, RetailFlow retail, Ps2Flow ps2, SteamFolder steam)
{
    private bool _checking;

    public IReadOnlyList<SettingsSection> State()
    {
        bool windows = shell.Platform.IsWindows;
        var sections = new List<SettingsSection> { Launcher(), GameFiles() };
        if (windows) sections.Add(new SettingsSection(Wording.Game, 0, GameOptions()));
        sections.Add(ExtraGames(windows));
        if (windows) sections.Add(new SettingsSection(Wording.Editor, 1, EditorRows()));
        if (shell.Shows(LauncherProduct.Unreal)) sections.Add(new SettingsSection(Wording.Unreal, 1, UnrealRows()));
        if (shell.Shows(LauncherProduct.RetailPc)) sections.Add(new SettingsSection(Wording.RetailPc, 1, retail.Settings()));
        if (shell.Shows(LauncherProduct.Ps2)) sections.Add(new SettingsSection(Wording.Ps2, 1, ps2.Settings()));
        return sections;
    }

    // ---- the launcher ----------------------------------------------------------------------------------------------

    private SettingsSection Launcher()
    {
        LauncherSettings settings = shell.Settings;
        var rows = new List<SettingRow>
        {
            new ToggleRow("Check for updates when the launcher opens", null, settings.CheckOnStart, on => { if (shell.Save(s => s.SetChecks(on)) && on) shell.Checks.Tick(); }),
            new ToggleRow("Offer preview versions", "They come out earlier and may have more faults", settings.IncludePrereleases, on => shell.Run(() => SetPreviewsAsync(on))),
            new ToggleRow("Close the launcher when the game starts", null, settings.CloseOnPlay, on => shell.Save(s => s.CloseOnPlay = on)),
            new ActionRow("Check for updates now", null, new UiAction(_checking ? "Checking" : "Check now", () => shell.Run(CheckNowAsync), Enabled: !_checking)),
            new ActionRow("Launcher folder", "Settings and the log file", new UiAction(Wording.Open, () => shell.OpenFolder(shell.Layout.Root), Icon: ActionIcon.Open)),
        };
        if (shell.Host.ThirdPartyNotices is not null) rows.Add(new ActionRow("Third-party notices", null, new UiAction(Wording.Open, () => shell.Run(ShowNoticesAsync), Icon: ActionIcon.Open)));
        return new SettingsSection("Launcher", 0, rows);
    }

    private async Task SetPreviewsAsync(bool on)
    {
        if (!shell.Save(s => s.SetPreviews(on))) return;
        if (!on)
        {
            // A waiting preview goes. During other work the next look around does it.
            await game.FinishPendingAsync();
            await unreal.FinishPendingAsync();
        }

        // The last answers were for the other choice. Without them nothing wrong is offered.
        (shell.GameCheck, shell.EditorCheck, shell.UnrealCheck) = (null, null, null);
        foreach (CheckList list in new[] { CheckList.Game, CheckList.Editor, CheckList.Unreal }) shell.Checks.Forget(list);
        shell.Invalidate(Part.All);
        if (shell.Settings.CheckOnStart) shell.Checks.Tick();
        else await ReadShownAsync();
    }

    private async Task<IReadOnlyList<CheckOutcome>> ReadShownAsync() => await Task.WhenAll(
        Enum.GetValues<CheckList>().Where(l => LauncherModel.Reads(shell, l)).Select(shell.Checks.ReadAsync));

    private async Task CheckNowAsync()
    {
        _checking = true;
        shell.Invalidate(Part.Settings);
        IReadOnlyList<CheckOutcome> results;
        try { results = await ReadShownAsync(); }
        finally
        {
            _checking = false;
            shell.Invalidate(Part.Settings);
        }

        await shell.RefreshLocalAsync();
        var found = new List<string>();
        if (game.Update is not null || shell.Local is { Game: not null, Files: { Ready: true, Update: not null } }) found.Add(Wording.Game);
        if (editor.Update is not null) found.Add("the Editor");
        if (shell.Shows(LauncherProduct.Unreal) && unreal.Update is not null) found.Add(Wording.Unreal);
        int maps = shell.Local.Maps.Count(m => m.State == Content.MapState.UpdateAvailable);
        if (maps > 0) found.Add(Wording.Maps(maps));
        string? problem = results.Select(r => r.Problem).FirstOrDefault(p => p is not null);
        string text = found.Count > 0 ? "There are updates for " + Wording.List(found) + "." : problem is not null ? string.Empty
            : shell.Local is { Game: null, GameDamaged: false } ? "OpenSCCT is not installed yet."
            : shell.Local.IsReady(LauncherProduct.Game) ? "Everything is up to date." : "There are no updates. OpenSCCT is not ready to play yet.";
        shell.Notices.Show(problem is null ? Severity.Info : Severity.Warning, (text + " " + problem).Trim(), problem is null ? null : new UiAction(Wording.TryAgain, () => shell.Run(CheckNowAsync)));
    }

    private async Task ShowNoticesAsync()
    {
        string file = Path.Combine(shell.Layout.Root, "THIRD-PARTY-NOTICES.txt");
        await Task.Run(() => AtomicFile.WriteAllText(file, shell.Host.ThirdPartyNotices!()));
        shell.OpenLink(new Uri(file).AbsoluteUri);
    }

    // ---- the game --------------------------------------------------------------------------------------------------

    private SettingsSection GameFiles()
    {
        LocalState local = shell.Local;
        bool installed = local.Game is not null, free = shell.Busy is null;
        var rows = new List<SettingRow>
        {
            new ActionRow("Open the game folder", null, new UiAction(Wording.Open, () => shell.OpenFolder(shell.Layout.Versions), Icon: ActionIcon.Open)),
            new ActionRow("Settings and saves", "The game’s own folder", new UiAction(Wording.Open, () => shell.OpenFolder(shell.GameUserData), Icon: ActionIcon.Open)),
            new ActionRow("Check and repair the game", "Replaces damaged program files", new UiAction("Repair", game.Repair, Enabled: (installed || local.GameDamaged) && free)),
            new ActionRow("Download game files again", "When maps, characters or sounds are damaged", new UiAction("Download", game.DownloadAgain, Enabled: installed && free)),
            new ActionRow("Build game files from your Steam copy", "Instead of the download", new UiAction("Build", () => shell.Run(BuildAsync), Enabled: installed && free)),
            new ActionRow("Steam copy of Chaos Theory", local.SteamSource ?? "Not found", new UiAction("Choose", () => shell.Run(steam.ChooseAsync))),
        };
        if (shell.Layout.Platform.IsLinux && local.GamePrevious is { } previous)
            rows.Add(new ActionRow("Use the version before", $"Version {previous}", new UiAction("Go back", game.GoBack, Enabled: free)));
        rows.Add(new ActionRow("Remove the game", "Settings and saves are kept", new UiAction("Remove", game.Remove, Style: ActionStyle.Danger, Enabled: free && (installed || local.GameDamaged || local.Files.Ready || local.Maps.Any(m => m.Pack is not null)))));
        return new SettingsSection("Game files", 0, rows);
    }

    private async Task BuildAsync()
    {
        if (shell.Local.SteamSource is not null || await steam.ChooseAsync()) game.BuildFromSteam();
    }

    private IReadOnlyList<SettingRow> GameOptions()
    {
        var rows = new List<SettingRow>();
        IReadOnlyList<string> monitors = shell.Platform.Monitors();
        if (monitors.Count > 1)
            rows.Add(new ChoiceRow("Monitor", shell.Running.Game.Count + shell.Running.Others.Count > 0 ? "Close the game to change it" : "The screen the game opens on",
                new UiChoice("Monitor", monitors, Math.Clamp(shell.Local.Monitor - 1, 0, monitors.Count - 1), i => shell.Run(() => SetMonitorAsync(i + 1)))));
        string? import = shell.Local.EnhancedImport;
        rows.Add(new ActionRow("Import Enhanced SCCT Versus settings", import switch
        {
            null => "Controls, display, HUD, voice, volumes and gear",
            "" => "Key bindings, volumes and gear are imported when the game starts",
            _ => "Everything from " + import + " is imported when the game starts",
        }, new UiAction("Choose folder", () => shell.Run(ChooseEnhancedAsync))));
        if (import != "") rows.Add(new ActionRow("Import without the Enhanced folder", "Key bindings, volumes and gear only", new UiAction("Import", () => shell.Run(() => SetImportAsync("")))));
        if (import is not null) rows.Add(new ActionRow("Cancel the import", null, new UiAction(Wording.Cancel, () => shell.Run(() => SetImportAsync(null)))));
        return rows;
    }

    private async Task SetMonitorAsync(int monitor)
    {
        await shell.RefreshRunningAsync();
        // The game writes its settings when it closes, over anything changed meanwhile.
        if (shell.Running.Game.Count > 0) shell.Notices.Show(Severity.Info, "Close the game to change its monitor.");
        else if (shell.Running.Others.Count > 0) shell.Notices.Show(Severity.Info, Wording.OtherCopy + " Close it to change the monitor.");
        else await Task.Run(() => GameMonitorSettings.Save(shell.GameUserData, monitor));
        await shell.RefreshLocalAsync();
    }

    private async Task ChooseEnhancedAsync()
    {
        if (await shell.Platform.PickFolderAsync("Choose your Enhanced SCCT Versus folder", null) is not { } folder) return;
        if (await Task.Run(() => EnhancedImportRequest.LooksLikeInstall(folder))) await SetImportAsync(folder);
        else shell.Notices.Show(Severity.Warning, "This folder holds no Enhanced SCCT Versus. Choose the folder that has the System folder in it.", new UiAction("Choose again", () => shell.Run(ChooseEnhancedAsync)));
    }

    private async Task SetImportAsync(string? folder)
    {
        await Task.Run(() => EnhancedImportRequest.Save(shell.GameUserData, folder));
        shell.Notices.Clear();
        await shell.RefreshLocalAsync();
    }

    // ---- extra games -----------------------------------------------------------------------------------------------

    private SettingsSection ExtraGames(bool windows)
    {
        var rows = new List<SettingRow>();
        if (windows) rows.Add(new ToggleRow(Wording.Unreal, $"OpenSCCT in Unreal Engine {OpenScct.Project.UnrealEdition.EngineVersion}", shell.Wanted(LauncherProduct.Unreal), on => Turn(s => s.ShowUnreal = on)));
        rows.Add(new ToggleRow(Wording.RetailPc, "The original game from Steam", shell.Wanted(LauncherProduct.RetailPc), on => Turn(s => s.ShowRetail = on)));
        rows.Add(new ToggleRow(Wording.Ps2, "The original game, played in PCSX2", shell.Wanted(LauncherProduct.Ps2), on => Turn(s => s.ShowPs2 = on)));
        return new SettingsSection("Extra games", 1, rows, "Games you turn on appear on the Play page.");
    }

    private void Turn(Action<LauncherSettings> change)
    {
        if (!shell.Save(change)) return;
        shell.Checks.Tick();
        shell.Run(async () =>
        {
            await shell.RefreshLocalAsync();
            await shell.RefreshRunningAsync();
        });
    }

    // ---- tools and other games -------------------------------------------------------------------------------------

    private IReadOnlyList<SettingRow> EditorRows()
    {
        bool installed = shell.Local.Editor is not null || shell.Local.EditorDamaged;
        string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OpenSCCT Editor");
        return
        [
            new ActionRow("Open the Editor’s folder", null, new UiAction(Wording.Open, () => shell.OpenFolder(shell.Layout.Editor), Icon: ActionIcon.Open, Enabled: installed)),
            new ActionRow("Editor settings and autosaves", null, new UiAction(Wording.Open, () => shell.OpenFolder(data), Icon: ActionIcon.Open)),
            new ActionRow("Remove the Editor", "Your projects are kept", new UiAction("Remove", editor.Remove, Style: ActionStyle.Danger, Enabled: installed && shell.Busy is null)),
        ];
    }

    private IReadOnlyList<SettingRow> UnrealRows()
    {
        LauncherSettings settings = shell.Settings;
        bool installed = shell.Local.Unreal is not null || shell.Local.UnrealDamaged, free = shell.Busy is null;
        var rows = new List<SettingRow>
        {
            new ActionRow("Folder with your own maps", settings.UnrealMapModRoot ?? "Not chosen", new UiAction("Choose", () => shell.Run(ChooseUnrealMapsAsync))),
        };
        if (settings.UnrealMapModRoot is not null) rows.Add(new ToggleRow("Use your own maps", null, settings.UnrealMapModsEnabled, on => shell.Run(() => SetUnrealMapsAsync(settings.UnrealMapModRoot, on))));
        rows.Add(new ActionRow("Open the game folder", null, new UiAction(Wording.Open, () => shell.OpenFolder(shell.Layout.Unreal), Icon: ActionIcon.Open, Enabled: installed)));
        rows.Add(new ActionRow("Open the folder of downloaded maps", null, new UiAction(Wording.Open, () => shell.OpenFolder(shell.Unreal.ShownMapPacks), Icon: ActionIcon.Open, Enabled: installed)));
        rows.Add(new ActionRow("Build the game files again", "When maps, characters or sounds are damaged", new UiAction("Build", unreal.Rebuild, Enabled: shell.Local.Unreal is not null && free)));
        rows.Add(new ActionRow("Remove OpenSCCT Unreal", "You choose whether its maps are kept", new UiAction("Remove", unreal.Remove, Style: ActionStyle.Danger, Enabled: installed && free)));
        return rows;
    }

    private async Task ChooseUnrealMapsAsync()
    {
        if (await shell.Platform.PickFolderAsync("Choose the folder with your own maps", shell.Settings.UnrealMapModRoot) is { } folder) await SetUnrealMapsAsync(folder, true);
    }

    private async Task SetUnrealMapsAsync(string folder, bool on)
    {
        if (on)
        {
            // A folder without maps would keep the game from starting.
            (bool good, string root, string error) = await Task.Run(() =>
            {
                string? content = shell.Unreal.ActiveContentRoot();
                bool ok = UnrealMapMods.TryGetMapRoot(folder, out string found, out string why, content is null ? null : Path.Combine(content, "svmap"));
                return (ok, found, why);
            });
            if (!good)
            {
                shell.Notices.Show(Severity.Warning, error, new UiAction("Choose again", () => shell.Run(ChooseUnrealMapsAsync)));
                shell.Invalidate(Part.Settings);
                return;
            }

            folder = root;
        }

        if (shell.Save(s => (s.UnrealMapModRoot, s.UnrealMapModsEnabled) = (folder, on))) shell.Notices.Clear();
    }
}
