using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using OpenScct.Launcher.Shell;

namespace OpenScct.Launcher.UI.Maps;

/// <summary>One map. The whole card is a button for its main action, and its menu has the others.</summary>
internal sealed class MapCardView : PushButton
{
    private const double Bar = 5;
    private static readonly Skin Rest = new(Look.Panel, Look.Text), Bright = new(Look.Paper, Look.Ink);
    private readonly MapPictures _pictures;
    private readonly Picture _picture = new();
    private readonly NoPicture _none = new();
    private readonly Border _done = new() { Background = Look.Yellow, HorizontalAlignment = HorizontalAlignment.Left, Height = Bar };
    private readonly Label _title = new() { FontSize = 18, FontWeight = FontWeight.SemiBold };
    private readonly Label _status = new() { FontSize = 15, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center };
    private readonly Icon _problem = new(Shape.Warning, 15) { Margin = new Thickness(0, 0, 6, 0) };
    private readonly Label _verb = new() { FontSize = 15, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _verbBox;
    private readonly Border _mark = new() { BorderBrush = Look.Yellow, BorderThickness = new Thickness(3), IsHitTestVisible = false, IsVisible = false };
    private MapCard? _card;

    public MapCardView(MapPictures pictures) : base(Rest, Bright, new(Look.PaperDown, Look.Ink))
    {
        _pictures = pictures;
        LightOnFocus = true;
        FocusAdorner = Look.Ring();
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        _verbBox = new Border { Child = _verb, Padding = new Thickness(11, 2), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center, MaxWidth = 150 };
        var line = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Height = 30, Children = { _problem, _status, _verbBox } };
        Grid.SetColumn(_status, 1);
        Grid.SetColumn(_verbBox, 2);
        _verbBox.Margin = new Thickness(8, 0, 0, 0);
        var words = new StackPanel { Margin = new Thickness(14, 8, 14, 10), Children = { _title, line } };
        var art = new Panel { Children = { _none, _picture } };
        var track = new Panel { Height = Bar, Children = { _done } };
        Content = new Grid { RowDefinitions = new RowDefinitions($"*,{Bar},Auto"), Children = { art, track, words, _mark } };
        Grid.SetRowSpan(_mark, 3);
        Grid.SetRow(track, 1);
        Grid.SetRow(words, 2);
        Painted += Colour;
        ContextRequested += OnMenu;
        AutomationProperties.SetControlTypeOverride(this, AutomationControlType.ListItem);
    }

    public string Code => _card?.Code ?? "";

    public int Index { get; set; }

    /// <param name="marked">A link asked for this map.</param>
    public void Show(MapCard card, int index, int count, bool marked)
    {
        bool other = _card?.Code != card.Code;
        if (other)
        {
            _picture.Source = null;
            _none.IsVisible = true;
        }
        else if (_card!.State != card.State && card.State == MapCardState.Installed)
        {
            _pictures.Retry(card.Code);
        }

        bool look = other || _card?.State != card.State;
        Index = index;
        _card = card;
        if (look) Load(card.Code);
        // A card whose action is off still takes the focus, so that the arrow keys can pass it.
        Show(card.Main with { Enabled = true });
        // A recycled card shows another map, which is no reason to ignore a click.
        if (other) Release();
        _title.Text = card.Title;
        _status.Text = card.Status;
        _verb.Text = card.Main.Text;
        _verbBox.Opacity = card.Main.Enabled ? 1 : 0.5;
        _problem.IsVisible = card.State == MapCardState.Failed;
        _done.IsVisible = card.State == MapCardState.Working;
        _done.Width = Math.Max(0, Bounds.Width * Math.Clamp(card.Progress, 0, 1));
        string name = $"{card.Main.Text} {card.Title}, {card.Status}";
        if (AutomationProperties.GetName(this) != name) AutomationProperties.SetName(this, name);
        if (ToolTip.GetTip(this) as string != card.Detail) ToolTip.SetTip(this, card.Detail);
        AutomationProperties.SetHelpText(this, card.Detail);
        _mark.IsVisible = marked;
        AutomationProperties.SetPositionInSet(this, index + 1);
        AutomationProperties.SetSizeOfSet(this, count);
        Colour();
    }

    protected override void OnClick()
    {
        if (_card is { Main.Enabled: true }) base.OnClick();
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_card is not null) _done.Width = Math.Max(0, finalSize.Width * Math.Clamp(_card.Progress, 0, 1));
        return base.ArrangeOverride(finalSize);
    }

    private void Load(string code) => _pictures.Get(code, picture =>
    {
        if (Code != code) return;
        _picture.Source = picture;
        _none.IsVisible = picture is null;
    });

    private void Colour()
    {
        bool lit = IsLit, update = _card?.State == MapCardState.UpdateAvailable, failed = _card?.State == MapCardState.Failed;
        _status.Foreground = failed ? lit ? Look.ErrorOnPaper : Look.Error : lit ? Look.OnPaperQuiet : Look.Quiet;
        _problem.Ink = _status.Foreground;
        _verbBox.Background = update ? Look.Yellow : Look.Plain;
        _verbBox.BorderBrush = update ? Look.Yellow : Look.Edge;
        _verb.Foreground = update ? Look.OnYellow : Look.Text;
    }

    private void OnMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (_card is not { More.Count: > 0 } card) return;
        e.Handled = true;
        var menu = new MenuFlyout { Placement = e.TryGetPosition(this, out _) ? PlacementMode.Pointer : PlacementMode.BottomEdgeAlignedLeft };
        foreach (UiAction action in card.More.Prepend(card.Main))
        {
            var item = new MenuItem { Header = new Label { Text = action.Detail is { Length: > 0 } ? $"{action.Text} ({action.Detail})" : action.Text, FontSize = 16 }, IsEnabled = action.Enabled };
            AutomationProperties.SetName(item, action.Text);
            item.Click += (_, _) => action.Run();
            menu.Items.Add(item);
        }

        menu.ShowAt(this);
    }

    /// <summary>Stands in for a map without a picture: a plan grid and the launcher's mark.</summary>
    private sealed class NoPicture : Control
    {
        private static readonly IPen Line = new Pen(Look.Brush("#1f2f38")), Bold = new Pen(Look.Brush("#3b525e"), 2);

        public override void Render(DrawingContext context)
        {
            var all = new Rect(Bounds.Size);
            using var clip = context.PushClip(all);
            context.FillRectangle(Look.Brush("#142027"), all);
            for (double x = all.Center.X % 24; x < all.Width; x += 24) context.DrawLine(Line, new Point(x, 0), new Point(x, all.Height));
            for (double y = all.Center.Y % 24; y < all.Height; y += 24) context.DrawLine(Line, new Point(0, y), new Point(all.Width, y));
            Point middle = all.Center;
            context.DrawEllipse(null, Bold, middle, 26, 26);
            foreach (Vector way in new[] { new Vector(1, 0), new Vector(-1, 0), new Vector(0, 1), new Vector(0, -1) })
                context.DrawLine(Bold, middle + way * 20, middle + way * 38);
        }
    }
}
