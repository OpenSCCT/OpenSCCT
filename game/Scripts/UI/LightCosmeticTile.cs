using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Net.Cosmetics;

namespace OpenScctGame.UI;

/// <summary>A finish in the "In the light" Armoury: picture, name and whether it is worn or unlocked.</summary>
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

    /// <summary>The item the picture shows, or null.</summary>
    public CosmeticItem? Item { get; init; }

    /// <summary>Shows the whole picture with bars beside it. Otherwise it fills the tile.</summary>
    public bool WholePicture
    {
        get => _picture.StretchMode == TextureRect.StretchModeEnum.KeepAspectCentered;
        init => _picture.StretchMode = value ? TextureRect.StretchModeEnum.KeepAspectCentered : TextureRect.StretchModeEnum.KeepAspectCovered;
    }

    /// <summary>Lets a long title wrap to a second line, with a smaller picture.</summary>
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

    /// <summary>Whether the picture was looked up.</summary>
    public bool Loaded { get; private set; }

    /// <summary>Loads a few missing pictures. Call each frame: some lists have more than sixty.</summary>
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
        // Locked finishes stay recognisable, because they can be previewed too.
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
            // A wrapping label reports no minimum height.
            int letters = compact ? 13 : medium ? 15 : 16;
            float line = _title.GetThemeFont("font").GetHeight(letters) - 4f;
            _title.AddThemeFontSizeOverride("font_size", letters);
            _title.CustomMinimumSize = new Vector2(0f, line * 2f);
            CustomMinimumSize += new Vector2(0f, line - 4f);
        }

        Relight();
    }
}
