using Godot;
using OpenScctGame.Controls;
using OpenScctGame.UI;

namespace OpenScctGame.Options;

/// <summary>
/// Controller use of the menus: the D-pad and left stick move the focus, A presses, B, Back and Start send Escape. Also
/// shows Reloaded's connection notices and asks once about controller support.
/// </summary>
public partial class PadMenus : Node
{
    public const string NodeName = "PadMenus";

    /// <summary>A key and a controller press this close together are one press sent twice.</summary>
    private const ulong MirrorMs = 150;

    /// <summary>How long another controller must send input alone before it takes over.</summary>
    private const ulong AdoptMs = 300;

    private static int s_lastDevice = -1;
    private static int s_candidate = -1;
    private static ulong s_candidateAt;
    private static ulong s_buttonAt;
    private static bool s_listening;
    private readonly PadMenuNavigation _navigation = new();
    private readonly System.Collections.Generic.Dictionary<string, ulong> _padAt = new(System.StringComparer.Ordinal);
    private readonly System.Collections.Generic.Dictionary<string, ulong> _keyAt = new(System.StringComparer.Ordinal);
    private bool _pushing;
    private int _mirrored;
    private int _navigationDevice = -1;
    private double _deviceLastInput = double.NegativeInfinity;

    public PadMenus()
    {
        Name = NodeName;
        ProcessMode = ProcessModeEnum.Always;
    }

    /// <summary>The controller in use: the last one with input, else the first connected, else -1.</summary>
    public static int CurrentDevice()
    {
        Godot.Collections.Array<int> pads = Input.GetConnectedJoypads();
        if (pads.Count == 0)
        {
            return -1;
        }

        return pads.Contains(s_lastDevice) ? s_lastDevice : pads[0];
    }

    /// <summary>Whether a key press may be Steam Input's copy of a button press.</summary>
    public static bool MayMirrorKeys => SettingsStore.Current.Pad.Enabled && Input.GetConnectedJoypads().Count > 0;

    /// <summary>Whether a controller button went down within <see cref="MirrorMs"/> of <paramref name="ms"/>.</summary>
    public static bool ButtonPressedNear(ulong ms) =>
        s_buttonAt != 0 && (s_buttonAt > ms ? s_buttonAt - ms : ms - s_buttonAt) <= MirrorMs;

    /// <summary>The binding editor is waiting for a control and reads the controller itself.</summary>
    public static bool ListeningForBinding
    {
        get => s_listening && BindingInput.Current?.CaptureSuspended == true;
        set => s_listening = value;
    }

    /// <summary>Switches device only when the current one is silent. Steam Input can show one pad as two.</summary>
    private static void Adopt(InputEvent @event)
    {
        bool strong = @event is InputEventJoypadButton { Pressed: true } or InputEventJoypadMotion { AxisValue: > 0.5f or < -0.5f };
        if (@event.Device == s_lastDevice)
        {
            if (strong || @event is InputEventJoypadButton) s_candidate = -1;
            return;
        }
        if (!strong) return;
        if (s_lastDevice < 0 || !Input.GetConnectedJoypads().Contains(s_lastDevice))
        {
            s_lastDevice = @event.Device;
            s_candidate = -1;
        }
        else if (s_candidate != @event.Device)
        {
            s_candidate = @event.Device;
            s_candidateAt = Time.GetTicksMsec();
        }
    }

    private static void AdoptCandidate()
    {
        if (s_candidate < 0 || Time.GetTicksMsec() - s_candidateAt < AdoptMs) return;
        if (Input.GetConnectedJoypads().Contains(s_lastDevice) && Busy(s_lastDevice)) return;
        GD.Print($"SVM_PAD controller in use: device {s_candidate} ({Input.GetJoyName(s_candidate)}), was device {s_lastDevice}");
        s_lastDevice = s_candidate;
        s_candidate = -1;
    }

