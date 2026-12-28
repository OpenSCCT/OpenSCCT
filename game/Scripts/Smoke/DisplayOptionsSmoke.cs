using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScctGame.Options;
using OpenScctGame.Render;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=display-options</c>: the Display page with the picture drawn at another size than the window. For each
/// window and fullscreen resolution it checks the size the page is laid out for, that a mouse click at the place the
/// player sees a check box on the window reaches it, and that a mouse movement still reads as the mouse moved. Then the
/// typed sizes, and the "keep these settings?" question putting every screen setting back. With a window and
/// <c>SVM_PLAY_SHOTS</c> it saves the pages. <c>SVM_DISPLAY_HOLD</c> (seconds) keeps each case up for a look.
/// </summary>
public sealed partial class DisplayOptionsSmoke : SmokeTest
{
    public const string TestName = "display-options";

    private sealed record Case(string Label, Vector2I Window, (int, int)? Resolution, bool Keep, Vector2I Picture, string Aspect = "Auto");

    private static readonly Case[] Cases =
    [
        new("5x4-stretched", new(1720, 720), (1280, 1024), false, new(1280, 1024)),
        new("5x4-kept", new(1720, 720), (1280, 1024), true, new(1280, 1024)),
        new("smallest", new(1720, 720), (800, 600), false, new(800, 600)),
        new("21x9", new(1720, 720), null, false, new(1720, 720)),
        new("32x9", new(2560, 720), null, false, new(2560, 720)),
        new("4x3-chosen-stretched", new(1720, 720), null, false, new(960, 720), "4:3"),
        new("16x9-chosen-kept", new(1720, 720), (1280, 1024), true, new(1280, 720), "16:9"),
    ];

    private readonly List<string> _failures = [];
    private readonly MotionProbe _probe = new();
    private OptionsMenu? _menu;
    private int _case = -1, _frames;
    private double _caseStart;
    private bool _checkedBefore, _checked;
    private GameSettings? _original;

    public override string Name => TestName;

    public override SmokeResult Step(SmokeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Window root = context.Tree.Root;
        if (_menu is null)
        {
            _original = SettingsStore.Current.Clone();
            _menu = (OptionsMenu)FrontEnd.ShowOptions(context.Tree);
            root.AddChild(_probe);
            return SmokeResult.Running;
        }

        _frames++;
        if (_case < 0)
        {
            if (_frames < 5) return SmokeResult.Running;
            Next(root, context.ElapsedSeconds);
            return SmokeResult.Running;
        }

        if (_case < Cases.Length)
        {
            RunCase(root, context.ElapsedSeconds);
            return SmokeResult.Running;
        }

        // The disk space rows read the real folders here, and are only looked at: Clear deletes at once.
        var total = (Label)_menu.FindChild("StorageTotal", true, false);
        if (_frames == 1)
        {
            WindowPicture.Resolution = null;
            WindowPicture.Aspect = 0f;
            WindowPicture.Fit(root);
            _menu.Tabs!.CurrentTab = Enumerable.Range(0, _menu.Tabs.GetTabCount()).First(i => _menu.Tabs.GetTabTitle(i) == "General");
        }

        if (_frames < 10 || (total.Text == "Checking" && _frames < 900)) return SmokeResult.Running;
        if (_frames < 1000)
        {
            Expect(total.Text.EndsWith('B'), "the disk space shows " + total.Text);
            ScrollTo((Control)_menu.FindChild("ClearBotNav", true, false));
            _frames = 1000;
            return SmokeResult.Running;
        }

        if (_frames < 1010) return SmokeResult.Running;
        Shot(root, "disk-space");
        CheckModes();
        CheckTypedSizes();
        CheckRevert();
        SettingsStore.Reset(_original);
        WindowPicture.Resolution = null;
        WindowPicture.KeepShape = false;
        WindowPicture.Aspect = 0f;
        WindowPicture.Fit(root);
        foreach (string failure in _failures) GD.Print("SVM_DISPLAY fail " + failure);
        return _failures.Count == 0 ? SmokeResult.Pass($"cases={Cases.Length} display modes, typed sizes and revert") : SmokeResult.Fail(string.Join(" | ", _failures));
    }

