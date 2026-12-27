using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScctGame.Controls;
using OpenScctGame.Tutorials;

namespace OpenScctGame.UI;

/// <summary>
/// The HUD and keys part of Learn in the "In the light" look (docs/MENUS.md). The HUD pages show the original's picture of
/// the HUD without its frame: the part the focus is on stands out and says what it is for. The keyboard pages show the
/// player's own keys for each side.
/// </summary>
public partial class HudLegendScreen
{
    /// <summary>A part of the HUD: its label on the original's page with the name without the game's texts, its place in the picture and what it is for.</summary>
    private readonly record struct HudPart(string Control, string Fallback, Rect2 At, string Use);

    /// <summary>Something to do in play. Several actions share a line where they belong together.</summary>
    private readonly record struct KeyLine(string Title, string Use, params string[] Actions);

    /// <summary>Where the screenshot lies in the original's 512 x 512 page.</summary>
    private static readonly Rect2 Screen = new(120f, 120f, 272f, 272f);

    private static readonly HudPart[] SpyParts =
    [
        new("LBLRadar", "Tactical Radar", new(0.049f, 0.088f, 0.230f, 0.255f), "What is near you, such as what your gadgets pick up. The name under it is the player who is speaking."),
        new("LBLStealth", "Enhanced Reality", new(0.289f, 0.350f, 0.091f, 0.113f), "Marks objectives and the places to reach them from. It shows how far they are and how much is done."),
        new("LBLSystemMessage", "System Messages", new(0.412f, 0.100f, 0.167f, 0.047f), "News about objectives and alarms."),
        new("LBLTime", "Remaining Time and Objectives", new(0.760f, 0.137f, 0.150f, 0.113f), "How many objectives are left and how much time the round has."),
        new("LBLInteractionMenu", "Interaction Menu", new(0.748f, 0.314f, 0.179f, 0.167f), "What you can do here. It opens where there is more than one choice."),
        new("LBLTimer", "Timers", new(0.086f, 0.346f, 0.145f, 0.402f), "Count down alarms, hacking and objectives that are under way."),
        new("LBLLife", "Life Indicator", new(0.895f, 0.478f, 0.034f, 0.292f), "Your health. When it is empty you are out until you respawn."),
        new("LBLEnergy", "Energy Indicator", new(0.863f, 0.478f, 0.034f, 0.292f), "The energy of your suit. Cloak uses it up."),
        new("LBLGadget", "Current Gadget", new(0.721f, 0.770f, 0.203f, 0.147f), "The gadget you have selected and how many are left."),
        new("LBLGameMessage", "Game Status Messages", new(0.402f, 0.694f, 0.189f, 0.083f), "Tells you what to do next and what just happened to you."),
        new("LBLAlarm", "Coop Move Indicator", new(0.125f, 0.836f, 0.071f, 0.081f), "Shows when a move with your teammate is possible."),
    ];

    private static readonly HudPart[] MercParts =
    [
        new("LBLRadar", "Tactical Radar", new(0.711f, 0.081f, 0.230f, 0.262f), "What is near you, such as alarms and what your gadgets pick up. The name under it is the player who is speaking."),
        new("LBLER", "Enhanced Reality", new(0.211f, 0.358f, 0.086f, 0.110f), "Marks the objectives you protect. It shows how far they are and how much is done."),
        new("LBLSystemMessage", "System Messages", new(0.429f, 0.105f, 0.164f, 0.047f), "News about objectives and alarms."),
        new("LBLAlarm", "Alarm Indicator", new(0.417f, 0.316f, 0.186f, 0.069f), "Warns you while an objective is under attack."),
        new("LBLRObj", "Remaining Objectives", new(0.071f, 0.147f, 0.120f, 0.051f), "How many objectives the spies still need."),
        new("LBLTime", "Remaining Time", new(0.091f, 0.203f, 0.108f, 0.039f), "How much time the round has."),
        new("LBLLocalMsg", "Local Messages", new(0.279f, 0.473f, 0.157f, 0.042f), "Short notes about your weapon, beside your aim."),
        new("LBLReticule", "Reticle", new(0.434f, 0.392f, 0.145f, 0.248f), "Where you aim. The arrows around it point to loud sounds: front, back, left, right, above and below."),
        new("LBLTimer", "Timers", new(0.775f, 0.346f, 0.150f, 0.409f), "Count down alarms, hacking and objectives that are under way."),
        new("LBLInteraction", "Interaction Menu", new(0.740f, 0.762f, 0.184f, 0.167f), "What you can do here, such as the kind of mine to place."),
        new("LBLLife", "Life Indicator", new(0.074f, 0.475f, 0.037f, 0.289f), "Your health. When it is empty you are out until you respawn."),
        new("LBLAmmo", "Position Indicator", new(0.108f, 0.703f, 0.037f, 0.061f), "Whether you stand or crouch."),
        new("LBLGameMessage", "Game Status Messages", new(0.402f, 0.728f, 0.189f, 0.051f), "Tells you what to do next and what just happened to you."),
        new("LBLGadget", "Current Gadget", new(0.078f, 0.777f, 0.206f, 0.152f), "The gadget you have selected and how many are left."),
    ];

