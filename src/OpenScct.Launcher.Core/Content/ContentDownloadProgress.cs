using System;
using System.Collections.Generic;
using System.Threading;
using OpenScct.Maps;

namespace OpenScct.Launcher.Content;

public enum ContentStep { Checking, Downloading, Installing }

/// <summary>How far a download of several archives is: the archive at work, and the bytes of all of them.</summary>
/// <param name="Title">The map or pack being fetched.</param>
/// <param name="Number">Its place among <paramref name="Count"/>, from 1.</param>
public sealed record ContentDownloadProgress(ContentStep Step, string Title, int Number, int Count, long Received, long Total, double BytesPerSecond)
{
    /// <summary>How far the archive at work is, from 0 to 1.</summary>
    public double ItemFraction { get; init; }

    public double Fraction => Total > 0 ? Math.Clamp((double)Received / Total, 0, 1) : 0;

    /// <summary>"Downloading Aquarius (3 of 24)".</summary>
    public string Heading
    {
        get
        {
            string verb = Step switch { ContentStep.Checking => "Checking", ContentStep.Installing => "Unpacking", _ => "Downloading" };
            return $"{verb} {Title}" + (Count > 1 ? $" ({Number} of {Count})" : string.Empty);
        }
    }
}

/// <summary>Adds up the archives of one operation: bytes so far, bytes in all and the speed across them.</summary>
internal sealed class DownloadTally(IProgress<ContentDownloadProgress>? target, TimeProvider? time = null)
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(5);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Queue<(long At, long Moved)> _samples = new();
    private string _title = string.Empty;
    private int _number, _waiting;
    private long _finished, _size, _last, _moved, _ahead;

    private long Total => _finished + _size + _ahead;

    /// <summary>What comes after the archive at work.</summary>
    public void Expect(int waiting, long bytes) => (_waiting, _ahead) = (waiting, bytes);

    /// <summary>The next archive. Its reports count on top of the finished ones.</summary>
    public IProgress<PackProgress> Start(string title, long size)
    {
        (_title, _size, _last) = (title, size, -1);
        _number++;
        Report(ContentStep.Downloading, 0);
        return new Inline(OnReport);
    }

    /// <summary>The archive is installed.</summary>
    public void Finish()
    {
        _finished += _size;
        _size = 0;
    }

    /// <summary>The archive did not make it: it leaves the count and the total.</summary>
    public void Drop()
    {
        _size = 0;
        _number--;
    }

    public void Check(string title) => target?.Report(new ContentDownloadProgress(ContentStep.Checking, title, 1, 1, _finished, 0, 0));

    private void OnReport(PackProgress p)
    {
        // The first report of a resumed archive holds what an earlier try received: it is no speed.
        if (!p.Extracting)
        {
            if (_last >= 0 && p.Received > _last) _moved += p.Received - _last;
            _last = p.Received;
            long now = _time.GetTimestamp();
            _samples.Enqueue((now, _moved));
            while (_samples.Count > 2 && _time.GetElapsedTime(_samples.Peek().At, now) > Window) _samples.Dequeue();
        }

        // A map built from sources counts its bytes apart from the size the list gives.
        long share = p.Total > 0 && p.Total != _size ? (long)((double)p.Received / p.Total * _size) : p.Received;
        Report(p.Extracting ? ContentStep.Installing : ContentStep.Downloading, Math.Clamp(share, 0, _size));
    }

    private void Report(ContentStep step, long received) =>
        target?.Report(new ContentDownloadProgress(step, _title, _number, _number + _waiting, _finished + received, Total, Speed())
        {
            ItemFraction = step == ContentStep.Installing ? 1 : _size > 0 ? (double)received / _size : 0,
        });

    private double Speed()
    {
        if (_samples.Count < 2) return 0;
        (long at, long moved) = _samples.Peek();
        double seconds = _time.GetElapsedTime(at).TotalSeconds;
        return seconds >= 0.5 ? (_moved - moved) / seconds : 0;
    }

    private sealed class Inline(Action<PackProgress> report) : IProgress<PackProgress>
    {
        public void Report(PackProgress value) => report(value);
    }
}

/// <summary>
/// Hands reports from a worker to the thread this was made on, until it is disposed. A report that was still on its way
/// then is dropped, so it cannot replace the final message.
/// </summary>
public sealed class UiProgress<T>(Action<T> show) : IProgress<T>, IDisposable
{
    private readonly SynchronizationContext? _thread = SynchronizationContext.Current;
    private volatile bool _over;

    public void Report(T value)
    {
        if (_over) return;
        if (_thread is null) show(value);
        else _thread.Post(_ => { if (!_over) show(value); }, null);
    }

    public void Dispose() => _over = true;
}
