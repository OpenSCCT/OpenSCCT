using System;
using Godot;

namespace OpenScctGame.UI;

/// <summary>The base of every menu page (docs/MENUS.md): theme, scaled canvas, mouse pointer and music.</summary>
public partial class MenuPage : Control
{
    private Control? _responsiveCanvas;

    /// <summary>The page's scaled canvas, or the page itself. Never affects gameplay or other pages.</summary>
    protected Control PageCanvas => _responsiveCanvas ?? this;

    protected Vector2 LayoutSize => PageCanvas.Size;

    protected void ConfirmLeave(Action leave, bool unsaved = false) => ConfirmBox.Open(this, new ConfirmBox
    {
        Name = "LeaveLobbyConfirmation",
        Question = unsaved ? "Leave the lobby and discard unapplied match settings?" : "Leave the lobby?",
        YesCaption = "Leave lobby", NoCaption = "Stay", Yes = leave,
    });

    /// <summary>Frees the mouse pointer, which a round or the In-Game Menu may have left captured.</summary>
    public override void _EnterTree()
    {
        OpenScctGame.Controls.Pointer.Release();

        // Starts the menu music.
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
            // Rasterize fonts and SVG icons at the displayed scale instead of enlarging their 720p versions.
            OversamplingWithScale = OversamplingWithScaleEnum.Enabled,
        };
        AddChild(_responsiveCanvas);
        FitResponsiveCanvas();
    }

    protected virtual Vector2 ResponsiveReference => new(1280f, 720f);

    private void FitResponsiveCanvas()
    {
        if (_responsiveCanvas is null) return;
        // Scale up on large windows. Small windows reflow instead of shrinking the text.
        float scale = Render.WindowPicture.PageScale(this, ResponsiveReference);
        Vector2 logical = Size / scale;
        if (_responsiveCanvas.Scale.X != scale)
        {
            _responsiveCanvas.Scale = new Vector2(scale, scale);
            // Set again after the scale changed, or children keep sampling at the old one.
            _responsiveCanvas.OversamplingWithScale = OversamplingWithScaleEnum.Disabled;
            _responsiveCanvas.OversamplingWithScale = OversamplingWithScaleEnum.Enabled;
            RedrawSoon(_responsiveCanvas);
        }
        if (_responsiveCanvas.Size != logical) _responsiveCanvas.Size = logical;
    }

    /// <summary>
    /// Redraws everything under a canvas over the next frames. Godot drops the glyphs of a scale that is no longer
    /// used. Text drawn while the scale changed can still point at them and shows as solid boxes.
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

    /// <summary>Saves the frame as a PNG when <c>SVM_PLAY_SHOTS</c> names a folder (windowed only).</summary>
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
