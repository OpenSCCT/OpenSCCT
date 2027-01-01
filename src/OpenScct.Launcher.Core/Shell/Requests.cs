using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using OpenScct.Launcher.Launch;

namespace OpenScct.Launcher.Shell;

/// <summary>
/// Website links and other starts of the launcher. A link waits while a question is open. It turns the page when it is
/// handled and never later, so it cannot pull the player away from something else.
/// </summary>
internal sealed class Requests(ShellContext shell)
{
    private const string Key = "join";
    private readonly Queue<LauncherRequest> _waiting = [];
    private bool _handling, _playing;

    /// <summary>The session that waits for the game, or null.</summary>
    public string? Joining { get; private set; }

    /// <summary>Starts the game. True looks for updates first. Set once by the model.</summary>
    public Func<bool, Task> Play { get; set; } = _ => Task.CompletedTask;

    public Action<LauncherProduct> Select { get; set; } = _ => { };

    public Action<string> FindMap { get; set; } = _ => { };

    /// <summary>The link that is not done yet, for a launcher that takes over from this one.</summary>
    public LauncherRequest? Open => Joining is { } id ? new LauncherRequest(LauncherRequestKind.Join, id) : _waiting.Count > 0 ? _waiting.Peek() : null;

    public void Add(LauncherRequest request)
    {
        shell.Platform.BringToFront();
        if (request.Kind == LauncherRequestKind.Show) return;
        _waiting.Enqueue(request);
        Next();
    }

    /// <summary>Handles the links that wait, one after another. Called again when a question is answered.</summary>
    public void Next()
    {
        if (_handling || _waiting.Count == 0 || shell.Questions.Open) return;
        _handling = true;
        shell.Run(async () =>
        {
            try
            {
                while (!shell.Questions.Open && _waiting.TryDequeue(out LauncherRequest? request)) await HandleAsync(request);
            }
            finally { _handling = false; }
        });
    }

    private async Task HandleAsync(LauncherRequest request)
    {
        switch (request.Kind)
        {
            case LauncherRequestKind.Join when WebJoinRequest.IsValidServerId(request.Value):
                await JoinAsync(request.Value);
                break;
            case LauncherRequestKind.Map when WebMapRequest.IsValidCode(request.Value):
                FindMap(request.Value);
                break;
            case LauncherRequestKind.UnrealEdition when !shell.Platform.IsWindows:
                shell.Notices.Show(Severity.Info, "OpenSCCT Unreal runs on Windows only.");
                break;
            case LauncherRequestKind.UnrealEdition:
                if (!shell.Wanted(LauncherProduct.Unreal)) shell.Save(s => s.ShowUnreal = true);
                Select(LauncherProduct.Unreal);
                shell.ShowPage(LauncherPage.Play);
                break;
            default:
                shell.Notices.Show(Severity.Warning, "This link is not valid. Open the website and try it again.");
                break;
        }
    }

    private async Task JoinAsync(string id)
    {
        Joining = id;
        await shell.RefreshRunningAsync();
        if (shell.Running.Game.Count > 0)
        {
            await HandOverAsync(id);
            return;
        }

        Select(LauncherProduct.Game);
        shell.ShowPage(LauncherPage.Play);
        // Starting the game answers the link. Until then it can be seen and dismissed.
        Tell("Joining the session from the website.");
        if (shell.BusyFor(LauncherProduct.Game) is not null || !shell.Local.IsReady(LauncherProduct.Game))
        {
            Reword();
            return;
        }

        _playing = true;
        try { await Play(true); }
        finally { _playing = false; }

        shell.Invalidate(0);
    }

    /// <summary>Says what the session waits for now. Called before every change reaches the window.</summary>
    public void Reword()
    {
        // A running game that did not take it has its own words.
        if (Joining is null || shell.Running.Game.Count > 0) return;
        shell.Notices.Reword(Key, _playing || shell.IsStarting(LauncherProduct.Game) ? "Joining the session from the website."
            : shell.Gate.Current is { RemovesGame: true } ? "OpenSCCT is being removed. Install it again to join the session from the website."
            : shell.Gate.Current is { UsesGame: true } ? "You join the session when this is done."
            : shell.Local is { Game: null, GameDamaged: false } ? "Install OpenSCCT to join the session from the website."
            : shell.Local.IsReady(LauncherProduct.Game) ? "The session from the website waits. Choose Join when you are ready."
            : "OpenSCCT has to be made ready before you can join the session.");
    }

    /// <summary>A running game takes the session itself. An old or busy one may not answer.</summary>
    private async Task HandOverAsync(string id)
    {
        if (await shell.Host.SendToGame(id))
        {
            Joined(id);
            shell.ShowProgram(LauncherProduct.Game);
            shell.Platform.Minimise();
        }
        else Tell("The running game did not take the session. Close it, then choose Join.");
    }

    private void Tell(string text)
    {
        shell.Notices.Show(Severity.Info, text, key: Key, dismissed: Forget);
        shell.Invalidate(Part.Blades);
    }

    private void Forget()
    {
        Joining = null;
        shell.Invalidate(Part.Blades);
    }

    /// <summary>The game was started with the session.</summary>
    public void Joined(string id)
    {
        if (Joining != id) return;
        shell.Notices.Clear(Key);
        Forget();
    }

    /// <summary>Work on the game has ended. A session that waited for it goes on, when it went well.</summary>
    public async Task ContinueAsync(bool done)
    {
        if (Joining is not { } id) return;
        if (done && shell.Running.Game.Count > 0)
        {
            await HandOverAsync(id);
            return;
        }

        if (done) await Play(false);
    }
}
