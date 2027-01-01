using System;
using System.Collections.Generic;
using Godot;
using OpenScct.Core;
using OpenScct.Game.Lighting;
using OpenScct.Provenance;
using OpenScctGame.Render.Data;

namespace OpenScctGame.Render;

/// <summary>
/// The map's dynamic world lights: those the original does not bake, such as triggered and pulsing ones. The template
/// adds them per pixel to BSP and static meshes. They live in a float texture, one row per light, so a switch or pulse
/// is one texture update. A bAffectOwnZoneOnly light reaches only its zone. docs/RENDERING.md#dynamic-lights.
/// </summary>
[PortOf("eng:Render.DynamicLights", Spec = "docs/RENDERING.md#dynamic-lights")]
public sealed class WorldLights
{
    public const string TextureParameter = "svm_dyn_lights";
    public const string CountParameter = "svm_dyn_light_count";
    public const string TuneParameter = "svm_dyn_tune";
    public const string ZoneAmbientParameter = "svm_zone_ambient";
    public const string ZoneAmbientGainParameter = "svm_zone_ambient_gain";

    // The names Update writes every frame, made once (a name passed as a string makes a StringName per call).
    private static readonly StringName s_textureName = TextureParameter;
    private static readonly StringName s_countName = CountParameter;
    private static readonly StringName s_cellTextureName = "svm_dyn_cells";
    private static readonly StringName s_cellTransformName = "svm_dyn_cell_transform";
    private static readonly StringName s_indexedRowsName = "svm_dyn_indexed_rows";
    private const int CellSide = 16;
    private const int OutsideCell = CellSide * CellSide;
    private const int MinIndexedLights = 12;
    // Pad the influence bounds for floating-point differences at cell edges.
    private const float BoundsPadding = 0.001f;

    /// <summary>
    /// Extra width (metres) each light is binned at. A mesh with a light sphere (<see cref="MeshLightSpheres"/>) looks
    /// the grid up at the sphere's centre. One with a larger sphere walks every row (SVM_MESH_GRID_REACH).
    /// </summary>
    public const float MeshGridReach = 2f;
    private bool _textureSet;
    public const int MaxLights = 256;

    /// <summary>Rows kept for lights spawned during play (flash lights of explosions and shots).</summary>
    public const int MaxSpawned = 16;

    // The global parameters outlive any map. This remembers that they were added.
    private static bool s_globalsAdded;

    private readonly List<LightEntry> _lights = [];
    private readonly List<LightEntry> _spawned = [];
    private float _time;
    private readonly bool[] _on;
    private readonly Image _image;
    private readonly ImageTexture _texture;
    private readonly PackedLight[] _packed;
    private readonly float[] _zones;
    private readonly float[] _brightness;
    private readonly bool[] _written;
    private Image? _cellImage;
    private ImageTexture? _cellTexture;
    private readonly int[] _cellCounts = new int[OutsideCell + 1];
    private bool _dirty;
    private int _lastRows = -1;
    private int _lastMapRows = -1;
    private int _indexedRows = -1;
    // Switches and moves since the last Update, and the rows that Update wrote (LightReach).
    private int _placeChanges = 1;
    private int _placeWritten;
    private readonly Vector4?[] _reachRows;

    public WorldLights(LightingDoc lighting)
    {
        ArgumentNullException.ThrowIfNull(lighting);
        foreach (LightEntry l in lighting.Lights)
        {
            if (IsDynamicWorldLight(l) && _lights.Count < MaxLights)
            {
                _lights.Add(l);
            }
        }

        _on = new bool[_lights.Count];
        _reachRows = new Vector4?[_lights.Count];
        for (int i = 0; i < _on.Length; i++)
        {
            _on[i] = _lights[i].InitiallyOn && _lights[i].LightType != 0;
        }

        _image = Image.CreateEmpty(4, _lights.Count + MaxSpawned, false, Image.Format.Rgbaf);
        _packed = new PackedLight[_lights.Count + MaxSpawned];
        _zones = new float[_packed.Length];
        _brightness = new float[_packed.Length];
        _written = new bool[_packed.Length];
        _texture = ImageTexture.CreateFromImage(_image);
        EnsureGlobals();
        ShaderGlobals.Set(ZoneAmbientParameter, ZoneAmbientTexture(lighting));
        ShaderGlobals.Set(ZoneAmbientGainParameter,
            new Vector2(RenderK.ZoneAmbientLightmapGain, RenderK.ZoneAmbientVertexGain));
    }

