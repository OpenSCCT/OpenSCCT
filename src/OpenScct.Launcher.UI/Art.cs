using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace OpenScct.Launcher.UI;

/// <summary>The pictures that come with the launcher.</summary>
internal static class Art
{
    private static readonly ConcurrentDictionary<string, Bitmap?> Loaded = new();

    public static Bitmap? Load(string name) => Loaded.GetOrAdd(name, static name =>
    {
        using Stream? stream = Open("art." + name + ".jpg");
        return stream is null ? null : new Bitmap(stream);
    });

    public static Stream? Open(string name) => typeof(Art).Assembly.GetManifestResourceStream("OpenScct.Launcher.UI." + name);

    /// <summary>Fills the area with the middle of the picture and keeps its shape.</summary>
    public static void Cover(DrawingContext context, Bitmap picture, Rect area)
    {
        if (area.Width <= 0 || area.Height <= 0) return;
        Size size = picture.Size;
        double scale = Math.Max(area.Width / size.Width, area.Height / size.Height);
        var part = new Size(area.Width / scale, area.Height / scale);
        context.DrawImage(picture, new Rect(new Point((size.Width - part.Width) / 2, (size.Height - part.Height) / 2), part), area);
    }
}

/// <summary>A picture that fills its place.</summary>
internal sealed class Picture : Control
{
    public Picture() => RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);

    /// <summary>The pictures that are still being read.</summary>
    public static int Waiting { get; private set; }

    public Bitmap? Source
    {
        get;
        set { if (!ReferenceEquals(field, value)) { field = value; InvalidateVisual(); } }
    }

    /// <summary>Reads one of the launcher's pictures away from the UI thread, so that the window opens sooner.</summary>
    public async void Load(string name)
    {
        Waiting++;
        Source = await Task.Run(() => Art.Load(name));
        Waiting--;
    }

    public override void Render(DrawingContext context)
    {
        if (Source is { } source) Art.Cover(context, source, new Rect(Bounds.Size));
    }
}

/// <summary>A disc, for a game that has no picture of its own.</summary>
internal sealed class Disc : Control
{
    private static readonly IBrush Body = Look.Brush("#2c3f49"), Shine = Look.Brush("#4a626e"), Ring = Look.Brush("#1c2a32");
    private static readonly Geometry Upper = Geometry.Parse("M100 8a92 92 0 0 1 80 46L120 88a23 23 0 0 0-20-11z");
    private static readonly Geometry Lower = Geometry.Parse("M100 192a92 92 0 0 1-80-46l60-34a23 23 0 0 0 20 11z");

    public override void Render(DrawingContext context)
    {
        using var place = context.PushTransform(Matrix.CreateScale(2.1, 2.1) * Matrix.CreateTranslation(Bounds.Width / 2 - 210, -60));
        var middle = new Point(100, 100);
        context.DrawEllipse(Body, null, middle, 92, 92);
        context.DrawGeometry(Shine, null, Upper);
        context.DrawGeometry(Shine, null, Lower);
        context.DrawEllipse(Ring, null, middle, 34, 34);
        context.DrawEllipse(Look.Ink, null, middle, 13, 13);
    }
}
