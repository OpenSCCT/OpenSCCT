using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using OpenScct.Content.Maps;
using OpenScct.Provenance;
using OpenScct.Server;

namespace OpenScctGame.UI;

/// <summary>A point in world units (Unreal axes: X forward, Y right, Z up).</summary>
public readonly record struct StrategicMapPoint(float X, float Y, float Z)
{
    public float Dot(StrategicMapPoint o) => X * o.X + Y * o.Y + Z * o.Z;

    public static StrategicMapPoint operator -(StrategicMapPoint a, StrategicMapPoint b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
}

/// <summary>A floor of the strategic map (<c>LevelInfo.MapFloors</c>): height and picture file.</summary>
public sealed record StrategicMapFloor(float FloorZ, string Texture, string? Picture);

/// <summary>A numbered place of the map's identity on a floor's picture: 0..1 across (U) and down (V).</summary>
public readonly record struct StrategicMapPlace(int Number, int Floor, float U, float V);

/// <summary>A marker: 0..1 across (U) and down (V), its angle in radians clockwise from pointing right.</summary>
public readonly record struct StrategicMapMarker(float U, float V, float Angle);

/// <summary>A world point and a yaw (65536 a turn) to place on the map.</summary>
public readonly record struct StrategicMapPosition(StrategicMapPoint Location, int Yaw);

/// <summary>The pictures' camera (<c>LevelInfo.SnapshotCamera</c>). Without one there are no markers.</summary>
public sealed record StrategicMapCamera(StrategicMapPoint Position, StrategicMapPoint Forward, StrategicMapPoint Right, StrategicMapPoint Up, float Fov)
{
    /// <summary>Whether the field of view is between 0 and 180 degrees and the forward axis is not zero.</summary>
    public bool Valid => Fov > 0f && Fov < 180f && Forward.Dot(Forward) > 0.5f;
}

/// <summary>
/// A map's strategic map (spec/hud/strategic-map.md), from <c>sim/gameplay.json</c>, <c>ui/mapinfo.json</c> and
/// <c>ui/strategicmap/floor&lt;n&gt;.png</c>. A missing or broken file gives an empty map (the F7 crash fix, also
/// enh:fix.strategic_map).
/// </summary>
[PortOf("rl:fix.f7_crash", Spec = "spec/hud/strategic-map.md#rules")]
public sealed class StrategicMapData
{
    /// <summary>The folder of the floor pictures in a converted map (the maps step writes them).</summary>
    public const string PictureFolder = "ui/strategicmap";

    public static readonly StrategicMapData Empty = new(Array.Empty<StrategicMapFloor>(), null, string.Empty);

    public StrategicMapData(IReadOnlyList<StrategicMapFloor> floors, StrategicMapCamera? camera, string legend,
        IReadOnlyList<StrategicMapPlace>? places = null)
    {
        Floors = floors;
        Camera = camera;
        Legend = legend;
        Places = places ?? [];
    }

    /// <summary>The floors, lowest first (the map's order).</summary>
    public IReadOnlyList<StrategicMapFloor> Floors { get; }

    /// <summary>The snapshot camera. Without one (null) no markers are placed.</summary>
    public StrategicMapCamera? Camera { get; }

    /// <summary>The legend (<c>SMapSettings.LegendMapInBrief</c>), with "|" as line breaks.</summary>
    public string Legend { get; }

    /// <summary>Numbered places (<c>ui/identity.json</c>). Converted maps have them in the picture.</summary>
    public IReadOnlyList<StrategicMapPlace> Places { get; }

    /// <summary>The picture file of floor <paramref name="i"/>, or null when there is none.</summary>
    public string? Picture(int i) => i >= 0 && i < Floors.Count ? Floors[i].Picture : null;

    /// <summary>The floor a height is on: the highest floor whose FloorZ is at or below it, else the lowest.</summary>
    [Provenance(ProvenanceKind.Estimated, "Native 1531/1868 find the map section by height; the stock native could not be decoded (packed code)")]
    public int FloorAt(float z)
    {
        int floor = 0;
        for (int i = 0; i < Floors.Count; i++)
        {
            if (z >= Floors[i].FloorZ)
            {
                floor = i;
            }
        }

        return floor;
    }

    /// <summary>The world point on the picture (0..1). Null without a camera or behind it.</summary>
    [Provenance(ProvenanceKind.Decoded, "spec/native/reloaded-hooks.md rule 21: projection with the camera's axes and tan(FOV/2); axes checked against the floor pictures")]
    public (float U, float V)? Project(StrategicMapPoint p)
    {
        if (Camera is not { Valid: true } cam)
        {
            return null;
        }

        StrategicMapPoint d = p - cam.Position;
        float depth = d.Dot(cam.Forward);
        if (depth < 1f)
        {
            return null;
        }

        float half = depth * MathF.Tan(cam.Fov * MathF.PI / 360f);
        return (0.5f + 0.5f * d.Dot(cam.Right) / half, 0.5f - 0.5f * d.Dot(cam.Up) / half);
    }

    /// <summary>A yaw on the picture in radians, clockwise from pointing right. 0 without a camera.</summary>
    public float Angle(int yaw)
    {
        if (Camera is not { Valid: true } cam)
        {
            return 0f;
        }

        float a = yaw * MathF.PI * 2f / 65536f;
        var dir = new StrategicMapPoint(MathF.Cos(a), MathF.Sin(a), 0f);
        return MathF.Atan2(-dir.Dot(cam.Up), dir.Dot(cam.Right));
    }

    /// <summary>Reads a converted map folder. Null or missing gives <see cref="Empty"/>.</summary>
    public static StrategicMapData Load(string? mapFolder)
    {
        if (string.IsNullOrEmpty(mapFolder) || !Directory.Exists(mapFolder))
        {
            return Empty;
        }

        var floors = new List<StrategicMapFloor>();
        StrategicMapCamera? camera = null;
        try
        {
            string gameplay = Path.Combine(mapFolder, "sim", "gameplay.json");
            if (File.Exists(gameplay))
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(gameplay));
                if (doc.RootElement.TryGetProperty("levelInfo", out JsonElement li) && li.TryGetProperty("props", out JsonElement props))
                {
                    if (props.TryGetProperty("MapFloors", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement f in list.EnumerateArray())
                        {
                            int i = floors.Count;
                            string picture = Path.Combine(mapFolder, PictureFolder, $"floor{i}.png");
                            floors.Add(new StrategicMapFloor(Number(f, "FloorZ"), Asset(f, "FloorMapTexture"), File.Exists(picture) ? picture : null));
                        }
                    }

                    if (props.TryGetProperty("SnapshotCamera", out JsonElement c) && c.ValueKind == JsonValueKind.Object)
                    {
                        // The stored rows hold the camera's axes in their columns: forward, right, up.
                        StrategicMapPoint r0 = Point(c, "RotationRow0"), r1 = Point(c, "RotationRow1"), r2 = Point(c, "RotationRow2");
                        camera = new StrategicMapCamera(Point(c, "Position"), new(r0.X, r1.X, r2.X), new(r0.Y, r1.Y, r2.Y), new(r0.Z, r1.Z, r2.Z),
                            Number(c, "FOV"));
                    }
                }
            }
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            floors.Clear();
            camera = null;
        }

        var data = new StrategicMapData(floors, camera, ReadLegend(mapFolder));
        List<StrategicMapPlace> places = data.PlacesOf(mapFolder);
        return places.Count == 0 ? data : new StrategicMapData(floors, camera, data.Legend, places);
    }

    /// <summary>The places projected onto the pictures, on their own floor or else the floor of their height.</summary>
    private List<StrategicMapPlace> PlacesOf(string mapFolder)
    {
        var places = new List<StrategicMapPlace>();
        foreach (OpenScct.Content.Maps.MapPlace place in OpenScct.Content.Maps.MapIdentity.Load(mapFolder).Places)
        {
            if (Project(new StrategicMapPoint(place.At.X, place.At.Y, place.At.Z)) is { } uv)
            {
                int floor = place.Floor is { } f && f < Floors.Count ? f : FloorAt(place.At.Z);
                places.Add(new StrategicMapPlace(place.Number, floor, uv.U, uv.V));
            }
        }

        return places;
    }

    private static string ReadLegend(string mapFolder)
    {
        try
        {
            string path = Path.Combine(mapFolder, "ui", "mapinfo.json");
            if (!File.Exists(path))
            {
                return string.Empty;
            }

            using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(path));
            string legend = doc.RootElement.TryGetProperty("LegendMapInBrief", out JsonElement l) && l.ValueKind == JsonValueKind.String
                ? l.GetString() ?? string.Empty
                : string.Empty;

            // Use the map's translation when it has one.
            return MapText.Load(mapFolder, ContentPaths.Language).MapInfoOr("LegendMapInBrief", legend).Replace('|', '\n');
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    private static float Number(JsonElement o, string name) =>
        o.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : 0f;

    private static StrategicMapPoint Point(JsonElement o, string name) =>
        o.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Object ? new(Number(v, "X"), Number(v, "Y"), Number(v, "Z")) : default;

    private static string Asset(JsonElement o, string name) =>
        o.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Object && v.TryGetProperty("$asset", out JsonElement a) &&
        a.ValueKind == JsonValueKind.String ? a.GetString() ?? string.Empty : string.Empty;
}

