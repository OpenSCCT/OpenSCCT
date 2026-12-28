using System;
using System.Threading;

namespace OpenScct.Server;

/// <summary>
/// Tells the server once a second that this player is still loading (docs/ONLINE.md, "Travel"), from a timer thread:
/// the load itself holds the thread that runs the connection, for more than a minute on a slow PC's first load.
/// </summary>
internal sealed class LoadingBeats : IDisposable
{
    private const int IntervalMilliseconds = 1000;

    private readonly Timer _timer;

    public LoadingBeats(Action send)
    {
        _timer = new Timer(_ =>
        {
            try
            {
                send();
            }
            catch (ObjectDisposedException)
            {
                // The visit ended while this beat was on its way.
            }
        }, null, 0, IntervalMilliseconds);
    }

    public void Dispose() => _timer.Dispose();
}
