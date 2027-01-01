using System;
using Godot;

namespace OpenScctGame.UI;

/// <summary>The OpenSCCT mark of game/branding (tools/branding/make_branding.py), drawn with lines.</summary>
public static class UiWordmark
{
    /// <summary>Draws the mark with the proportions of make_branding.py's draw_mark.</summary>
    public static void DrawMark(CanvasItem canvas, Vector2 centre, float size, Color ring, Color ticks)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        float rOut = size * 0.34f, rIn = size * 0.25f;
        float r = (rOut + rIn) * 0.5f, w = rOut - rIn;
        float gap = size * 0.035f;
        float a = MathF.Asin(Math.Clamp((gap + w * 0.5f) / r, 0f, 0.9f));
        canvas.DrawArc(centre, r, a, MathF.PI - a, 48, ring, w, true);
        canvas.DrawArc(centre, r, MathF.PI + a, MathF.Tau - a, 48, ring, w, true);
        canvas.DrawCircle(centre, size * 0.045f, ring, true, -1f, true);
        float o = rOut + size * 0.03f, len = size * 0.07f, tw = size * 0.022f;
        canvas.DrawRect(new Rect2(centre.X - tw, centre.Y - o - len, 2f * tw, len), ticks);
        canvas.DrawRect(new Rect2(centre.X - tw, centre.Y + o, 2f * tw, len), ticks);
        canvas.DrawRect(new Rect2(centre.X - o - len, centre.Y - tw, len, 2f * tw), ticks);
        canvas.DrawRect(new Rect2(centre.X + o, centre.Y - tw, len, 2f * tw), ticks);
    }
}
