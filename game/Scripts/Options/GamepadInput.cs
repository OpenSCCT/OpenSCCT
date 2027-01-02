using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Provenance;
using OpenScctGame.Controls;
using OpenScctGame.Play.Session;

namespace OpenScctGame.Options;

/// <summary>
/// Plays the local player with a controller (rl:input.pad): the last one that sent input, else the first. The left
/// stick moves (<see cref="LocalInput.PadForward"/>) and holds the direction keys past <see cref="MovePress"/>. The
/// right stick adds look counts. PadBindingState resolves the buttons.
/// </summary>
public partial class GamepadInput : Node
{
    /// <summary>The Godot buttons of the pad controls. Triggers are axes.</summary>
    public static readonly IReadOnlyDictionary<string, JoyButton> Buttons = new Dictionary<string, JoyButton>(StringComparer.Ordinal)
    {
        ["A"] = JoyButton.A,
        ["B"] = JoyButton.B,
        ["X"] = JoyButton.X,
        ["Y"] = JoyButton.Y,
        ["LB"] = JoyButton.LeftShoulder,
        ["RB"] = JoyButton.RightShoulder,
        ["LS"] = JoyButton.LeftStick,
        ["RS"] = JoyButton.RightStick,
        ["DpadUp"] = JoyButton.DpadUp,
        ["DpadDown"] = JoyButton.DpadDown,
        ["DpadLeft"] = JoyButton.DpadLeft,
        ["DpadRight"] = JoyButton.DpadRight,
        ["Start"] = JoyButton.Start,
        ["Back"] = JoyButton.Back,
        ["P1"] = JoyButton.Paddle1,
        ["P2"] = JoyButton.Paddle2,
        ["P3"] = JoyButton.Paddle3,
        ["P4"] = JoyButton.Paddle4,
    };

    /// <summary>How far a trigger must go down to count as pressed.</summary>
    public const float TriggerPress = 7680f / 32767f;

    /// <summary>How far the left stick must lean to press a direction key.</summary>
    public const float MovePress = 0.38f;

    /// <summary>The key each held control pressed so its release lifts the same key.</summary>
    private readonly Dictionary<string, string> _held = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _keyOf = new(StringComparer.OrdinalIgnoreCase);
    private InputBindings? _keysFor;
    private bool _wasMerc;
    private bool _wasFast;
    private bool _stickSet;
    private readonly PadBindingState _buttonsState = new();
    private readonly PadActionState _actionState = new();
    private readonly HashSet<string> _clutchOne = new(StringComparer.Ordinal);
    private readonly HashSet<string> _clutchTwo = new(StringComparer.Ordinal);
    private GameSettings? _settingsFor;
    private bool _wasFlying;

    /// <summary>The longest the look stick is ignored after the ping wheel closes without recentring.</summary>
    public const double WheelRecentreSeconds = 0.5;
    private bool _wheelWas;
    private double _lookHold;

    private static ulong s_drivenFrame = ulong.MaxValue;
    private static readonly HashSet<GamepadInput> s_instances = new();
    private bool _suppressButtonsUntilRelease;
    private static bool s_mercLayout;

    internal static readonly PadVoiceButtons Voice = new((id, source, pressed) => BindingInput.Current?.PadVoice(id, source, pressed));

    // Events can come before the first frame. Ask the owner and not last frame's marker.
    public static bool GameplayActive => s_instances.Any(pad => pad.Settings.Pad.Enabled &&
        pad.PlayInput is { Enabled: true });

    public override void _EnterTree()
    {
        s_instances.Add(this);
        _suppressButtonsUntilRelease = true;
    }

    public static void SuppressHeldButtons()
    {
        foreach (GamepadInput pad in s_instances) pad._suppressButtonsUntilRelease = true;
    }

    public GamepadInput()
    {
        Name = "GamepadInput";
    }

    public PlayInput? PlayInput { get; set; }

    public PlaySession? Session { get; set; }

    public GameSettings Settings { get; set; } = new();

    /// <summary>The pad in use, or -1.</summary>
    public int Device { get; private set; } = -1;

    /// <summary>Whether the last input came from a controller and not a mouse or key.</summary>
    public static bool InUse { get; private set; }

