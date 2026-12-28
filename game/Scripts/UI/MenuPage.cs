using System;
using Godot;

namespace OpenScctGame.UI;

/// <summary>
/// What every menu page shares (docs/MENUS.md): the theme, the canvas that scales with the window, the free mouse pointer and
/// the menu music. The parts of a page come from <see cref="LightPageFrame"/> or are laid out by the page.
/// </summary>
public partial class MenuPage : Control
{
    private Control? _responsiveCanvas;

    /// <summary>Optional page-local logical canvas. Scaling it never changes gameplay or other pages.</summary>
    protected Control PageCanvas => _responsiveCanvas ?? this;

    protected Vector2 LayoutSize => PageCanvas.Size;

    protected void ConfirmLeave(Action leave, bool unsaved = false) => ConfirmBox.Open(this, new ConfirmBox
    {
        Name = "LeaveLobbyConfirmation",
        Question = unsaved ? "Leave the lobby and discard unapplied match settings?" : "Leave the lobby?",
        YesCaption = "Leave lobby", NoCaption = "Stay", Yes = leave,
    });

    /// <summary>Every menu page frees the mouse pointer, however it was reached (a round's end, a disconnect, the In-Game Menu).</summary>
    public override void _EnterTree()
    {
        OpenScctGame.Controls.Pointer.Release();

        // The menu music follows the page on screen (FrontEndAudio).
        OpenScctGame.Audio.FrontEndAudio.Get(GetTree());
    }

    /// <summary>The page's theme and canvas. Call first in _Ready.</summary>
    protected void BuildCanvas(bool responsive)
    {
        Theme = UiStyle.MenuTheme;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        if (!responsive) return;
        _responsiveCanvas = new Control
        {
            Name = "ResponsiveCanvas",
            // Rasterize fonts and SVG icons at the displayed scale instead of enlarging their 720p caches.
            OversamplingWithScale = OversamplingWithScaleEnum.Enabled,
        };
        AddChild(_responsiveCanvas);
        FitResponsiveCanvas();
    }

    protected virtual Vector2 ResponsiveReference => new(1280f, 720f);

    private void FitResponsiveCanvas()
    {
        if (_responsiveCanvas is null) return;
        // Design units scale together on large/high-DPI windows. Small windows reflow instead of shrinking text.
        float scale = Render.WindowPicture.PageScale(this, ResponsiveReference);
        Vector2 logical = Size / scale;
        if (_responsiveCanvas.Scale.X != scale)
        {
            _responsiveCanvas.Scale = new Vector2(scale, scale);
            // Refresh after the transform changes so descendants do not keep sampling at the previous scale.
            _responsiveCanvas.OversamplingWithScale = OversamplingWithScaleEnum.Disabled;
            _responsiveCanvas.OversamplingWithScale = OversamplingWithScaleEnum.Enabled;
            RedrawSoon(_responsiveCanvas);
        }
        if (_responsiveCanvas.Size != logical) _responsiveCanvas.Size = logical;
    }

    /// <summary>
    /// Draws everything under a canvas again over the next frames. Godot drops the letters of a scale nobody uses any more,
    /// and text that was drawn while the scale changed can keep pointing at them: it shows as solid boxes.
    /// </summary>
    internal static async void RedrawSoon(Control canvas)
    {
        for (int frame = 0; frame < 3; frame++)
        {
            if (!IsInstanceValid(canvas) || !canvas.IsInsideTree()) return;
            await canvas.ToSignal(canvas.GetTree(), SceneTree.SignalName.ProcessFrame);
            if (!IsInstanceValid(canvas) || !canvas.IsInsideTree()) return;
            Redraw(canvas);
        }
    }

    private static void Redraw(Node node)
    {
        if (node is CanvasItem item) item.QueueRedraw();
        for (int i = 0; i < node.GetChildCount(true); i++) Redraw(node.GetChild(i, true));
    }

    public override void _Process(double delta) => FitResponsiveCanvas();

    /// <summary>Saves the window's frame as a PNG when <c>SVM_PLAY_SHOTS</c> names a folder (windowed runs only).</summary>
    public static string? Shot(Node node, string label)
    {
        string? folder = System.Environment.GetEnvironmentVariable("SVM_PLAY_SHOTS");
        if (string.IsNullOrWhiteSpace(folder) || DisplayServer.GetName() == "headless" || node.GetViewport() is not { } viewport)
        {
            return null;
        }

        System.IO.Directory.CreateDirectory(folder);
        string file = System.IO.Path.Combine(folder, label + ".png");
        viewport.GetTexture().GetImage().SavePng(file);
        return file;
    }
}
