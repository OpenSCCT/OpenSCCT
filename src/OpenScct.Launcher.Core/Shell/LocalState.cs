using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenScct.Launcher.Content;
using OpenScct.Launcher.Editor;
using OpenScct.Launcher.Ps2;
using OpenScct.Launcher.Retail;
using OpenScct.Launcher.Unreal;
using OpenScct.Launcher.Versioning;

namespace OpenScct.Launcher.Shell;

/// <summary>The original PC game: where it is, and what of it can be played.</summary>
internal sealed record RetailState(RetailInstallation? Base, RetailInstallation? Campaign, RetailInstallation? Versus, RetailInstallation? Mod, RetailInstallation? Detected)
{
    public RetailInstallation? Steam { get; init; }

    public bool InSteam => RetailGame.IsSame(Base, Steam);
}

/// <summary>What is installed, as the disk said at the last look. The blades are made from it, so drawing them reads nothing.</summary>
internal sealed record LocalState
{
    public SemVersion? Game { get; init; }

    /// <summary>Installed. It becomes current when the game closes.</summary>
    public SemVersion? GamePending { get; init; }

    public SemVersion? GamePrevious { get; init; }

    /// <summary>A version is recorded as installed, and program files of it are missing.</summary>
    public bool GameDamaged { get; init; }

    public GameFilesStatus Files { get; init; } = new(GameFilesSource.None, null, null, null, null, null);

    public EditorInstallation? Editor { get; init; }
    public bool EditorDamaged { get; init; }
    public bool EditorNeedsRecovery { get; init; }

    /// <summary>What the Editor still needs before it can open.</summary>
    public string? EditorMissing { get; init; }

    public UnrealInstallation? Unreal { get; init; }
    public SemVersion? UnrealPending { get; init; }
    public bool UnrealDamaged { get; init; }
    public bool UnrealFilesReady { get; init; }
    public bool UnrealRuntimeMissing { get; init; }

    /// <summary>The Versus folder of the Steam copy that game files can be built from, or null.</summary>
    public string? SteamSource { get; init; }

    public RetailState Retail { get; init; } = new(null, null, null, null, null);
    public Ps2Edition Ps2 { get; init; } = new();
    public IReadOnlyList<MapListing> Maps { get; init; } = [];

    /// <summary>An import of Enhanced settings that waits for the game's next start; empty for the key bindings alone.</summary>
    public string? EnhancedImport { get; init; }

    public int Monitor { get; init; } = 1;

    /// <summary>The installed version can start. Every way to start a product asks this.</summary>
    public bool IsReady(LauncherProduct product) => product switch
    {
        LauncherProduct.Game => !GameDamaged && GodotSteamContent.SupportsClient(Game) && Files.Ready,
        LauncherProduct.Editor => Editor is not null && !EditorDamaged && !EditorNeedsRecovery && EditorMissing is null,
        LauncherProduct.Unreal => Unreal is not null && !UnrealDamaged && UnrealFilesReady,
        _ => true,
    };

    public static LocalState Read(ShellContext shell)
    {
        Settings.LauncherSettings settings = shell.Settings;
        SemVersion? game = shell.Store.Current();
        EditorInstallation? editor = shell.Platform.IsWindows ? shell.Editor.Installed() : null;
        UnrealInstallation? unreal = shell.Platform.IsWindows ? shell.Unreal.Installed() : null;
        RetailInstallation? steam = shell.Host.FindSteam();
        RetailProfiles profiles = settings.Retail;
        return new LocalState
        {
            Game = game,
            GamePending = shell.Store.Pending(),
            GamePrevious = shell.Store.Previous(),
            GameDamaged = game is null ? !string.IsNullOrEmpty(shell.Store.LoadManifest().Current) : shell.Store.IsDamaged(game),
            Files = shell.Content.Status(shell.Index),
            Editor = editor,
            EditorDamaged = shell.Platform.IsWindows && shell.Editor.Damaged,
            EditorNeedsRecovery = shell.Platform.IsWindows && shell.Editor.NeedsRecovery,
            EditorMissing = editor is null ? null : shell.Editor.PrerequisiteProblem(),
            Unreal = unreal,
            UnrealPending = shell.Platform.IsWindows ? shell.Unreal.Pending : null,
            UnrealDamaged = shell.Platform.IsWindows && (unreal is null ? shell.Unreal.Broken : UnrealService.Damage(unreal) is not null),
            UnrealFilesReady = unreal is not null && shell.Unreal.PrerequisiteProblem() is null,
            UnrealRuntimeMissing = unreal is not null && shell.Unreal.VcRuntimeMissing() && shell.Unreal.VcRuntimeInstaller() is not null,
            SteamSource = (RetailGame.Inspect(settings.GodotSteamFolder) is null ? null : GodotSteamContent.FindSource(settings.GodotSteamFolder))
                ?? (steam is null ? null : GodotSteamContent.FindSource(steam.Folder)),
            Retail = new RetailState(RetailGame.Base(profiles, steam), RetailGame.Campaign(profiles, steam), RetailGame.Selected(profiles, steam),
                RetailGame.Inspect(profiles.ModFolder), profiles.ModFolder is null && settings.ShowRetail == true ? FindEnhanced(shell.Host.Desktop ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)) : null) { Steam = steam },
            Ps2 = Ps2Edition.Load(shell.Layout.Root),
            Maps = MapListing.Read(shell.Index, shell.Packs),
            EnhancedImport = Settings.EnhancedImportRequest.Pending(shell.GameUserData),
            Monitor = Settings.GameMonitorSettings.Load(shell.GameUserData),
        };
    }

    /// <summary>The one Enhanced copy on the desktop. With several, the player chooses.</summary>
    private static RetailInstallation? FindEnhanced(string desktop)
    {
        if (!Directory.Exists(desktop)) return null;
        RetailInstallation[] found = Directory.EnumerateDirectories(desktop, "Enhanced SCCT Versus*").Select(RetailGame.Inspect)
            .OfType<RetailInstallation>().Where(g => g.HasReloaded).Take(2).ToArray();
        return found.Length == 1 ? found[0] : null;
    }
}

/// <summary>The programs that run now, by process id.</summary>
internal sealed record RunningState(IReadOnlyList<int> Game, IReadOnlyList<int> Editor, IReadOnlyList<int> Unreal, IReadOnlyList<int> Retail, IReadOnlyList<int> Ps2)
{
    public static RunningState None { get; } = new([], [], [], [], []);

    /// <summary>Copies of OpenSCCT from other folders. They use the same game files, maps and settings.</summary>
    public IReadOnlyList<int> Others { get; init; } = [];

    public IReadOnlyList<int> Of(LauncherProduct product) => product switch
    {
        LauncherProduct.Editor => Editor,
        LauncherProduct.Unreal => Unreal,
        LauncherProduct.RetailPc => Retail,
        LauncherProduct.Ps2 => Ps2,
        _ => Game,
    };

    public bool Same(RunningState other) => Game.SequenceEqual(other.Game) && Others.SequenceEqual(other.Others) && Editor.SequenceEqual(other.Editor) && Unreal.SequenceEqual(other.Unreal)
        && Retail.SequenceEqual(other.Retail) && Ps2.SequenceEqual(other.Ps2);

    /// <summary>A program that reads game or map files.</summary>
    public bool UsesMaps => Game.Count + Editor.Count + Unreal.Count + Others.Count > 0;

    /// <summary>Only another copy is in the way, which has to be named as such.</summary>
    public bool OnlyOthers => Others.Count > 0 && Game.Count + Editor.Count + Unreal.Count == 0;
}
