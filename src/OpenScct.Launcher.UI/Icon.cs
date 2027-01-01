using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using OpenScct.Launcher.Shell;

namespace OpenScct.Launcher.UI;

internal enum Shape { None, Open, Back, Play, Cancel, Link, Pause, Warning, Info, Logo, Minimise, Maximise, Restore, Close, Tick }

/// <summary>A small drawing in the colour of the text around it.</summary>
internal sealed class Icon : Control
{
    private Shape _shape;
    private IBrush? _ink;

    static Icon()
    {
        AffectsRender<Icon>(TextElement.ForegroundProperty);
    }

    public Icon(Shape shape, double size = 18)
    {
        _shape = shape;
        Width = Height = size;
        IsHitTestVisible = false;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
    }

    public Shape Shape
    {
        get => _shape;
        set { if (_shape != value) { _shape = value; InvalidateVisual(); } }
    }

    /// <summary>Null takes the colour of the text.</summary>
    public IBrush? Ink
    {
        get => _ink;
        set { if (!ReferenceEquals(_ink, value)) { _ink = value; InvalidateVisual(); } }
    }

    public static Shape For(ActionIcon icon) => icon switch
    {
        ActionIcon.Open => Shape.Open,
        ActionIcon.Play => Shape.Play,
        ActionIcon.Cancel => Shape.Cancel,
        ActionIcon.Link => Shape.Link,
        _ => Shape.None,
    };

    public override void Render(DrawingContext context)
    {
        if (_shape == Shape.None) return;
        IBrush ink = _ink ?? TextElement.GetForeground(this) ?? Look.Text;
        (string path, double box, double line, bool fill) = _shape switch
        {
            Shape.Open => ("M6.5 3.5L12 9l-5.5 5.5", 18, 2.2, false),
            Shape.Back => ("M11.5 3.5L6 9l5.5 5.5", 18, 2.2, false),
            Shape.Play => ("M5.5 3.5v11l8.5-5.5z", 18, 2.2, true),
            Shape.Cancel => ("M4 4l10 10M14 4L4 14", 18, 2.2, false),
            Shape.Link => ("M7 3.5H3.5v11h11V11M10 3.5h4.5v4.5M14.5 3.5L8 10", 18, 2, false),
            Shape.Pause => ("M4 3h3.5v12H4zM10.5 3H14v12h-3.5z", 18, 0, true),
            Shape.Warning => ("M9 1.8L17 16H1zM9 6.8v4.2M9 13v.6", 18, 1.8, false),
            Shape.Info => ("M9 1.5A7.5 7.5 0 1 0 9 16.5A7.5 7.5 0 1 0 9 1.5M9 8v5M9 5v.6", 18, 1.8, false),
            Shape.Logo => ("M5 12a7 7 0 1 0 14 0a7 7 0 1 0-14 0M12 1v3M12 20v3M1 12h3M20 12h3M11 12a1 1 0 1 0 2 0a1 1 0 1 0-2 0", 24, 2, false),
            Shape.Minimise => ("M1 6.5h10", 12, 1, false),
            Shape.Maximise => ("M1.5 1.5h9v9h-9z", 12, 1, false),
            Shape.Restore => ("M1.5 3.5h7v7h-7zM3.5 3.5v-2h7v7h-2", 12, 1, false),
            Shape.Close => ("M1.5 1.5l9 9M10.5 1.5l-9 9", 12, 1, false),
            _ => ("M3 9.5l4 4L15 5", 18, 2.4, false),
        };
        Geometry shape = Geometry.Parse(path);
        using (context.PushTransform(Matrix.CreateScale(Bounds.Width / box, Bounds.Height / box)))
            context.DrawGeometry(fill ? ink : null, line > 0 ? new Pen(ink, line) : null, shape);
    }
}
