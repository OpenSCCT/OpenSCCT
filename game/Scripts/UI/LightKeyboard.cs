using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScctGame.Controls;

namespace OpenScctGame.UI;

/// <summary>
/// A keyboard and a mouse, drawn. Keys with a job are lighter than the others and the shown ones have the paper line. Keys
/// have the names the key layouts use.
/// </summary>
public partial class LightKeyboard : Control
{
    private const float Across = 22.4f, Down = 6.5f;

    private static readonly List<(string Key, string Text, Rect2 At)> Keys = Build();

    private HashSet<string> _used = new(StringComparer.OrdinalIgnoreCase), _shown = new(StringComparer.OrdinalIgnoreCase);

    public LightKeyboard()
    {
        Name = "Keyboard";
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = true;
        Resized += QueueRedraw;
    }

    /// <summary>The keys the shown action has (tests).</summary>
    internal IReadOnlyCollection<string> Shown => _shown;

    public static bool Has(string key) => Keys.Any(k => string.Equals(k.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <param name="used">Every key with a job.</param>
    /// <param name="shown">The keys to point out.</param>
    public void Show(IEnumerable<string> used, IEnumerable<string> shown)
    {
        _used = new(used, StringComparer.OrdinalIgnoreCase);
        _shown = new(shown, StringComparer.OrdinalIgnoreCase);
        QueueRedraw();
    }

    /// <summary>The keys an input needs: "Ctrl+H" has two.</summary>
    public static IEnumerable<string> Parts(string input)
    {
        if (!BindingKey.TryParse(input, out BindingKey key)) return [input];
        return new[] { "Ctrl", "Shift", "Alt" }.Where(m => (key.HeldModifiers & BindingKey.ModifierOf(m)) != BindingModifiers.None).Append(key.Base);
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), UiLight.Ink);
        float unit = Math.Min((Size.X - 24f) / Across, (Size.Y - 24f) / Down);
        if (unit < 4f || (UiLight.Semi ?? ThemeDB.FallbackFont) is not { } font) return;
        Vector2 from = (Size - (new Vector2(Across, Down) * unit)) * 0.5f;
        float gap = Math.Max(1.5f, unit * 0.05f);
        foreach (bool shown in new[] { false, true })
        {
            foreach ((string key, string text, Rect2 at) in Keys)
            {
                if (_shown.Contains(key) != shown) continue;
                var box = new Rect2(from + (at.Position * unit), at.Size * unit).Grow(-gap);
                bool used = shown || _used.Contains(key);
                DrawRect(box, used ? UiLight.Line : UiLight.Base);
                if (shown) DrawRect(box, UiLight.Paper, false, Math.Max(2f, unit * 0.07f));
                int size = Math.Max(8, (int)(unit * (text.Length > 1 ? 0.27f : 0.4f)));
                Vector2 extent = font.GetStringSize(text, HorizontalAlignment.Left, -1f, size);
                if (extent.X > box.Size.X - 2f) continue;
                DrawString(font, box.GetCenter() + new Vector2(-extent.X * 0.5f, (font.GetAscent(size) - font.GetDescent(size)) * 0.5f), text,
                    HorizontalAlignment.Left, -1f, size, used ? UiLight.Text : UiLight.Dim with { A = 0.55f });
            }
        }
    }

    private static List<(string, string, Rect2)> Build()
    {
        var keys = new List<(string, string, Rect2)>();
        Row(0f, 0f, ("Escape", "Esc", 1f), ("", "", 1f), ("F1", "F1", 1f), ("F2", "F2", 1f), ("F3", "F3", 1f), ("F4", "F4", 1f), ("", "", 0.5f),
            ("F5", "F5", 1f), ("F6", "F6", 1f), ("F7", "F7", 1f), ("F8", "F8", 1f), ("", "", 0.5f), ("F9", "F9", 1f), ("F10", "F10", 1f), ("F11", "F11", 1f), ("F12", "F12", 1f),
            ("", "", 0.3f), ("PrintScrn", "Prt", 1f), ("ScrollLock", "Scr", 1f), ("Pause", "Pse", 1f));
        Row(0f, 1.4f, [("Tilde", "`", 1f), .. "1234567890".Select(c => (c.ToString(), c.ToString(), 1f)), ("Minus", "-", 1f), ("Equals", "=", 1f), ("Backspace", "Back", 2f),
            ("", "", 0.3f), ("Insert", "Ins", 1f), ("Home", "Hm", 1f), ("PageUp", "PgU", 1f)]);
        Row(0f, 2.4f, [("Tab", "Tab", 1.5f), .. "QWERTYUIOP".Select(c => (c.ToString(), c.ToString(), 1f)), ("LeftBracket", "[", 1f), ("RightBracket", "]", 1f), ("Backslash", "\\", 1.5f),
            ("", "", 0.3f), ("Delete", "Del", 1f), ("End", "End", 1f), ("PageDown", "PgD", 1f)]);
        Row(0f, 3.4f, [("CapsLock", "Caps", 1.75f), .. "ASDFGHJKL".Select(c => (c.ToString(), c.ToString(), 1f)), ("Semicolon", ";", 1f), ("SingleQuote", "'", 1f), ("Enter", "Enter", 2.25f)]);
        Row(0f, 4.4f, [("Shift", "Shift", 2.25f), .. "ZXCVBNM".Select(c => (c.ToString(), c.ToString(), 1f)), ("Comma", ",", 1f), ("Period", ".", 1f), ("Slash", "/", 1f), ("Shift", "Shift", 2.75f),
            ("", "", 1.3f), ("Up", "Up", 1f)]);
        Row(0f, 5.4f, ("Ctrl", "Ctrl", 1.5f), ("", "", 1f), ("Alt", "Alt", 1.5f), ("Space", "Space", 7f), ("Alt", "Alt", 1.5f), ("", "", 1f), ("Ctrl", "Ctrl", 1.5f),
            ("", "", 0.3f), ("Left", "Lt", 1f), ("Down", "Dn", 1f), ("Right", "Rt", 1f));
        // The mouse: two buttons with the wheel between them, the side buttons on the body.
        keys.Add(("LeftMouse", "Left", new Rect2(19.1f, 1.4f, 1.15f, 2f)));
        keys.Add(("MouseWheelUp", "+", new Rect2(20.25f, 1.4f, 0.8f, 0.6f)));
        keys.Add(("MiddleMouse", "Mid", new Rect2(20.25f, 2f, 0.8f, 0.8f)));
        keys.Add(("MouseWheelDown", "-", new Rect2(20.25f, 2.8f, 0.8f, 0.6f)));
        keys.Add(("RightMouse", "Right", new Rect2(21.05f, 1.4f, 1.15f, 2f)));
        keys.Add(("MouseX2", "5", new Rect2(19.1f, 3.4f, 0.8f, 0.75f)));
        keys.Add(("MouseX1", "4", new Rect2(19.1f, 4.15f, 0.8f, 0.75f)));
        keys.Add(("MouseBody", "Mouse", new Rect2(19.9f, 3.4f, 2.3f, 3f)));
        return keys;

        void Row(float x, float y, params (string Key, string Text, float Wide)[] row)
        {
            foreach ((string key, string text, float wide) in row)
            {
                if (key.Length > 0) keys.Add((key, text, new Rect2(x, y, wide, 1f)));
                x += wide;
            }
        }
    }
}
