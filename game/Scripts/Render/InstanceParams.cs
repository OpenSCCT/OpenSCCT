using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;

namespace OpenScctGame.Render;

/// <summary>
/// The per-instance shader parameters the game sets on its meshes, with a copy of each kept here. Reading one back from
/// the engine waits for the render thread, so every write must go through <see cref="Set"/>.
/// </summary>
public static class InstanceParams
{
    private static readonly ConditionalWeakTable<GeometryInstance3D, Dictionary<StringName, Variant>> s_values = new();

    /// <summary>Sets an instance shader parameter on the node and records it.</summary>
    public static void Set(GeometryInstance3D node, StringName name, Variant value)
    {
        var values = s_values.GetValue(node, static _ => []);
        values[name] = value;
        node.SetInstanceShaderParameter(name, value);
    }

    /// <summary>The value last given through <see cref="Set"/>, or nil.</summary>
    public static Variant Get(GeometryInstance3D node, StringName name) =>
        s_values.TryGetValue(node, out Dictionary<StringName, Variant>? values) && values.TryGetValue(name, out Variant value) ? value : default;
}
