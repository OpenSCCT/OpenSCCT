using System;
using System.Collections.Generic;
using Godot;
using OpenScct.Project;
using OpenScctGame.Options;
using OpenScctGame.Play;

namespace OpenScctGame.UI;

/// <summary>A local help page over the current screen. Opening it never replaces or leaves a session.</summary>
public partial class HelpFeedbackScreen : MenuPage
{
    private readonly Dictionary<Control, FocusModeEnum> _backgroundFocus = new();
    private Control? _returnFocus;
    private ProjectLinkActions? _actions;
    private Label? _message;
    private LineEdit? _url;
    private bool _closed;
    private int _initialLayoutFrames = 4;
    private SceneTree? _tree;
    private Viewport? _viewport;
    private Button? _firstAction;
    private TextureRect? _screenshotPreview;
    private Label? _screenshotStatus;
    private bool _capturingScreenshot;
    internal string? ScreenshotFolder { get; set; }
    internal string? ScreenshotFile { get; private set; }
    private Button? _showScreenshot;

    internal ReportContext Context { get; init; } = new() { Source = ReportSource.Game };
    internal ProjectLinkActions? Actions { get; init; }
    internal Action? Closed { get; init; }
    internal bool MatchContinues { get; init; }

    internal static HelpFeedbackScreen? Open(Node parent, Control? returnFocus = null, ReportContext? context = null,
        ProjectLinkActions? actions = null, Action? closed = null, bool? matchContinues = null)
    {
        if (parent.GetNodeOrNull<HelpFeedbackScreen>("HelpFeedback") is { } existing && !existing.IsQueuedForDeletion())
            return existing;
        ReportContext report = context ?? GameReportContext.Capture(parent.GetTree());
        var screen = new HelpFeedbackScreen
        {
            Name = "HelpFeedback", _returnFocus = returnFocus ?? parent.GetViewport().GuiGetFocusOwner(),
            Context = report, Actions = actions, Closed = closed,
            MatchContinues = matchContinues ?? (parent.GetTree().CurrentScene is PlayRoot { Config.Demo: null }),
        };
        parent.AddChild(screen);
        return screen;
    }

    public override void _Ready()
    {
        BuildLight();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        // TextEdit and nested containers settle over several frames; keep the first action visible on entry.
        if (_initialLayoutFrames > 0 && --_initialLayoutFrames == 0 &&
            PageCanvas.GetNodeOrNull<ScrollContainer>("BodyScroll") is { } scroll) scroll.ScrollVertical = 0;
    }

    private async void CaptureScreenshot()
    {
        if (_capturingScreenshot || _closed) return;
        _capturingScreenshot = true;
        // Hide the whole menu ancestor, including its dimming panel, for one rendered frame.
        CanvasItem hidden = GetParent() as InGameMenu ?? (CanvasItem)this;
        Color modulate = hidden.Modulate;
        try
        {
            hidden.Modulate = new Color(modulate.R, modulate.G, modulate.B, 0f);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (_closed || !IsInsideTree()) return;
            using Image image = GetViewport().GetTexture().GetImage();
            if (ScreenshotTaker.Save(image, ScreenshotFolder ?? ScreenshotTaker.DefaultFolder) is not { } file)
            {
                _screenshotStatus!.Text = "Could not save the screenshot.";
                return;
            }
            _screenshotPreview!.Texture = ImageTexture.CreateFromImage(image);
            _screenshotPreview.Show();
            _screenshotStatus!.Text = "Screenshot saved.";
            ScreenshotFile = file;
            _showScreenshot!.Show();
        }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
        {
            if (!_closed) _screenshotStatus!.Text = "Could not save the screenshot.";
        }
        finally
        {
            if (IsInstanceValid(hidden)) hidden.Modulate = modulate;
            _capturingScreenshot = false;
        }
    }

    private Label Text(string name, string text, bool warning = false)
    {
        var label = new Label { Name = name, Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, Modulate = warning ? UiStyle.MenuFocus : UiStyle.Text };
        Body.AddChild(label);
        return label;
    }

    private void OpenLink(ProjectDestination destination)
    {
        if (_closed) return;
        _actions!.Open(destination, Context);
        RefreshMessage();
    }

    private void RefreshMessage()
    {
        _message!.Text = _actions!.Message;
        _url!.Text = _actions.TargetUrl ?? string.Empty;
        _url.Visible = _actions.Message.StartsWith("Could not open", StringComparison.Ordinal);
        // Keep browser failures and their selectable fallback address visible.
        Callable.From(() =>
        {
            if (!_closed && IsInsideTree() && PageCanvas.GetNodeOrNull<ScrollContainer>("BodyScroll") is { } scroll)
                scroll.EnsureControlVisible(_url.Visible ? _url : _message);
        }).CallDeferred();
    }

    private void DisableBackgroundFocus(Node parent)
    {
        foreach (Node node in parent.FindChildren("*", nameof(Control), recursive: true, owned: false))
        {
            if (node is not Control control || control == this || IsAncestorOf(control)) continue;
            DisableFocus(control);
        }
    }

    private void DisableFocus(Control control)
    {
        _backgroundFocus.TryAdd(control, control.FocusMode);
        control.FocusMode = FocusModeEnum.None;
    }

    private void OnBackgroundNodeAdded(Node node)
    {
        if (node is not Control control || !GetParent().IsAncestorOf(control) || IsAncestorOf(control)) return;
        // Wait for the new control's _Ready/theme setup before remembering its normal focus mode.
        Callable.From(() =>
        {
            if (!_closed && IsInsideTree() && IsInstanceValid(control) && !control.IsQueuedForDeletion() &&
                GetParent().IsAncestorOf(control) && !IsAncestorOf(control)) DisableFocus(control);
        }).CallDeferred();
    }

    private void KeepFocusInside(Control control)
    {
        if (_closed || IsAncestorOf(control) || !GetParent().IsAncestorOf(control)) return;
        DisableFocus(control);
        _firstAction?.CallDeferred(Control.MethodName.GrabFocus);
    }

    public override void _Input(InputEvent input)
    {
        if (input is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape } or
            InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right } ||
            (SettingsStore.Current.Pad.Enabled && input is InputEventJoypadButton
                { Pressed: true, ButtonIndex: JoyButton.B or JoyButton.Back or JoyButton.Start }))
        {
            GetViewport().SetInputAsHandled();
            Close();
        }
    }

    public override void _UnhandledKeyInput(InputEvent input)
    {
        // Keyboard navigation is handled by controls; remaining keys cannot activate the underlying page.
        if (input is InputEventKey) GetViewport().SetInputAsHandled();
    }

    private void RestoreFocus()
    {
        foreach (var pair in _backgroundFocus)
            if (IsInstanceValid(pair.Key) && !pair.Key.IsQueuedForDeletion()) pair.Key.FocusMode = pair.Value;
        _backgroundFocus.Clear();
    }

    public void Close()
    {
        if (_closed) return;
        _closed = true;
        RestoreFocus();
        QueueFree();
        Closed?.Invoke();
        if (IsInstanceValid(_returnFocus) && !_returnFocus!.IsQueuedForDeletion() && _returnFocus.IsVisibleInTree())
            _returnFocus.CallDeferred(Control.MethodName.GrabFocus);
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(_tree)) _tree!.NodeAdded -= OnBackgroundNodeAdded;
        if (IsInstanceValid(_viewport)) _viewport!.GuiFocusChanged -= KeepFocusInside;
        RestoreFocus();
    }
}
