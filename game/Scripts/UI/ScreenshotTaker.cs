using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using OpenScctGame.Controls;

namespace OpenScctGame.UI;

/// <summary>The "Take screenshot" key. Its "saved" notice never appears in a picture.</summary>
public sealed partial class ScreenshotTaker : CanvasLayer
{
    private const double NoticeSeconds = 2.5;
    private Label? _notice;
    private double _noticeLeft;
    private bool _busy;

    /// <summary>The running game's one, for a controller button.</summary>
    public static ScreenshotTaker? Current { get; private set; }

    public static string DefaultFolder => ProjectSettings.GlobalizePath("user://screenshots");

    /// <summary>The save folder, for tests. Null is <see cref="DefaultFolder"/>.</summary>
    internal string? Folder { get; set; }

    internal string? LastFile { get; private set; }

    public override void _Ready()
    {
        Current = this;
        Layer = 128;
        ProcessMode = ProcessModeEnum.Always;
        _notice = new Label
        {
            Name = "Notice", Visible = false, HorizontalAlignment = HorizontalAlignment.Center, Modulate = UiStyle.Text,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _notice.AddThemeColorOverride("font_shadow_color", Colors.Black);
        AddChild(_notice);
        _notice.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        _notice.OffsetTop = 24f;
        // Before the first round nothing has loaded the keys. Deferred: the settings load after this node.
        Callable.From(Voice.VoiceInput.EnsureActions).CallDeferred();
        InputBindings.Rebound += OnRebound;
    }

    public override void _ExitTree()
    {
        if (Current == this) Current = null;
        InputBindings.Rebound -= OnRebound;
    }

    /// <summary>Loads the changed keys in the menus. A running round or visit reloads its own.</summary>
    private void OnRebound(Play.Session.PlaySide side)
    {
        if (side != Play.Session.PlaySide.Spy || GetTree().CurrentScene is Play.PlayRoot) return;
        Voice.VoiceInput.BindLayout(InputBindings.Load(side, seedInputMap: false, draft: true));
    }

    public override void _Process(double delta)
    {
        if (_noticeLeft > 0 && (_noticeLeft -= delta) <= 0) _notice!.Hide();
    }

    public override void _Input(InputEvent @event)
    {
        if (@event is not InputEventKey key || BindingInput.Current is not { CaptureSuspended: false } input ||
            input.Resolve(@event).Key is not { } pressed || !input.Layout.Resolve(pressed).Any(IsScreenshot)) return;
        // A letter bound to this key must still type in a text field.
        if (key.Unicode != 0 && GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit) return;
        Take();
    }

    private static bool IsScreenshot(KeyAction action) => action.Kind == KeyActionKind.Command &&
        action.Name.Equals(DefaultKeyLayout.ScreenshotCommand, StringComparison.OrdinalIgnoreCase);

    /// <summary>Saves a picture of the screen, unless one is being saved.</summary>
    public async void Take()
    {
        if (_busy || DisplayServer.GetName() == "headless") return;
        _busy = true;
        try
        {
            _notice!.Hide();
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (!IsInsideTree()) return;
            string folder = Folder ?? DefaultFolder;
            string? file = null;
            if (GetTree().Root.GetTexture().GetImage() is { } image)
            {
                // Off the main thread, because compressing a large picture takes several frames.
                file = await Task.Run(() => { using (image) return Save(image, folder); });
            }
            if (!IsInstanceValid(this) || !IsInsideTree()) return;
            LastFile = file;
            if (file is not null) GD.Print($"Screenshot saved: {file}");
            _notice.Text = file is null ? "Could not save the screenshot." : "Screenshot saved: " + Path.GetFileName(file);
            _notice.Show();
            _noticeLeft = NoticeSeconds;
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Saves the picture under a new name. Returns null on failure.</summary>
    internal static string? Save(Image image, string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "screenshot-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff",
                System.Globalization.CultureInfo.InvariantCulture) + ".png");
            return image.SavePng(file) == Error.Ok ? file : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
