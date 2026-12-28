using Godot;
using OpenScctGame.Options;

namespace OpenScctGame.Render;

/// <summary>
/// The one place that decides how the main window shows the picture: at the window's own size, or drawn at another size
/// and stretched over the window (or kept in shape, with black bars). Three things ask for the second: the player's
/// fullscreen resolution, the player's aspect ratio, and Reloaded's rule that a round is laid out at 16:9 at most (docs/HUD.md). Godot maps the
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

    /// <summary>The shape the picture is drawn in, width over height, or 0 for the shape of its size.</summary>
    public static float Aspect { get; set; }

    /// <summary>Keep the picture's shape, with black bars, instead of stretching it over the window.</summary>
    public static bool KeepShape { get; set; }

    /// <summary>True while a round's view limits the picture to 16:9 (Render/FaithfulView).</summary>
    public static bool CapWide { get; set; }

    /// <summary>True while a map is drawn in the main window: its size in pixels is the picture's, so nothing scales it.</summary>
    public static bool ShowsMap { get; set; }

    /// <summary>The smallest page the menus are laid out for.</summary>
    private const float MinMenuWidth = 1152f, MinMenuHeight = 648f;

    /// <summary>
    /// How much larger or smaller the menus are drawn for the chosen text size. Larger is no more than leaves them the
    /// smallest page they fit on.
    /// </summary>
    public static float MenuScale(Vector2 picture) =>
        AccessibilityView.TextScale is < 1f and var smaller ? smaller
            : System.Math.Max(1f, System.Math.Min(AccessibilityView.TextScale, System.Math.Min(picture.X / MinMenuWidth, picture.Y / MinMenuHeight)));

    /// <summary>
    /// The scale of a page that grows with the window: as large as <paramref name="reference"/> asks on this screen, times
    /// the chosen text size, no more than leaves it the smallest page the menus fit on. What already enlarges the page (the
    /// window's scaling, a menu around it) is taken off, or a large screen would undo the text size.
    /// </summary>
    public static float PageScale(Control page, Vector2 reference)
    {
        System.ArgumentNullException.ThrowIfNull(page);
        float applied = page.IsInsideTree() ? page.GetGlobalTransform().Scale.X * (page.GetViewport() is Window window ? window.ContentScaleFactor : 1f) : 1f;
        Vector2 picture = page.Size * applied;
        float plain = System.Math.Max(1f, System.Math.Min(picture.X / reference.X, picture.Y / reference.Y));
        float most = System.Math.Min(picture.X / MinMenuWidth, picture.Y / MinMenuHeight);
        float text = AccessibilityView.TextScale;
        float wanted = text < 1f ? plain * text : System.Math.Max(plain, System.Math.Min(plain * text, most));
        return System.Math.Max(System.Math.Min(1f, text), wanted / applied);
    }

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
        if (ScreenSizes.PictureFor(size.X, size.Y, Resolution, CapWide, Aspect) is not { } picture)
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
