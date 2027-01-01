using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using OpenScct.Launcher.Shell;

namespace OpenScct.Launcher.UI;

/// <summary>A question over the window. Focus stays inside until it is answered, and Escape gives the last answer.</summary>
internal sealed class QuestionView : Panel
{
    private readonly Label _title = new() { FontSize = 28, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap, Line = 1.2 };
    private readonly Label _text = new() { FontSize = 17, Foreground = Look.Note, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), Line = 1.4 };
    private readonly Border _option = new() { Background = Look.Ink, Padding = new Thickness(16, 12), Margin = new Thickness(0, 20, 0, 0) };
    private readonly WrapPanel _answers = new() { ItemSpacing = 12, LineSpacing = 12 };
    private readonly Border _card;
    private readonly Switch _switch = new();
    private readonly Label _optionName = new() { FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly Label _optionAbout = new() { FontSize = 15, Foreground = Look.Quiet, TextWrapping = TextWrapping.Wrap };
    private QuestionState? _question;

    public QuestionView()
    {
        IsVisible = false;
        Background = Look.Brush("#c70a1012");
        var option = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { new StackPanel { Children = { _optionName, _optionAbout }, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center }, _switch } };
        Grid.SetColumn(_switch, 1);
        _option.Child = option;
        var words = new ScrollViewer { Content = new StackPanel { Children = { _title, _text, _option } } };
        var body = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Children = { words, _answers } };
        _answers.Margin = new Thickness(0, 24, 0, 0);
        Grid.SetRow(_answers, 1);
        _card = new Border
        {
            Child = body, Background = Look.PanelSolid, BorderBrush = Look.Edge, BorderThickness = new Thickness(1), Padding = new Thickness(31, 27, 31, 31),
            MaxWidth = 600, Margin = new Thickness(20), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        KeyboardNavigation.SetTabNavigation(_card, KeyboardNavigationMode.Cycle);
        AutomationProperties.SetControlTypeOverride(_card, AutomationControlType.Window);
        AutomationProperties.SetLiveSetting(_title, AutomationLiveSetting.Assertive);
        AutomationProperties.SetHeadingLevel(_title, 1);
        Children.Add(_card);
    }

    public bool Asking => _question is not null;

    /// <summary>True when the window should give the focus back to where it was.</summary>
    public bool Show(QuestionState? question)
    {
        bool fresh = question is not null && (_question is null || _question.Title != question.Title || _question.Text != question.Text);
        bool over = question is null && _question is not null;
        _question = question;
        IsVisible = question is not null;
        if (question is null) return over;
        _title.Text = question.Title;
        _text.Text = question.Text;
        AutomationProperties.SetName(_card, question.Title);
        AutomationProperties.SetHelpText(_card, question.Text);
        _option.IsVisible = question.Option is not null;
        if (question.Option is { } row)
        {
            _switch.Show(row);
            _optionName.Text = row.Name;
            _optionAbout.Text = row.About;
            _optionAbout.IsVisible = row.About is not null;
        }

        bool same = !fresh && _answers.Children.Count == question.Answers.Count &&
            question.Answers.Select((a, i) => ((SmallButton)_answers.Children[i]).Kind == a.Style).All(s => s);
        if (same)
        {
            for (int i = 0; i < question.Answers.Count; i++) ((SmallButton)_answers.Children[i]).Show(question.Answers[i]);
            return false;
        }

        _answers.Children.Clear();
        foreach (UiAction answer in question.Answers)
        {
            SmallButton button = Buttons.Small(answer, 48);
            button.MinWidth = 110;
            button.Padding = new Thickness(20, 4);
            button.Guard();
            _answers.Children.Add(button);
        }

        // Enter must never delete anything by surprise, so a question about a loss starts on the safe answer.
        bool risky = question.Answers.Any(a => a.Style == ActionStyle.Danger);
        Control? first = _answers.Children.Count == 0 ? null : risky ? _answers.Children[^1] : _answers.Children[0];
        Avalonia.Threading.Dispatcher.UIThread.Post(() => first?.Focus(NavigationMethod.Tab), Avalonia.Threading.DispatcherPriority.Loaded);
        return false;
    }

    public void Escape()
    {
        if (_question is { Answers.Count: > 0 } question && question.Answers[^1] is { Enabled: true } last) last.Run();
    }

    /// <summary>Brings the focus back when something outside took it.</summary>
    public void Hold() => (_answers.Children.FirstOrDefault(b => b.IsEffectivelyEnabled))?.Focus(NavigationMethod.Tab);
}
