using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace OpenScct.Launcher.UI.Film;

/// <summary>
/// The silent flight through the maps behind the OpenSCCT blade. It shows its still picture at once and the film as soon as
/// the first frame is ready. Everything but the drawing happens on a thread of its own, which rests while
/// <see cref="Playing"/> is off and ends when the control leaves the window. A film that cannot be played leaves the still.
/// </summary>
public sealed class FilmView : Control
{
    private const string FilmName = "OpenScct.Launcher.UI.film.ivf", StillName = "OpenScct.Launcher.UI.art.flight.jpg";

    private readonly Func<Stream?> _open;
    private readonly FilmPace _pace = new();
    private readonly Bitmap? _still;
    private FilmPlayer? _player;
    private Bitmap? _last;
    private int _position;
    private bool _attached, _broken;

    public FilmView() : this(() => Resource(FilmName), () => Resource(StillName))
    {
    }

    internal FilmView(Func<Stream?> film, Func<Stream?> still)
    {
        _open = film;
        ClipToBounds = true;
        // The picture is drawn smaller than it is on most screens. Linear is enough for that and the cheapest.
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.LowQuality);
        try
        {
            using Stream? stream = still();
            if (stream is not null) _still = new Bitmap(stream);
        }
        catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException)
        {
            // A missing picture leaves what lies behind the control.
        }
    }

    /// <summary>True while the film should move. The window decides, from the player's choice and from what else goes on.</summary>
    public bool Playing
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            Update();
        }
    }

    /// <summary>What the player has done so far, for the tool that measures it.</summary>
    internal FilmCounts Counts => _player?.Counts ?? default;

    /// <summary>The film could not be played, so only the still is shown.</summary>
    internal bool Broken => _broken;

    /// <summary>The frame of the film that is shown, or -1 for the still.</summary>
    internal int Shown => _player?.Current is not null || _last is not null ? _player?.Position ?? _position : -1;

    public override void Render(DrawingContext context)
    {
        _player?.Taken();
        if ((_player?.Current ?? _last ?? _still) is not { } picture) return;
        double width = Bounds.Width, height = Bounds.Height;
        if (width <= 0 || height <= 0) return;
        Size size = picture.Size;
        double scale = Math.Max(width / size.Width, height / size.Height);
        var part = new Size(width / scale, height / scale);
        context.DrawImage(picture, new Rect(new Point((size.Width - part.Width) / 2, (size.Height - part.Height) / 2), part), new Rect(Bounds.Size));
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        Update();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _attached = false;
        Update();
    }

    private void Update()
    {
        if (!_attached)
        {
            Close();
            return;
        }

        if (Playing && _player is null && !_broken) _player = new FilmPlayer(_open, _position, _pace, InvalidateVisual, Fail);
        if (_player is not null) _player.Playing = Playing;
    }

    /// <summary>Ends the thread and keeps the place in the film and its picture.</summary>
    private void Close()
    {
        if (_player is not { } player) return;
        _player = null;
        _position = player.Position;
        if (player.Close() is not { } picture) return;
        _last?.Dispose();
        _last = picture;
    }

    private void Fail(FilmPlayer player)
    {
        if (player != _player) return;
        _broken = true;
        _player = null;
        player.Close()?.Dispose();
        _last?.Dispose();
        _last = null;
        InvalidateVisual();
    }

    private static Stream? Resource(string name) => typeof(FilmView).Assembly.GetManifestResourceStream(name);
}
