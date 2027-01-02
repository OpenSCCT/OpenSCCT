using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using OpenScct.Launcher.Shell;

namespace OpenScct.Launcher.UI;

internal readonly record struct Skin(IBrush? Back, IBrush Fore, IBrush? Edge = null);

/// <summary>A flat button. Every button of the launcher is one of these, with its own colours.</summary>
internal class PushButton : Button
{
    /// <summary>A second click this soon after a button changed its meaning was meant for the old one.</summary>
    public static int GuardMilliseconds { get; set; } = 450;

    /// <summary>A button that is off stays readable, because it often says what the launcher waits for.</summary>
    private static readonly Skin Off = new(Look.Brush("#e626343d"), Look.Quiet, Look.Brush("#4d626b"));

    private readonly List<(Label Label, IBrush Normal, IBrush Lit)> _quiet = new();
    private Border? _frame;
    private Border? _line;
    private long _changed = long.MinValue / 2;
    private UiAction? _action;

    public PushButton(Skin normal, Skin lit, Skin? down = null)
    {
        Normal = normal;
        Lit = lit;
        Down = down ?? lit;
        Cursor = new Cursor(StandardCursorType.Hand);
        HorizontalContentAlignment = HorizontalAlignment.Left;
        VerticalContentAlignment = VerticalAlignment.Center;
        // The line inside the button shows the focus. An outer ring would touch the button next to it.
        FocusAdorner = null;
        ClipToBounds = false;
        Template = new FuncControlTemplate<PushButton>((button, _) => button._frame = new Border
        {
            Child = new Panel
            {
                Children =
                {
                    new ContentPresenter
                    {
                        Name = "PART_ContentPresenter",
                        [!ContentPresenter.ContentProperty] = button[!ContentProperty],
                        [!Layoutable.MarginProperty] = button[!PaddingProperty],
                        [!ContentPresenter.HorizontalContentAlignmentProperty] = button[!HorizontalContentAlignmentProperty],
                        [!ContentPresenter.VerticalContentAlignmentProperty] = button[!VerticalContentAlignmentProperty],
                    },
                    (button._line = new Border { BorderThickness = new Thickness(2), Margin = new Thickness(3), IsHitTestVisible = false, IsVisible = false }),
                },
            },
        });
        Paint();
    }

    protected override Type StyleKeyOverride => typeof(PushButton);

    public Skin Normal { get; set; }

    public Skin Lit { get; set; }

    public Skin Down { get; set; }

    /// <summary>Lights the button on keyboard focus as well as under the pointer.</summary>
    public bool LightOnFocus { get; set; }

    /// <summary>False for a button that marks the choice in another way.</summary>
    public bool LightWhenChosen { get; set; } = true;

    /// <summary>False for a button that shows the focus in its own way. One with a focus adorner has no line either.</summary>
    public bool FocusLine { get; set; } = true;

    public bool KeyboardFocus { get; private set; }

    public bool IsLit => IsEffectivelyEnabled && (IsPointerOver || LightOnFocus && KeyboardFocus);

    /// <summary>Raised after the colours changed.</summary>
    public event Action? Painted;

    /// <summary>Set for one of several buttons of which one is chosen, such as a page or a filter.</summary>
    public bool? Chosen
    {
        get;
        set
        {
            if (field == value) return;
            bool? old = field;
            field = value;
            Paint();
            if (ControlAutomationPeer.FromElement(this) is ChoicePeer peer) peer.Changed(old == true, value == true);
        }
    }

    public UiAction? Action => _action;

    /// <summary>Shows an action. The click always runs the action that is on show.</summary>
    public virtual void Show(UiAction action)
    {
        if (_action is { } old && old.Text != action.Text) Guard();
        _action = action;
        IsEnabled = action.Enabled;
        string name = action.Detail is { Length: > 0 } detail ? $"{action.Text}, {detail}" : action.Text;
        if (AutomationProperties.GetName(this) != name) AutomationProperties.SetName(this, name);
    }

    /// <summary>Ignores clicks for a moment, because what this button does has just changed.</summary>
    public void Guard() => _changed = Environment.TickCount64;

    /// <summary>Takes clicks again at once.</summary>
    public void Release() => _changed = long.MinValue / 2;

    /// <summary>A label whose colour differs from the button's own, and its colour while the button is lit.</summary>
    public Label Quiet(Label label, IBrush normal, IBrush lit)
    {
        _quiet.Add((label, normal, lit));
        label.Foreground = normal;
        return label;
    }

