using System;
using System.Globalization;
using Godot;
using OpenScct.Game.Combat;
using OpenScctGame.Hud.Magma;

namespace OpenScctGame.Hud;

/// <summary>The player's shock immunity, beside the health gauge.</summary>
public sealed class HudShockImmunity
{
    // Page units: beside the health gauge, above the weapon texts.
    public static readonly Rect2 PageBounds = new(78f, 274f, 170f, 25f);
    public static readonly Color Amber = new(1f, 0.72f, 0.27f, 1f);

    public MagmaDrawList DrawList { get; } = new();
    public string Label { get; private set; } = "";
    public float Progress { get; private set; }
    public Rect2 Bounds { get; private set; }
    public bool Shown => DrawList.Items.Count != 0;

    public void Draw(Vector2 screen, HudSnapshot snapshot, WhiteRegion? region, bool stretch, bool suppressed = false)
    {
        DrawList.Clear();
        Label = "";
        Progress = 0f;
        Bounds = default;
        ShockImmunityView immunity = snapshot.ShockImmunity;
        if (region is not { } white || suppressed || !snapshot.Valid || snapshot.HideHud || snapshot.Side != HudSide.Merc ||
            snapshot.Spectator.Active || snapshot.Spectator.GameEnded ||
            !snapshot.HasPawn || snapshot.Health <= 0 || !immunity.Active || screen.X <= 0f || screen.Y <= 0f)
        {
            return;
        }

        float sy = HudLayout.PageScale(screen.Y);
        // Anchored left like in MagmaRenderer. The ultrawide stretch comes later.
        float sx = stretch ? screen.X / HudLayout.PageWidth : sy;
        Vector2 Point(float x, float y) => new(x * sx, y * sy);
        Vector2 At(float x, float y) => Point(x, y);
        Bounds = new Rect2(At(PageBounds.Position.X, PageBounds.Position.Y), Point(PageBounds.Size.X, PageBounds.Size.Y));
        Progress = immunity.StateProtected ? 1f : Math.Clamp(immunity.Fraction, 0f, 1f);
        // Can stay at 0.0s until the server clears it. The flag decides when it goes.
        double seconds = Math.Ceiling(Math.Max(0d, immunity.RemainingSeconds) * 10d) / 10d;
        Label = immunity.StateProtected ? "STATE PROTECTED" :
            "SHOCK IMMUNE · " + seconds.ToString("0.0", CultureInfo.InvariantCulture) + "s";

        DrawList.Items.Add(white.Quad("ShockImmunity/Panel", Bounds.Position, Bounds.Size, new Color(.035f, .027f, .015f, .65f)));
        DrawList.Items.Add(white.Quad("ShockImmunity/Accent", Bounds.Position, Point(1.5f, PageBounds.Size.Y), Amber));

        // A crossed lightning bolt and no shield: it protects only against shock.
        Stroke("BoltA", At(92f, 278f), At(87f, 285f), 1.6f * sy, Amber, white);
        Stroke("BoltB", At(87f, 285f), At(93f, 285f), 1.6f * sy, Amber, white);
        Stroke("BoltC", At(93f, 285f), At(88f, 292f), 1.6f * sy, Amber, white);
        Stroke("CrossShadow", At(85f, 278f), At(96f, 292f), 3.4f * sy, new Color(.035f, .027f, .015f, 1f), white);
        Stroke("Cross", At(85f, 278f), At(96f, 292f), 1.2f * sy, Amber, white);

        Vector2 textAt = At(101f, 277f);
        MagmaDrawItem text = HudText.Item("ShockImmunity/Label", Label,
            new Rect2(textAt, Point(141f, 11f)), 8.5f * sy, MagmaAlign.Left, Amber);
        text.XScale = sx / sy;
        text.TrackingPx *= text.XScale;
        DrawList.Items.Add(text);
        DrawList.Items.Add(white.Quad("ShockImmunity/Track", At(101f, 291f), Point(141f, 2f), new Color(.5f, .36f, .14f, .35f)));
        if (Progress > 0f)
        {
            DrawList.Items.Add(white.Quad("ShockImmunity/Progress", At(101f, 291f), Point(141f * Progress, 2f), Amber));
        }
    }

    private void Stroke(string name, Vector2 from, Vector2 to, float thickness, Color colour, WhiteRegion white)
    {
        Vector2 direction = (to - from).Normalized();
        Vector2 side = new Vector2(-direction.Y, direction.X) * (thickness / 2f);
        DrawList.Items.Add(new MagmaDrawItem
        {
            Path = "ShockImmunity/" + name,
            Kind = MagmaWidgetKind.Image,
            Package = white.Package,
            Texture = white.Texture,
            Points = [from + side, to + side, to - side, from - side],
            Uvs = [white.Uv, white.Uv, white.Uv, white.Uv],
            Colors = [colour, colour, colour, colour],
        });
    }
}