    /// <summary>
    /// Zone ambient of world surfaces, one texel per zone index (256 x 1), added to the baked light
    /// (docs/RENDERING.md#baked-light). Without sky zones, as the converter gives their backdrops the ambient.
    /// </summary>
    [Provenance(ProvenanceKind.Measured, "zone ambient goldens: OrphD/E/T outdoor, SancD Church, MissD/E spy spawn")]
    public static ImageTexture ZoneAmbientTexture(LightingDoc lighting)
    {
        ArgumentNullException.ThrowIfNull(lighting);
        Image image = Image.CreateEmpty(256, 1, false, Image.Format.Rgbaf);
        foreach (ZoneEntry z in lighting.Zones)
        {
            if (z.Sky || z.ZoneIndex < 0 || z.ZoneIndex > 255)
            {
                continue;
            }

            image.SetPixel(z.ZoneIndex, 0, new Color(z.Ambient.R, z.Ambient.G, z.Ambient.B, 0f));
        }

        return ImageTexture.CreateFromImage(image);
    }

    public int Count => _lights.Count;

    /// <summary>
    /// Gain, radius scale and falloff. 1 - (d / R)^2 matches the original's lit rooms far better than the actor
    /// falloff.
    /// </summary>
    [Provenance(ProvenanceKind.Measured, "SteeE golden sweep of gain, radius and falloff (tools/golden, shop and yard-north views)")]
    public static readonly Vector4 DefaultTune = new(1f, 1f, 1f, 1f);

    /// <summary>Overrides the calibration (gain, radius scale, falloff mode) for calibration runs.</summary>
    public static void SetTune(Vector4 tune)
    {
        EnsureGlobals();
        Tune = tune;
        ShaderGlobals.Set(TuneParameter, tune);
    }

    /// <summary>The calibration in use (process wide, like the global shader parameter it feeds).</summary>
    public static Vector4 Tune { get; private set; } = DefaultTune;

    public IReadOnlyList<LightEntry> Lights => _lights;

    /// <summary>
    /// Every bDynamicLight light, whatever its bApplyToStaticLighting: that flag only decides what Build Lighting bakes
    /// (editor 0x110cd700, UnVisi.cpp 0x1101dcb7). MoonD's flickering STriggerLights show it in the game.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "editor 0x110cd700 and 0x1101dcb7: lights kept for run time are in-game or bDynamicLight")]
    public static bool IsDynamicWorldLight(LightEntry l)
    {
        ArgumentNullException.ThrowIfNull(l);
        return l.Dynamic && l.Effect != RenderK.LE_ESpotShadow && l.Brightness > 0f;
    }

    /// <summary>Switches a light. Takes effect at the next <see cref="Update"/>.</summary>
    public void SetOn(string name, bool on)
    {
        for (int i = 0; i < _lights.Count; i++)
        {
            if (string.Equals(_lights[i].Name, name, StringComparison.OrdinalIgnoreCase) && _on[i] != on)
            {
                _on[i] = on;
                _placeChanges++;
            }
        }
    }

    /// <summary>Moves a light. Takes effect at the next <see cref="Update"/>.</summary>
    public void SetPlace(string name, FVector location, FRotator rotation)
    {
        for (int i = 0; i < _lights.Count; i++)
        {
            if (string.Equals(_lights[i].Name, name, StringComparison.OrdinalIgnoreCase)
                && (_lights[i].Location != location || _lights[i].Rotation != rotation))
            {
                _lights[i] = _lights[i] with { Location = location, Rotation = rotation };
                _placeChanges++;
            }
        }
    }