    public override void _Input(InputEvent @event) => InUse = OpenScctGame.UI.LightTopBar.FromPad(@event, InUse);

    /// <summary>The button for a layout command ("bUsing", "AltFire"), or null on the keyboard or if unbound.</summary>
    public static string? NameOf(string command, bool merc) =>
        NamedSettings is { } settings ? PadNames.ForCommand(settings, command, merc) : null;

    /// <summary>The same for one of <see cref="UI.ControlActions"/> by its id.</summary>
    public static string? NameOfAction(string actionId, bool merc) =>
        NamedSettings is { } settings ? PadNames.ForAction(settings, actionId, merc) : null;

    private static GameSettings? NamedSettings =>
        InUse && SettingsStore.Current is { Pad: { Enabled: true, Binds: true } } settings ? settings : null;

    public override void _Process(double delta)
    {
        int previousDevice = Device;
        Device = PadMenus.CurrentDevice();
        bool merc = Session?.LocalPawn is SPAWNDEFENSE || Session?.LocalPawn is null && PlayInput?.Bindings?.Side == PlaySide.Merc;
        LookSettings swaps = Settings.LookOf(merc, pad: true);
        HashSet<string> down = ControlsDown(Device, swaps, Settings.Pad.TriggerThreshold);

        s_mercLayout = merc;
        UpdateVoice(down, swaps, merc, delta);
        if (!Settings.Pad.Enabled || PlayInput is not { Bindings: { } bindings } input || Typing() || !input.HasInputFocus ||
            !input.Enabled)
        {
            ReleaseAll();
            _buttonsState.Reset(down);
            return;
        }

        if (Device < 0)
        {
            ReleaseAll();
            return;
        }

        if (!ReferenceEquals(_keysFor, bindings) || merc != _wasMerc || !ReferenceEquals(_settingsFor, Settings) || previousDevice != Device)
        {
            bool hadLayout = _keysFor is not null;
            ReleaseAll();
            if (hadLayout) _buttonsState.Reset(down);
            _keyOf.Clear();
            _keysFor = bindings;
            _settingsFor = Settings;
            _wasMerc = merc;
        }

        s_drivenFrame = Engine.GetProcessFrames();
        PadSettings pad = Settings.Pad;
        if (!input.Enabled)
        {
            ClearStick();
            foreach (string key in _held.Values) SendControl(input, key, false);
            _held.Clear();
            if (pad.Binds) UpdateButtons(input, merc, down, delta);
            return;
        }
        if (pad.Move)
        {
            Vector2 move = Stick(JoyAxis.LeftX, JoyAxis.LeftY, pad.DeadzoneLeft);
            bool snap = merc ? pad.MercMove8 : pad.SpyMove8;
            if (snap && move != Vector2.Zero)
            {
                float a = Mathf.Snapped(move.Angle(), Mathf.Pi / 4f);
                move = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * move.Length();
            }

            // The direction keys are still pressed, because the menus and others read them. The move itself is the
            // analog stick. With slow walk off only its direction counts.
            bool direct = pad.LayoutVersionOf(merc) > 0;
            Hold(input, "MoveUp", direct ? "Action:forward" : "BT_Up", move.Y < -MovePress);
            Hold(input, "MoveDown", direct ? "Action:back" : "BT_Down", move.Y > MovePress);
            Hold(input, "MoveLeft", direct ? "Action:left" : "BT_Left", move.X < -MovePress);
            Hold(input, "MoveRight", direct ? "Action:right" : "BT_Right", move.X > MovePress);
            Vector2 analog = pad.SlowWalk || move == Vector2.Zero ? move : move.Normalized();
            Session?.Input.SetPadStick(-analog.Y, analog.X);
            _stickSet = true;
            if (direct) input.SetPadWalk(!merc && pad.SlowWalk && move.Length() > 0f ? move.Length() < pad.RunThreshold : null);
            else RunThreshold(input, merc, move.Length(), pad.RunThreshold);
        }
        else
        {
            ClearStick();
        }

        bool flying = FreeCamera();
        if (flying != _wasFlying)
        {
            ReleaseButtons();
            _buttonsState.Reset(down);
            _wasFlying = flying;
        }
        if (flying) down.RemoveWhere(c => IsFreeCamControl(swaps.PhysicalControl(c)));

        bool wheelOpen = input.TeamPing.WheelOpen;
        Vector2 look = pad.Aim || wheelOpen ? Stick(JoyAxis.RightX, JoyAxis.RightY, pad.DeadzoneRight) : Vector2.Zero;
        if (wheelOpen) input.TeamPing.StickDirection(look.X, look.Y);

        // After the ping wheel closes, its stick is still pushed. Ignore it until it is centred or the time is up.
        if (_wheelWas && !wheelOpen) _lookHold = WheelRecentreSeconds;
        _wheelWas = wheelOpen;
        if (_lookHold > 0)
        {
            if (look == Vector2.Zero) _lookHold = 0;
            else
            {
                _lookHold -= delta;
                look = Vector2.Zero;
            }
        }

        if (_suppressButtonsUntilRelease && down.Count == 0) _suppressButtonsUntilRelease = false;
        if (pad.Binds && !_suppressButtonsUntilRelease) UpdateButtons(input, merc, down, delta);
        else { ReleaseButtons(); _buttonsState.Reset(down); }

        if (pad.Aim && !wheelOpen && Session is { } session)
        {
            LookSettings group = Settings.LookOf(merc, pad: true);
            float k = StickCountsPerSecond * pad.LookScale * (float)delta;
            float clutch = group.ClutchOf(_clutchOne.Count > 0, _clutchTwo.Count > 0);
            (float h, float v) = PadMultipliers(session);
            string response = !merc && session.LocalPawn?.WeaponLoaded == 2 ? group.GunLookResponse : group.LookResponse;
            bool camera = session.LocalController is { } viewer && MouseLook.InCameraView(viewer);
            Vector2 shaped = Shape(look, response) * clutch * CurveGain(response, camera, merc);
            session.Input.MouseX += shaped.X * k * h;
            session.Input.MouseY -= shaped.Y * k * v * pad.VerticalScale;
            if (look != Vector2.Zero)
            {
                Capture(input);
            }
        }
    }

