using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using OpenScct.Content.Collision;
using OpenScct.Game.AI;

namespace OpenScct.Server;

/// <summary>
/// Reads what the bots need to know of a map's EMF picture: the EMFOpacity of its still scenery (the instances of
/// <c>render/world.glb</c>) by collider, and the translucent materials (<c>render/materials.json</c>). The collision
/// data names each collider's source actor in its CSRC chunk. A server without the render part, or a map converted
/// without that chunk, gets <see cref="AiEmfView.Solid"/>.
/// </summary>
public static class MapEmfView
{
    private const uint GlbMagic = 0x46546C67, JsonChunk = 0x4E4F534A;
    private const int CsrcStride = 16;

    public static AiEmfView Load(string? mapFolder, CollisionData collision)
    {
        ArgumentNullException.ThrowIfNull(collision);
        if (mapFolder is null) return AiEmfView.Solid;
        string world = Path.Combine(mapFolder, "render", "world.glb");
        if (!File.Exists(world)) return AiEmfView.Solid;
        Dictionary<string, float> opacities = Opacities(world);
        string materials = Path.Combine(mapFolder, "render", "materials.json");
        HashSet<string> panes = File.Exists(materials) ? Panes(materials) : [];
        return Build(collision, opacities, panes);
    }

    /// <summary>The view of the colliders whose source actors <paramref name="opacities"/> names (1 for the rest).</summary>
    public static AiEmfView Build(CollisionData collision, IReadOnlyDictionary<string, float> opacities, IReadOnlySet<string> panes)
    {
        ArgumentNullException.ThrowIfNull(collision);
        ArgumentNullException.ThrowIfNull(opacities);
        ArgumentNullException.ThrowIfNull(panes);
        var opacity = new float[collision.Colliders.Length];
        Array.Fill(opacity, 1f);
        foreach (CollisionUnknownChunk chunk in collision.UnknownChunks)
        {
            if (chunk.FourCC != "CSRC" || chunk.Count != (uint)opacity.Length || chunk.Payload.Length < opacity.Length * CsrcStride) continue;
            for (int i = 0; i < opacity.Length; i++)
            {
                uint source = BinaryPrimitives.ReadUInt32LittleEndian(chunk.Payload.AsSpan(i * CsrcStride, 4));
                if (source < (uint)collision.Strings.Length && opacities.TryGetValue(collision.Strings[(int)source], out float o)) opacity[i] = o;
            }
        }

        for (int i = 0; i < opacity.Length; i++)
        {
            if (collision.Colliders[i].Kind == ColliderKind.WorldBsp) opacity[i] = AiEmfView.Wall;
        }

        var pane = new bool[collision.Materials.Length];
        for (int i = 0; i < pane.Length; i++) pane[i] = collision.GetString(collision.Materials[i].Name) is { } name && panes.Contains(name);
        return new AiEmfView(opacity, pane);
    }

    private static Dictionary<string, float> Opacities(string path)
    {
        var found = new Dictionary<string, float>(StringComparer.Ordinal);
        using FileStream file = File.OpenRead(path);
        Span<byte> head = stackalloc byte[20];
        if (file.ReadAtLeast(head, 20, throwOnEndOfStream: false) < 20 || BinaryPrimitives.ReadUInt32LittleEndian(head) != GlbMagic ||
            BinaryPrimitives.ReadUInt32LittleEndian(head[16..]) != JsonChunk) return found;
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(head[12..]);
        if (length > file.Length - 20) return found;
        var bytes = new byte[length];
        file.ReadExactly(bytes);
        using JsonDocument json = JsonDocument.Parse(bytes);
        if (!json.RootElement.TryGetProperty("extras", out JsonElement extras) || !extras.TryGetProperty("svmap", out JsonElement map) ||
            !map.TryGetProperty("instances", out JsonElement instances) || instances.ValueKind != JsonValueKind.Array) return found;
        foreach (JsonElement e in instances.EnumerateArray())
        {
            // A hidden instance is no part of the picture; what its collider stands for is not known, so it stays solid.
            if (e.TryGetProperty("hidden", out JsonElement hidden) && hidden.ValueKind == JsonValueKind.True ||
                !e.TryGetProperty("actor", out JsonElement actor) || actor.GetString() is not { } name ||
                !e.TryGetProperty("vision", out JsonElement vision) || !vision.TryGetProperty("emfOpacity", out JsonElement o) ||
                !o.TryGetSingle(out float value)) continue;
            // Several instances of one actor: the most solid counts.
            found[name] = found.TryGetValue(name, out float other) ? MathF.Max(other, value) : value;
        }

        return found;
    }

    private static HashSet<string> Panes(string path)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        using JsonDocument json = JsonDocument.Parse(File.ReadAllBytes(path));
        if (!json.RootElement.TryGetProperty("materials", out JsonElement materials) || materials.ValueKind != JsonValueKind.Object) return found;
        foreach (JsonProperty m in materials.EnumerateObject())
        {
            if (m.Value.TryGetProperty("flags", out JsonElement flags) && flags.TryGetProperty("translucent", out JsonElement t) &&
                t.ValueKind == JsonValueKind.True) found.Add(m.Name);
        }

        return found;
    }
}