    /// <summary>Changes when an <see cref="Update"/> writes a switched or moved map light.</summary>
    internal int PlaceStamp { get; private set; }

    /// <summary>
    /// A map light's position row as of the last <see cref="Update"/> (radius in w, below 0 for a sun), or null while
    /// it is off. The light type does not change it.
    /// </summary>
    internal Vector4? ReachOf(int index) => _reachRows[index];

    /// <summary>The rows of the lights spawned this frame (<see cref="SetSpawned"/>), as the template reads them.</summary>
    internal ReadOnlySpan<PackedLight> SpawnedRows =>
        _lastRows < 0 ? default : _packed.AsSpan(_lastMapRows, _lastRows - _lastMapRows);

    /// <summary>The light texture's rows as of the last <see cref="Update"/>, spawned lights last.</summary>
    internal ReadOnlySpan<PackedLight> Rows => _lastRows < 0 ? default : _packed.AsSpan(0, _lastRows);

    internal ReadOnlySpan<float> RowZones => _lastRows < 0 ? default : _zones.AsSpan(0, _lastRows);

    /// <summary>Spawned lights drawn.</summary>
    public int SpawnedCount => _spawned.Count;

    /// <summary>
    /// Writes this frame's spawned lights (flash lights, muzzle flashes), at most <see cref="MaxSpawned"/>.
    /// </summary>
    public void SetSpawned(IEnumerable<LightEntry> lights)
    {
        ArgumentNullException.ThrowIfNull(lights);
        _spawned.Clear();
        foreach (LightEntry l in lights)
        {
            if (_spawned.Count < MaxSpawned)
            {
                _spawned.Add(l);
            }
        }

        Update(_time);
    }

    /// <summary>Writes every light at scene time <paramref name="time"/> (Level.TimeSeconds) and makes them current.</summary>
    public void Update(float time)
    {
        _time = time;
        if (_placeWritten != _placeChanges)
        {
            // The switches and moves this Update writes, for LightReach (positions do not depend on the modulation).
            _placeWritten = _placeChanges;
            for (int i = 0; i < _lights.Count; i++)
            {
                _reachRows[i] = _on[i] ? ActorLighting.PackWorld(_lights[i], 1f).Pos : null;
            }

            PlaceStamp++;
        }

        // Only lights that are lit this frame take rows, to keep the shader's per-pixel loop short.
        int rows = 0;
        bool cellsDirty = false;
        for (int i = 0; i < _lights.Count; i++)
        {
            LightEntry l = _lights[i];
            float m = _on[i] ? Modulation(l, time) : 0f;
            if (m > 0f)
            {
                int row = rows++;
                Vector4 previousPosition = _packed[row].Pos;
                Write(row, l, m);
                cellsDirty |= previousPosition != _packed[row].Pos;
            }
        }
        int mapRows = rows;

        for (int i = 0; i < _spawned.Count; i++)
        {
            Write(rows++, _spawned[i], 1f);
        }

        // Compare the packed values, not the scene time: effects often call this again with the same rows.
        if (_dirty)
        {
            _texture.Update(_image);
            _dirty = false;
        }

        if (!_textureSet)
        {
            // The same texture every frame (only its pixels change): set once, a texture variant is a finalizable wrapper.
            _textureSet = true;
            ShaderGlobals.Set(s_textureName, _texture);
        }

        if (cellsDirty || mapRows != _lastMapRows)
        {
            UpdateCells(mapRows);
            _lastMapRows = mapRows;
        }

        if (rows != _lastRows)
        {
            _lastRows = rows;
            ShaderGlobals.Set(s_countName, rows);
        }
    }