    private static HashSet<string> ControlsDown(int device, LookSettings swaps, float triggerThreshold)
    {
        var down = new HashSet<string>(StringComparer.Ordinal);
        if (device < 0) return down;
        foreach (string control in PadSettings.PhysicalControls)
            if (IsDown(device, swaps.PhysicalControl(control), triggerThreshold)) down.Add(control);
        return down;
    }

    /// <summary>The voice buttons in play, also while the chat line has the keys. <see cref="PadMenus"/> reads them otherwise.</summary>
    private void UpdateVoice(HashSet<string> down, LookSettings swaps, bool merc, double delta)
    {
        if (!Settings.Pad.Enabled || PlayInput is not { Enabled: true } input) return;
        if (!Settings.Pad.Binds || Device < 0 || !input.HasInputFocus)
        {
            Voice.Stop(down);
            return;
        }

        var talk = new HashSet<string>(down, StringComparer.Ordinal);
        if (Session?.LocalController is { FreeCameraFlying: not 0 }) talk.RemoveWhere(c => IsFreeCamControl(swaps.PhysicalControl(c)));
        Voice.Update(Settings.Pad.ButtonsOf(merc), talk, delta, inMenu: false);
    }

    /// <summary>
    /// The voice buttons in menus and the lobby: those of the role last played, or of the other role when it has none.
    /// </summary>
    internal static void UpdateMenuVoice(bool listening, double delta)
    {
        GameSettings settings = SettingsStore.Current;
        bool merc = s_mercLayout;
        if (!PadVoiceButtons.AnyIn(settings.Pad.ButtonsOf(merc))) merc = !merc;
        int device = PadMenus.CurrentDevice();
        HashSet<string> down = ControlsDown(device, settings.LookOf(merc, pad: true), settings.Pad.TriggerThreshold);
        if (listening && settings.Pad is { Enabled: true, Binds: true } && device >= 0)
            Voice.Update(settings.Pad.ButtonsOf(merc), down, delta, inMenu: true);
        else Voice.Stop(down);
    }

