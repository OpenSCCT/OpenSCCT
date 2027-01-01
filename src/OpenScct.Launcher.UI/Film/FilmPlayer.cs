using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace OpenScct.Launcher.UI.Film;

/// <summary>Frames decoded, drawn into a picture, and left out because the computer was late, and the step of <see cref="FilmPace"/>.</summary>
internal readonly record struct FilmCounts(int Decoded, int Shown, int Dropped, int Step);

/// <summary>
/// The thread that decodes the film and hands one picture after the other to the window, at the film's own speed. The film
/// starts again at its end. Frames that come too late are left out, and a computer that stays too slow is asked for less.
/// Only the three pictures that go round are ever kept.
/// </summary>
internal sealed class FilmPlayer
{
    /// <summary>Further behind than this, the film goes on from where it is instead of hurrying.</summary>
    private static readonly long MostLate = Stopwatch.Frequency / 4;

    /// <summary>A window that draws nothing for this long is not seen, behind a locked screen for example. The film then waits for it.</summary>
    private static readonly long Forgotten = Stopwatch.Frequency;

    private readonly Func<Stream?> _open;
    private readonly FilmPace _pace;
    private readonly Action _changed;
    private readonly Action<FilmPlayer> _failed;
    private readonly Lock _lock = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly WriteableBitmap?[] _pictures = new WriteableBitmap?[3];
    private volatile WriteableBitmap? _current;
    private volatile bool _playing, _closed, _forgotten;
    private volatile int _position;
    private int _waiting, _decoded, _shown, _dropped;

    /// <param name="open">Opens the film.</param>
    /// <param name="position">The frame to go on from.</param>
    /// <param name="pace">What is known about this computer's speed.</param>
    /// <param name="changed">Called on the window's thread when there is another picture.</param>
    /// <param name="failed">Called on the window's thread when the film cannot be played.</param>
    public FilmPlayer(Func<Stream?> open, int position, FilmPace pace, Action changed, Action<FilmPlayer> failed)
    {
        (_open, _position, _pace, _changed, _failed) = (open, position, pace, changed, failed);
        new Thread(Run) { Name = "Launcher film", IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
    }

    public bool Playing
    {
        set
        {
            _playing = value;
            _wake.Set();
        }
    }

    /// <summary>The newest picture, or null before the first.</summary>
    public Bitmap? Current => _current;

    /// <summary>The frame of <see cref="Current"/>, or the one playback starts from.</summary>
    public int Position => _position;

    public FilmCounts Counts => new(Volatile.Read(ref _decoded), Volatile.Read(ref _shown), Volatile.Read(ref _dropped), _pace.Step);

    /// <summary>The window has drawn the current picture, so the next one may follow.</summary>
    public void Taken()
    {
        Volatile.Write(ref _waiting, 0);
        if (_forgotten) _wake.Set();
    }

    /// <summary>Ends the thread and frees everything but the current picture, which now belongs to the caller.</summary>
    public Bitmap? Close()
    {
        lock (_lock)
        {
            _closed = true;
            foreach (WriteableBitmap? picture in _pictures)
            {
                if (picture != _current) picture?.Dispose();
            }

            Array.Clear(_pictures);
        }

        _wake.Set();
        return _current;
    }

    /// <summary>The window has not drawn the current picture yet.</summary>
    private bool Undrawn => Volatile.Read(ref _waiting) != 0;

    private void Run()
    {
        try
        {
            using Stream stream = _open() ?? throw new FileNotFoundException("The launcher has no film.");
            using var film = new FilmDecoder(stream);
            using var clock = new FilmClock();
            film.Seek(_position);
            long frame = (long)(Stopwatch.Frequency / film.FramesPerSecond), due = Stopwatch.GetTimestamp(), drawn = due;
            int next = 0;
            bool unseen = false;
            if (_pace.Step == 0) _pace.Resume();
            while (!_closed)
            {
                if (!_playing)
                {
                    _wake.WaitOne();
                    due = drawn = Stopwatch.GetTimestamp();
                    _pace.Pause();
                    continue;
                }

                if (_pace.Step == 0)
                {
                    _ = _wake.WaitOne(_pace.Rest);
                    _pace.Resume();
                    due = drawn = Stopwatch.GetTimestamp();
                    continue;
                }

                if (Undrawn && Stopwatch.GetTimestamp() - drawn > Forgotten)
                {
                    _forgotten = true;
                    if (Undrawn) _wake.WaitOne();
                    _forgotten = false;
                    due = drawn = Stopwatch.GetTimestamp();
                    _pace.Pause();
                    continue;
                }

                film.Next();
                Interlocked.Increment(ref _decoded);
                if (_pace.Step == 2 && (film.Index & 1) != 0)
                {
                    due += frame;
                    continue;
                }

                long now = Stopwatch.GetTimestamp();
                int lost = 0;
                if (now - due > MostLate)
                {
                    lost = (int)((now - due) / (frame * _pace.Step));
                    due = now;
                }

                // Too late, or the window did not draw the last one in a whole frame: this one is not even drawn here.
                bool shown = now - due <= frame && !(unseen && Undrawn) && Show(film, clock, due, ref next);
                if (shown) drawn = due;
                else
                {
                    Interlocked.Increment(ref _dropped);
                    if (Undrawn) clock.WaitUntil(due);
                }

                _pace.Add(!shown, Stopwatch.GetTimestamp(), lost);
                unseen = !shown;
                due += frame;
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or ArgumentException or
            DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or ObjectDisposedException or OutOfMemoryException)
        {
            if (!_closed) Dispatcher.UIThread.Post(() => _failed(this));
        }
    }

    /// <summary>Draws the frame into the picture that has been out of sight longest and hands it over on time.</summary>
    private bool Show(FilmDecoder film, FilmClock clock, long due, ref int next)
    {
        lock (_lock)
        {
            if (_closed) return false;
            WriteableBitmap picture = _pictures[next] ??= new WriteableBitmap(new PixelSize(film.Width, film.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            using ILockedFramebuffer target = picture.Lock();
            film.Draw(target.Address, target.RowBytes);
        }

        clock.WaitUntil(due);
        lock (_lock)
        {
            if (_closed || Undrawn) return false;
            _current = _pictures[next];
            _position = film.Index;
            Volatile.Write(ref _waiting, 1);
        }

        next = (next + 1) % _pictures.Length;
        Interlocked.Increment(ref _shown);
        Dispatcher.UIThread.Post(_changed, DispatcherPriority.Render);
        return true;
    }
}