    private void Next(Window root, double now)
    {
        _case++;
        _frames = 0;
        _checked = false;
        _caseStart = now;
        if (_case >= Cases.Length) return;
        Case c = Cases[_case];
        root.Size = c.Window;
        WindowPicture.Resolution = c.Resolution;
        WindowPicture.KeepShape = c.Keep;
        WindowPicture.Aspect = ScreenSizes.AspectOf(c.Aspect);
        WindowPicture.Fit(root);
        _menu!.Tabs!.CurrentTab = Enumerable.Range(0, _menu.Tabs.GetTabCount()).First(i => _menu.Tabs.GetTabTitle(i) == "Display");
    }

    private void RunCase(Window root, double now)
    {
        Case c = Cases[_case];
        CheckBox box = Box("widescreen");
        switch (_frames)
        {
            case 10:
                Vector2 laidOut = root.GetVisibleRect().Size;
                Expect((laidOut - (Vector2)c.Picture).Length() <= 2f, $"{c.Label}: laid out for {laidOut}, expected {c.Picture}");
                foreach (string text in new[] { "Apply", "Back" })
                {
                    Button? button = _menu!.FindChildren("*", nameof(Button), true, false).OfType<Button>().FirstOrDefault(b => b.IsVisibleInTree() && b.Text.Trim() == text);
                    Expect(button is not null && root.GetVisibleRect().Encloses(button.GetGlobalRect()), $"{c.Label}: {text} is off the screen at {button?.GetGlobalRect()}");
                }

                ScrollTo(box);
                break;
            case 14:
                _checkedBefore = box.ButtonPressed;
                _probe.Reset();
                Vector2 at = OnWindow(c, box.GetGlobalRect().Position + new Vector2(12f, box.Size.Y * .5f));
                Expect(root.GetVisibleRect().HasPoint(box.GetGlobalRect().GetCenter()), $"{c.Label}: the row is off the screen at {box.GetGlobalRect()}");
                Send(new InputEventMouseMotion { Position = at, GlobalPosition = at, Relative = new Vector2(30f, 30f), ScreenRelative = new Vector2(30f, 30f) });
                Send(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = at, GlobalPosition = at });
                Send(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = at, GlobalPosition = at });
                break;
            case 18:
                Expect(box.ButtonPressed != _checkedBefore, $"{c.Label}: a click where the box is seen does not reach it");
                Expect(_probe.Moved == new Vector2(30f, 30f), $"{c.Label}: 30 x 30 of mouse movement reads as {_probe.Moved}");
                box.ButtonPressed = _checkedBefore;
                Shot(root, c.Label);
                _checked = true;
                break;
        }

        double hold = double.TryParse(System.Environment.GetEnvironmentVariable("SVM_DISPLAY_HOLD"), NumberStyles.Float, CultureInfo.InvariantCulture, out double h) ? h : 0;
        if (_checked && now - _caseStart >= hold) Next(root, now);
    }

    /// <summary>Where the window shows a point of the picture.</summary>
    private static Vector2 OnWindow(Case c, Vector2 point)
    {
        Vector2 scale = (Vector2)c.Window / c.Picture;
        if (!c.Keep) return point * scale;
        float s = MathF.Min(scale.X, scale.Y);
        return point * s + ((Vector2)c.Window - (Vector2)c.Picture * s) * .5f;
    }

    /// <summary>The three named modes, each choosing the value older settings files have for it. No window mode is set here.</summary>
    private void CheckModes()
    {
        var list = (OptionButton)_menu!.Controls["display_mode"];
        (string Label, string Value, DisplayServer.WindowMode Mode)[] modes =
        [
            ("Windowed", "Windowed", DisplayServer.WindowMode.Windowed),
            ("Borderless fullscreen", "BorderlessFullscreen", DisplayServer.WindowMode.Fullscreen),
            ("Exclusive fullscreen", "Fullscreen", DisplayServer.WindowMode.ExclusiveFullscreen),
        ];
        Expect(list.ItemCount == modes.Length, $"{list.ItemCount} display modes");
        string before = _menu.Editing.DisplayMode;
        for (int i = 0; i < modes.Length; i++)
        {
            Expect(list.GetItemText(i) == modes[i].Label, $"display mode {i} is '{list.GetItemText(i)}'");
            list.EmitSignal(OptionButton.SignalName.ItemSelected, (long)i);
            Expect(_menu.Editing.DisplayMode == modes[i].Value, $"{modes[i].Label} saves '{_menu.Editing.DisplayMode}'");
            Expect(SettingsApplier.WindowModeOf(modes[i].Value) == modes[i].Mode, $"{modes[i].Label} asks for {SettingsApplier.WindowModeOf(modes[i].Value)}");
        }

        _menu.Editing.DisplayMode = before;
    }

    private void CheckTypedSizes()
    {
        var box = (LineEdit)_menu!.FindChild("fullscreen_resolution_Custom", true, false);
        var list = (OptionButton)_menu.FindChild("fullscreen_resolution", true, false);
        void Type(string text)
        {
            box.Text = text;
            box.EmitSignal(LineEdit.SignalName.TextSubmitted, text);
        }

        Type("1234x700");
        Expect(_menu.Editing.FullscreenResolution == "1234x700", "a typed size is not taken");
        Expect(list.GetItemText(list.Selected) == "1234 x 700 (16:9)" || list.GetItemText(list.Selected).StartsWith("1234 x 700", StringComparison.Ordinal),
            "the list does not show the typed size: " + list.GetItemText(list.Selected));
        foreach (string bad in new[] { "99999x99999", "100x100", "640x480", "wide", "16384x500" })
        {
            Type(bad);
            Expect(_menu.Editing.FullscreenResolution == "1234x700", $"'{bad}' was taken");
        }

        list.EmitSignal(OptionButton.SignalName.ItemSelected, 0L);
        Expect(_menu.Editing.FullscreenResolution.Length == 0, "the first item is not the screen's own size");
    }

    /// <summary>A change of the shape asks to keep it, and No puts every screen setting back.</summary>
    private void CheckRevert()
    {
        if (DisplayServer.GetName() == "headless") return;
        // Windowed on the screen this window counts as being on: applying must not move a test window into view.
        int here = Enumerable.Range(1, DisplayServer.GetScreenCount()).First(m => SettingsApplier.ScreenForMonitor(m) == DisplayServer.WindowGetCurrentScreen());
        GameSettings start = SettingsStore.Current.Clone();
        start.DisplayMode = "Windowed";
        start.WindowPosition = "Default";
        start.Resolution = "";
        start.Monitor = here;
        SettingsStore.Reset(start);
        GameSettings edit = _menu!.Editing;
        (edit.DisplayMode, edit.WindowPosition, edit.Resolution, edit.Monitor) = ("Windowed", "Default", "", here);
        edit.PictureFit = "Keep";
        edit.AspectRatio = "4:3";
        edit.FullscreenResolution = "1280x1024";
        _menu.Save();
        Expect(WindowPicture.KeepShape && WindowPicture.Aspect > 1.3f && WindowPicture.Aspect < 1.4f && WindowPicture.Resolution is null, "applying did not set the shape, or used the fullscreen size in a window");
        var ask = _menu.FindChild("KeepScreen", true, false) as ConfirmBox;
        Expect(ask is not null, "no question to keep the screen settings");
        ask?.Answer(false);
        Expect(!WindowPicture.KeepShape && SettingsStore.Current is { PictureFit: "Stretch", AspectRatio: "Auto", FullscreenResolution: "" } &&
            _menu.Editing is { PictureFit: "Stretch", AspectRatio: "Auto", FullscreenResolution: "" }, "No did not put the screen settings back");
    }

    private CheckBox Box(string name) => _menu!.FindChildren(name, nameof(CheckBox), true, false).OfType<CheckBox>().First(b => b.IsVisibleInTree());

    private static void ScrollTo(Control control)
    {
        for (Node? n = control.GetParent(); n is not null; n = n.GetParent())
        {
            if (n is ScrollContainer scroll) { scroll.EnsureControlVisible(control); return; }
        }
    }

    private static void Send(InputEvent @event)
    {
        Input.ParseInputEvent(@event);
        Input.FlushBufferedEvents();
    }

    private static void Shot(Window root, string label)
    {
        string? folder = System.Environment.GetEnvironmentVariable("SVM_PLAY_SHOTS");
        if (string.IsNullOrWhiteSpace(folder) || DisplayServer.GetName() == "headless") return;
        System.IO.Directory.CreateDirectory(folder);
        root.GetTexture().GetImage().SavePng(System.IO.Path.Combine(folder, $"display-{label}.png"));
    }

    private void Expect(bool condition, string message)
    {
        if (!condition) _failures.Add(message);
    }

    /// <summary>Hears the mouse as the play input does.</summary>
    private sealed partial class MotionProbe : Node
    {
        public Vector2 Moved { get; private set; }

        public void Reset() => Moved = Vector2.Zero;

        public override void _Input(InputEvent @event)
        {
            if (@event is InputEventMouseMotion motion) Moved += Controls.Pointer.Moved(motion);
        }
    }
}
