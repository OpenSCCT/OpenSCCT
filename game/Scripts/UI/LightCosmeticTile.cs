using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Net.Cosmetics;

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

    /// <summary>What the tile's picture shows, or null for none.</summary>
    public CosmeticItem? Item { get; init; }

    /// <summary>All of the picture shows, with bars beside it. A finish fills the tile instead.</summary>
    public bool WholePicture
    {
        get => _picture.StretchMode == TextureRect.StretchModeEnum.KeepAspectCentered;
        init => _picture.StretchMode = value ? TextureRect.StretchModeEnum.KeepAspectCentered : TextureRect.StretchModeEnum.KeepAspectCovered;
    }

    /// <summary>A long title goes on to a second line. The picture gives up the room.</summary>
    public bool TwoLines
    {
        get => _title.MaxLinesVisible == 2;
        init
        {
            if (!value) return;
            _title.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
            _title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _title.MaxLinesVisible = 2;
        }
    }

    /// <summary>The picture has been looked up.</summary>
    public bool Loaded { get; private set; }

    /// <summary>Loads a few of the missing pictures. Called each frame: some lists have sixty and more.</summary>
    public static void LoadSome(IEnumerable<LightCosmeticTile> tiles)
    {
        foreach (LightCosmeticTile tile in tiles.Where(t => !t.Loaded && t.Item is not null).Take(3))
        {
            tile.Loaded = true;
            tile.Picture = CosmeticThumbs.For(tile.Item!, 128);
        }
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
        if (TwoLines)
        {
            // A label that wraps asks for no height of its own.
            int letters = compact ? 13 : medium ? 15 : 16;
            float line = _title.GetThemeFont("font").GetHeight(letters) - 4f;
            _title.AddThemeFontSizeOverride("font_size", letters);
            _title.CustomMinimumSize = new Vector2(0f, line * 2f);
            CustomMinimumSize += new Vector2(0f, line - 4f);
        }

        Relight();
    }
}