    private static bool Busy(int device)
    {
        foreach (JoyButton button in GamepadInput.Buttons.Values)
            if (Input.IsJoyButtonPressed(device, button)) return true;
        for (JoyAxis axis = JoyAxis.LeftX; axis <= JoyAxis.TriggerRight; axis++)
            if (Mathf.Abs(Input.GetJoyAxis(device, axis)) > 0.5f) return true;
        return false;
    }

    private static string? MenuKeyOf(InputEventKey key) => (key.Keycode == Key.None ? key.PhysicalKeycode : key.Keycode) switch
    {
        Key.Up => "Up", Key.Down => "Down", Key.Left => "Left", Key.Right => "Right",
        Key.Enter or Key.KpEnter => "Enter", Key.Escape => "Escape", _ => null,
    };

    /// <summary>Drops a key that comes with the same press. Some Steam Input layouts send both.</summary>
    private void DropMirroredKey(InputEventKey key)
    {
        if (_pushing || !SettingsStore.Current.Pad.Enabled || s_lastDevice < 0 || GamepadInput.GameplayActive ||
            MenuKeyOf(key) is not { } name) return;
        ulong now = Time.GetTicksMsec();
        if (_navigation.Holds(name) || _padAt.TryGetValue(name, out ulong at) && now - at <= MirrorMs)
        {
            GetViewport().SetInputAsHandled();
            if (key.Pressed && !key.Echo) NoteMirror();
            return;
        }
        if (key.Pressed && !key.Echo) _keyAt[name] = now;
    }

    /// <summary>The third doubled press turns <see cref="PadMirror"/> on, which also drops copies in play.</summary>
    private void NoteMirror()
    {
        if (++_mirrored == 3) PadMirror.Declare();
    }

    /// <summary>Says once that Steam's keyboard and mouse copies were found and are ignored.</summary>
    private void OnMirrorDetected()
    {
        ShowNotice("Steam is also sending keyboard and mouse input for the controller. The game ignores it while you play with the controller; a gamepad layout in Steam avoids it.");
        _noticeLeft = 12.0;
    }

    public override void _Input(InputEvent @event)
    {
        if (@event is InputEventKey typed)
        {
            DropMirroredKey(typed);
            return;
        }
        if (@event is not (InputEventJoypadButton or InputEventJoypadMotion))
        {
            return;
        }
        if (@event is InputEventJoypadButton { Pressed: true }) s_buttonAt = Time.GetTicksMsec();
        Adopt(@event);
        if (ListeningForBinding)
        {
            return;
        }
        // Godot's ui_accept and ui_cancel must not reach the chat or menu behind the game.
        GetViewport().SetInputAsHandled();
        if (!SettingsStore.Current.Pad.Enabled || GamepadInput.GameplayActive)
        {
            _navigation.Reset();
            return;
        }
        if (@event is InputEventJoypadMotion { Axis: JoyAxis.LeftX or JoyAxis.LeftY } ||
            @event is InputEventJoypadButton { ButtonIndex: JoyButton.DpadUp or JoyButton.DpadDown or JoyButton.DpadLeft or JoyButton.DpadRight or
                JoyButton.A or JoyButton.B or JoyButton.Back or JoyButton.Start or JoyButton.LeftShoulder or JoyButton.RightShoulder })
            DispatchMenuInput(@event, Time.GetTicksMsec() / 1000d);
        // Sending a key changes the viewport's handled flag. Mark the pad event again.
        GetViewport().SetInputAsHandled();
    }

    private void DispatchMenuInput(InputEvent @event, double now)
    {
        if (_navigationDevice != @event.Device)
        {
            // One controller per press. The short gap also covers a virtual controller that repeats a tap late.
            if (_navigation.IsActive || now < _deviceLastInput + .1) return;
            _navigation.Reset();
            _navigationDevice = @event.Device;
        }
        bool wasActive = _navigation.IsActive;
        string? command = @event switch
        {
            InputEventJoypadButton button => Button(button, now),
            InputEventJoypadMotion { Axis: JoyAxis.LeftX } axis => _navigation.Axis(true, axis.AxisValue, now),
            InputEventJoypadMotion { Axis: JoyAxis.LeftY } axis => _navigation.Axis(false, axis.AxisValue, now),
            _ => null,
        };
        if (wasActive || _navigation.IsActive) _deviceLastInput = now;
        if (command is not null)
        {
            ulong at = Time.GetTicksMsec();
            _padAt[command] = at;
            // The same press already arrived as a key and moved the menu.
            if (_keyAt.TryGetValue(command, out ulong keyAt) && at - keyAt <= MirrorMs)
            {
                command = null;
                NoteMirror();
            }
        }
        Navigate(command);
    }