    /// <summary>Presses the buttons after the stick and bumper swaps. Also used by the controller smoke.</summary>
    internal void UpdateButtons(PlayInput input, bool merc, IReadOnlySet<string> down, double delta)
    {
        SPlayerController? pc = Session?.LocalController ?? input.Controller?.Invoke();
        SBasePawn? pawn = pc?.SBPawn;
        var context = new PadActionContext(InCamera: pc is not null && PlayerCommands.InCamera(pc), IsSpy: !merc,
            WeaponDrawn: pawn?.WeaponLoaded == 2, Scoped: pc?.bBinocularVision == true,
            CameraTransition: pc?.IsInState("s_UseObject_StickyCam_SmoothToPosition") == true,
            CameraNetwork: merc && pc?.IsInState(GadgetStates.s_UseObject_CamNetwork) == true,
            Zooming: pc is not null && (PlayerCommands.InCamera(pc) || pc.bBinocularVision || pc.IsInState(GadgetStates.s_Binoculars_Att)));
        foreach (PadBindingEvent ev in _actionState.Update(_buttonsState.Update(Settings.Pad.ButtonsOf(merc), down, delta), delta, context))
        {
            if (ev.Pressed && !input.Enabled) continue;
            if (ev.Action is PadSettings.ClutchOneAction or PadSettings.ClutchTwoAction)
            {
                HashSet<string> held = ev.Action == PadSettings.ClutchOneAction ? _clutchOne : _clutchTwo;
                if (Settings.Accessibility.Toggled("clutch"))
                {
                    if (ev.Pressed && !held.Remove(ev.Control)) held.Add(ev.Control);
                }
                else if (ev.Pressed) held.Add(ev.Control); else held.Remove(ev.Control);
                continue;
            }
            string action = ev.Action;
            if (action == "Pad:walllaser")
                action = (Session?.LocalPawn ?? input.Controller?.Invoke()?.SBPawn)?.WeaponLoaded == 2 ? "Action:weaponlaser" : "Action:wall";
            if (!ev.Pressed && down.Contains(ev.Control) && _held.TryGetValue(ev.Control, out string? key))
                input.TeamPing.CancelSource(key);
            Hold(input, ev.Control, action, ev.Pressed);
        }
    }

    private void ReleaseButtons()
    {
        _buttonsState.ReleaseAll();
        foreach (PadBindingEvent ev in _actionState.ReleaseAll())
        {
            if (PlayInput is not { } input) continue;
            if (_held.TryGetValue(ev.Control, out string? key)) input.TeamPing.CancelSource(key);
            Hold(input, ev.Control, ev.Action, false);
        }
        _clutchOne.Clear();
        _clutchTwo.Clear();
    }

    /// <summary>The pad's look multipliers (rl:input.sens) over the mouse's, which apply to all counts.</summary>
    private (float Horizontal, float Vertical) PadMultipliers(PlaySession session)
    {
        if (session.LocalController is not { } pc)
        {
            return (1f, 1f);
        }

        if (!ReferenceEquals(_padLookFor, Settings))
        {
            _padLookFor = Settings;
            _padLook = SettingsApplier.MouseLookOf(Settings, pad: true);
        }

        (float ph, float pv) = _padLook.Multipliers(pc);
        (float mh, float mv) = session.Mouse.Multipliers(pc);
        return (ph / Math.Max(1e-3f, mh), pv / Math.Max(1e-3f, mv));
    }

    /// <summary>
    /// The look stick's rate at full deflection and multiplier 1, in mouse counts a second. Reloaded writes <c>aMouseX
    /// = frame seconds x 62 x stick x multiplier x clutch x 0.5</c>. UInput::ReadInput then scales it by 2 / DeltaTime.
    /// The engine sees <c>62 x stick x multiplier x clutch</c> at any frame rate. A mouse count gives <c>0.1 x
    /// multiplier / 10 x 2 / DeltaTime</c> (<see cref="MouseLook"/>). The stick is worth 62 / (0.1 / 10 x 2) = 3100
    /// counts, or 9300 rotation units (51.1 degrees) a second.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x100b2840 (Enhanced 4.0 Beta 3): frame ms (0x1036e2bc, written at 0x100a6aae) x 62 / 1000 x 0.5 into PlayerController+0x4d4/+0x4d8 (aMouseX, aMouseY); called from the Present hook (0x100b63e0), before the next frame's ReadInput x 2 / DeltaTime (game 0x109fe9a0)")]
    public const float StickCountsPerSecond = 62f / (MouseLook.AxisEventScale / MouseLook.MultiplierDivisor * MouseLook.ReadInputScale);

