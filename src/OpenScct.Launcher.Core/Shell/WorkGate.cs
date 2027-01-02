using System;
using System.Threading;
using System.Threading.Tasks;

namespace OpenScct.Launcher.Shell;

/// <summary>What the player sees of running work. <paramref name="Fraction"/> is null while its size is unknown.</summary>
internal sealed record WorkStatus(string Title, string Detail, double? Fraction = null, bool CanCancel = true)
{
    /// <summary>Bytes of a download, for the message after it ended early.</summary>
    public long Received { get; init; }

    public long Total { get; init; }

    /// <summary>What is said instead of "Stopping" when the stop takes longer.</summary>
    public string? WhileStopping { get; init; }
}

/// <summary>One piece of work that changes files.</summary>
internal sealed class Work
{
    private static readonly TimeSpan Pace = TimeSpan.FromMilliseconds(100);

    private readonly WorkGate _gate;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _lock = new();
    private WorkStatus _latest;
    private long _posted;
    private bool _waiting, _over;

    internal Work(WorkGate gate, LauncherProduct? owner, string cause, WorkStatus first)
    {
        (_gate, Owner, Cause) = (gate, owner, cause);
        Status = _latest = first;
        Started = gate.Time.GetTimestamp();
    }

    /// <summary>The product whose blade shows it, or null for maps.</summary>
    public LauncherProduct? Owner { get; }

    /// <summary>Why other buttons have to wait, as a sentence: "OpenSCCT is being updated."</summary>
    public string Cause { get; }

    /// <summary>Downloads that can step aside for a game or another install, and go on afterwards.</summary>
    public bool CanPause { get; init; }

    /// <summary>The launcher itself is at work, which no page shows as a download.</summary>
    public bool OfLauncher { get; init; }

    /// <summary>It changes files that OpenSCCT itself runs from, whoever owns it.</summary>
    public bool UsesGame { get; set; }

    /// <summary>It takes OpenSCCT off this PC, so nothing can be played after it.</summary>
    public bool RemovesGame { get; init; }

    /// <summary>What is shown now. Changes on the UI thread only.</summary>
    public WorkStatus Status { get; private set; }

    public bool Stopping { get; private set; }

    public long Started { get; }

    public CancellationToken Token => _stop.Token;

    /// <summary>Changes what is shown, from any thread. The reports of one piece of work keep their order.</summary>
    public void Report(WorkStatus status) => Report(_ => status);

    public void Report(Func<WorkStatus, WorkStatus> change)
    {
        lock (_lock)
        {
            if (_over) return;
            WorkStatus next = change(_latest);
            if (next == _latest) return;
            // Bytes come many times a second. A new step is shown at once.
            bool step = next.Title != _latest.Title || next.CanCancel != _latest.CanCancel || (next.Fraction is null) != (_latest.Fraction is null);
            _latest = next;
            if (_waiting || (!step && _posted != 0 && _gate.Time.GetElapsedTime(_posted) < Pace)) return;
            (_waiting, _posted) = (true, _gate.Time.GetTimestamp());
        }

        _gate.Post(Show);
    }

    /// <summary>A new step: the bar starts again, without a length until one is known.</summary>
    public void Phase(string title, string detail = "", bool canCancel = true) => Report(new WorkStatus(title, detail, null, canCancel));

    /// <summary>Shows what the pace held back. On the UI thread.</summary>
    internal void Show()
    {
        WorkStatus latest;
        lock (_lock)
        {
            _waiting = false;
            if (_over) return;
            latest = _latest;
        }

        if (latest == Status) return;
        Status = latest;
        _gate.Notify(whole: false);
    }

    public void Cancel()
    {
        if (Stopping || _over || !Status.CanCancel) return;
        Stopping = true;
        _gate.Notify(whole: true);
        _stop.Cancel();
    }

    internal void End()
    {
        lock (_lock)
        {
            Status = _latest;
            _over = true;
        }
    }
}

internal enum WorkEnd { Done, Stopped, Failed }

internal sealed record WorkResult(WorkEnd End, Exception? Problem, WorkStatus Last);

/// <summary>Lets one piece of work change files at a time. All members are for the UI thread.</summary>
/// <param name="changed">Told of every change: true when work starts, stops or ends, false when it goes on.</param>
internal sealed class WorkGate(TimeProvider time, Action<Action> post, Action<bool> changed)
{
    private TaskCompletionSource? _idle;

    public TimeProvider Time { get; } = time;

    public Work? Current { get; private set; }

    public bool Busy => Current is not null;

    /// <summary>Raised after work has ended and the gate is free.</summary>
    public event Action? Freed;

    internal void Post(Action action) => post(action);

    internal void Notify(bool whole) => changed(whole);

    /// <summary>Runs work, or returns null when other work is on. Expected failures come back in the result.</summary>
    /// <param name="settle">Runs before the gate opens again, so that what the work did is known by then.</param>
    public async Task<WorkResult?> RunAsync(Work work, Func<Work, Task> body, Func<Task> settle)
    {
        if (Busy) return null;
        Current = work;
        _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        changed(true);
        Exception? problem = null;
        try { await body(work); }
        catch (Exception ex) { problem = ex; }
        work.End();
        // A time limit ends with the same exception as the player's Cancel, and nobody pressed anything then.
        WorkEnd end = problem is null ? WorkEnd.Done
            : problem is OperationCanceledException && work.Token.IsCancellationRequested ? WorkEnd.Stopped : WorkEnd.Failed;
        try { await settle(); }
        finally
        {
            Current = null;
            _idle.SetResult();
            changed(true);
            post(() => { if (!Busy) Freed?.Invoke(); });
        }

        return new WorkResult(end, problem, work.Status);
    }

    /// <summary>Waits until no work runs.</summary>
    public Task IdleAsync() => Busy ? _idle!.Task : Task.CompletedTask;
}
