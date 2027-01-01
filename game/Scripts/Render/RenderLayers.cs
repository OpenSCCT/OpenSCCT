namespace OpenScctGame.Render;

/// <summary>Visibility layers of the Faithful views.</summary>
public static class RenderLayers
{
    /// <summary>Unused geometry layers hold a per-camera fog slot. Zero means no surface fog.</summary>
    public const int FogViewShift = 8;
    public const uint FogViewMask = 127u << FogViewShift;

    /// <summary>The world: BSP, static meshes, actors (Godot's default layer 1).</summary>
    public const uint World = 1u;

    /// <summary>Fixed merged BSP and static geometry, cached separately in map-light shadow maps.</summary>
    public const uint StaticWorld = 1u << 16;

    /// <summary>Merged geometry Rd/RdWorldRenderer draws. The main view draws it only while that is off.</summary>
    public const uint StaticWorldRd = 1u << 4;

    /// <summary>Sky zone geometry the world pass draws: as <see cref="Sky"/> for every other purpose.</summary>
    public const uint SkyRd = 1u << 5;

    /// <summary>The fixed merged geometry, whoever draws it in the main view.</summary>
    public const uint StaticWorldAll = StaticWorld | StaticWorldRd;

    /// <summary>The sky zone's geometry, whoever draws it in the main view.</summary>
    public const uint SkyAll = Sky | SkyRd;

    /// <summary>Colour-only effects: visible in the main view, excluded from custom depth cameras.</summary>
    public const uint Effects = 1u << 15;

    /// <summary>The sky zone's geometry. Its materials place it as the sky camera sees it.</summary>
    public const uint Sky = 1u << 1;

    /// <summary>The first-person arms and gun. Shadow cameras leave them out.</summary>
    public const uint FirstPerson = 1u << 2;

    /// <summary>Player body masks drawn only by the demo X-ray camera.</summary>
    public const uint DemoXRay = 1u << 3;

    /// <summary>The body seen from its own eyes: hidden, but still in the flares' shadows (FlareLights).</summary>
    public const uint ShadowOnly = 1u << 17;

    /// <summary>
    /// No geometry. In a camera's cull mask it makes the world template draw depth only (SVM_SHADOW_PASS).
    /// </summary>
    public const uint ShadowPass = 1u << 18;

    /// <summary>The sky backdrop quad. The sky camera leaves it out, or it would sample itself.</summary>
    public const uint Backdrop = 1u << 19;

    /// <summary>The geometry visible to the main camera.</summary>
    public const uint MainView = 0xFFFFFu & ~SkyAll & ~ShadowOnly & ~ShadowPass & ~FogViewMask & ~DemoXRay;

    /// <summary>What a spot light's shadow camera draws.</summary>
    public const uint SpotShadow = World | StaticWorldAll | ShadowPass;

    /// <summary>What a flare's shadow camera draws: the world and the local pawn's hidden body.</summary>
    public const uint FlareShadow = World | StaticWorldAll | ShadowOnly | ShadowPass;
}