/// <summary>The page's state (<c>GUI.StrategicMap</c>, spec/hud/strategic-map.md).</summary>
public sealed class StrategicMapModel
{
    /// <summary>GUI.StrategicMap.InitComponent: SetTimer(0.5, true).</summary>
    [Provenance(ProvenanceKind.Decoded, "GUI.StrategicMap.InitComponent: SetTimer(0.5, true)")]
    public const double TimerSeconds = 0.5;

    /// <summary>One for every other player in a lobby, even with uneven teams.</summary>
    public const int MaxTeamMates = OpenScct.Server.Online.LobbySetup.MaxMaxPlayers - 1;

    private readonly StrategicMapMarker?[] _mates = new StrategicMapMarker?[MaxTeamMates];

    public StrategicMapModel(StrategicMapData data)
    {
        Data = data ?? StrategicMapData.Empty;
    }

    public StrategicMapData Data { get; }

    public int FloorIndex { get; private set; }

    /// <summary>The markers' blink (<c>bFade</c>): true draws them bright, false dim.</summary>
    public bool Bright { get; private set; }

    /// <summary>The local player's marker. Null without a position, on another floor or outside the picture.</summary>
    public StrategicMapMarker? You { get; private set; }

    /// <summary>The team-mate markers. Null for a mate that is not shown.</summary>
    public IReadOnlyList<StrategicMapMarker?> Mates => _mates;