    /// <summary>What the original's keyboard page names, and the actions added since. A line without words takes the action's own.</summary>
    private static readonly KeyLine[] KeyLines =
    [
        new("Move", "Walk and run in the four directions.", "forward", "left", "back", "right"),
        new("Jump", string.Empty, "jump"),
        new("Crouch", string.Empty, "crouch"),
        new("Roll", string.Empty, "roll"),
        new("Walk slowly", string.Empty, "speed"),
        new("Interact", string.Empty, "use"),
        new("Back to wall", string.Empty, "wall"),
        new("Co-op move", string.Empty, "coop"),
        new("Fire", string.Empty, "fire"),
        new("Use gadget", string.Empty, "altfire"),
        new("Choose a gadget", "Each key takes the gadget of one slot in hand.", "slot1", "slot2", "slot3", "slot4"),
        new("Ready weapon", string.Empty, "ready"),
        new("Reload", string.Empty, "reload"),
        new("Fire mode", string.Empty, "rof"),
        new("Hold breath", string.Empty, "breath"),
        new("Cloak", string.Empty, "cloak"),
        new("Laser", string.Empty, "weaponlaser"),
        new("Laser sight", string.Empty, "laser"),
        new("Flashlight", string.Empty, "torch"),
        new("Previous camera", string.Empty, "sticky"),
        new("Switch vision", string.Empty, "visioncycle"),
        new("Look closer", string.Empty, "scope"),
        new("Zoom", "Closer and further away, in views that can zoom.", "zoomin", "zoomout"),
        new("Enhanced reality", string.Empty, "er"),
        new("Hack radio", string.Empty, "hackcomms"),
        new("Talk", string.Empty, "chat"),
        new("Game status", "Shows both teams and how the round stands.", "session"),
        new("Game menu", string.Empty, "menu"),
    ];

    private readonly List<(LightValueRow Row, Action Show)> _lines = [];
    private readonly List<string> _boundKeys = [];
    private LightCareerFrame? _frame;
    private HBoxContainer? _lightBody;
    private VBoxContainer? _nav, _rows;
    private LightChoices? _pages;
    private LightFigure? _figure;
    private LightKeyboard? _keyboard;
    private LightLearnPanel? _panel;
    private int _line;
    private bool _under;

    /// <summary>Shows the page as it is without the original's pictures (tests).</summary>
    internal bool PreviewEmpty { get; init; }

    private bool KeysPage => Page is HudLegendPage.Keyboard1 or HudLegendPage.Keyboard2;

    private int Team => Page is HudLegendPage.SpyHud or HudLegendPage.Keyboard1 ? 0 : 1;

