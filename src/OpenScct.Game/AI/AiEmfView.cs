using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Physics.Collision;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>
/// How solid each surface is in the mercs' EMF picture, as the renderer draws it (docs/RENDERING.md, "Vision modes").
/// Without the map's data (<c>MapEmfView</c>) still scenery is solid, so a bot never sees more than a player.
/// </summary>
public sealed class AiEmfView
{
    /// <summary>EMFOpacity from which a surface draws solid (the renderer's EmfOpaqueFrom).</summary>
    [Provenance(ProvenanceKind.Decoded, "bridge docs/VISION_MODES.md (EMFOpacity rules)")]
    public const float SolidFrom = 0.99f;

    /// <summary>The EMF picture fades out between these distances (uu).</summary>
    [Provenance(ProvenanceKind.Decoded, "bridge docs/VISION_MODES.md (EMF pass fog 1500 to 2000)")]
    public const float FogStart = 1500f, FogEnd = 2000f;

    /// <summary>How much a pane covers. The maps' glass textures average an alpha of 0.15 to 0.85.</summary>
    [Provenance(ProvenanceKind.Estimated, "Mean alpha of the translucent collision materials of eight maps, about 0.45")]
    public const float PaneCover = 0.5f;

    /// <summary>A body with less than this left of its picture is too faint to see.</summary>
    [Provenance(ProvenanceKind.Estimated, "Play choice: a body behind two wood crates (0.2 x 0.2) is lost, behind one it shows")]
    public const float FaintestShown = 0.1f;

    /// <summary>Opacity of the level's own walls: always solid.</summary>
    public const float Wall = 2f;

    /// <summary>Used without map data: still scenery is solid.</summary>
    public static readonly AiEmfView Solid = new([], []);

    private readonly float[] _opacity;
    private readonly bool[] _pane;

    /// <summary>EMFOpacity by collider, and the translucent collision materials.</summary>
    public AiEmfView(float[] opacity, bool[] pane)
    {
        _opacity = opacity ?? throw new ArgumentNullException(nameof(opacity));
        _pane = pane ?? throw new ArgumentNullException(nameof(pane));
    }

    /// <summary>The share (0 to 1) of the picture behind <paramref name="hit"/> that shows through it.</summary>
    public float Through(in FCheckResult hit)
    {
        float opacity = hit.Actor is Mover or SBase.SBasicGamePlayObject ? hit.Actor.EMFOpacity
            : (uint)hit.Collider < (uint)_opacity.Length ? _opacity[hit.Collider] : 1f;
        if (opacity <= 0f) return 1f;
        if (opacity >= Wall) return 0f;
        if (IsPane(hit)) return 1f - SvmMath.Min(opacity, 1f) * PaneCover;
        return opacity >= SolidFrom ? 0f : 1f - opacity;
    }

    internal bool IsPane(in FCheckResult hit) => (uint)hit.Material < (uint)_pane.Length && _pane[hit.Material];

    /// <summary>Share of a body's picture the fog leaves at <paramref name="distance"/>.</summary>
    public static float FogLeaves(float distance) => SvmMath.Clamp((FogEnd - distance) / (FogEnd - FogStart), 0f, 1f);
}

public sealed partial class AiWorld
{
    private const ETraceFlags EmfFlags = ETraceFlags.TRACE_World;

    private readonly List<FCheckResult> _emfHits = new(), _emfBehind = new();

    /// <summary>The map's surfaces in EMF. Solid until the host installs the map's data.</summary>
    public AiEmfView EmfView { get; set; } = AiEmfView.Solid;

    /// <summary>Share of <paramref name="b"/> that EMF shows from <paramref name="a"/>, 0 to 1.</summary>
    public float EmfThrough(FVector a, FVector b)
    {
        if (LineOpen(a, b)) return 1f;
        ChargeWork(AiK.TraceWork);
        Collision.MultiLineCheck(_emfHits, null, b, a, default, EmfFlags);
        float left = 1f;
        foreach (FCheckResult hit in _emfHits)
        {
            left *= EmfView.Through(hit);
            if (left >= AiEmfView.FaintestShown && EmfView.IsPane(hit)) left *= RestOf(hit, b);
            if (left < AiEmfView.FaintestShown) return 0f;
        }

        return left;
    }

    /// <summary>Finds what the same mesh has behind its glass, because a trace hits each mesh once.</summary>
    private float RestOf(in FCheckResult pane, FVector b)
    {
        FVector on = b - pane.Location;
        float length = on.Size();
        if (length <= PaneStep) return 1f;
        ChargeWork(AiK.TraceWork);
        Collision.MultiLineCheck(_emfBehind, null, b, pane.Location + on * (PaneStep / length), default, EmfFlags);
        foreach (FCheckResult hit in _emfBehind)
        {
            if (hit.Collider == pane.Collider && !hit.bStartPenetrating) return EmfView.Through(hit);
        }

        return 1f;
    }

    /// <summary>How far behind a pane the trace goes on (uu), to clear the glass.</summary>
    private const float PaneStep = 4f;
}
