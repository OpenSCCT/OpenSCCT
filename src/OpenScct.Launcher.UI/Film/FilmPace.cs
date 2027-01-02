using System;
using System.Diagnostics;

namespace OpenScct.Launcher.UI.Film;

/// <summary>
/// Decides how much of the film this computer is asked for. When frames come late for several seconds, only every second one
/// is drawn. When even that is too much, the film stands still. After a while it tries the next better step again, and
/// waits twice as long after every failure.
/// </summary>
internal sealed class FilmPace
{
    /// <summary>Three of these in a row with too many late frames are a step down.</summary>
    private static readonly long Look = Stopwatch.Frequency * 2;

    private static readonly long LongestWait = Stopwatch.Frequency * 1800;

    private long _started = -1, _steady, _wait = Stopwatch.Frequency * 30;
    private int _frames, _late, _bad;

    /// <summary>1 draws every frame, 2 every second one, 0 none at all.</summary>
    public int Step { get; private set; } = 1;

    /// <summary>How long the film stands still before it tries again.</summary>
    public TimeSpan Rest => Stopwatch.GetElapsedTime(0, _wait);

    /// <summary>Forgets what was counted, after a pause that says nothing about the computer.</summary>
    public void Pause() => (_started, _frames, _late, _bad) = (-1, 0, 0, 0);

    /// <summary>The film has stood still long enough.</summary>
    public void Resume()
    {
        Pause();
        Step = 2;
    }

    /// <summary>One frame that should have been drawn.</summary>
    /// <param name="late">It was not, because it came too late or the window had not drawn the one before.</param>
    /// <param name="now">The time, as <see cref="Stopwatch"/> gives it.</param>
    /// <param name="lost">How many frames' time was given up before it, because the film was too far behind.</param>
    public void Add(bool late, long now, int lost = 0)
    {
        if (_started < 0)
        {
            _started = now;
            if (_steady == 0) _steady = now;
        }

        _frames += lost + 1;
        _late += late ? lost + 1 : lost;
        if (now - _started < Look) return;
        // A single hitch is no reason. A quarter of the frames is.
        bool bad = _late * 4 > _frames;
        (_started, _frames, _late) = (now, 0, 0);
        _bad = bad ? _bad + 1 : 0;
        if (bad) _steady = now;
        if (_bad == 3)
        {
            (Step, _bad) = (Step == 1 ? 2 : 0, 0);
            _wait = Math.Min(_wait * 2, LongestWait);
        }
        else if (Step == 2 && now - _steady >= _wait)
        {
            (Step, _steady) = (1, now);
        }
    }
}
