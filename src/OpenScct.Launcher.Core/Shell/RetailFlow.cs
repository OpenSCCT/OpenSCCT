using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using OpenScct.Launcher.Retail;
using OpenScct.Launcher.Settings;

namespace OpenScct.Launcher.Shell;

internal sealed record RetailActions(Action PlayVersus, Action PlayCampaign, Action ChooseFolder, Action ChooseMod, Action UseOriginal, Action Show);

internal static class RetailBlade
{
    /// <param name="versus">Versus can be started on this system.</param>
    /// <param name="campaign">The campaign can be started on this system.</param>
    public static BladeState Create(RetailState retail, bool useMod, bool versus, bool campaign, Situation now, RetailActions act)
    {
        bool modded = useMod && retail.Mod is not null;
        UiAction? story = campaign ? new UiAction("Play campaign", act.PlayCampaign, "And co-op", ActionIcon.Play, Enabled: now.BusyPlay is null) : null;
        var blade = new BladeBuilder(LauncherProduct.RetailPc, now, []);
        if (blade.Common("The original game", act.Show) is { } common) return common;
        if (useMod && retail.Mod is null)
            return blade.State("The modded copy is missing", "Its folder was moved or deleted", "Choose folder", act.ChooseMod, status: "Folder missing", severity: Severity.Warning,
                first: [retail.Base is null ? null : new UiAction("Use the original", act.UseOriginal)]);
        if (retail.Base is null && !modded) return blade.State("Not found", "Install it in Steam, or choose its folder", "Choose folder", act.ChooseFolder);
        string heading = modded ? "Modded copy" : retail.InSteam ? "Found in Steam" : "Ready to play";
        string detail = (versus, campaign) switch { (true, true) => "Versus and campaign", (true, false) => "Versus", (false, true) => "Campaign and co-op", _ => "This copy cannot be played here" };
        return versus ? blade.State(heading, detail, "Play Versus", act.PlayVersus, plays: true, first: [story])
            : campaign ? blade.State(heading, detail, "Play campaign", act.PlayCampaign, plays: true)
            : blade.State(heading, detail, "Choose folder", act.ChooseFolder);
    }
}

/// <summary>The original PC game: its Steam copy or another folder, and a separate modded copy.</summary>
internal sealed class RetailFlow(ShellContext shell)
{
    private RetailState Retail => shell.Local.Retail;

    /// <summary>Linux starts the original through Steam, which only knows the campaign.</summary>
    private bool HasVersus => shell.Platform.IsWindows && Retail.Versus is { HasVersus: true };

    private bool HasCampaign => Retail.Campaign is { CampaignExecutable: not null } game && (shell.Platform.IsWindows || RetailGame.IsSame(game, Retail.Steam));

    public BladeState Blade() => RetailBlade.Create(Retail, shell.Settings.Retail.UseMod, HasVersus, HasCampaign,
        new Situation(Running: shell.Running.Retail.Count > 0, Starting: shell.IsStarting(LauncherProduct.RetailPc)),
        new RetailActions(() => Play(versus: true), () => Play(versus: false), ChooseFolder, ChooseMod, () => UseMod(false), () => shell.ShowProgram(LauncherProduct.RetailPc)));

    private void Play(bool versus) => shell.Run(async () =>
    {
        await shell.RefreshRunningAsync();
        if (shell.Running.Retail.Count > 0) shell.ShowProgram(LauncherProduct.RetailPc);
        else if ((versus ? Retail.Versus : Retail.Campaign) is { } install)
            await shell.LaunchAsync(LauncherProduct.RetailPc, () => versus ? RetailGame.CreateStart(install) : RetailGame.CreateCampaignStart(install, Retail.Steam));
        await shell.RefreshLocalAsync();
    });

    public void ChooseFolder() => shell.Run(() => ChooseAsync("Choose the Chaos Theory folder", shell.Settings.Retail.InstallFolder, RetailGame.SetBase));

    public void ChooseMod() => shell.Run(() => ChooseAsync("Choose the folder of your modded copy", shell.Settings.Retail.ModFolder, (p, f) => RetailGame.SetMod(p, f, Retail.Steam)));

    public void UseSteam() => shell.Run(() => SetAsync(p => p.InstallFolder = null));

    public void UseMod(bool on) => shell.Run(() => SetAsync(p => p.UseMod = on));

    public void UseDetected() => shell.Run(async () =>
    {
        if (Retail.Detected is { } found) await SetAsync(p => RetailGame.SetMod(p, found.Folder, Retail.Steam));
    });

    public void ForgetMod() => shell.Run(() => SetAsync(p => (p.UseMod, p.ModFolder) = (false, null)));

    private async Task ChooseAsync(string title, string? start, Action<RetailProfiles, string> set)
    {
        if (await shell.Platform.PickFolderAsync(title, start) is { } folder) await SetAsync(p => set(p, folder));
    }

    private async Task SetAsync(Action<RetailProfiles> change)
    {
        try
        {
            if (!shell.Save(s => change(s.Retail))) return;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            shell.Notices.Show(Severity.Warning, Problems.Text(ex));
            return;
        }

        shell.Notices.Clear();
        await shell.RefreshLocalAsync();
    }

    public IReadOnlyList<SettingRow> Settings()
    {
        RetailProfiles profiles = shell.Settings.Retail;
        var rows = new List<SettingRow> { new ActionRow("Game folder", Retail.Base is null ? "Not found" : Retail.InSteam ? "Found in Steam" : Retail.Base.Folder, new UiAction("Choose", ChooseFolder)) };
        if (profiles.InstallFolder is not null && Retail.Steam is not null && !Retail.InSteam) rows.Add(new ActionRow("Use the Steam copy", Retail.Steam.Folder, new UiAction("Use", UseSteam)));
        if (!shell.Platform.IsWindows) return rows;
        if (profiles.ModFolder is null)
        {
            if (Retail.Detected is { } found) rows.Add(new ActionRow("Play the Enhanced SCCT Versus you have", "Found on your desktop", new UiAction("Use", UseDetected)));
            rows.Add(new ActionRow("Modded copy", "A separate folder with a modded game", new UiAction("Choose", ChooseMod)));
        }
        else
        {
            rows.Add(new ToggleRow("Play the modded copy", Retail.Mod is null ? "Its folder is missing" : Retail.Mod.Folder, profiles.UseMod, UseMod));
            rows.Add(new ActionRow("Modded copy", "Choose another folder", new UiAction("Choose", ChooseMod)));
            rows.Add(new ActionRow("Forget the modded copy", "Its files are kept", new UiAction("Forget", ForgetMod)));
        }

        rows.Add(new ActionRow("Get Enhanced SCCT Versus", "Opens its website", new UiAction("Open", () => shell.OpenLink(RetailGame.EnhancedWebsite + "/releases"), Icon: ActionIcon.Link)));
        rows.Add(new ActionRow("Get SCCT Versus Reloaded", "Opens its website", new UiAction("Open", () => shell.OpenLink(RetailGame.ReloadedWebsite), Icon: ActionIcon.Link)));
        return rows;
    }
}
