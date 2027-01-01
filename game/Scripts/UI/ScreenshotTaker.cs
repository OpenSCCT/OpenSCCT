using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using OpenScctGame.Controls;

namespace OpenScctGame.UI;

/// <summary>
/// The "Take screenshot" key (Print Screen by default), in play and in menus. The picture is what is on the screen; the
/// line that says it was saved is never in one.
/// </summary>
public sealed partial class ScreenshotTaker : CanvasLayer
{
    private const double NoticeSeconds = 2.5;
    private Label? _notice;
    private double _noticeLeft;
    private bool _busy;

    /// <summary>The running game's one, for a controller button.</summary>
    public static ScreenshotTaker? Current { get; private set; }

    public static string DefaultFolder => ProjectSettings.GlobalizePath("user://screenshots");

    /// <summary>Where the key saves, for tests; null is <see cref="DefaultFolder"/>.</summary>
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
        // Before the first round nothing has loaded the player's keys. Deferred: the settings come after this node.
        Callable.From(Voice.VoiceInput.EnsureActions).CallDeferred();
        InputBindings.Rebound += OnRebound;
    }

    public override void _ExitTree()
    {
        if (Current == this) Current = null;
        InputBindings.Rebound -= OnRebound;
    }

    /// <summary>A running round or visit reloads its own side's keys; in the menus nobody else does.</summary>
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
        // A letter chosen for this is still a letter while the player types.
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
                // Compressing a large picture takes several frames' time: not on the game's thread.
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

    /// <summary>Writes the picture under a new name; null when that failed.</summary>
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
