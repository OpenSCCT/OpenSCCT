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
        FitCanvas(this, _responsiveCanvas, ResponsiveReference);
    }

    /// <summary>Scales a canvas with the page that holds it and makes it fill the page. Returns its new size.</summary>
    internal static Vector2 FitCanvas(Control page, Control canvas, Vector2 reference)
    {
        float scale = Render.WindowPicture.PageScale(page, reference);
        Vector2 logical = page.Size / scale;
        ScaleCanvas(canvas, scale);
        if (canvas.Size != logical) canvas.Size = logical;
        return logical;
    }

    internal static void ScaleCanvas(Control canvas, float scale)
    {
        if (canvas.Scale.X == scale) return;
        canvas.Scale = new Vector2(scale, scale);
        // Set again after the scale changed, or children keep sampling at the old one.
        canvas.OversamplingWithScale = OversamplingWithScaleEnum.Disabled;
        canvas.OversamplingWithScale = OversamplingWithScaleEnum.Enabled;
        RedrawSoon(canvas);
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
