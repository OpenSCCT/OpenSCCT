using System;
using Godot;

namespace OpenScctGame.UI;

/// <summary>
/// A piece of equipment on the "In the light" Loadout page: what is carried in a slot, or one that can be. A card that
/// cannot be pressed only shows what it holds.
/// </summary>
public partial class LightGearCard : LightButton
{
    private readonly bool _tile;
    private readonly MarginContainer _margin = new() { Name = "Margin", MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _place, _title, _note;
    private readonly TextureRect _icon;

    public LightGearCard() : this("LightGearCard", static () => { }, tile: false) { }

    /// <param name="tile">Something to choose, with a large picture. Otherwise a slot with its name above.</param>
    public LightGearCard(string name, Action pressed, bool tile) : base(name, pressed, UiLight.Slate)
    {
        _tile = tile;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _place = UiLight.Trimmed(UiLight.Label("Place", string.Empty, 16, UiLight.Dim));
        _place.Visible = !tile;
        _title = UiLight.Trimmed(UiLight.Label("Title", string.Empty, 20, UiLight.Text, UiLight.Semi));
        _note = UiLight.Trimmed(UiLight.Label("Note", string.Empty, 15, UiLight.Dim));
        _icon = new TextureRect
        {
            Name = "Icon",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.LinearWithMipmaps,
            MouseFilter = MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = tile ? SizeFlags.ShrinkBegin : SizeFlags.ShrinkEnd,
            SizeFlagsVertical = SizeFlags.ShrinkBegin,
        };
        var top = new HBoxContainer { Name = "Top", SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        _place.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        top.AddChild(_place);
        top.AddChild(_icon);
        var column = new VBoxContainer { Name = "Column", MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", -2);
        column.AddChild(top);
        column.AddChild(_title);
        column.AddChild(_note);
        _margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _margin.AddChild(column);
        AddChild(_margin);
        Relit = lit =>
        {
            _place.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Dim);
            _title.AddThemeColorOverride("font_color", lit ? UiLight.Ink : Open ? UiLight.Text : UiLight.Dim);
            _note.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Dim);
            _icon.SelfModulate = (lit ? _iconLit : _iconRest) with { A = Open ? 1f : 0.45f };
        };
        Relight();
    }

    private Color _iconRest = Colors.White, _iconLit = Colors.White;

    /// <summary>It can be had here. What is locked stays readable, so that it can be looked at.</summary>
    public bool Open { get; private set; } = true;

    public string Title => _title.Text;

    public string Note => _note.Text;

    /// <param name="rest">The picture's colour, and <paramref name="lit"/> on the lit card.</param>
    public void Set(string place, string title, string note, Texture2D? icon, Color rest, Color lit, bool open = true)
    {
        _place.Text = place;
        _title.Text = title;
        _note.Text = note;
        _icon.Texture = icon;
        (_iconRest, _iconLit, Open) = (rest, lit, open);
        AccessibilityName = place.Length > 0 ? place + ": " + title : title;
        AccessibilityDescription = note;
        TooltipText = title;
        Relight();
    }

    /// <summary>Only shows what is carried: nothing to press or to reach.</summary>
    public void Still()
    {
        FocusMode = FocusModeEnum.None;
        MouseFilter = MouseFilterEnum.Ignore;
        Disabled = true;
    }

    public void Fit(PlayRowSize size)
    {
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        CustomMinimumSize = new Vector2(0f, _tile ? compact ? 88f : medium ? 114f : 168f : compact ? 76f : medium ? 98f : 124f);
        float icon = _tile ? compact ? 36f : medium ? 54f : 76f : compact ? 26f : medium ? 38f : 52f;
        _icon.CustomMinimumSize = new Vector2(icon, icon);
        int side = compact ? 9 : medium ? 13 : 18, end = compact ? 6 : medium ? 9 : 13;
        foreach (string edge in new[] { "margin_left", "margin_right" }) _margin.AddThemeConstantOverride(edge, side);
        foreach (string edge in new[] { "margin_top", "margin_bottom" }) _margin.AddThemeConstantOverride(edge, end);
        _place.AddThemeFontSizeOverride("font_size", compact ? 13 : 16);
        _title.AddThemeFontSizeOverride("font_size", compact ? 15 : medium ? 17 : 20);
        _note.AddThemeFontSizeOverride("font_size", compact ? 12 : 15);
        Relight();
    }
}
