using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using OpenScct.Launcher.Shell;

namespace OpenScct.Launcher.UI;

/// <summary>Holds one button for an action that comes and goes, and keeps the same button while its kind stays the same.</summary>
internal sealed class ActionSlot : Decorator
{
    public SmallButton? Button => Child as SmallButton;

    public void Show(UiAction? action, double height = 40)
    {
        IsVisible = action is not null;
        if (action is null) return;
        if (Button is { } button && button.Kind == action.Style) button.Show(action);
        else Child = Buttons.Small(action, height);
    }
}

/// <summary>A result or a problem in words, with what the player can do about it.</summary>
internal sealed class MessageStrip : Border
{
    private readonly Icon _icon = new(Shape.Info, 20) { VerticalAlignment = VerticalAlignment.Center };
    private readonly Label _text = new() { FontSize = 16, FontWeight = FontWeight.Medium, TextWrapping = TextWrapping.Wrap, MaxLines = 5, VerticalAlignment = VerticalAlignment.Center };
    private readonly ActionSlot _action = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly ActionSlot _dismiss = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _grid = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto") };
    private bool _narrow;

    public MessageStrip(Thickness padding)
    {
        Background = Look.PanelSolid;
        Padding = padding;
        IsVisible = false;
        _icon.Margin = new Thickness(0, 0, 14, 0);
        Place();
        _grid.Children.AddRange([_icon, _text, _action, _dismiss]);
        Child = _grid;
        SizeChanged += (_, e) =>
        {
            bool narrow = e.NewSize.Width < 620;
            if (narrow == _narrow) return;
            _narrow = narrow;
            Place();
        };
    }

    public bool HasFocus => _action.IsKeyboardFocusWithin || _dismiss.IsKeyboardFocusWithin;

    public void Show(UiMessage? message)
    {
        IsVisible = message is not null;
        if (message is null) { _text.Text = ""; return; }
        bool quiet = message.Severity == Severity.Info;
        _icon.Shape = quiet ? Shape.Info : Shape.Warning;
        _icon.Ink = message.Severity switch { Severity.Error => Look.Error, Severity.Warning => Look.Yellow, _ => Look.Quiet };
        _text.Foreground = message.Severity == Severity.Error ? Look.Error : Look.Text;
        AutomationProperties.SetLiveSetting(_text, message.Severity == Severity.Error ? AutomationLiveSetting.Assertive : AutomationLiveSetting.Polite);
        _text.Text = message.Text;
        _action.Show(message.Action);
        _dismiss.Show(message.Dismiss);
    }

    private void Place()
    {
        Grid.SetColumn(_text, 1);
        Grid.SetColumnSpan(_text, _narrow ? 3 : 1);
        Grid.SetColumn(_action, _narrow ? 1 : 2);
        Grid.SetRow(_action, _narrow ? 1 : 0);
        Grid.SetColumnSpan(_action, 1);
        Grid.SetColumn(_dismiss, 3);
        Grid.SetRow(_dismiss, _narrow ? 1 : 0);
        _action.HorizontalAlignment = HorizontalAlignment.Left;
        _action.Margin = _narrow ? new Thickness(0, 8, 0, 0) : new Thickness(16, 0, 0, 0);
        _dismiss.Margin = _narrow ? new Thickness(8, 8, 0, 0) : new Thickness(8, 0, 0, 0);
    }
}

/// <summary>Running work on a page that has no main button: what it is, how far it is, and a large Cancel.</summary>
internal sealed class WorkStrip : Border
{
    private readonly Label _title = new() { FontSize = 17, FontWeight = FontWeight.SemiBold };
    private readonly Label _detail = new() { FontSize = 16, Foreground = Look.Note };
    private readonly WorkBar _bar = new() { Height = 48, TextSize = 26, VerticalAlignment = VerticalAlignment.Center };
    private readonly StopButton _stop = new() { Height = 48, FontSize = 26, Width = 190, VerticalAlignment = VerticalAlignment.Center };

    public WorkStrip()
    {
        Background = Look.Panel;
        Padding = new Thickness(14, 12);
        IsVisible = false;
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0), Children = { _title, _detail } };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("2*,3*,Auto"), Children = { words, _bar, _stop } };
        Grid.SetColumn(_bar, 1);
        Grid.SetColumn(_stop, 2);
        _stop.Margin = new Thickness(6, 0, 0, 0);
        Child = grid;
        AutomationProperties.SetLiveSetting(_title, AutomationLiveSetting.Polite);
    }

    public void Show(WorkState? work)
    {
        IsVisible = work is not null;
        if (work is null) return;
        _title.Text = work.Title;
        _detail.Text = work.Detail;
        _bar.Show(work);
        _stop.Show(work);
    }
}

/// <summary>The large Cancel beside a progress.</summary>
internal sealed class StopButton : PushButton
{
    private readonly Label _text = new() { FontFamily = Look.Condensed, FontWeight = FontWeight.Bold, Line = 1, VerticalAlignment = VerticalAlignment.Center };
    private readonly Icon _icon = new(Shape.Cancel, 24);

    public StopButton() : base(new(Look.Paper, Look.Ink), new(Look.White, Look.Ink), new(Look.PaperDown, Look.Ink))
    {
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Center;
        FontSize = 32;
        _text.Margin = new Thickness(12, 0, 0, 0);
        _text.Bind(TextBlock.FontSizeProperty, this.GetObservable(FontSizeProperty));
        Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { _icon, _text } };
    }

    public void Show(WorkState work)
    {
        IsVisible = work.Cancel is not null || work.Stopping;
        if (work.Cancel is { } cancel) base.Show(cancel);
        _text.Text = work.Stopping ? "Stopping" : work.Cancel?.Text;
        _icon.IsVisible = !work.Stopping;
        _text.Margin = new Thickness(work.Stopping ? 0 : 12, 0, 0, 0);
        IsEnabled = !work.Stopping && work.Cancel is { Enabled: true };
        AutomationProperties.SetName(this, work.Stopping ? "Stopping" : $"{work.Cancel?.Text}, {work.Title}");
        Paint();
    }
}
