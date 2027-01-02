using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace OpenScct.Launcher.UI;

/// <summary>Text with a line height in parts of its size. Text that had to be cut shows in full as a tooltip.</summary>
internal class Label : TextBlock
{
    /// <summary>The height of Saira's own line, in parts of the size. Both families share it.</summary>
    private const double NaturalLine = 1.574;

    private double _line = 1.35;
    private bool _tip;

    public Label()
    {
        LineHeight = FontSize * _line;
        TextTrimming = TextTrimming.CharacterEllipsis;
        // Letters such as y reach below a low line.
        ClipToBounds = false;
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    public double Line
    {
        get => _line;
        set { _line = value; LineHeight = FontSize * value; }
    }

    /// <summary>True when the last layout had to cut the text.</summary>
    public bool Cut { get; private set; }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FontSizeProperty) LineHeight = FontSize * _line;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Size size = base.ArrangeOverride(finalSize);
        Cut = false;
        foreach (TextLine line in TextLayout.TextLines)
            if (line.HasCollapsed) Cut = true;
        if (Cut != _tip || Cut && !Equals(ToolTip.GetTip(this), Text))
        {
            ToolTip.SetTip(this, Cut ? Text : null);
            _tip = Cut;
        }

        return size;
    }

    /// <summary>A line lower than the font's own is not centred by the text engine. This puts it back in the middle.</summary>
    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        double spare = Math.Max(0, NaturalLine * FontSize - LineHeight) / 2;
        base.RenderTextLayout(context, origin.WithY(origin.Y - spare));
    }
}

/// <summary>Text that gets smaller until it fits on one line, and wraps at its smallest size.</summary>
internal sealed class FitLabel : Label
{
    public double Largest { get; set; } = 32;

    public double Smallest { get; set; } = 20;

    protected override Size MeasureOverride(Size availableSize)
    {
        double size = Largest;
        if (!double.IsInfinity(availableSize.Width) && !string.IsNullOrEmpty(Text))
        {
            var face = new Typeface(FontFamily, FontStyle, FontWeight);
            using var layout = new TextLayout(Text, face, Largest, Foreground);
            double wanted = layout.WidthIncludingTrailingWhitespace + 1;
            if (wanted > availableSize.Width) size = Math.Max(Smallest, Math.Floor(Largest * availableSize.Width / wanted));
            bool wrap = wanted * size / Largest > availableSize.Width + 0.5;
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
            MaxLines = wrap ? 2 : 1;
        }

        if (FontSize != size) FontSize = size;
        return base.MeasureOverride(availableSize);
    }
}
