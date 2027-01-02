using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using OpenScct.Launcher.Ps2;

namespace OpenScct.Launcher.Shell;

internal sealed record Ps2Actions(Action ChooseDisc, Action ChooseEmulator, Action ChooseMod, Action UseOriginal, Action Play, Action Show);

internal static class Ps2Blade
{
    public static BladeState Create(Ps2Edition ps2, Situation now, Ps2Actions act)
    {
        var blade = new BladeBuilder(LauncherProduct.Ps2, now, []);
        if (blade.Common("The original game in PCSX2", act.Show) is { } common) return common;
        return ps2.NextAction switch
        {
            Ps2Action.ChooseDisc when ps2.DiscPath is null => blade.State("No disc chosen", "Runs in PCSX2", "Choose disc", act.ChooseDisc),
            Ps2Action.ChooseDisc => blade.State("The disc image is missing", "It was moved or deleted", "Choose disc", act.ChooseDisc, status: "Disc missing", severity: Severity.Warning),
            Ps2Action.ChooseEmulator => blade.State(ps2.EmulatorPath is null ? "PCSX2 isn’t chosen" : "PCSX2 is missing", "The disc is ready. PCSX2 runs it.", "Choose PCSX2", act.ChooseEmulator, status: "PCSX2 needed"),
            Ps2Action.ChooseMod => blade.State("The patched disc is missing", "It was moved or deleted", "Choose disc", act.ChooseMod, status: "Disc missing", severity: Severity.Warning,
                first: [new UiAction("Use the original disc", act.UseOriginal)]),
            _ => blade.State("Ready to play", ps2.ModPath is null ? "Original disc" : "Patched disc", Wording.Play, act.Play, plays: true),
        };
    }
}

/// <summary>The original PS2 game: a disc image and the player's own PCSX2, which keeps its BIOS and saves itself.</summary>
internal sealed class Ps2Flow(ShellContext shell)
{
    private static readonly FileKind Disc = new("PS2 disc image", ["*.iso", "*.ISO"]);

    private Ps2Edition Ps2 => shell.Local.Ps2;

    public BladeState Blade() => Ps2Blade.Create(Ps2, new Situation(Running: shell.Running.Ps2.Count > 0, Starting: shell.IsStarting(LauncherProduct.Ps2)),
        new Ps2Actions(ChooseDisc, ChooseEmulator, ChooseMod, UseOriginal, Play, () => shell.ShowProgram(LauncherProduct.Ps2)));

    private void Play() => shell.Run(async () =>
    {
        await shell.RefreshRunningAsync();
        if (shell.Running.Ps2.Count > 0) shell.ShowProgram(LauncherProduct.Ps2);
        else await shell.LaunchAsync(LauncherProduct.Ps2, Ps2.CreateStartInfo);
        await shell.RefreshLocalAsync();
    });

    public void ChooseDisc() => shell.Run(ChooseDiscAsync);

    private async Task ChooseDiscAsync()
    {
        if (await shell.Platform.PickFileAsync("Choose your disc image", Disc) is { } file) await SetAsync(p => p.WithDisc(file));
    }

    /// <summary>Takes the one disc of the game in a folder. With several, the player chooses.</summary>
    public void ChooseDiscFolder() => shell.Run(async () =>
    {
        if (await shell.Platform.PickFolderAsync("Choose the folder with your disc image", Path.GetDirectoryName(Ps2.DiscPath)) is not { } folder) return;
        string[] found = await Task.Run(() => Directory.EnumerateFiles(folder).Where(f => Path.GetExtension(f).Equals(".iso", StringComparison.OrdinalIgnoreCase)).Where(IsGame).Take(2).ToArray());
        if (found.Length == 1) await SetAsync(p => p.WithDisc(found[0]));
        else if (found.Length == 0) shell.Notices.Show(Severity.Warning, "This folder holds no disc image of Chaos Theory. It has to be an uncompressed .iso file.");
        else await ChooseDiscAsync();
    });

    private static bool IsGame(string path)
    {
        try { return Ps2Disc.ReadSerial(path).Length > 0; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return false; }
    }

    public void ChooseEmulator() => shell.Run(async () =>
    {
        var kind = new FileKind("PCSX2", shell.Platform.IsWindows ? ["*.exe"] : ["*"]);
        if (await shell.Platform.PickFileAsync("Choose PCSX2", kind) is { } file) await SetAsync(p => p.WithEmulator(file));
    });

    public void ChooseMod() => shell.Run(async () =>
    {
        if (await shell.Platform.PickFileAsync("Choose your patched disc image", Disc) is { } file) await SetAsync(p => p.WithMod(file));
    });

    public void UseOriginal() => shell.Run(() => SetAsync(p => p.WithoutMod()));

    private async Task SetAsync(Func<Ps2Edition, Ps2Edition> change)
    {
        try
        {
            Ps2Edition before = Ps2;
            await Task.Run(() => change(before).Save(shell.Layout.Root));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        {
            shell.Log.Write("A PS2 file was not accepted", ex);
            shell.Notices.Show(Severity.Warning, Problems.Text(ex));
            return;
        }

        shell.Notices.Clear();
        await shell.RefreshLocalAsync();
    }

    public IReadOnlyList<SettingRow> Settings()
    {
        var rows = new List<SettingRow>
        {
            new ActionRow("Disc image", Ps2.DiscPath ?? "Not chosen", new UiAction("Choose", ChooseDisc)),
            new ActionRow("Find the disc in a folder", "Takes the disc image of Chaos Theory in it", new UiAction("Choose", ChooseDiscFolder)),
            new ActionRow("PCSX2", Ps2.EmulatorPath ?? "Not chosen", new UiAction("Choose", ChooseEmulator)),
        };
        if (Ps2.DiscPath is not null) rows.Add(new ActionRow("Patched disc", Ps2.ModPath ?? "A patched copy of the same disc", new UiAction("Choose", ChooseMod)));
        if (Ps2.ModPath is not null) rows.Add(new ActionRow("Use the original disc", "The patched copy is kept", new UiAction("Use", UseOriginal)));
        return rows;
    }
}