    private string? Button(InputEventJoypadButton button, double now)
    {
        string? key = button.ButtonIndex switch
        {
            JoyButton.DpadUp => "Up", JoyButton.DpadDown => "Down", JoyButton.DpadLeft => "Left", JoyButton.DpadRight => "Right",
            JoyButton.A => "Enter", JoyButton.B or JoyButton.Back or JoyButton.Start => "Escape",
            JoyButton.LeftShoulder => PaneLeft, JoyButton.RightShoulder => PaneRight, _ => null,
        };
        return key is null ? null : _navigation.Button(key, button.Pressed, now);
    }

    /// <summary>The dialog or popup with the focus, else the main window, the only one that gets pad events.</summary>
    private Viewport FocusedView()
    {
        Window? focused = null;
        foreach (Node node in GetTree().Root.FindChildren("*", nameof(Window), true, false))
        {
            if (node is Window { Visible: true } window && window.HasFocus()) focused = window;
        }

        return focused ?? GetViewport();
    }

    /// <summary>The shoulder buttons: jump to the column on the left or right.</summary>
    private const string PaneLeft = "PaneLeft", PaneRight = "PaneRight";

    private void Navigate(string? key)
    {
        if (key is null) return;
        Viewport view = FocusedView();
        Control? focus = view.GuiGetFocusOwner();
        if (key is PaneLeft or PaneRight)
        {
            // On pages with the "In the light" bar they step through the bar.
            if (view == GetViewport() && LightTopBar.Step(key == PaneLeft ? -1 : 1)) return;
            if (focus is not null) PadFocusPanes.Step(focus, key == PaneLeft ? -1 : 1);
            return;
        }
        // A popup menu takes the keys itself. Anything else needs a focused control first.
        if (key != "Escape" && focus is null && view is not PopupMenu && FirstFocusable(view) is { } first)
        {
            first.GrabFocus();
            return;
        }
        // At a list's edge, go to the next list's selected or last used entry, not to what is at the same height.
        if (key is "Left" or "Right" && focus is not null && PadFocusPanes.LeavesPane(focus, key == "Left") &&
            PadFocusPanes.Step(focus, key == "Left" ? -1 : 1))
        {
            return;
        }
        // A controller cannot type. Left and right leave a text field.
        if (key is "Left" or "Right" && focus is LineEdit && focus.FindValidFocusNeighbor(key == "Left" ? Side.Left : Side.Right) is { } beside)
        {
            beside.GrabFocus();
            return;
        }
        if (GodotKeys.ToEvent(key) is not InputEventKey press) return;
        press.Keycode = press.PhysicalKeycode;
        press.Pressed = true;
        _pushing = true;
        try
        {
            PadMirror.MarkSynthetic(press);
            BindingInput.Current?.Resolve(press);
            view.PushInput(press);
            var release = new InputEventKey { Keycode = press.Keycode, PhysicalKeycode = press.PhysicalKeycode };
            PadMirror.MarkSynthetic(release);
            BindingInput.Current?.Resolve(release);
            if (GodotObject.IsInstanceValid(view) && view.IsInsideTree()) view.PushInput(release);
        }
        finally
        {
            _pushing = false;
        }
        if (GamepadInput.GameplayActive) GamepadInput.SuppressHeldButtons();
    }

