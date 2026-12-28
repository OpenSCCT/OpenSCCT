using System;
using System.Globalization;
using Godot;

namespace OpenScctGame.UI;

/// <summary>What a row of the lobby says about its player.</summary>
public sealed record LobbyRowText(string Rank, string Name, string Detail, string State, bool Strong, bool Talking);

/// <summary>
/// A player in the "In the light" Lobby Room: the rank in the side's colour, the name with what is known about them under it,
/// and whether they are ready. A row with nothing behind it does not take the focus.
/// </summary>
public partial class LightLobbyRow : LightButton
{
    private readonly MarginContainer _margin = new() { Name = "Margin", MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _rank, _name, _talking, _detail, _state;
    private Color _side = UiLight.Text, _sideLit = UiLight.Ink;
    private bool _strong;
    private string _fullDetail = string.Empty;

    public LightLobbyRow() : this("LightLobbyRow", static () => { }, own: false) { }

    /// <param name="own">The local player's row, a shade lighter than the others.</param>
    public LightLobbyRow(string name, Action pressed, bool own) : base(name, pressed, own ? UiLight.Line : UiLight.Slate)
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _rank = UiLight.Label("Rank", string.Empty, 18, UiLight.Text, UiLight.Bold);
        _rank.HorizontalAlignment = HorizontalAlignment.Center;
        _name = UiLight.Trimmed(UiLight.Label("Name", string.Empty, 20, UiLight.Text, UiLight.Semi));
        _name.SizeFlagsHorizontal = SizeFlags.Fill;
        _talking = UiLight.Label("Talking", "Talking", 15, UiLight.Text, UiLight.Semi);
        _talking.Visible = false;
        _detail = UiLight.Trimmed(UiLight.Label("Note", string.Empty, 16, UiLight.Note));
        _state = UiLight.Label("ReadyState", string.Empty, 17, UiLight.Text, UiLight.Semi);
        foreach (Label label in new[] { _rank, _name, _talking, _detail, _state }) label.VerticalAlignment = VerticalAlignment.Center;
        var top = new NameLine(_name, _talking);
        var text = new VBoxContainer { Name = "Text", SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
        text.AddThemeConstantOverride("separation", -2);
        text.AddChild(top);
        text.AddChild(_detail);
        var line = new HBoxContainer { Name = "Line", MouseFilter = MouseFilterEnum.Ignore };
        line.AddThemeConstantOverride("separation", 10);
        line.AddChild(_rank);
        line.AddChild(text);
        line.AddChild(_state);
        _margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _margin.AddChild(line);
        AddChild(_margin);
        Relit = Colour;
        _detail.Resized += FitDetail;
        Fit(PlayRowSize.Wide, dense: false);
    }

    public string PlayerName => _name.Text;

    /// <summary>What the row says in full. A narrow row shows the first things and how many more there are.</summary>
    public string Detail => _fullDetail;

    public string State => _state.Text;

    /// <summary>The colours of the player's side. Somebody who watches has none.</summary>
    public void Wear(bool? merc)
    {
        (_side, _sideLit) = merc switch { true => (UiLight.Merc, UiLight.MercLit), false => (UiLight.Spy, UiLight.SpyLit), _ => (UiLight.Text, UiLight.Ink) };
        Relight();
    }

    public void Set(LobbyRowText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _rank.Text = text.Rank;
        _name.Text = text.Name;
        _detail.Visible = text.Detail.Length > 0;
        if (_fullDetail != text.Detail)
        {
            _fullDetail = text.Detail;
            FitDetail();
        }

        _state.Text = text.State;
        _strong = text.Strong;
        TooltipText = text.Detail.Length > 0 ? text.Name + "\n" + text.Detail : text.Name;
        AccessibilityName = text.Name;
        AccessibilityDescription = text.Detail + " " + text.State;
        Talk(text.Talking);
        Relight();
    }

    public void Talk(bool talking)
    {
        if (_talking.Visible != talking) _talking.Visible = talking;
    }

    /// <summary>Whether the row leads anywhere. Set only when it changes, so a page over this one can hold the focus back.</summary>
    public bool? Leads { get; set; }

    /// <summary>A lobby without ranks leaves no room for them.</summary>
    public void HideRank() => _rank.Visible = false;

    public void Fit(PlayRowSize size, bool dense)
    {
        bool compact = size == PlayRowSize.Compact;
        CustomMinimumSize = new Vector2(0f, compact ? 44f : size == PlayRowSize.Medium ? 54f : dense ? 58f : 78f);
        _rank.CustomMinimumSize = new Vector2(compact ? 34f : 52f, 0f);
        _margin.AddThemeConstantOverride("margin_left", _rank.Visible ? compact ? 4 : 10 : compact ? 12 : 18);
        _margin.AddThemeConstantOverride("margin_right", compact ? 8 : 18);
        _rank.AddThemeFontSizeOverride("font_size", compact ? 14 : 18);
        _name.AddThemeFontSizeOverride("font_size", compact ? 16 : size == PlayRowSize.Medium ? 18 : 21);
        _talking.AddThemeFontSizeOverride("font_size", compact ? 13 : 16);
        _detail.AddThemeFontSizeOverride("font_size", compact ? 13 : size == PlayRowSize.Medium ? 15 : 16);
        _state.AddThemeFontSizeOverride("font_size", compact ? 13 : 17);
        FitDetail();
        Relight();
    }

    private void FitDetail()
    {
        string text = _fullDetail;
        string[] parts = text.Split(", ");
        Font font = _detail.GetThemeFont("font");
        int size = _detail.GetThemeFontSize("font_size");
        for (int kept = parts.Length - 1; kept > 0 && _detail.Size.X > 1f && font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X > _detail.Size.X; kept--)
            text = string.Join(", ", parts[..kept]) + " and " + (parts.Length - kept).ToString(CultureInfo.InvariantCulture) + " more";
        if (_detail.Text != text) _detail.Text = text;
    }

    private void Colour(bool lit)
    {
        // The base constructor lights the button before this class has its labels.
        if (_state is null) return;
        _rank.AddThemeColorOverride("font_color", lit ? _sideLit : _side);
        _talking.AddThemeColorOverride("font_color", lit ? _sideLit : _side);
        _name.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Text);
        _detail.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Note);
        _state.AddThemeColorOverride("font_color", lit ? UiLight.Ink : _strong ? UiLight.Text : UiLight.Dim);
    }

    /// <summary>The name with the word Talking right behind it. A long name gives way to the word.</summary>
    private sealed partial class NameLine : Container
    {
        private const float Gap = 10f;
        private readonly Label _name, _talking;

        public NameLine() : this(new Label(), new Label()) { }

        public NameLine(Label name, Label talking)
        {
            Name = "NameLine";
            MouseFilter = MouseFilterEnum.Ignore;
            (_name, _talking) = (name, talking);
            AddChild(name);
            AddChild(talking);
        }

        public override Vector2 _GetMinimumSize() => new(0f, _name.GetCombinedMinimumSize().Y);

        public override void _Notification(int what)
        {
            if (what != NotificationSortChildren) return;
            float word = _talking.Visible ? _talking.GetCombinedMinimumSize().X + Gap : 0f;
            float text = _name.GetThemeFont("font").GetStringSize(_name.Text, HorizontalAlignment.Left, -1f, _name.GetThemeFontSize("font_size")).X + 2f;
            float name = Math.Clamp(text, 0f, Math.Max(0f, Size.X - word));
            FitChildInRect(_name, new Rect2(0f, 0f, name, Size.Y));
            if (_talking.Visible) FitChildInRect(_talking, new Rect2(name + Gap, 0f, word - Gap, Size.Y));
        }
    }
}
