using System;
using Godot;

namespace OpenScctGame.UI;

/// <summary>A padlock beside a setting of the bot editor. Closed means Randomize leaves the setting alone.</summary>
public partial class BotLockButton : LightButton
{
    private readonly string _what;
    private bool? _held = false;
    private bool _lit;

    public BotLockButton() : this("Lock", string.Empty, static () => { }) { }

    /// <param name="what">What it locks, inside a sentence: "the skill".</param>
    public BotLockButton(string name, string what, Action pressed) : base(name, pressed, UiLight.Base)
    {
        _what = what;
        AccessibilityName = "Lock " + what;
        Relit = lit =>
        {
            _lit = lit;
            QueueRedraw();
        };
        Show(false);
        Fit(compact: false);
    }

    /// <summary>Closed, open, or null (half closed) when only some of the settings under it are locked.</summary>
    public bool? Held => _held;

    public void Show(bool? held)
    {
        _held = held;
        TooltipText = (held switch
        {
            true => $"Locked. Randomize leaves {_what} alone.",
            null => $"Partly locked. Randomize changes some of {_what}.",
            _ => $"Randomize changes {_what}. Select to lock.",
        }) + "\nKey L, or X on a controller, on the setting.";
        AccessibilityDescription = held switch { true => "Locked", null => "Partly locked", _ => "Not locked" };
        QueueRedraw();
    }

    public void Fit(bool compact)
    {
        CustomMinimumSize = new Vector2(compact ? 28f : 36f, 0f);
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (Size.Y <= 0f) return;
        float u = Math.Clamp(Math.Min(Size.X, Size.Y) / 22f, 1f, 1.8f);
        Vector2 at = (Size * 0.5f).Round();
        Color colour = _lit ? UiLight.Ink : _held == false ? UiLight.Dim with { A = 0.7f } : UiLight.Text;
        float line = 1.6f * u;
        var body = new Rect2(at.X - (5f * u), at.Y - (0.5f * u), 10f * u, 7.5f * u);
        // When open, the bow is raised and only its left leg is in the lock.
        float top = body.Position.Y - ((_held == false ? 4.5f : 2.5f) * u), bow = 3.1f * u;
        DrawArc(new Vector2(at.X, top), bow, Mathf.Pi, Mathf.Tau, 14, colour, line, true);
        DrawLine(new Vector2(at.X - bow, top), new Vector2(at.X - bow, body.Position.Y), colour, line, true);
        DrawLine(new Vector2(at.X + bow, top), new Vector2(at.X + bow, _held == false ? top + (1.6f * u) : body.Position.Y), colour, line, true);
        if (_held == true)
        {
            DrawRect(body, colour);
            DrawCircle(body.GetCenter(), 1.3f * u, _lit ? UiLight.Paper : UiLight.Base);
            return;
        }

        DrawRect(body.Grow(-line * 0.5f), colour, filled: false, line);
        if (_held is null) DrawRect(new Rect2(body.Position.X, body.GetCenter().Y, body.Size.X, body.Size.Y * 0.5f), colour);
    }
}