    /// <summary>The topmost menu's first focusable control: highest layer first, newest screen next.</summary>
    public static Control? FirstFocusable(Node root)
    {
        Control? best = null;
        (int Layer, int Screen) bestRank = (int.MinValue, int.MinValue);
        int screen = 0;

        void Walk(Node node, int layer, bool screenTop)
        {
            if (node is Window && node != root)
            {
                // Popups and other windows keep their own focus.
                return;
            }

            if (node is CanvasLayer canvas)
            {
                if (!canvas.Visible)
                {
                    return;
                }

                layer = canvas.Layer;
                screenTop = true;
            }

            if (node is Control control)
            {
                if (!control.IsVisibleInTree())
                {
                    return;
                }

                if (screenTop)
                {
                    screen++;
                    screenTop = false;
                }

                if (control.FocusMode == Control.FocusModeEnum.All && control is not BaseButton { Disabled: true } &&
                    (layer, screen).CompareTo(bestRank) > 0)
                {
                    best = control;
                    bestRank = (layer, screen);
                }
            }

            foreach (Node child in node.GetChildren())
            {
                Walk(child, layer, screenTop);
            }
        }

        Walk(root, 0, true);
        return best;
    }

    // ---- hot plug messages and the first-run prompt (rl:input.pad) ------------------------------------------

    /// <summary>How long a "Gamepad connected" line stays.</summary>
    public const double NoticeSeconds = 3.0;

    /// <summary>Above the menus and the HUD.</summary>
    private const int NoticeLayer = 120;

    private CanvasLayer? _noticeLayer;
    private Label? _notice;
    private PanelContainer? _noticePanel;
    private double _noticeLeft;
    private Control? _prompt;

    public override void _Ready()
    {
        Input.JoyConnectionChanged += OnJoyConnectionChanged;
        PadMirror.Detected += OnMirrorDetected;
        GetViewport().GuiFocusChanged += PadFocusPanes.Remember;
        // One line per device shows a controller that is listed twice.
        foreach (int device in Input.GetConnectedJoypads()) GD.Print("SVM_PAD at start: " + Describe(device));
        // No connection event comes for a controller that is already plugged in.
        Callable.From(PromptIfWanted).CallDeferred();
    }

    public override void _ExitTree()
    {
        Input.JoyConnectionChanged -= OnJoyConnectionChanged;
        PadMirror.Detected -= OnMirrorDetected;
        GetViewport().GuiFocusChanged -= PadFocusPanes.Remember;
    }

    private static string Describe(int device) => $"device {device}, {Input.GetJoyName(device)}, guid {Input.GetJoyGuid(device)}";

    public override void _Process(double delta)
    {
        AdoptCandidate();
        WatchFocusedWindow();
        bool focused = GetWindow().HasFocus() || Pointer.Detached;
        if (!GamepadInput.GameplayActive) GamepadInput.UpdateMenuVoice(focused && !ListeningForBinding, delta);
        if (!SettingsStore.Current.Pad.Enabled || GamepadInput.GameplayActive || ListeningForBinding || !focused)
            _navigation.Reset();
        else Navigate(_navigation.Advance(Time.GetTicksMsec() / 1000d));
        if (_notice is not null && _noticeLeft > 0 && (_noticeLeft -= delta) <= 0)
        {
            _noticePanel!.Visible = false;
        }
        if (_noticePanel is not null && _noticePanel.Visible) FitNotice();
    }

    /// <summary>The notice for a connection change (Reloaded's "Gamepad connected").</summary>
    public static string NoticeText(bool connected, string name) =>
        connected ? (name.Length > 0 ? "Gamepad connected: " + name : "Gamepad connected") : "Gamepad disconnected";

    private void OnJoyConnectionChanged(long device, bool connected)
    {
        if (!connected && device == _navigationDevice)
        {
            _navigation.Reset();
            _navigationDevice = -1;
            _deviceLastInput = double.NegativeInfinity;
        }
        string name = connected ? Input.GetJoyName((int)device) : string.Empty;
        GD.Print("SVM_PAD " + NoticeText(connected, name) + (connected ? " (" + Describe((int)device) + ")" : " (device " + device + ")"));
        if (!connected && device == s_candidate) s_candidate = -1;
        ShowNotice(NoticeText(connected, name));
        if (connected)
        {
            PromptIfWanted();
        }
    }

