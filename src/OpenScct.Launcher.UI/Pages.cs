using System;
using Avalonia;
using Avalonia.Controls;

namespace OpenScct.Launcher.UI;

internal static class Pages
{
    /// <summary>The space around a page of text, smaller in a small window.</summary>
    public static Thickness Padding(Size size)
    {
        double side = size.Width < 860 ? 24 : 56, top = size.Height < 520 ? 20 : 36;
        return new Thickness(side, top, side, 36);
    }
}

/// <summary>Gives its child the whole width up to a limit, at the left.</summary>
internal sealed class LeftBox(double widest) : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        double height = 0;
        foreach (Control child in Children)
        {
            child.Measure(availableSize.WithWidth(Math.Min(widest, availableSize.Width)));
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(0, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (Control child in Children) child.Arrange(new Rect(0, 0, Math.Min(widest, finalSize.Width), finalSize.Height));
        return finalSize;
    }
}
