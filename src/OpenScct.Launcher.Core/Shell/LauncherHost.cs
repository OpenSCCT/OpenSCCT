using System;
using System.Net.Http;
using OpenScct.Launcher.Content;
using OpenScct.Launcher.Editor;
using OpenScct.Launcher.Install;
using OpenScct.Launcher.Launch;
using OpenScct.Launcher.Retail;
using OpenScct.Launcher.Unreal;

namespace OpenScct.Launcher.Shell;

/// <summary>What a starter tells the launcher about this PC and this run.</summary>
public sealed class LauncherHost
{
    public required LauncherLayout Layout { get; init; }

    /// <summary>One client for everything. Its own timeout only has to cover the wait for an answer's headers.</summary>
    public required HttpClient Http { get; init; }

    /// <summary>This launcher's version, as "0.9.28".</summary>
    public required string Version { get; init; }

    /// <summary>The running exe, or null when it is unknown. Without it the launcher cannot update itself.</summary>
    public string? Executable { get; init; }

    /// <summary>The game's own folder for settings and saves.</summary>
    public string? GameUserData { get; init; }

    /// <summary>A problem from before the window, such as links that could not be registered.</summary>
    public string? StartProblem { get; init; }

    /// <summary>The text of the third-party notices, or null to leave them out of Settings.</summary>
    public Func<string>? ThirdPartyNotices { get; init; }

    /// <summary>Where a copy of Enhanced SCCT Versus is looked for. Null is the desktop of the player.</summary>
    internal string? Desktop { get; init; }

    /// <summary>Whether a process is the Editor's live bridge, which does not hold map files open. Windows only.</summary>
    public Func<int, bool> IsLiveEditorBridge { get; init; } = _ => false;

    /// <summary>Finds the Steam copy of Chaos Theory.</summary>
    public Func<RetailInstallation?> FindSteam { get; init; } = RetailGame.FindSteam;

    internal TimeProvider Time { get; init; } = TimeProvider.System;

    internal IGameProcessProbe? Games { get; init; }

    internal IPrograms Programs { get; init; } = new SystemPrograms();

    /// <summary>Test hooks: change a service before it is used.</summary>
    internal Action<EditorService>? SetUpEditor { get; init; }

    internal Action<UnrealService>? SetUpUnreal { get; init; }

    internal Action<Update.UpdateService>? SetUpUpdates { get; init; }

    internal Func<LauncherLayout, HttpClient, OpenScct.Maps.ContentStore>? OpenPacks { get; init; }

    internal Func<LauncherLayout, GodotSteamContent>? OpenContent { get; init; }

    /// <summary>Hands a session to a running game.</summary>
    internal Func<string, System.Threading.Tasks.Task<bool>> SendToGame { get; init; } = id => WebJoinPipe.SendAsync(WebJoinPipe.GameName, id);
}

