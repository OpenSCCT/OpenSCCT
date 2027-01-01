using System;
using OpenScct.Provenance;

namespace OpenScctGame.Options;

/// <summary>
/// The field of view from a FovAngle (horizontal at 4:3). With <c>widescreen</c> on, wider screens see more up to 16:9
/// and most views are capped at <c>ws_fov</c>. Off, the 4:3 picture is stretched. No Godot types.
/// </summary>
public static class ViewFov
{
    /// <summary>The aspect FovAngle is horizontal for.</summary>
    [Provenance(ProvenanceKind.Decoded, "spec/native/reloaded-features-from-code.md rule 20: 4:3 FOV converted with 3/4 x aspect")]
    public const float ReferenceAspect = 4f / 3f;

    /// <summary>The widest aspect the picture is laid out for. Wider screens stretch it.</summary>
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x100a4ac0: the FOV's aspect is min(W, H x 1.7777777777777777) / H")]
    public const float WidestAspect = 16f / 9f;

    /// <summary>The controller states Reloaded leaves uncapped. Its GotoState hook clears the flag elsewhere.</summary>
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x10017d70: name indices 0x192 and 0x7ef set the exempt flag 0x1036abbc; read live as s_UseObject_StickyCam and s_UseObject_CamNetwork")]
    public static readonly string[] UncappedStates = ["s_UseObject_StickyCam", "s_UseObject_CamNetwork"];

    /// <summary>The horizontal angle in degrees. An <paramref name="aspect"/> above 16:9 counts as 16:9.</summary>
    [Provenance(ProvenanceKind.Decoded, "spec/native/reloaded-features-from-code.md rule 20: fov = 2 atan(tan(fov43 / 2) x 3/4 x aspect), capped at ws_fov")]
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x100a7080: 2 atan(tan(2 atan(0.75 tan(fov / 2)) / 2) x aspect), then min(ws_fov) unless 0x1036abbc")]
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core hooks 0x100a71f0 / 0x100a72f0 on game 0x10a0b126 / 0x109ec46b: the main view's FovAngle takes this path only, ws_er_small not read; projection hook 0x100a6260 keeps the horizontal scale")]
    public static float ScreenHorizontal(float fov43, float aspect, bool widescreen, float? cap)
    {
        if (!(aspect > 0f) || !(fov43 > 0f))
        {
            return fov43;
        }

        float h = fov43;
        if (widescreen)
        {
            double half = fov43 * Math.PI / 360.0;
            h = (float)(Math.Atan(Math.Tan(half) * Math.Min(aspect, WidestAspect) / ReferenceAspect) * 360.0 / Math.PI);
        }

        if (cap is { } c && c > 0f && h > c)
        {
            h = c;
        }

        return h;
    }

    /// <summary>The vertical angle in degrees for a horizontal one.</summary>
    public static float VerticalOf(float horizontal, float aspect)
    {
        if (!(aspect > 0f))
        {
            aspect = ReferenceAspect;
        }

        double half = horizontal * Math.PI / 360.0;
        return (float)(Math.Atan(Math.Tan(half) / aspect) * 360.0 / Math.PI);
    }

    /// <summary>
    /// The camera's vertical angle. With widescreen on it is the 4:3 angle up to 16:9. A wider picture is stretched.
    /// <paramref name="capped"/> is false only in <see cref="UncappedStates"/>.
    /// </summary>
    public static float Vertical(float fov43, float aspect, GameSettings settings, bool capped)
    {
        ArgumentNullException.ThrowIfNull(settings);
        float h = ScreenHorizontal(fov43, aspect, settings.Widescreen, capped && settings.Widescreen ? settings.MercFovCap : null);
        return VerticalOf(h, settings.Widescreen ? Math.Min(aspect, WidestAspect) : aspect);
    }

    /// <summary>Whether the ws_fov cap applies in a controller state.</summary>
    public static bool CapApplies(string? state) => state is null || Array.IndexOf(UncappedStates, state) < 0;
}