    public void Paint()
    {
        Skin skin = LightWhenChosen && Chosen == true || IsLit ? Lit : Normal;
        if (IsPressed && IsEffectivelyEnabled) skin = Down;
        bool off = !IsEffectivelyEnabled;
        if (off) skin = Off;
        Foreground = skin.Fore;
        bool lit = !ReferenceEquals(skin.Fore, Normal.Fore);
        foreach ((Label label, IBrush normal, IBrush bright) in _quiet) label.Foreground = off ? skin.Fore : lit ? bright : normal;
        if (_frame is not null)
        {
            _frame.Background = skin.Back ?? Brushes.Transparent;
            _frame.BorderBrush = skin.Edge;
            _frame.BorderThickness = new Thickness(Normal.Edge is null ? 0 : 1);
        }

        if (_line is not null)
        {
            _line.IsVisible = KeyboardFocus && FocusLine && FocusAdorner is null;
            _line.BorderBrush = skin.Fore;
        }

        Painted?.Invoke();
    }

    protected override void OnApplyTemplate(Avalonia.Controls.Primitives.TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        Paint();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPointerOverProperty || change.Property == IsPressedProperty || change.Property == IsEffectivelyEnabledProperty)
            Paint();
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        KeyboardFocus = e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional;
        Paint();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        KeyboardFocus = false;
        Paint();
    }

    protected override void OnClick()
    {
        if (Environment.TickCount64 - _changed < GuardMilliseconds) return;
        base.OnClick();
        _action?.Run();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => Chosen is null ? new ButtonAutomationPeer(this) : new ChoicePeer(this);

    private sealed class ChoicePeer(PushButton owner) : ButtonAutomationPeer(owner), ISelectionItemProvider
    {
        public bool IsSelected => ((PushButton)Owner).Chosen == true;

        public ISelectionProvider? SelectionContainer => null;

        public void AddToSelection() => Select();

        public void RemoveFromSelection()
        {
            // One of them is always chosen.
        }

        public void Select() => Invoke();

        public void Changed(bool old, bool now) =>
            RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, old, now);
    }
}

/// <summary>The buttons of the launcher.</summary>
internal static class Buttons
{
    private static readonly Skin PlainSkin = new(Look.Plain, Look.Text, Look.Edge);
    private static readonly Skin PaperSkin = new(Look.Paper, Look.Ink, Look.Paper);
    private static readonly Skin PaperDownSkin = new(Look.PaperDown, Look.Ink, Look.PaperDown);

    public static PushButton Plain() => new(PlainSkin, PaperSkin, PaperDownSkin) { LightOnFocus = true };

    public static PushButton Yellow() => new(new(Look.Yellow, Look.OnYellow), new(Look.YellowHover, Look.OnYellow), new(Look.YellowDown, Look.OnYellow))
    {
        HorizontalContentAlignment = HorizontalAlignment.Center,
    };

    public static PushButton Paper() => new(new(Look.Paper, Look.Ink), new(Look.White, Look.Ink), new(Look.PaperDown, Look.Ink))
    {
        HorizontalContentAlignment = HorizontalAlignment.Center,
    };

    private static PushButton Danger() => new(new(Look.Error, Look.Ink), new(Look.Brush("#ffb3a5"), Look.Ink), new(Look.ErrorDown, Look.Ink));

    /// <summary>A square with a drawing, such as the pause button of the film.</summary>
    public static PushButton Square(Shape shape, string name)
    {
        PushButton button = Plain();
        button.Width = button.Height = 44;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.Content = new Icon(shape);
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        return button;
    }

    /// <summary>One of several, such as a filter or a product.</summary>
    public static PushButton Chip(string text, Action click)
    {
        PushButton chip = Plain();
        chip.LightOnFocus = false;
        chip.Padding = new Thickness(16, 8);
        chip.Chosen = false;
        chip.Content = new Label { Text = text, FontSize = 16, FontWeight = FontWeight.SemiBold, Line = 1.25 };
        AutomationProperties.SetName(chip, text);
        AutomationProperties.SetControlTypeOverride(chip, AutomationControlType.RadioButton);
        chip.Click += (_, _) => click();
        return chip;
    }

    public static void SetText(PushButton chip, string text)
    {
        if (chip.Content is not Label label || label.Text == text) return;
        label.Text = text;
        AutomationProperties.SetName(chip, text);
    }

    /// <summary>A button of ordinary size for strips, lists and questions.</summary>
    public static SmallButton Small(UiAction action, double height = 40)
    {
        PushButton source = action.Style switch { ActionStyle.Primary => Yellow(), ActionStyle.Danger => Danger(), _ => Plain() };
        var button = new SmallButton(source.Normal, source.Lit, source.Down, action.Style) { MinHeight = height, LightOnFocus = action.Style == ActionStyle.Plain };
        button.Show(action);
        return button;
    }
}

