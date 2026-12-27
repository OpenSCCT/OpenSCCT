using Godot;
using OpenScctGame.Controls;

namespace OpenScctGame.Options;

public partial class PadMenus
{
    private Window? _watched;

    /// <summary>
    /// An open list or dialog is a window of its own, and while it has the focus the controller's events go to it and
    /// not to the main window this node listens on. Godot moves through it with the D-pad and stick, but nothing there
    /// answers A or B: a list opened with the controller could not be chosen from or left. Those come from here.
    /// </summary>
    private void WatchFocusedWindow()
    {
        Window? focused = Window.GetFocusedWindow();
        if (focused is null || focused == GetWindow()) focused = null;
        if (ReferenceEquals(focused, _watched)) return;
        if (_watched is not null && IsInstanceValid(_watched)) _watched.WindowInput -= OnWindowInput;
        _watched = focused;
        if (_watched is not null) _watched.WindowInput += OnWindowInput;
    }

    private void OnWindowInput(InputEvent @event)
    {
        if (@event is not InputEventJoypadButton { Pressed: true } button || _watched is not { Visible: true } window ||
            !SettingsStore.Current.Pad.Enabled || GamepadInput.GameplayActive || ListeningForBinding) return;
        Key key = button.ButtonIndex switch
        {
            JoyButton.A => Key.Enter,
            JoyButton.B or JoyButton.Back => Key.Escape,
            _ => Key.None,
        };
        if (key == Key.None) return;
        s_buttonAt = Time.GetTicksMsec();
        // Not within the window's own event: the key may close it.
        Callable.From(() =>
        {
            if (!IsInstanceValid(window) || !window.Visible) return;
            foreach (bool pressed in new[] { true, false })
                BindingInput.Inject(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed, WindowId = window.GetWindowId() });
        }).CallDeferred();
    }
}
