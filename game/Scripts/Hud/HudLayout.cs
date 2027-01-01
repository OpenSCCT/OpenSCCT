using System;
using OpenScct.Provenance;

namespace OpenScctGame.Hud;

/// <summary>
/// Reloaded's widescreen rules (spec/reloaded/FEATURES.md rl:gfx.widescreen and rl:gfx.hud,
/// spec/native/reloaded-features-from-code.md rules 20 and 21). No Godot types.
/// <list type="bullet">
/// <item>Picture and HUD are laid out for at most 16:9 (Reloaded.Core 0x100a4ac0: min(W, 16/9 H)). A wider screen
/// stretches them (the projection patch is 0x100a6260).</item>
/// <item>With the widescreen HUD the page keeps the 4:3 scale (H / 480). Its edges move out by ceil((aspect / (4/3) -
/// 1) x 320) page units on each side and the areas follow them.</item>
/// <item>The Enhanced Reality canvas (0x10079880) is 640 x 480 without the widescreen settings. With ws_er_small
/// HudScreenRight = 320 + 240 x aspect and the icons keep their 4:3 size. Without it HudScreenBottom = 240 + 320 /
/// aspect and the icons grow.</item>
/// </list>
/// </summary>
public static class HudLayout
{
    public const float PageWidth = 640f;
    public const float PageHeight = 480f;

    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x100a4ac0 and 0x100a6260: width capped at height x 1.7777777777777777")]
    public const float WidestAspect = 16f / 9f;

    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x100a4ac0 and 0x100a7330: aspect / 1.3333334")]
    public const float ReferenceAspect = 4f / 3f;

    /// <summary>The layout's aspect: the screen's, at most 16:9 with widescreen on.</summary>
    public static float LayoutAspect(float width, float height, bool widescreen = true)
    {
        if (!(width > 0f) || !(height > 0f))
        {
            return ReferenceAspect;
        }

        float aspect = width / height;
        return widescreen ? MathF.Min(aspect, WidestAspect) : aspect;
    }

    /// <summary>The layout's width: min(W, 16/9 H) with widescreen on.</summary>
    public static float LayoutWidth(float width, float height, bool widescreen = true) =>
        widescreen ? MathF.Min(width, height * WidestAspect) : width;

    /// <summary>How much a screen wider than 16:9 stretches the picture (1 up to 16:9, 21/16 at 21:9).</summary>
    public static float StretchX(float width, float height, bool widescreen = true)
    {
        float layout = LayoutWidth(width, height, widescreen);
        return layout > 0f ? width / layout : 1f;
    }

    /// <summary>How far the page edges move out, in page units: 0 at 4:3, 64 at 16:10, 107 from 16:9 on.</summary>
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x100a4ac0: ceil((aspect / 1.3333 - 1) x 0.5 x 640); left edge -d (0x1036b05c), right edge 640 + d (0x10360fd0)")]
    public static float PageEdge(float layoutAspect)
    {
        float d = (layoutAspect / ReferenceAspect - 1f) * 0.5f * PageWidth;
        return d > 0f ? MathF.Ceiling(d) : 0f;
    }

    /// <summary>Screen pixels per page unit, before the stretch past 16:9.</summary>
    public static float PageScale(float height) => height / PageHeight;

    /// <summary>The Enhanced Reality canvas (HudScreenRight, HudScreenBottom) for the settings.</summary>
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x10079880: 640 and 480; with widescreen or widescreen_hud: ws_er_small -> Right = aspect x 240 + 320, else Bottom = 320 / aspect + 240")]
    public static (float Right, float Bottom) HudScreen(float layoutAspect, bool widescreen, bool widescreenHud, bool erSmall)
    {
        if (!widescreen && !widescreenHud)
        {
            return (PageWidth, PageHeight);
        }

        return erSmall ? ((layoutAspect * 240f) + 320f, PageHeight) : (PageWidth, (320f / layoutAspect) + 240f);
    }

    /// <summary>Screen pixels per unit of the Enhanced Reality canvas.</summary>
    public static float ErScale(float layoutWidth, float height, bool widescreen, bool widescreenHud, bool erSmall)
    {
        if (!(layoutWidth > 0f) || !(height > 0f))
        {
            return 1f;
        }

        (float right, float bottom) = HudScreen(layoutWidth / height, widescreen, widescreenHud, erSmall);
        return MathF.Min(layoutWidth / right, height / bottom);
    }

    /// <summary>The screen place of a page x. Each area keeps its distance to its own edge or the middle.</summary>
    public static float PageToScreenX(float x, HudAnchor anchor, float layoutWidth, float height)
    {
        float s = PageScale(height);
        return anchor switch
        {
            HudAnchor.Right => layoutWidth - ((PageWidth - x) * s),
            HudAnchor.Center => (layoutWidth * 0.5f) + ((x - (PageWidth * 0.5f)) * s),
            HudAnchor.Stretch => x * layoutWidth / PageWidth,
            _ => x * s,
        };
    }
}

/// <summary>How a top-level area is placed on a wide picture.</summary>
public enum HudAnchor
{
    Left,
    Right,
    Center,
    Stretch,
}
