using System;
using Godot;

namespace OpenScctGame.UI;

/// <summary>A finish on the "In the light" Armoury: its picture, its name and whether it is worn, open or how far off it is.</summary>
public partial class LightCosmeticTile : LightButton
{
    private readonly MarginContainer _margin = new() { Name = "Margin", MouseFilter = MouseFilterEnum.Ignore };
    private readonly TextureRect _picture;
    private readonly Label _title, _note;

    public LightCosmeticTile() : this("LightCosmeticTile", string.Empty, static () => { }) { }

    public LightCosmeticTile(string name, string title, Action pressed) : base(name, pressed, UiLight.Slate)
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AccessibilityName = title;
        _margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_margin);
        var column = new VBoxContainer { Name = "Column", MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 0);
        _margin.AddChild(column);
        var ground = new ColorRect { Name = "Ground", Color = UiLight.Ink, SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        column.AddChild(ground);
        _picture = new TextureRect
        {
            Name = "Picture",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            TextureFilter = TextureFilterEnum.Linear,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _picture.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        ground.AddChild(_picture);
        _title = UiLight.Trimmed(UiLight.Label("Title", title, 18, UiLight.Text, UiLight.Semi));
        _note = UiLight.Trimmed(UiLight.Label("Note", string.Empty, 15, UiLight.Dim));
        column.AddChild(_title);
        column.AddChild(_note);
        Relit = lit =>
        {
            _title.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Text);
            _note.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Dim);
        };
        Relight();
    }

    public string Title => _title.Text;

    public string Note => _note.Text;

    public Texture2D? Picture
    {
        get => _picture.Texture;
        set => _picture.Texture = value;
    }

    public void Set(string note, bool open)
    {
        _note.Text = note;
        AccessibilityDescription = note;
        // Locked finishes stay recognisable. They can be tried on like the others.
        _picture.Modulate = open ? Colors.White : new Color(0.62f, 0.62f, 0.62f);
    }

    public void Fit(PlayRowSize size)
    {
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        CustomMinimumSize = new Vector2(0f, compact ? 104f : medium ? 132f : 176f);
        foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) _margin.AddThemeConstantOverride(side, compact ? 5 : 8);
        _title.AddThemeFontSizeOverride("font_size", compact ? 15 : medium ? 16 : 18);
        _note.AddThemeFontSizeOverride("font_size", compact ? 13 : medium ? 14 : 16);
        foreach (Label label in new[] { _title, _note }) label.AddThemeConstantOverride("line_spacing", -4);
        Relight();
    }
}