    /// <summary>Reloaded's stick multiplier in a camera view, before the side's cam setting.</summary>
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x100b2840: 3.2 in place of the look multiplier while the camera-view flag 0x1036abbc is set; 0x10019b20 then scales by the pad's cam setting x 10 with fSensibiliteSouris 0.4")]
    public const float CameraStickMultiplier = 3.2f;

    /// <summary>
    /// The stick's extra multiplier, divided by the inner scale: 1x at the knee, 2x to 3x at the rim.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x100b2840: spy free or gun look / table[curve].scale, camera view 3.2 with no division; merc (look or 3.2) / table[curve].scale")]
    public static float CurveGain(string curve, bool cameraView, bool merc)
    {
        float scale = Curve(curve).Scale;
        return cameraView ? CameraStickMultiplier / (merc ? scale : 1f) : 1f / scale;
    }

    private GameSettings? _padLookFor;
    private MouseLook _padLook = new();

    public override void _ExitTree()
    {
        s_instances.Remove(this);
        ReleaseAll();
        Voice.Stop(ControlsDown(Device, Settings.LookOf(s_mercLayout, pad: true), Settings.Pad.TriggerThreshold));
    }

    private bool _lbWas;
    private bool _rbWas;

    /// <summary>The controls the free camera takes while it flies.</summary>
    private static bool IsFreeCamControl(string control) => control is "LT" or "RT" or "LB" or "RB";

    /// <summary>The free camera's controls (spec/hud/cinematic-camera.md rule 8). True while it flies.</summary>
    private bool FreeCamera()
    {
        if (Session is not { LocalController: { FreeCameraFlying: not 0 } } session)
        {
            if (Session is { } idle)
            {
                idle.Input.PadUp = 0f;
            }

            _lbWas = _rbWas = false;
            return false;
        }

        session.Input.PadUp = Godot.Input.GetJoyAxis(Device, JoyAxis.TriggerRight) - Godot.Input.GetJoyAxis(Device, JoyAxis.TriggerLeft);
        bool lb = IsDown(Device, "LB");
        bool rb = IsDown(Device, "RB");
        if (rb && !_rbWas)
        {
            session.Input.Wheel++;
        }

        if (lb && !_lbWas)
        {
            session.Input.Wheel--;
        }

        _lbWas = lb;
        _rbWas = rb;
        return true;
    }

    /// <summary>Whether a control is down. Triggers count past <paramref name="threshold"/>.</summary>
    public static bool IsDown(int device, string control, float threshold = TriggerPress) => control switch
    {
        "LT" => Godot.Input.GetJoyAxis(device, JoyAxis.TriggerLeft) > threshold,
        "RT" => Godot.Input.GetJoyAxis(device, JoyAxis.TriggerRight) > threshold,
        _ => Buttons.TryGetValue(control, out JoyButton b) && Godot.Input.IsJoyButtonPressed(device, b),
    };

    /// <summary>A stick with a radial deadzone.</summary>
    public Vector2 Stick(JoyAxis x, JoyAxis y, float deadzone)
    {
        var v = new Vector2(Godot.Input.GetJoyAxis(Device, x), Godot.Input.GetJoyAxis(Device, y));
        return Radial(v, deadzone);
    }

    /// <summary>Removes a radial deadzone: 0 inside it, rising to 1 at the rim.</summary>
    public static Vector2 Radial(Vector2 v, float deadzone)
    {
        float len = v.Length();
        if (len <= deadzone || len <= 0f)
        {
            return Vector2.Zero;
        }

        float scaled = Math.Min(1f, (len - deadzone) / Math.Max(1e-4f, 1f - deadzone));
        return v / len * scaled;
    }

