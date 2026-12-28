using System;
using System.Threading;

namespace OpenScct.Server;

/// <summary>
/// Tells the server once a second that this player is still loading (docs/ONLINE.md, "Travel"). The load itself holds
/// the thread that runs the connection, for more than a minute on a slow PC's first load. It has a thread of its own,
/// since a load can also keep every thread of the pool busy. Nothing is sent once <see cref="Dispose"/> has returned.
/// </summary>
internal sealed class LoadingBeats : IDisposable
{
    private const int IntervalMilliseconds = 1000;

    private readonly object _gate = new();
    private readonly Action _send;
    private bool _stopped;

    public LoadingBeats(Action send)
    {
        _send = send;
        new Thread(Run) { IsBackground = true, Name = "OpenSCCT loading beats" }.Start();
    }

    private void Run()
    {
        lock (_gate)
        {
            while (!_stopped)
            {
                try
                {
                    _send();
                }
                catch (Exception e) when (e is ObjectDisposedException or System.Net.Sockets.SocketException)
                {
                    // The visit's socket closed under this beat.
                    return;
                }

                // Lets go of the gate until the next beat, or until Dispose wakes it.
                Monitor.Wait(_gate, IntervalMilliseconds);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _stopped = true;
            Monitor.PulseAll(_gate);
        }
    }
}