    // Keep the order of the original light loop. Each horizontal cell lists every light whose padded radius can touch
    // it. Directional lights also go in the row used outside the grid.
    private void UpdateCells(int rows)
    {
        if (rows < MinIndexedLights)
        {
            SetIndexedRows(0);
            return;
        }

        Vector2 min = new(float.PositiveInfinity, float.PositiveInfinity);
        Vector2 max = new(float.NegativeInfinity, float.NegativeInfinity);
        for (int row = 0; row < rows; row++)
        {
            Vector4 p = _packed[row].Pos;
            if (p.W < 0f) continue;
            Vector2 center = new(p.X, p.Z);
            Vector2 extent = Vector2.One * CullExtent(p.W);
            min = min.Min(center - extent);
            max = max.Max(center + extent);
        }

        Vector2 scale = new Vector2(CellSide, CellSide) / (max - min);
        if (!min.IsFinite() || !scale.IsFinite() || scale.X <= 0f || scale.Y <= 0f)
        {
            SetIndexedRows(0);
            return;
        }

        _cellImage ??= Image.CreateEmpty(_lights.Count + 1, OutsideCell + 1, false, Image.Format.Rf);
        Array.Clear(_cellCounts);
        for (int row = 0; row < rows; row++)
        {
            Vector4 p = _packed[row].Pos;
            if (p.W < 0f)
            {
                for (int cell = 0; cell <= OutsideCell; cell++)
                {
                    AddCellLight(cell, row);
                }
                continue;
            }

            float extent = CullExtent(p.W);
            int x0 = CellCoordinate(p.X - extent, min.X, scale.X);
            int x1 = CellCoordinate(p.X + extent, min.X, scale.X);
            int z0 = CellCoordinate(p.Z - extent, min.Y, scale.Y);
            int z1 = CellCoordinate(p.Z + extent, min.Y, scale.Y);
            for (int z = z0; z <= z1; z++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    AddCellLight(z * CellSide + x, row);
                }
            }
        }

        for (int cell = 0; cell <= OutsideCell; cell++)
        {
            _cellImage.SetPixel(0, cell, new Color(_cellCounts[cell], 0f, 0f));
        }