    private void EnsureLayer()
    {
        if (_noticeLayer is not null)
        {
            return;
        }

        _noticeLayer = new CanvasLayer { Name = "PadNotices", Layer = NoticeLayer };
        AddChild(_noticeLayer);
    }

    internal void ShowNotice(string text)
    {
        EnsureLayer();
        if (_notice is null)
        {
            _noticePanel = new PanelContainer
            {
                Name = "PadNoticePanel", Theme = OpenScctGame.UI.UiStyle.Theme,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                AnchorLeft = .5f, AnchorRight = .5f, GrowHorizontal = Control.GrowDirection.Both,
                OversamplingWithScale = CanvasItem.OversamplingWithScaleEnum.Enabled,
            };
            _noticePanel.AddThemeStyleboxOverride("panel", OpenScctGame.UI.UiLight.Fill(OpenScctGame.UI.UiLight.Slate, 16f, 8f));
            _notice = new Label
            {
                Name = "PadNotice", HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore,
                ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            };
            OpenScctGame.UI.UiLight.Style(_notice, 18, OpenScctGame.UI.UiLight.Text, OpenScctGame.UI.UiLight.Semi);
            _noticePanel.AddChild(_notice);
            _noticeLayer!.AddChild(_noticePanel);
        }

        _notice.Text = text;
        _noticePanel!.Visible = true;
        FitNotice();
        _noticeLeft = NoticeSeconds;
    }

    private void FitNotice()
    {
        Vector2 viewport = GetViewport().GetVisibleRect().Size;
        float scale = System.Math.Max(1f, System.Math.Min(viewport.X / 1600f, viewport.Y / 900f));
        float width = System.Math.Min(560f, System.Math.Max(1f, (viewport.X - 48f) / scale));
        // Under the top bar, where no page has a row to press.
        float top = System.Math.Max(80f, viewport.Y * .11f);
        float height = _noticePanel!.GetCombinedMinimumSize().Y;
        _noticePanel.Scale = new Vector2(scale, scale);
        _noticePanel.OffsetLeft = -width * scale / 2f;
        _noticePanel.OffsetRight = _noticePanel.OffsetLeft + width;
        _noticePanel.OffsetTop = top;
        _noticePanel.OffsetBottom = _noticePanel.OffsetTop + height;
    }

    /// <summary>Asks Reloaded's first-run question once, when a controller is connected and support is off.</summary>
    private void PromptIfWanted()
    {
        PadSettings pad = SettingsStore.Current.Pad;
        if (_prompt is not null || pad.Enabled || pad.Prompted || SettingsStore.Isolated || Input.GetConnectedJoypads().Count == 0)
        {
            return;
        }

        EnsureLayer();
        var panel = new PanelContainer { Name = "PadPrompt", Theme = OpenScctGame.UI.UiStyle.Theme };
        panel.AddThemeStyleboxOverride("panel", OpenScctGame.UI.UiStyle.MenuPanelBox());
        panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center);
        panel.GrowHorizontal = Control.GrowDirection.Both;
        panel.GrowVertical = Control.GrowDirection.Both;
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 12);
        panel.AddChild(column);
        column.AddChild(new Label
        {
            Text = "Would you like to enable native controller support?", HorizontalAlignment = HorizontalAlignment.Center,
            Modulate = OpenScctGame.UI.UiStyle.Text,
        });
        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        Button yes = OpenScctGame.UI.UiStyle.MenuButton("Yes", () => Answer(true), "PadPromptYes");
        Button no = OpenScctGame.UI.UiStyle.MenuButton("No", () => Answer(false), "PadPromptNo");
        buttons.AddChild(yes);
        buttons.AddChild(no);
        column.AddChild(buttons);
        _noticeLayer!.AddChild(panel);
        _prompt = panel;
        yes.CallDeferred(Control.MethodName.GrabFocus);
    }

    private void Answer(bool enable)
    {
        GameSettings settings = SettingsStore.Current.Clone();
        settings.Pad.Enabled = enable;
        settings.Pad.Prompted = true;
        SettingsStore.Save(settings);
        _prompt?.QueueFree();
        _prompt = null;
    }
}
