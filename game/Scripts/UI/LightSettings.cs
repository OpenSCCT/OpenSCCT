using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace OpenScctGame.UI;

/// <summary>A choice between a few options side by side. The chosen one carries the paper line.</summary>
public partial class LightChoices : GridContainer
{
    private readonly Action<int> _chosen;
    private readonly List<LightButton> _buttons = [];
    private bool _compact;

    public LightChoices() : this("LightChoices", static _ => { }) { }

    public LightChoices(string name, Action<int> chosen)
    {
        Name = name;
        _chosen = chosen;
        AddThemeConstantOverride("h_separation", 0);
        AddThemeConstantOverride("v_separation", 2);
    }

    public IReadOnlyList<LightButton> Buttons => _buttons;

    /// <summary>The chosen option's button, else the first.</summary>
    public LightButton? Current { get; private set; }

    public void Set(IReadOnlyList<string> options, int chosen)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.SequenceEqual(_buttons.Select(b => b.Text)))
        {
            foreach (LightButton old in _buttons)
            {
                RemoveChild(old);
                old.QueueFree();
            }

            _buttons.Clear();
            // Four words do not fit side by side.
            Columns = options.Count > 3 ? 2 : Math.Max(1, options.Count);
            for (int i = 0; i < options.Count; i++)
            {
                int at = i;
                var button = new LightButton(Name + "_" + i, () => _chosen(at), UiLight.Ink) { Text = options[i], SizeFlagsHorizontal = SizeFlags.ExpandFill };
                _buttons.Add(button);
                AddChild(button);
            }

            Fit(_compact);
        }

        for (int i = 0; i < _buttons.Count; i++) _buttons[i].Mark(i == chosen ? LightEdge.Bottom : LightEdge.None);
        Current = _buttons.ElementAtOrDefault(chosen) ?? _buttons.FirstOrDefault();
    }

    public void Fit(bool compact)
    {
        _compact = compact;
        foreach (LightButton button in _buttons)
        {
            // Equal parts of the row, whatever the words need.
            button.CustomMinimumSize = new Vector2(0f, compact ? 34f : 46f);
            button.Padding = 4f;
            button.AddThemeFontSizeOverride("font_size", compact ? 14 : 17);
            button.Relight();
        }
    }
}

/// <summary>A number with a button to lower and one to raise it. Holding a button goes on.</summary>
public partial class LightStepper : HBoxContainer
{
    private const double HoldSeconds = 0.45, RepeatSeconds = 0.07;

    private readonly Action<int> _step;
    private readonly Label _caption, _value;
    private double _held;

    public LightStepper() : this("LightStepper", static _ => { }) { }

    public LightStepper(string name, Action<int> step)
    {
        Name = name;
        _step = step;
        AddThemeConstantOverride("separation", 0);
        _caption = UiLight.Trimmed(UiLight.Label("Caption", string.Empty, 18, UiLight.Text));
        _caption.VerticalAlignment = VerticalAlignment.Center;
        _value = UiLight.Label("Value", string.Empty, 18, UiLight.Text, UiLight.Semi);
        _value.HorizontalAlignment = HorizontalAlignment.Center;
        _value.VerticalAlignment = VerticalAlignment.Center;
        _value.AddThemeStyleboxOverride("normal", UiLight.Fill(UiLight.Ink));
        AddChild(_caption);
        Less = Step("Less", "–", -1);
        AddChild(_value);
        More = Step("More", "+", 1);
        Fit(compact: false);

        LightButton Step(string part, string sign, int by)
        {
            var button = new LightButton(name + part, () => _step(by), UiLight.Line) { Text = sign, ActionMode = BaseButton.ActionModeEnum.Press };
            AddChild(button);
            return button;
        }
    }

    /// <summary>Right and Left go from one button to the other, past the number between them.</summary>
    public override void _Ready()
    {
        Less.FocusNeighborRight = Less.GetPathTo(More);
        More.FocusNeighborLeft = More.GetPathTo(Less);
    }

    public LightButton Less { get; }

    public LightButton More { get; }

    public string Value => _value.Text;

    public void Set(string caption, string value)
    {
        _caption.Text = caption;
        _value.Text = value;
        Less.AccessibilityName = "Less: " + caption;
        More.AccessibilityName = "More: " + caption;
        Less.AccessibilityDescription = More.AccessibilityDescription = value;
    }

    public void Fit(bool compact)
    {
        float side = compact ? 34f : 44f;
        UiLight.Style(_caption, compact ? 15 : 18, UiLight.Text);
        UiLight.Style(_value, compact ? 15 : 18, UiLight.Text, UiLight.Semi);
        _value.CustomMinimumSize = new Vector2(compact ? 58f : 84f, side);
        foreach (LightButton button in new[] { Less, More })
        {
            button.CustomMinimumSize = new Vector2(side, side);
            button.AddThemeFontSizeOverride("font_size", compact ? 18 : 22);
        }
    }

    public override void _Process(double delta)
    {
        int by = More.IsPressed() ? 1 : Less.IsPressed() ? -1 : 0;
        if (by == 0 || !IsVisibleInTree())
        {
            _held = 0;
            return;
        }

        _held += delta;
        if (_held < HoldSeconds) return;
        _held -= RepeatSeconds;
        _step(by);
    }
}

