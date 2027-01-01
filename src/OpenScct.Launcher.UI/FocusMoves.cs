using Avalonia.Input;

namespace OpenScct.Launcher.UI;

/// <summary>Moves the focus for the player. The focus line shows only when the last thing they used was the keyboard.</summary>
internal static class FocusMoves
{
    public static bool ByKeyboard { get; set; }

    public static bool TakeFocus(this InputElement control, NavigationMethod method = NavigationMethod.Tab) =>
        control.Focus(ByKeyboard ? method : NavigationMethod.Pointer);
}
