using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using OpenScct.Launcher.Shell;

namespace OpenScct.Launcher.UI;

/// <summary>An on and off switch. It shows what the launcher says and never flips by itself.</summary>
internal sealed class Switch : ToggleButton
{
    private static readonly IBrush Rim = new ImmutableSolidColorBrush(Color.FromArgb(46, 16, 24, 27));
    private static readonly Color Off = Color.Parse("#5d727b"), On = Color.Parse("#ffd23f");
    private readonly Tween _slide;
    private ToggleRow? _row;

    public Switch()
    {
        Width = 52;
        Height = 30;
        Cursor = new Cursor(StandardCursorType.Hand);
        VerticalAlignment = VerticalAlignment.Center;
        FocusAdorner = Look.Ring();
        ClipToBounds = false;
        _slide = new Tween(this, 0, 180, _ => InvalidateVisual());
    }

    protected override Type StyleKeyOverride => typeof(Switch);

    public void Show(ToggleRow row)
    {
        bool first = _row is null;
        _row = row;
        IsEnabled = row.Enabled;
        Opacity = row.Enabled ? 1 : 0.5;
        IsChecked = row.On;
        _slide.To(row.On ? 1 : 0, first);
        AutomationProperties.SetName(this, row.Name);
        if (row.About is not null) AutomationProperties.SetHelpText(this, row.About);
    }

    protected override void OnClick() => _row?.Set(!_row.On);

    protected override void Toggle() => OnClick();

    public override void Render(DrawingContext context)
    {
        double part = _slide.Value;
        Color back = Color.FromRgb(Mix(Off.R, On.R), Mix(Off.G, On.G), Mix(Off.B, On.B));
        context.DrawRectangle(new ImmutableSolidColorBrush(back), null, new RoundedRect(new Rect(Bounds.Size), 15));
        var knob = new Rect(3 + 22 * part, 3, 24, 24);
        context.DrawRectangle(Look.White, new Pen(Rim), new RoundedRect(knob, 12),
            new BoxShadows(new BoxShadow { OffsetY = 2, Blur = 5, Color = Color.FromArgb(102, 16, 24, 27) }));
        byte Mix(byte a, byte b) => (byte)(a + (b - a) * part);
    }
}
