using System;
using System.Threading.Tasks;
using OpenScct.Launcher.Versioning;

namespace OpenScct.Launcher.Shell;

/// <summary>What the game, the Editor and the Unreal build do alike: their failure, and the look for updates before a start.</summary>
internal abstract class ProductFlow(ShellContext shell, LauncherProduct product, CheckList list)
{
    /// <summary>A slow server never holds a start for longer than this.</summary>
    private static readonly TimeSpan StartCheck = TimeSpan.FromSeconds(5);

    private bool _asking;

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

    /// <summary>Everything that stands before a start. True when the installed version may start now.</summary>
    /// <param name="check">Look for an update when the last look is old.</param>
    /// <param name="old">The answer that leaves the update for later.</param>
    protected async Task<bool> MayStartAsync(bool check, string old)
    {
        if (Preparing) return false;
        await Shell.RefreshRunningAsync();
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

        return !check || await AskForUpdateAsync(old);
    }

    private async Task<bool> AskForUpdateAsync(string old)
    {
        if (!Shell.Settings.CheckOnStart || !Shell.Checks.IsDue(list) && !Shell.Checks.IsRunning(list)) return true;
        _asking = true;
        Shell.Invalidate(Part.Blades);
        try
        {
            await Shell.Checks.ReadAsync(list).WaitAsync(StartCheck, Shell.Time);
        }
        catch (TimeoutException)
        {
            return true;
        }
        finally
        {
            _asking = false;
            Shell.Invalidate(Part.Blades);
        }

        if (Update is not { } update) return true;
        Chosen chosen = await Shell.Questions.AskAsync($"Update {update} is ready", $"Version {Installed} is installed. Do you want to update first?",
            [new Answer(Wording.Update, ActionStyle.Primary), new Answer(old), new Answer(Wording.Cancel)]);
        if (chosen.Index == 0) Install();
        return chosen.Index == 1;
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
        if (result?.End == WorkEnd.Done) Shell.Notices.Show(Severity.Info, done);
        else if (result?.End == WorkEnd.Failed)
        {
            Failure failure = Failure.From(result, what, retry);
            Shell.Notices.Show(Severity.Error, $"{failure.Heading}. {failure.Detail}", failure.Retry);
        }
    }

    /// <summary>A failed update is settled when nothing newer is left to install.</summary>
    public virtual void Checked()
    {
        if (Failure is null || Update is not null || Installed is null) return;
        Failure = null;
        Shell.Invalidate(Part.Blades);
    }
}
