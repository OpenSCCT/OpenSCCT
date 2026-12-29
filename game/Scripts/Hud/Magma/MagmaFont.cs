using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace OpenScctGame.Hud.Magma;

/// <summary>One glyph of a Magma bitmap font: its cell in a (top-down) atlas page and its metrics in font pixels.</summary>
public readonly record struct MagmaGlyph(int X, int Y, int W, int H, int Page, int XOff, int Base, int Advance);

/// <summary>
/// A Magma bitmap font (<c>shared/ui/fonts/&lt;Font&gt;.json</c>, svm.font/1, from the game's .mft glyph tables). Text
/// of Magma height h scales glyphs by h / <see cref="Size"/>; glyphs hang from a pen line <c>Base</c> rows below
/// the top of their cell.
/// </summary>
public sealed class MagmaFont
{
    public const string Format = "svm.font/1";

    private readonly Dictionary<int, MagmaGlyph> _glyphs = new();
    private readonly List<string> _pageFiles = new();

    public string Name { get; private init; } = "";

    /// <summary>Nominal height in font pixels.</summary>
    public int Size { get; private init; } = 20;

    /// <summary>Transparent pixels round every glyph cell in the pages (0 for the game's edge-to-edge pages).</summary>
    public int Padding { get; private init; }

    /// <summary>
    /// The atlas rect to sample for a glyph. With padded pages it is the exact cell. Without padding a filtered
    /// draw would pick up the neighbouring cells, so the rect is inset half a texel on every side (this loses the
    /// edge rows at small scales, which is why the converter pads the pages).
    /// </summary>
    public Rect2 SourceRect(in MagmaGlyph g) => Padding > 0
        ? new Rect2(g.X, g.Y, g.W, g.H)
        : new Rect2(g.X + 0.5f, g.Y + 0.5f, Math.Max(0f, g.W - 1f), Math.Max(0f, g.H - 1f));

    /// <summary>How many times the stored size each copy of a page has. The first is the page as stored.</summary>
    private static readonly int[] Sizes = [1, 2, 4, 8];

    /// <summary>The copies of every page in the order of <see cref="Sizes"/>, made on first draw (empty headless or when missing).</summary>
    private Texture2D[][] _pages = [];

    /// <summary>Font pixels taken in round a glyph's cell, for the soft rim of its outermost strokes.</summary>
    public float Rim => Padding > 0 ? 0.5f : 0f;

    /// <summary>
    /// The page to draw a glyph from at <paramref name="scale"/> screen pixels to a font pixel, and that page's size.
    /// The copy is at least as large as the glyph on the screen and less than twice as large, so a linear filter
    /// neither blurs nor skips anything. Letters near their stored size come from the page as stored.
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

    /// <summary>Up to this enlargement the page as stored is the clearest: its strokes still fill whole pixels.</summary>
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

    /// <summary>Advance of a character in font pixels (a third of the size for characters the font lacks).</summary>
    public float AdvanceOf(char c) => _glyphs.TryGetValue(c, out MagmaGlyph g) && g.Advance > 0 ? g.Advance : Size / 3f;

    /// <summary>Width in screen pixels of <paramref name="text"/> at <paramref name="heightPx"/>.</summary>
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

    /// <summary>Makes the page textures once. A page whose file is missing stays empty.</summary>
    public void LoadPages()
    {
        if (_pages.Length == _pageFiles.Count) return;
        _pages = new Texture2D[_pageFiles.Count][];
        for (int i = 0; i < _pageFiles.Count; i++) _pages[i] = LoadPage(_pageFiles[i]);
    }

    /// <summary>
    /// A page as stored and its larger copies. The game's letters are 15 pixels high, so a plain stretch blurs them on
    /// any screen of today. A smooth enlargement keeps the outline where half coverage was, and <see cref="Harden"/>
    /// makes it a clean edge again.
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

    /// <summary>Grey and coverage pairs of an enlarged page: white letters whose edge is two texels wide round half coverage.</summary>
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
