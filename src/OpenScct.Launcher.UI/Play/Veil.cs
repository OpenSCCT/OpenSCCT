using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace OpenScct.Launcher.UI.Play;

/// <summary>Darkens the lower part of a blade so that its text stays readable. Pointing at a closed blade thins it.</summary>
internal sealed class Veil : Control
{
    /// <summary>A film fades into the window completely, so that it has no lower edge.</summary>
    public bool Film { get; set; }

    /// <summary>0 closed, 1 open.</summary>
    public double Open
    {
        get;
        set { if (field != value) { field = value; InvalidateVisual(); } }
    }

    /// <summary>0 at rest, 1 under the pointer.</summary>
    public double Lit
    {
        get;
        set { if (field != value) { field = value; InvalidateVisual(); } }
    }

    public override void Render(DrawingContext context)
    {
        var all = new Rect(Bounds.Size);
        if (all.Width <= 0 || all.Height <= 0) return;
        double foot = Math.Min(0.2, 4 / all.Height);
        (double middle, double top) = (Mix(0.48, 0.42, Open), Mix(0.78, 0.82, Open));
        double low, half, high;
        if (Film)
        {
            (low, half, high) = (1, Mix(0.84, 0.86, Open), Mix(0.4, 0.1, Open));
            (half, high) = (Mix(half, 0.73, Lit), Mix(high, 0, Lit));
        }
        else
        {
            double thin = Mix(1, 0.3, Lit);
            (low, half, high) = (Mix(0.94, 0.97, Open) * thin, Mix(0.84, 0.86, Open) * thin, Mix(0.4, 0.12, Open) * thin);
        }

        context.FillRectangle(Shade((0, low), (foot, low), (middle, half), (top, high), (1, high)), all);
        if (Open < 1)
        {
            double height = all.Height * 0.56;
            context.FillRectangle(Shade((0, 0.82 * (1 - Open)), (1, 0)), new Rect(0, all.Height - height, all.Width, height));
        }

        // The last rows are the window's own colour at every scale.
        if (Film) context.FillRectangle(Look.Ink, new Rect(0, all.Height - 3, all.Width, 3));
    }

    private static double Mix(double a, double b, double part) => a + (b - a) * part;

    /// <summary>Ink from the bottom up, thinner by steps.</summary>
    private static LinearGradientBrush Shade(params ReadOnlySpan<(double At, double Alpha)> steps)
    {
        var brush = new LinearGradientBrush { StartPoint = new RelativePoint(0, 1, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 0, RelativeUnit.Relative) };
        foreach ((double at, double alpha) in steps)
            brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(255 * alpha), Look.InkColor.R, Look.InkColor.G, Look.InkColor.B), at));
        return brush;
    }
}
