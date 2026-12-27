using System.Linq;
using Godot;
using OpenScctGame.Chat;
using OpenScctGame.Render;

namespace OpenScctGame.Options;

/// <summary>
/// Accessibility work that belongs to no screen: the menus' size follows the window and the setting, and a control that
/// a screen reader would find nameless gets the name of the label beside it when it takes the focus.
/// </summary>
public sealed partial class AccessibilityRuntime : Node
{
    private Window? _window;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        _window = GetTree().Root;
        _window.SizeChanged += Fit;
        _window.GuiFocusChanged += Name;
        AccessibilityView.Changed += Changed;
        Fit();
    }

    public override void _ExitTree()
    {
        AccessibilityView.Changed -= Changed;
        if (_window is null) return;
        _window.SizeChanged -= Fit;
        _window.GuiFocusChanged -= Name;
    }

    private void Changed()
    {
        Fit();
        if (!AccessibilityView.Current.SpeakChat) ChatSpeech.Stop();
    }

    private void Fit()
    {
        if (_window is not null) WindowPicture.Fit(_window);
    }

    private static new void Name(Control control)
    {
        if (control.AccessibilityName.Length > 0 || SpeaksForItself(control)) return;
        if (NameOf(control) is { Length: > 0 } name) control.AccessibilityName = name;
        if (control.AccessibilityDescription.Length == 0) control.AccessibilityDescription = control.TooltipText;
    }

    // A plain button's text is its name. A list's text is only the chosen entry.
    private static bool SpeaksForItself(Control control) => control is Button { Text.Length: > 0 } and not OptionButton;

    /// <summary>The label before the control, or before the boxes it sits in; else its tooltip.</summary>
    public static string NameOf(Control control)
    {
        Node node = control;
        for (int depth = 0; depth < 4 && node.GetParent() is Control parent; depth++, node = parent)
        {
            for (int i = node.GetIndex() - 1; i >= 0; i--)
            {
                Node before = parent.GetChild(i);
                if (before is Label { Text.Length: > 0 } label) return label.Text;
                if (before is BaseButton or Range or LineEdit) break;
            }

            if (parent is TabContainer or ScrollContainer) break;
        }

        return control is LineEdit { PlaceholderText.Length: > 0 } entry ? entry.PlaceholderText : control.TooltipText.Split('\n').First();
    }
}
