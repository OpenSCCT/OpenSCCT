using Godot;
using OpenScctGame.Options;

namespace OpenScctGame.Render;

/// <summary>
/// The one place that decides how the main window shows the picture: at the window's own size, or drawn at another size
/// and stretched over the window (or kept in shape, with black bars). Two things ask for the second: the player's
/// fullscreen resolution, and Reloaded's rule that a round is laid out at 16:9 at most (docs/HUD.md). Godot maps the
/// mouse through the same scaling, so menus and clicks agree with what is seen.
/// </summary>
public static class WindowPicture
{
    private static bool s_active;
    private static Window.ContentScaleModeEnum s_oldMode;
    private static Window.ContentScaleAspectEnum s_oldAspect;
    private static Vector2I s_oldSize;

    /// <summary>The fullscreen resolution in force, or null for the screen's own size.</summary>
    public static (int Width, int Height)? Resolution { get; set; }

    /// <summary>Keep the picture's shape, with black bars, instead of stretching it over the window.</summary>
    public static bool KeepShape { get; set; }

    /// <summary>True while a round's view limits the picture to 16:9 (Render/FaithfulView).</summary>
    public static bool CapWide { get; set; }

    /// <summary>True while a map is drawn in the main window: its size in pixels is the picture's, so nothing scales it.</summary>
    public static bool ShowsMap { get; set; }

    /// <summary>The smallest page the menus are laid out for.</summary>
    private const float MinMenuWidth = 1152f, MinMenuHeight = 648f;

    /// <summary>
    /// How much larger the menus are drawn for the chosen text size, no more than leaves them the smallest page they
    /// fit on.
    /// </summary>
    public static float MenuScale(Vector2 picture) =>
        System.Math.Max(1f, System.Math.Min(AccessibilityView.TextScale, System.Math.Min(picture.X / MinMenuWidth, picture.Y / MinMenuHeight)));

    /// <summary>Sets the main window's scaling for what is asked now; does nothing when it already fits.</summary>
    public static void Fit(Window window)
    {
        System.ArgumentNullException.ThrowIfNull(window);
        Vector2I size = window.Size;
        FitPicture(window, size);
        float factor = ShowsMap ? 1f : MenuScale(s_active ? window.ContentScaleSize : size);
        if (window.ContentScaleFactor != factor) window.ContentScaleFactor = factor;
    }

    private static void FitPicture(Window window, Vector2I size)
    {
        if (ScreenSizes.PictureFor(size.X, size.Y, Resolution, CapWide) is not { } picture)
        {
            if (!s_active) return;
            s_active = false;
            window.ContentScaleMode = s_oldMode;
            window.ContentScaleAspect = s_oldAspect;
            window.ContentScaleSize = s_oldSize;
            return;
        }

        if (!s_active)
        {
            s_active = true;
            s_oldMode = window.ContentScaleMode;
            s_oldAspect = window.ContentScaleAspect;
            s_oldSize = window.ContentScaleSize;
        }

        var target = new Vector2I(picture.Width, picture.Height);
        Window.ContentScaleAspectEnum aspect = KeepShape ? Window.ContentScaleAspectEnum.Keep : Window.ContentScaleAspectEnum.Ignore;
        if (window.ContentScaleSize != target || window.ContentScaleAspect != aspect ||
            window.ContentScaleMode != Window.ContentScaleModeEnum.Viewport)
        {
            window.ContentScaleMode = Window.ContentScaleModeEnum.Viewport;
            window.ContentScaleAspect = aspect;
            window.ContentScaleSize = target;
        }
    }
}
