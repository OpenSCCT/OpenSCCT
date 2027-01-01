using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenScct.Launcher.Update;

/// <summary>
/// The speed of a transfer over its last few seconds. One meter runs across all files of a download, so the number does
/// not vanish or start over between two small files.
/// </summary>
internal sealed class TransferRate(TimeProvider? time = null)
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Slice = TimeSpan.FromMilliseconds(250);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Queue<(long At, long Bytes)> _slices = new();
    private (long At, long Bytes) _open;
    private bool _started;

    public void Add(long bytes)
    {
        long now = _time.GetTimestamp();
        if (!_started || _time.GetElapsedTime(_open.At, now) >= Window)
        {
            // The first bytes, or the first after a pause: the pause is not transfer time.
            _slices.Clear();
            _started = true;
            _open = (now, 0);
        }
        else if (_time.GetElapsedTime(_open.At, now) >= Slice)
        {
            _slices.Enqueue(_open);
            _open = (now, 0);
        }

        _open.Bytes += bytes;
        while (_slices.TryPeek(out (long At, long Bytes) oldest) && _time.GetElapsedTime(oldest.At, now) > Window)
        {
            _slices.Dequeue();
        }
    }

    /// <summary>Bytes a second, or 0 while there is too little to go by.</summary>
    public double BytesPerSecond
    {
        get
        {
            if (_slices.Count < 2)
            {
                return 0;
            }

            // The open slice has only just begun: the finished ones cover the time up to its start.
            double seconds = _time.GetElapsedTime(_slices.Peek().At, _open.At).TotalSeconds;
            return _slices.Sum(s => s.Bytes) / seconds;
        }
    }
}