/// <summary>A button as wide as its text.</summary>
internal sealed class SmallButton : PushButton
{
    private readonly Label _text = new() { FontSize = 16, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxLines = 2 };
    private readonly Label _detail = new() { FontSize = 15, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center };
    private readonly Icon _icon = new(Shape.None, 16);

    public SmallButton(Skin normal, Skin lit, Skin down, ActionStyle style) : base(normal, lit, down)
    {
        Kind = style;
        Padding = new Thickness(16, 4);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), HorizontalAlignment = HorizontalAlignment.Center };
        Grid.SetColumn(_detail, 1);
        Grid.SetColumn(_icon, 2);
        row.Children.AddRange([_text, _detail, _icon]);
        Content = row;
        HorizontalContentAlignment = HorizontalAlignment.Center;
    }

    public ActionStyle Kind { get; }

    public override void Show(UiAction action)
    {
        base.Show(action);
        _text.Text = action.Text;
        _detail.Text = action.Detail;
        _detail.IsVisible = action.Detail is { Length: > 0 };
        _detail.Margin = new Thickness(10, 0, 0, 0);
        _icon.Shape = Icon.For(action.Icon);
        _icon.IsVisible = _icon.Shape != Shape.None;
        _icon.Margin = new Thickness(10, 0, 0, 0);
    }
}

/// <summary>A wide button beside the main one: a name, a note and a drawing.</summary>
internal sealed class LinkButton : PushButton
{
    private readonly Label _name = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Label _note = new() { FontSize = 15, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center };
    private readonly Icon _icon = new(Shape.Open);

    public LinkButton() : base(new(Look.Plain, Look.Text, Look.Edge), new(Look.Paper, Look.Ink, Look.Paper), new(Look.PaperDown, Look.Ink, Look.PaperDown))
    {
        LightOnFocus = true;
        Padding = new Thickness(19, 0, 15, 0);
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        Quiet(_note, Look.LinkNote, Look.OnPaperQuiet);
        var row = new NameAndNote { Children = { _name, _note, _icon } };
        Content = row;
    }

    public void Size(bool big, bool compact)
    {
        Height = compact ? big ? 52 : 42 : big ? 72 : 48;
        _name.FontSize = compact ? 18 : 20;
        _name.TextWrapping = big && !compact ? TextWrapping.Wrap : TextWrapping.NoWrap;
        _name.MaxLines = big && !compact ? 2 : 1;
    }

    public override void Show(UiAction action)
    {
        base.Show(action);
        _name.Text = action.Text;
        _note.Text = action.Detail;
        _icon.Shape = action.Icon == ActionIcon.None ? Shape.Open : Icon.For(action.Icon);
    }
}

/// <summary>A name on the left, a note and a drawing on the right. The note gives way first, down to half of the width.</summary>
internal sealed class NameAndNote : Avalonia.Controls.Panel
{
    private const double Gap = 12;

    protected override Size MeasureOverride(Size availableSize)
    {
        Control name = Children[0], note = Children[1], icon = Children[2];
        icon.Measure(availableSize);
        double rest = Math.Max(0, availableSize.Width - icon.DesiredSize.Width - Gap);
        note.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        name.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        double noteWidth = note.DesiredSize.Width > 0 ? note.DesiredSize.Width + Gap : 0;
        if (!double.IsInfinity(rest) && name.DesiredSize.Width + noteWidth > rest)
        {
            double share = Math.Min(noteWidth, Math.Max(rest - name.DesiredSize.Width, rest * 0.42));
            note.Measure(new Size(Math.Max(0, share - Gap), availableSize.Height));
            name.Measure(new Size(Math.Max(0, rest - share), availableSize.Height));
            noteWidth = share;
        }

        double width = name.DesiredSize.Width + noteWidth + Gap + icon.DesiredSize.Width;
        return new Size(double.IsInfinity(availableSize.Width) ? width : Math.Min(width, availableSize.Width),
            Math.Max(name.DesiredSize.Height, Math.Max(note.DesiredSize.Height, icon.DesiredSize.Height)));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Control name = Children[0], note = Children[1], icon = Children[2];
        double x = finalSize.Width - icon.DesiredSize.Width;
        icon.Arrange(new Rect(x, 0, icon.DesiredSize.Width, finalSize.Height));
        x -= Gap + note.DesiredSize.Width;
        note.Arrange(new Rect(x, 0, note.DesiredSize.Width, finalSize.Height));
        name.Arrange(new Rect(0, 0, Math.Max(0, Math.Min(name.DesiredSize.Width, x)), finalSize.Height));
        return finalSize;
    }
}
