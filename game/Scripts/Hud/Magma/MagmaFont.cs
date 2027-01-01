using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace OpenScctGame.Hud.Magma;

/// <summary>A glyph: its cell in an atlas page and its metrics in font pixels.</summary>
public readonly record struct MagmaGlyph(int X, int Y, int W, int H, int Page, int XOff, int Base, int Advance);

/// <summary>
/// A Magma bitmap font (<c>shared/ui/fonts/&lt;Font&gt;.json</c>, svm.font/1, from the game's .mft tables). Text of
/// height h scales by h / <see cref="Size"/>. Glyphs hang from a pen line <c>Base</c> rows below the top of their cell.
/// </summary>
public sealed class MagmaFont
{
    public const string Format = "svm.font/1";

    private readonly Dictionary<int, MagmaGlyph> _glyphs = new();
    private readonly List<string> _pageFiles = new();

    public string Name { get; private init; } = "";

    /// <summary>The nominal height in font pixels.</summary>
    public int Size { get; private init; } = 20;

    /// <summary>Transparent pixels around each glyph cell, 0 for the game's own pages.</summary>
    public int Padding { get; private init; }

    /// <summary>
    /// A glyph's rect in the atlas. Without padding it is half a texel smaller on every side, or the filter would pick
    /// up neighbouring glyphs.
    /// </summary>
    public Rect2 SourceRect(in MagmaGlyph g) => Padding > 0
        ? new Rect2(g.X, g.Y, g.W, g.H)
        : new Rect2(g.X + 0.5f, g.Y + 0.5f, Math.Max(0f, g.W - 1f), Math.Max(0f, g.H - 1f));

    /// <summary>The sizes of each page's copies, as a multiple of the stored page.</summary>
    private static readonly int[] Sizes = [1, 2, 4, 8];

    /// <summary>Each page's copies by <see cref="Sizes"/>, made on first draw. Empty when headless.</summary>
    private Texture2D[][] _pages = [];

    /// <summary>Font pixels drawn around a glyph's cell for its soft edge.</summary>
    public float Rim => Padding > 0 ? 0.5f : 0f;

    /// <summary>
    /// The page copy to draw at <paramref name="scale"/> screen pixels per font pixel. Its glyphs are one to two times
    /// the size on the screen so a linear filter neither blurs nor skips.
    /// </summary>
    public bool TryPage(int page, float scale, out Texture2D texture, out int size)
    {
        texture = null!;
        size = 1;
        if (page < 0 || page >= _pages.Length || _pages[page].Length == 0) return false;
        int i = CopyFor(scale, _pages[page].Length);
        texture = _pages[page][i];
        size = Sizes[i];
        return true;
    }

    /// <summary>Up to this scale the stored page is the sharpest.</summary>
    private const float StoredUpTo = 1.3f;

    internal static int CopyFor(float scale, int copies)
    {
        if (scale <= StoredUpTo) return 0;
        int i = 0;
        while (i + 1 < copies && Sizes[i] < scale - 0.01f) i++;
        return i;
    }

    public static MagmaFont Load(string path)
    {
        using FileStream stream = File.OpenRead(path);
        using JsonDocument doc = JsonDocument.Parse(stream);
        JsonElement root = doc.RootElement;
        if (!root.TryGetProperty("format", out JsonElement f) || f.GetString() != Format)
        {
            throw new InvalidDataException($"{path}: not a {Format} file");
        }

        var font = new MagmaFont
        {
            Name = root.GetProperty("name").GetString() ?? "",
            Size = Math.Max(1, root.GetProperty("size").GetInt32()),
            Padding = root.TryGetProperty("padding", out JsonElement pad) ? Math.Max(0, pad.GetInt32()) : 0,
        };
        string dir = System.IO.Path.GetDirectoryName(path) ?? ".";
        foreach (JsonElement p in root.GetProperty("pages").EnumerateArray())
        {
            font._pageFiles.Add(System.IO.Path.Combine(dir, p.GetProperty("file").GetString() ?? ""));
        }

        foreach (JsonElement g in root.GetProperty("glyphs").EnumerateArray())
        {
            font._glyphs[g.GetProperty("c").GetInt32()] = new MagmaGlyph(g.GetProperty("x").GetInt32(), g.GetProperty("y").GetInt32(),
                g.GetProperty("w").GetInt32(), g.GetProperty("h").GetInt32(), g.GetProperty("page").GetInt32(),
                g.GetProperty("xoff").GetInt32(), g.GetProperty("base").GetInt32(), g.GetProperty("adv").GetInt32());
        }

        return font;
    }

    public bool TryGlyph(char c, out MagmaGlyph glyph) => _glyphs.TryGetValue(c, out glyph);

    /// <summary>A character's advance in font pixels, or a third of the size when the font lacks it.</summary>
    public float AdvanceOf(char c) => _glyphs.TryGetValue(c, out MagmaGlyph g) && g.Advance > 0 ? g.Advance : Size / 3f;

    /// <summary>A text's width in screen pixels at <paramref name="heightPx"/>.</summary>
    public float Measure(ReadOnlySpan<char> text, float heightPx, float xScale = 1f, float trackingPx = 0f)
    {
        float k = heightPx / Size * xScale;
        float w = 0f;
        for (int i = 0; i < text.Length; i++)
        {
            w += AdvanceOf(text[i]) * k + (i + 1 < text.Length ? trackingPx : 0f);
        }

        return w;
    }

    /// <summary>Makes the page textures once. A missing file leaves its page empty.</summary>
    public void LoadPages()
    {
        if (_pages.Length == _pageFiles.Count) return;
        _pages = new Texture2D[_pageFiles.Count][];
        for (int i = 0; i < _pageFiles.Count; i++) _pages[i] = LoadPage(_pageFiles[i]);
    }

    /// <summary>
    /// A page with its enlarged copies. The game's letters are only 15 pixels high. A smooth enlargement keeps their
    /// outline and <see cref="Harden"/> makes its edge sharp again.
    /// </summary>
    private static Texture2D[] LoadPage(string file)
    {
        if (!File.Exists(file)) return [];
        using Image? stored = Image.LoadFromFile(file);
        if (stored is null || stored.IsEmpty()) return [];
        var copies = new Texture2D[Sizes.Length];
        copies[0] = ImageTexture.CreateFromImage(stored);
        int w = stored.GetWidth(), h = stored.GetHeight(), largest = Sizes[^1];
        using Image image = (Image)stored.Duplicate();
        image.Convert(Image.Format.La8);
        image.Resize(w * largest, h * largest, Image.Interpolation.Cubic);
        byte[] data = image.GetData();
        Harden(data);
        image.SetData(w * largest, h * largest, false, Image.Format.La8, data);
        for (int i = Sizes.Length - 1; i > 0; i--)
        {
            if (i < Sizes.Length - 1) image.Resize(w * Sizes[i], h * Sizes[i], Image.Interpolation.Bilinear);
            copies[i] = ImageTexture.CreateFromImage(image);
        }

        return copies;
    }

    /// <summary>Sharpens an enlarged page (grey and coverage pairs) to an edge two texels wide.</summary>
    internal static void Harden(Span<byte> pairs)
    {
        Span<byte> steep = stackalloc byte[256];
        for (int i = 0; i < 256; i++) steep[i] = (byte)Math.Clamp(((i - 127.5f) * 4f) + 127.5f, 0f, 255f);
        for (int i = 0; i + 1 < pairs.Length; i += 2)
        {
            pairs[i] = 255;
            pairs[i + 1] = steep[pairs[i + 1]];
        }
    }
}