/// <summary>A setting's name with its value at the right. A press changes it or opens it.</summary>
public partial class LightValueRow : LightButton
{
    private readonly Label _caption, _value;
    private readonly MarginContainer _margin = new() { Name = "Margin", MouseFilter = MouseFilterEnum.Ignore };

    public LightValueRow() : this("LightValueRow", static () => { }) { }

    public LightValueRow(string name, Action pressed) : base(name, pressed, UiLight.Slate)
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _caption = UiLight.Trimmed(UiLight.Label("Caption", string.Empty, 18, UiLight.Text, UiLight.Semi));
        _value = UiLight.Label("Value", string.Empty, 18, UiLight.Note);
        _caption.VerticalAlignment = _value.VerticalAlignment = VerticalAlignment.Center;
        var line = new HBoxContainer { Name = "Line", MouseFilter = MouseFilterEnum.Ignore };
        line.AddThemeConstantOverride("separation", 12);
        line.AddChild(_caption);
        line.AddChild(_value);
        _margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _margin.AddChild(line);
        AddChild(_margin);
        Relit = lit =>
        {
            _caption.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Text);
            _value.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Note);
        };
        Fit(compact: false);
    }

    public string Value => _value.Text;

    public void Set(string caption, string value)
    {
        _caption.Text = caption;
        _value.Text = value;
        AccessibilityName = caption;
        AccessibilityDescription = value;
    }

    /// <param name="twoLines">Gives a caption too long for a compact row a second line.</param>
    public void Fit(bool compact, bool twoLines = false)
    {
        CustomMinimumSize = new Vector2(0f, twoLines ? 54f : compact ? 36f : 46f);
        _margin.AddThemeConstantOverride("margin_left", compact ? 10 : 14);
        _margin.AddThemeConstantOverride("margin_right", compact ? 10 : 14);
        _caption.AutowrapMode = twoLines ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off;
        _caption.MaxLinesVisible = twoLines ? 2 : -1;
        _caption.ClipText = !twoLines; // A label that wraps and clips asks for no height and shows nothing.
        _caption.AddThemeFontSizeOverride("font_size", compact ? 15 : 18);
        _value.AddThemeFontSizeOverride("font_size", compact ? 15 : 18);
        Relight();
    }
}

/// <summary>A map as a picture with its name. The session's map carries the paper line while something else is lit.</summary>
public partial class LightMapTile : LightButton
{
    private readonly TextureRect _picture;
    private readonly Label _title, _code;

    public LightMapTile() : this(string.Empty, string.Empty, static () => { }) { }

    /// <param name="code">Shows the map's code after its name: several maps have the same one.</param>
    public LightMapTile(string map, string title, Action pressed, bool code = false) : base("Map_" + map, pressed, UiLight.Slate)
    {
        Map = map;
        Title = title;
        TooltipText = title == map ? title : title + " (" + map + ")";
        AccessibilityName = title;
        var column = new VBoxContainer { Name = "Column", MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 0);
        column.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, LayoutPresetMode.Minsize, 4);
        var frame = new PanelContainer { Name = "Frame", SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore, ClipContents = true };
        frame.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Ink));
        _picture = new TextureRect
        {
            Name = "Picture",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            TextureFilter = TextureFilterEnum.LinearWithMipmaps,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        frame.AddChild(_picture);
        column.AddChild(frame);
        _title = UiLight.Trimmed(UiLight.Label("Title", title, 17, UiLight.Text, UiLight.Semi));
        _title.VerticalAlignment = VerticalAlignment.Center;
        _code = UiLight.Label("Code", map, 14, UiLight.Dim);
        _code.VerticalAlignment = VerticalAlignment.Center;
        _code.Visible = code;
        var names = new HBoxContainer { Name = "Names", MouseFilter = MouseFilterEnum.Ignore };
        names.AddThemeConstantOverride("separation", 0);
        names.AddChild(_title);
        names.AddChild(_code);
        column.AddChild(names);
        AddChild(column);
        Relit = lit =>
        {
            _title.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Text);
            _code.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Dim);
        };
        Relight();
    }

    public string Map { get; }

    public string Title { get; }

    /// <summary>The picture has been looked up. A map without one keeps the dark frame.</summary>
    public bool Loaded { get; private set; }

    public void Load(Texture2D? picture)
    {
        Loaded = true;
        _picture.Texture = picture;
    }

    public void Fit(float width, bool compact)
    {
        float name = compact ? 30f : 40f;
        CustomMinimumSize = new Vector2(width, MathF.Floor((width - 8f) * 0.53f) + name + 8f);
        _title.CustomMinimumSize = new Vector2(0f, name);
        _title.AddThemeFontSizeOverride("font_size", compact ? 14 : 17);
        _title.AddThemeStyleboxOverride("normal", new StyleBoxEmpty { ContentMarginLeft = compact ? 6f : 10f, ContentMarginRight = 6f });
        _code.AddThemeFontSizeOverride("font_size", compact ? 12 : 14);
        _code.AddThemeStyleboxOverride("normal", new StyleBoxEmpty { ContentMarginRight = compact ? 6f : 10f });
    }
}