    /// <summary>
    /// Reloaded's response curves (rl:input.curves). A curve shapes the stick's length after the deadzone, not each
    /// axis. The direction stays. Knee and inner scale: Linear 1 and 1, Soft 0.75 and 0.5, Medium 0.75 and 0.4,
    /// Aggressive 0.75 and 1/3. The length rises linearly to the scale at the knee, then by a square up to 1 at the
    /// rim. <see cref="CurveGain"/> makes that 1x at the knee and 2x, 2.5x or 3x at the rim.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x100b2840 (Enhanced 4.0 Beta 3): radial deadzone with rescale, table 0x103411b0 {knee, scale} = {1, 1}, {0.75, 0.5}, {0.75, 0.4}, {0.75, 0.3333}; a > knee: ((a - knee) / (1 - knee))^2 x (1 - scale) + scale, else scale / knee x a; times direction, look multiplier / scale, clutch")]
    public static Vector2 Shape(Vector2 stick, string curve)
    {
        float len = stick.Length();
        if (len <= 0f)
        {
            return Vector2.Zero;
        }

        (float knee, float scale) = Curve(curve);
        float a = Math.Min(1f, len);
        float shaped;
        if (a > knee)
        {
            float t = (a - knee) / (1f - knee);
            shaped = t * t * (1f - scale) + scale;
        }
        else
        {
            shaped = scale / knee * a;
        }

        return stick / len * shaped;
    }

    /// <summary>A response curve's knee and inner scale (Reloaded.Core table 0x103411b0).</summary>
    private static (float Knee, float Scale) Curve(string curve) => curve switch
    {
        "CurveSoft" => (0.75f, 0.5f),
        "CurveMedium" => (0.75f, 0.4f),
        "CurveAggressive" => (0.75f, 1f / 3f),
        _ => (1f, 1f),
    };

    /// <summary>Sends a key or mouse button (IK name) as a Godot event.</summary>
    public static void Send(Viewport? viewport, string ik, bool down)
    {
        switch (GodotKeys.ToEvent(ik))
        {
            case InputEventKey key:
                // Some handlers read Keycode, others PhysicalKeycode.
                key.Keycode = key.PhysicalKeycode;
                key.Pressed = down;
                BindingInput.Inject(key);
                break;
            case InputEventMouseButton button:
                // A captured pointer clicks at the middle of the window.
                Vector2 middle = viewport is null ? Vector2.Zero : viewport.GetVisibleRect().Size / 2f;
                button.Position = middle;
                button.GlobalPosition = middle;
                button.Pressed = down;
                BindingInput.Inject(button);
                break;
        }
    }

    /// <summary>Whether a text field has the keys. The pad must not type.</summary>
    private bool Typing() => GetViewport()?.GuiGetFocusOwner() is LineEdit or TextEdit;

    /// <summary>Run above the walk threshold, walk below (bFastSpeed). Mercs have no speed toggle.</summary>
    private void RunThreshold(PlayInput input, bool merc, float deflection, float threshold)
    {
        if (merc || (input.Bindings?.Layout.Bindings.Values.Any(c => c.Contains("Walk", StringComparison.OrdinalIgnoreCase)) ?? false) || Session?.LocalController is not { } pc || deflection <= 0f)
        {
            return;
        }

        bool fast = deflection >= threshold;
        if (fast != pc.bFastSpeed && fast != _wasFast && KeyFor(input, "ChangeSpeed") is { } key)
        {
            Capture(input);
            Send(GetViewport(), key, true);
            Send(GetViewport(), key, false);
        }

        _wasFast = fast;
    }

    /// <summary>Holds or releases the key bound to <paramref name="action"/> for one control.</summary>
    private void Hold(PlayInput input, string control, string action, bool down)
    {
        if (down && action is "Action:players" or "Action:scoreboard_hold")
        {
            if (_held.ContainsKey(control)) return;
            string local = "scoreboard-local:" + control + ":" + (action == "Action:players" ? "ShowConnectedPlayers" : "HoldScoreboard");
            _held[control] = local;
            SendControl(input, local, true);
            return;
        }
        if (down)
        {
            if (LocalCommandOf(action) is { } command)
            {
                input.SendLocalCommand(command);
                return;
            }
            if (action == "Action:screenshot")
            {
                UI.ScreenshotTaker.Current?.Take();
                return;
            }
            if (PadVoiceButtons.IsVoice(action)) return;
            if (action is "Action:quickchat" or "Action:chat" or "Action:teamchat")
            {
                if (_held.ContainsKey(control)) return;
                _held[control] = "chat-local:" + control;
                input.SendLocalCommand(action == "Action:quickchat" ? "QuickChat" : action == "Action:teamchat" ? "TeamTalk" : "Talk");
                return;
            }
            string? resolved = action.StartsWith(UI.ControlActions.PadPrefix, StringComparison.Ordinal)
                ? UI.ControlActions.VirtualPrefix + control + ":" + action[UI.ControlActions.PadPrefix.Length..]
                : KeyFor(input, action);
            if (_held.ContainsKey(control) || resolved is not { } key)
            {
                return;
            }

            if (!string.Equals(action, PadSettings.MenuAction, StringComparison.OrdinalIgnoreCase))
            {
                Capture(input);
            }

            SendControl(input, key, true);
            if (GodotKeys.IsPulse(key))
            {
                // The wheel has no hold: one notch per press.
                SendControl(input, key, false);
            }

            _held[control] = key;
        }
        else if (_held.Remove(control, out string? key) && !GodotKeys.IsPulse(key))
        {
            SendControl(input, key, false);
        }
    }