    private void BuildLight()
    {
        BuildCanvas(responsive: true);
        LightLearn.Team = Team;
        _frame = LightLearn.Frame(this, PageCanvas, LearnPart.Hud, FocusLine, ("Enter", "A", "Next"), ("Tab", string.Empty, "Next group"));
        _frame.Groups = () => [(_pages!.Current!, [_pages]), (_lines[_line].Row, [_rows!])];
        _lightBody = new HBoxContainer { Name = "HudBody" };
        _frame.Add(_lightBody);
        _nav = new VBoxContainer { Name = "HudNav" };
        _lightBody.AddChild(_nav);
        _pages = new LightChoices("Page", at =>
        {
            if (at != (int)Page) Show(GetTree(), (HudLegendPage)at);
        });
        _pages.Set(["Spy HUD", "Merc HUD", "Spy keys", "Merc keys"], (int)Page);
        _nav.AddChild(_pages);
        _rows = new VBoxContainer { Name = "HudRows", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _nav.AddChild(new LightScroll("HudScroll", _rows));
        if (KeysPage) BuildKeys();
        else BuildHud();
        FitLight();
        ShowLine(0);
        FocusLine();
    }

    private void BuildHud()
    {
        (string section, string texture, HudPart[] parts) = Team == 0
            ? ("View_Hud_Spy", "SPY_Tutorial2_User_Interface", SpyParts)
            : ("View_Hud_Sentry", "SENTRY_Tutorial2_User_Interface", MercParts);
        _figure = new LightFigure("Picture", "The picture comes with the menu content. Install it under Maps and content.");
        if (!PreviewEmpty && UiStyle.Assets?.Texture("Tutorials_PC", texture) is { } page)
        {
            Vector2 scale = page.GetSize() / 512f;
            _figure.Picture = new AtlasTexture { Atlas = page, Region = new Rect2(Screen.Position * scale, Screen.Size * scale), FilterClip = true };
        }
        else _figure.Picture = null;

        AddPanel(_figure);
        foreach (HudPart part in parts)
        {
            string name = LightLearn.Sentence(TutorialText.Caption(section, part.Control + ".Caption", part.Fallback));
            // The original's longest name does not fit beside the picture.
            if (name == "Remaining time and objectives") name = "Time and objectives";
            AddLine(name, string.Empty, () =>
            {
                _figure.Part = part.At;
                _panel!.Set(LightLearn.SideName(Team) + " HUD", LightLearn.SideColour(Team), name, part.Use);
            });
        }
    }

    private void BuildKeys()
    {
        KeyLayout layout = InputBindings.Load(LightSides.Side(Team), null, seedInputMap: false).Layout;
        _keyboard = new LightKeyboard();
        AddPanel(_keyboard);
        foreach (KeyLine line in KeyLines)
        {
            ControlAction[] actions = [.. line.Actions.Select(id => ControlActions.All.First(a => a.Id == id)).Where(a => a.Available && (Team == 0 ? a.Spy : a.Merc))];
            if (actions.Length == 0) continue;
            // The first key of each action, in the order the player gave them.
            string[] inputs = [.. actions.Select(a => layout.InputOrder(a.Id, layout.Bindings.Where(b => layout.Expanded(b.Value).Any(a.Matches)).Select(b => b.Key)).FirstOrDefault()).OfType<string>()];
            string keys = inputs.Length == 0 ? "Not set" : string.Join(' ', inputs.Select(KeyName));
            string use = line.Use.Length > 0 ? line.Use : actions[0].Description;
            string[] parts = [.. inputs.SelectMany(LightKeyboard.Parts)];
            _boundKeys.AddRange(parts);
            AddLine(line.Title, keys, () =>
            {
                _keyboard.Show(_boundKeys, parts);
                _panel!.Set(LightLearn.SideName(Team) + " keys", LightLearn.SideColour(Team), line.Title, use, ("Key", keys), ("Change it", "In Options, under bindings"));
            });
        }
    }

    /// <summary>A key's name in ordinary letters.</summary>
    private static string KeyName(string input) => BindingKey.TryParse(input, out BindingKey key) && key.Modifiers != BindingModifiers.None ? key.Format(KeyName, "+") : input switch
    {
        "LeftMouse" => "Left mouse",
        "RightMouse" => "Right mouse",
        "MiddleMouse" => "Middle mouse",
        "MouseWheelUp" => "Wheel up",
        "MouseWheelDown" => "Wheel down",
        "MouseX1" => "Mouse 4",
        "MouseX2" => "Mouse 5",
        "PageUp" => "PgUp",
        "PageDown" => "PgDn",
        "Escape" => "Esc",
        "CapsLock" => "Caps",
        _ => GodotKeys.DisplayName(input),
    };

    private void AddPanel(Control figure)
    {
        _panel = new LightLearnPanel("HudPanel", figure) { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _lightBody!.AddChild(_panel);
    }

    private void AddLine(string name, string value, Action show)
    {
        int at = _lines.Count;
        var row = new LightValueRow("Line" + at, static () => { });
        row.Set(name, value);
        row.FocusEntered += () => ShowLine(at);
        LightLearn.OnEnter(row, () => _lines[(at + 1) % _lines.Count].Row.GrabFocus());
        _lines.Add((row, show));
        _rows!.AddChild(row);
    }

    private void ShowLine(int line)
    {
        _line = line;
        for (int i = 0; i < _lines.Count; i++) _lines[i].Row.Mark(i == line ? LightEdge.Left : LightEdge.None);
        _lines[line].Show();
    }

    private void FocusLine() => _lines[_line].Row.GrabFocus();

    private void FitLight()
    {
        bool changed = _frame!.Fit(LayoutSize);
        PlayRowSize size = _frame.Size!.Value;
        bool under = KeysPage || LightSides.Under(LayoutSize, size);
        if (!changed && under == _under) return;
        _under = under;
        bool compact = size == PlayRowSize.Compact;
        _lightBody!.AddThemeConstantOverride("separation", compact ? 12 : 28);
        _nav!.CustomMinimumSize = new Vector2(compact ? 250f : size == PlayRowSize.Medium ? 284f : 330f, 0f);
        _nav.AddThemeConstantOverride("separation", compact ? 8 : 14);
        _rows!.AddThemeConstantOverride("separation", compact ? 2 : 4);
        _pages!.Fit(compact);
        foreach ((LightValueRow row, _) in _lines) row.Fit(compact);
        _panel!.Fit(size, under, KeysPage ? compact ? 0.5f : 0.42f : under && !compact ? 0.24f : 0.3f);
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        if (_frame is null) return;
        FitLight();
        _frame.Process();
    }

    public override void _Input(InputEvent @event) => _frame?.Input(@event);

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (_frame is { } frame) frame.Escape(@event);
        else base._UnhandledKeyInput(@event);
    }

    public override void _ExitTree() => _frame?.Release();
}
