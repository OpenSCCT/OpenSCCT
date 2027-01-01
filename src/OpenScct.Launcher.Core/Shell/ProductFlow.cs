using System;
using System.IO;
using System.Threading.Tasks;
using OpenScct.Launcher.Versioning;

namespace OpenScct.Launcher.Shell;

/// <summary>What the game, the Editor and the Unreal build do alike: their failure, and the look for updates before a start.</summary>
internal abstract class ProductFlow(ShellContext shell, LauncherProduct product, CheckList list)
{
    /// <summary>A slow server never holds a start for longer than this.</summary>
    private static readonly TimeSpan StartCheck = TimeSpan.FromSeconds(5);

    private bool _asking;
    private SemVersion? _noPreview;

    protected ShellContext Shell { get; } = shell;

    protected Failure? Failure { get; set; }

    protected string Name => Wording.Name(product);

    /// <summary>A start is being prepared, so a second click has to do nothing.</summary>
    protected bool Preparing => _asking || Shell.IsStarting(product);

    /// <summary>The newer version that can be installed, or null.</summary>
    public abstract SemVersion? Update { get; }

    protected abstract SemVersion? Installed { get; }

    public abstract void Install();

    protected Situation Now() => new(Shell.Gate.Current is { } work && work.Owner == product ? work : null, Shell.Busy, Shell.BusyFor(product),
        Shell.Running.Of(product).Count > 0, Preparing, Shell.Checks.IsRunning(list), Shell.Checks.Last(list)?.Problem, Failure);

    /// <summary>
    /// Everything that stands before a start, whoever asked for it. True when the installed version may start now. The look
    /// for updates and its question take a while, so everything is asked again after them.
    /// </summary>
    /// <param name="check">Look for an update when the last look is old.</param>
    /// <param name="old">The answer that leaves the update for later.</param>
    protected async Task<bool> MayStartAsync(bool check, string old)
    {
        if (Preparing || !await IsFreeAsync()) return false;
        return !check || await AskForUpdateAsync(old) && await IsFreeAsync();
    }

    /// <summary>A version that waited for its program to close becomes current.</summary>
    public virtual Task FinishPendingAsync() => Task.CompletedTask;

    /// <summary>Nothing runs or works, and the version to start is whole. Otherwise the player hears or sees why.</summary>
    protected async Task<bool> IsFreeAsync()
    {
        await Shell.RefreshRunningAsync();
        await Shell.RefreshLocalAsync();
        if (Shell.Running.Of(product).Count > 0)
        {
            Shell.ShowProgram(product);
            return false;
        }

        if (Shell.BusyFor(product) is { } busy)
        {
            Shell.Notices.Show(Severity.Info, busy);
            return false;
        }

        // The program can have closed since the last look: then the new version starts, not the old one.
        await FinishPendingAsync();
        // The blade says what is wrong and has the button for it.
        return Shell.Local.IsReady(product);
    }

    private async Task<bool> AskForUpdateAsync(string old)
    {
        if (!Shell.Settings.CheckOnStart) return true;
        // An update that is known already is asked about as well: the last look can have ended a moment ago.
        if ((Shell.Checks.IsDue(list) || Shell.Checks.IsRunning(list)) && !await LookAsync()) return true;
        if (Update is not { } update) return true;
        Chosen chosen = await Shell.Questions.AskAsync($"Update {update} is ready", $"Version {Installed} is installed. Do you want to update first?",
            [new Answer(Wording.Update, ActionStyle.Primary), new Answer(old), new Answer(Wording.Cancel)]);
        if (chosen.Index == 0) Install();
        return chosen.Index == 1;
    }

    /// <summary>False when the server was too slow to wait for.</summary>
    private async Task<bool> LookAsync()
    {
        _asking = true;
        Shell.Invalidate(Part.Blades);
        try
        {
            await Shell.Checks.ReadAsync(list).WaitAsync(StartCheck, Shell.Time);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
        finally
        {
            _asking = false;
            Shell.Invalidate(Part.Blades);
        }
    }

    /// <summary>Puts the end of work on the blade.</summary>
    /// <param name="what">What may have stopped: "The update".</param>
    /// <returns>True when it is done.</returns>
    protected bool Ended(WorkResult? result, string what, Action retry, UiAction? extra = null)
    {
        if (result is null) return false;
        Failure = result.End == WorkEnd.Failed ? Failure.From(result, what, retry, extra) : null;
        if (result.End == WorkEnd.Done) Shell.Notices.Clear();
        Shell.Invalidate(Part.Blades);
        return result.End == WorkEnd.Done;
    }

    /// <summary>Tells the end of work that was started on the Settings page.</summary>
    protected void Tell(WorkResult? result, string done, string what, Action retry)
    {
        if (result?.End == WorkEnd.Done)
        {
            // What stopped before is settled by this, whatever page it was started from.
            Failure = null;
            Shell.Invalidate(Part.Blades);
            Shell.Notices.Show(Severity.Info, done);
        }
        else if (result?.End == WorkEnd.Failed)
        {
            Failure failure = Failure.From(result, what, retry);
            Shell.Notices.Show(Severity.Error, $"{failure.Heading}. {failure.Detail}", failure.Retry);
        }
    }

    /// <summary>With previews off, a preview that waits for its program to close is dropped and never becomes current. True when it must not.</summary>
    /// <param name="may">Nothing else changes the product's files. Asked again when it is this one's turn.</param>
    protected async Task<bool> DropPreviewAsync(SemVersion pending, Func<bool, bool> discard, Func<bool> may, string notice)
    {
        // Settings that could not be read say nothing about previews. The player had them on when this one was installed.
        if (Shell.Settings.IncludePrereleases || Shell.Settings.Unread || _noPreview == pending) return false;
        try
        {
            bool? dropped = await Shell.SwitchAsync<bool?>(() => discard(false), may);
            if (dropped is false) _noPreview = pending;
            if (dropped != true) return dropped is null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Shell.Log.Write("The waiting preview could not be removed yet", ex);
            return true;
        }

        Shell.Notices.Clear(notice);
        await Shell.RefreshLocalAsync();
        return true;
    }

    /// <summary>A failed update is settled when nothing newer is left to install.</summary>
    public virtual void Checked()
    {
        if (Failure is null || Update is not null || Installed is null) return;
        Failure = null;
        Shell.Invalidate(Part.Blades);
    }
}