    /// <summary>The menus and HUD switches a button runs once per press, without a key.</summary>
    private static string? LocalCommandOf(string action) => action switch
    {
        "Action:menu" => "ShowMenu",
        "Action:session" => "DisplaySessionStatus",
        "Action:gear" => "ChangeGear",
        "Action:map" => "DisplayStrategicMap",
        "Action:er" => "SwitchEnhancedReality",
        "Action:teammatenames" => "ToggleTeammateNames",
        _ => null,
    };

    private void SendControl(PlayInput? input, string key, bool pressed)
    {
        if (key.StartsWith("chat-local:", StringComparison.Ordinal)) return;
        if (key.StartsWith("scoreboard-local:", StringComparison.Ordinal)) input?.SendLocalAction(key[(key.LastIndexOf(':') + 1)..], key, pressed);
        else if (key.StartsWith(UI.ControlActions.VirtualPrefix, StringComparison.Ordinal)) input?.Key(key, pressed);
        else Send(IsInsideTree() ? GetViewport() : null, key, pressed);
    }

    /// <summary>Captures the pointer, like a first mouse click: the play input reads keys only then.</summary>
    private static void Capture(PlayInput input)
    {
        if (input.RequireCapture && input.CapturePointer && !input.IsCaptured && DisplayServer.GetName() != "headless")
        {
            Pointer.Capture();
        }
    }

    /// <summary>The key an action names or is bound to, or Escape when no key runs ShowMenu.</summary>
    private string? KeyFor(PlayInput input, string action)
    {
        if (action.Length == 0)
        {
            return null;
        }

        if (action.StartsWith(PadSettings.KeyPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return action[PadSettings.KeyPrefix.Length..];
        }

        if (_keyOf.TryGetValue(action, out string? cached))
        {
            return cached;
        }

        string? found = null;
        if (input.Bindings is { } b)
        {
            foreach (string key in b.Layout.Bindings.Keys)
            {
                foreach (KeyAction a in b.Actions(key))
                {
                    if (string.Equals(a.Name, action, StringComparison.OrdinalIgnoreCase) && a.Kind != KeyActionKind.Axis)
                    {
                        found = key;
                        break;
                    }
                }

                if (found is not null)
                {
                    break;
                }
            }
        }

        if (found is null && string.Equals(action, PadSettings.MenuAction, StringComparison.OrdinalIgnoreCase))
        {
            found = "Escape";
        }

        _keyOf[action] = found;
        return found;
    }

    /// <summary>Releases the analog stick this node set.</summary>
    private void ClearStick()
    {
        PlayInput?.SetPadWalk(null);
        if (_stickSet)
        {
            _stickSet = false;
            Session?.Input.SetPadStick(0f, 0f);
        }
    }

    private void ReleaseAll()
    {
        ReleaseButtons();
        ClearStick();
        if (Session is { } session)
        {
            session.Input.PadUp = 0f;
        }

        if (_held.Count == 0)
        {
            return;
        }

        Viewport? viewport = IsInsideTree() ? GetViewport() : null;
        foreach (string key in _held.Values)
        {
            if (!GodotKeys.IsPulse(key))
            {
                PlayInput?.TeamPing.CancelSource(key);
                SendControl(PlayInput, key, false);
            }
        }

        _held.Clear();
    }
}
