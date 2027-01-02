using System.Threading.Tasks;
using OpenScct.Launcher.Content;
using OpenScct.Launcher.Retail;

namespace OpenScct.Launcher.Shell;

/// <summary>The Steam copy of Chaos Theory that game files are built from, when it is not found by itself.</summary>
internal sealed class SteamFolder(ShellContext shell)
{
    /// <summary>True when a usable copy is known afterwards.</summary>
    public async Task<bool> ChooseAsync()
    {
        string? folder = await shell.Platform.PickFolderAsync("Choose the Chaos Theory folder in your Steam library", shell.Settings.GodotSteamFolder);
        if (folder is null) return false;
        RetailInstallation? copy = await Task.Run(() => RetailGame.Inspect(folder));
        if (copy is null || await Task.Run(() => GodotSteamContent.FindSource(copy.Folder)) is null)
        {
            shell.Notices.Show(Severity.Warning, "This folder holds no complete Steam copy of Chaos Theory with Versus. Choose the folder that has the Versus folder in it.",
                new UiAction("Choose again", () => shell.Run(ChooseAsync)));
            return false;
        }

        if (!shell.Save(s => s.GodotSteamFolder = copy.Folder)) return false;
        shell.Notices.Clear();
        await shell.RefreshLocalAsync();
        return shell.Local.SteamSource is not null;
    }
}
