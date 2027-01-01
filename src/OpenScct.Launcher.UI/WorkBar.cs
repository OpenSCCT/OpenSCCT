using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using OpenScct.Launcher.Shell;

namespace OpenScct.Launcher.UI;

/// <summary>Progress with its percentage inside. The text is dark over the finished part and light over the rest.</summary>
internal sealed class WorkBar : ProgressBar
{
    private bool _ticking;
    private double _phase;
    private bool _stopping;

    static WorkBar()
    {
        AffectsRender<WorkBar>(ValueProperty, IsIndeterminateProperty);
    }

    public WorkBar()
    {
        Minimum = 0;
        Maximum = 100;
        ClipToBounds = true;
        Focusable = false;
    }

    protected override Type StyleKeyOverride => typeof(WorkBar);

    public double TextSize { get; set; } = 32;

    public void Show(WorkState work)
    {
        AutomationProperties.SetName(this, work.Title);
        IsIndeterminate = work.Fraction is null;
        Value = Math.Clamp(work.Fraction ?? 0, 0, 1) * 100;
        if (_stopping != work.Stopping) { _stopping = work.Stopping; InvalidateVisual(); }
        Run();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty) Run();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Run();
    }

    private void Run()
    {
        if (_ticking || !IsIndeterminate || Motion.Reduced || !IsEffectivelyVisible || TopLevel.GetTopLevel(this) is not { } top) return;
        if (top is Window { WindowState: WindowState.Minimized }) return;
        _ticking = true;
        top.RequestAnimationFrame(now =>
        {
            _ticking = false;
            _phase = now.TotalMilliseconds % 1500 / 1500;
            InvalidateVisual();
            Run();
        });
    }

    public override void Render(DrawingContext context)
    {
        var all = new Rect(Bounds.Size);
        context.FillRectangle(Look.Track, all);
        if (IsIndeterminate)
        {
            if (Motion.Reduced) Stripes(context, all);
            else
            {
                double width = all.Width * 0.32;
                context.FillRectangle(Look.Yellow, new Rect(_phase * (all.Width + width) - width, 0, width, all.Height));
            }

            return;
        }

        double done = all.Width * Value / 100;
        string text = $"{(int)Value}%";
        bool write = all.Height >= TextSize;
        if (write) Write(context, text, all, Look.Text);
        using (context.PushClip(new Rect(0, 0, done, all.Height)))
        {
            context.FillRectangle(Look.Yellow, all);
            if (write) Write(context, text, all, Look.OnYellow);
        }
    }

    private void Write(DrawingContext context, string text, Rect all, IBrush ink)
    {
        using var layout = new TextLayout(text, new Typeface(Look.Condensed, FontStyle.Normal, FontWeight.Bold), TextSize, ink);
        layout.Draw(context, new Point(all.Center.X - layout.Width / 2, all.Center.Y - layout.Height / 2));
    }

    private static void Stripes(DrawingContext context, Rect all)
    {
        double step = Math.Max(16, all.Height * 0.6);
        var pen = new Pen(Look.TrackStripe, step * 0.5);
        for (double x = -all.Height; x < all.Width + all.Height; x += step * 1.4)
            context.DrawLine(pen, new Point(x, all.Height + step), new Point(x + all.Height + 2 * step, -step));
    }
}