    public string? Picture => Data.Picture(FloorIndex);

    /// <summary><c>InitComponent</c>: opens on the player's floor, or the lowest without a position.</summary>
    [Uc("GUI.StrategicMap.InitComponent", Sha1 = "b9f73c4830ec2bb54f88e89698498dbdda15e79d")]
    [PortOf("uc:GUI.StrategicMap:InitComponent", Spec = "spec/hud/strategic-map.md#rules")]
    public void Open(StrategicMapPosition? you, IEnumerable<StrategicMapPosition> mates)
    {
        FloorIndex = 0;
        Place(you, followPlayer: true);
        PlaceMates(mates);
    }

    /// <summary><c>Timer</c>: blinks the markers and updates their positions.</summary>
    [Uc("GUI.StrategicMap.Timer", Sha1 = "ce5b301722f3d52add3536e0c109ff3496b509a9")]
    [PortOf("uc:GUI.StrategicMap:Timer", Spec = "spec/hud/strategic-map.md#rules")]
    public void Tick(StrategicMapPosition? you, IEnumerable<StrategicMapPosition> mates)
    {
        Bright = !Bright;
        Place(you, followPlayer: false);
        PlaceMates(mates);
    }

    /// <summary><c>ButtonClick</c> on Up. True when the floor changed.</summary>
    [Uc("GUI.StrategicMap.ButtonClick", Sha1 = "beadabc57cec2363bf298f746c29c33bbd86681e")]
    [PortOf("uc:GUI.StrategicMap:ButtonClick", Spec = "spec/hud/strategic-map.md#rules")]
    public bool Up(StrategicMapPosition? you, IEnumerable<StrategicMapPosition> mates) =>
        FloorIndex < Data.Floors.Count - 1 && Show(FloorIndex + 1, you, mates);

    /// <summary>Shows a floor by its number. True when the floor changed.</summary>
    public bool Go(int floor, StrategicMapPosition? you, IEnumerable<StrategicMapPosition> mates) =>
        floor != FloorIndex && floor >= 0 && floor < Data.Floors.Count && Show(floor, you, mates);

    private bool Show(int floor, StrategicMapPosition? you, IEnumerable<StrategicMapPosition> mates)
    {
        FloorIndex = floor;
        Place(you, followPlayer: false);
        PlaceMates(mates);
        return true;
    }

    /// <summary><c>UpdateStrategicMapPosition</c> (native 1531). On opening, the floor follows the player.</summary>
    [PortOf("nat:GUI.StrategicMap.UpdateStrategicMapPosition", Spec = "spec/hud/strategic-map.md#rules")]
    private void Place(StrategicMapPosition? you, bool followPlayer)
    {
        You = null;
        if (Data.Floors.Count == 0 || you is not { } p)
        {
            return;
        }

        int floor = Data.FloorAt(p.Location.Z);
        if (followPlayer)
        {
            FloorIndex = floor;
        }

        You = Marker(p, floor);
    }

    /// <summary><c>UpdateTeamMatesPositions</c> (native 1868), extended to the whole lobby.</summary>
    [Uc("GUI.StrategicMap.UpdateTeamMatesPositions", Sha1 = "c2cf14733fd6a8a587ec9c253405708938bf5a49")]
    [PortOf("uc:GUI.StrategicMap:UpdateTeamMatesPositions", Spec = "spec/hud/strategic-map.md#rules")]
    [PortOf("nat:GUI.StrategicMap.UpdateTeamMate", Spec = "spec/hud/strategic-map.md#rules")]
    [PortOf("rl:GUI.StrategicMap.UpdateTeamMate", Spec = "spec/hud/strategic-map.md#rules")]
    private void PlaceMates(IEnumerable<StrategicMapPosition> mates)
    {
        Array.Clear(_mates);
        int slot = 0;
        foreach (StrategicMapPosition m in mates ?? Array.Empty<StrategicMapPosition>())
        {
            if (slot >= MaxTeamMates)
            {
                break;
            }

            _mates[slot++] = Data.Floors.Count == 0 ? null : Marker(m, Data.FloorAt(m.Location.Z));
        }
    }

    private StrategicMapMarker? Marker(StrategicMapPosition p, int floor)
    {
        if (floor != FloorIndex || Data.Project(p.Location) is not { } uv || uv.U < 0f || uv.U > 1f || uv.V < 0f || uv.V > 1f)
        {
            return null;
        }

        return new StrategicMapMarker(uv.U, uv.V, Data.Angle(p.Yaw));
    }
}
