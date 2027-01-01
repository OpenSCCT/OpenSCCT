using Godot;

namespace OpenScctGame.Controls;

/// <summary>
/// The one place that takes or frees the mouse pointer. In a test run (<see cref="Detached"/>) the mode is only
/// remembered, so the person at the machine keeps their mouse.
/// </summary>
public static class Pointer
{
    private static Input.MouseModeEnum _requested = Input.MouseModeEnum.Visible;

    /// <summary>True in test runs: the real pointer is never captured or confined.</summary>
    public static bool Detached { get; set; }

    /// <summary>The app's last explicit request, even if native focus loss already changed the actual mode.</summary>
    internal static bool CaptureRequested => _requested == Input.MouseModeEnum.Captured;

    /// <summary>The pointer mode the game asked for (the real one when not detached).</summary>
    public static Input.MouseModeEnum Mode
    {
        get => Detached ? _requested : Input.MouseMode;
        set
        {
            _requested = value;
            if (!Detached)
            {
                Input.MouseMode = value;
            }
        }
    }

    public static bool IsCaptured => Mode == Input.MouseModeEnum.Captured;

    /// <summary>
    /// How far the mouse itself moved. An event's Relative is in picture pixels, which a stretched picture
    /// (Render/WindowPicture) distorts. Events made by tests may carry Relative only.
    /// </summary>
    public static Vector2 Moved(InputEventMouseMotion motion)
    {
        System.ArgumentNullException.ThrowIfNull(motion);
        return motion.ScreenRelative == Vector2.Zero ? motion.Relative : motion.ScreenRelative;
    }

    public static void Capture() => Mode = Input.MouseModeEnum.Captured;

    public static void Release() => Mode = Input.MouseModeEnum.Visible;
}
