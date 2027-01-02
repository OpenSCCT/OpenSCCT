using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.Update;

namespace OpenScct.Launcher.Shell;

internal enum CheckList { Game, Editor, Unreal, Maps }

/// <param name="Problem">Why the newest list could not be read, in words for the player, or null.</param>
/// <param name="RetryAt">When the server allows the next try.</param>
internal sealed record CheckOutcome(string? Problem, DateTimeOffset? RetryAt = null);

/// <summary>
/// Reads the release lists and the map list beside everything else, at the start and every ten minutes. A failed read is
/// tried again sooner and never counts as done. What is hidden or switched off is not read. For the UI thread.
/// </summary>
internal sealed class CheckScheduler(TimeProvider time, Func<CheckList, bool> shown, Func<bool> automatic,
    Func<CheckList, CancellationToken, Task<CheckOutcome>> read, Action changed) : IDisposable
{
    private static readonly TimeSpan[] Retries = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5), PollSchedule.Interval];

    private sealed class Entry
    {
        public Task<CheckOutcome>? Running;
        public CheckOutcome? Last;
        public long At;
        public TimeSpan Wait;
        public int Failures;
        public bool Again;
    }

    private readonly Dictionary<CheckList, Entry> _lists = Enum.GetValues<CheckList>().ToDictionary(l => l, _ => new Entry());
    private readonly CancellationTokenSource _closing = new();
    private bool _started;

    public bool IsRunning(CheckList list) => _lists[list].Running is not null;

    /// <summary>The answer of the last read, or null before the first.</summary>
    public CheckOutcome? Last(CheckList list) => _lists[list].Last;

    public bool IsDue(CheckList list) => _lists[list] is var e && (e.Last is null || time.GetElapsedTime(e.At) >= e.Wait);

    public void Start()
    {
        _started = true;
        Tick();
    }

    /// <summary>Reads what is due. Ask as often as you like.</summary>
    public void Tick()
    {
        if (!_started || !automatic()) return;
        foreach (CheckList list in _lists.Keys.Where(l => shown(l) && !IsRunning(l) && IsDue(l)).ToList()) _ = ReadAsync(list);
    }

    /// <summary>Reads a list now, or joins the read that is on.</summary>
    public Task<CheckOutcome> ReadAsync(CheckList list)
    {
        Entry entry = _lists[list];
        if (entry.Running is { } running) return running;
        // The entry has to know the read before it can end.
        var result = new TaskCompletionSource<CheckOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        entry.Running = result.Task;
        _ = RunAsync(list, entry, result);
        return result.Task;
    }

    /// <summary>The list has to be read again, such as after a change of the preview setting.</summary>
    public void Forget(CheckList list)
    {
        Entry entry = _lists[list];
        if (entry.Running is not null) entry.Again = true;
        (entry.Last, entry.Failures) = (null, 0);
    }

    private async Task RunAsync(CheckList list, Entry entry, TaskCompletionSource<CheckOutcome> result)
    {
        changed();
        CheckOutcome outcome;
        do
        {
            entry.Again = false;
            outcome = await read(list, _closing.Token);
        }
        while (entry.Again && !_closing.IsCancellationRequested);
        (entry.Last, entry.At, entry.Running) = (outcome, time.GetTimestamp(), null);
        if (outcome.Problem is null) (entry.Failures, entry.Wait) = (0, PollSchedule.Interval);
        else
        {
            entry.Wait = Retries[Math.Min(entry.Failures++, Retries.Length - 1)];
            if (outcome.RetryAt is { } at && at - time.GetUtcNow() is var until && until > entry.Wait) entry.Wait = until;
        }

        result.SetResult(outcome);
        if (!_closing.IsCancellationRequested) changed();
    }

    public void Dispose() => _closing.Cancel();
}