        if (_cellTexture is null)
        {
            _cellTexture = ImageTexture.CreateFromImage(_cellImage);
            ShaderGlobals.Set(s_cellTextureName, _cellTexture);
        }
        else
        {
            _cellTexture.Update(_cellImage);
        }
        ShaderGlobals.Set(s_cellTransformName, new Vector4(min.X, min.Y, scale.X, scale.Y));
        SetIndexedRows(rows);
    }

    private void SetIndexedRows(int rows)
    {
        if (_indexedRows != rows)
        {
            _indexedRows = rows;
            ShaderGlobals.Set(s_indexedRowsName, rows);
        }
    }

    private static int CellCoordinate(float value, float origin, float scale) =>
        Math.Clamp((int)MathF.Floor((value - origin) * scale), 0, CellSide - 1);

    private static float CullExtent(float radius) => MathF.Max(radius, 1e-5f) + BoundsPadding + MeshGridReach;

    private void AddCellLight(int cell, int row) =>
        _cellImage!.SetPixel(++_cellCounts[cell], cell, new Color(row, 0f, 0f));

    private void Write(int row, LightEntry l, float m)
    {
        PackedLight p = ActorLighting.PackWorld(l, m);
        float zone = l.OwnZoneOnly ? l.ZoneIndex : -1f;
        if (_written[row] && _packed[row] == p && _zones[row] == zone && _brightness[row] == l.Brightness)
        {
            return;
        }

        _written[row] = true;
        _packed[row] = p;
        _zones[row] = zone;
        _brightness[row] = l.Brightness;
        _dirty = true;
        _image.SetPixel(0, row, new Color(p.Pos.X, p.Pos.Y, p.Pos.Z, p.Pos.W));
        _image.SetPixel(1, row, new Color(p.Col.X, p.Col.Y, p.Col.Z, p.Col.W));
        _image.SetPixel(2, row, new Color(p.Spot.X, p.Spot.Y, p.Spot.Z, p.Spot.W));
        // y: LightBrightness alone, which ranks the light among those of a static mesh (the light type scales the colour only).
        _image.SetPixel(3, row, new Color(zone, l.Brightness, 0f, 0f));
    }

    /// <summary>
    /// Brightness factor of a light type at scene time <paramref name="time"/> (FDynamicLight::Update, once a frame).
    /// <see cref="ActorLightRules.Modulation"/> has the curves. Flicker is a new random each frame, 0 below 0.5. All
    /// strobe lights share one switch.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "FDynamicLight::Update light types, game 0x10a1de70 (editor 0x111af860)")]
    public static float Modulation(LightEntry l, float time)
    {
        ArgumentNullException.ThrowIfNull(l);
        // Reduced flashing: a light that blinks, flickers or strobes gives its average light instead.
        if (l.LightType is 3 or 4 or 5 && Options.AccessibilityView.Current.ReduceFlashing)
            return ActorLightRules.MeanModulation(l.LightType);

        // The curves are shared with the bots. The flicker's value and the strobe switch are kept here, per frame.
        return ActorLightRules.Modulation(l.LightType, l.Period, l.Phase, time,
            l.LightType == 4 ? FrameRandom(l, time) : 1f, l.LightType == 5 && StrobeOff(time));
    }

    // The shared strobe switch (a static in the original): toggled whenever a new scene time is seen.
    private static float s_strobeTime = float.NaN;
    private static bool s_strobeOff;

    private static bool StrobeOff(float time)
    {
        if (time != s_strobeTime)
        {
            s_strobeTime = time;
            s_strobeOff = !s_strobeOff;
        }

        return s_strobeOff;
    }

    /// <summary>The flicker's value: a hash of the scene time and the light, so world and actor terms agree.</summary>
    private static float FrameRandom(LightEntry l, float time)
    {
        uint h = (uint)BitConverter.SingleToInt32Bits(time) ^ (uint)l.Seed;
        h ^= h >> 16;
        h *= 0x7feb352dU;
        h ^= h >> 15;
        h *= 0x846ca68bU;
        h ^= h >> 16;
        return (h >> 8) / 16777216f;
    }

    public static void EnsureGlobals()
    {
        WindowLightFilter.EnsureGlobals();
        if (s_globalsAdded)
        {
            return;
        }

        Image empty = Image.CreateEmpty(4, 1, false, Image.Format.Rgbaf);
        ShaderGlobals.Add(TextureParameter, RenderingServer.GlobalShaderParameterType.Sampler2D,
            ImageTexture.CreateFromImage(empty));
        ShaderGlobals.Add(CountParameter, RenderingServer.GlobalShaderParameterType.Int, 0);
        ShaderGlobals.Add(s_cellTextureName, RenderingServer.GlobalShaderParameterType.Sampler2D,
            ImageTexture.CreateFromImage(empty));
        ShaderGlobals.Add(s_cellTransformName, RenderingServer.GlobalShaderParameterType.Vec4, Vector4.Zero);
        ShaderGlobals.Add(s_indexedRowsName, RenderingServer.GlobalShaderParameterType.Int, 0);
        ShaderGlobals.Add(TuneParameter, RenderingServer.GlobalShaderParameterType.Vec4, DefaultTune);
        ShaderGlobals.Add(ZoneAmbientParameter, RenderingServer.GlobalShaderParameterType.Sampler2D,
            ImageTexture.CreateFromImage(Image.CreateEmpty(256, 1, false, Image.Format.Rgbaf)));
        ShaderGlobals.Add(ZoneAmbientGainParameter, RenderingServer.GlobalShaderParameterType.Vec2, Vector2.Zero);
        MeshLightSpheres.EnsureGlobals();
        s_globalsAdded = true;
    }
}
