using System;
using Godot;

namespace OpenScctGame.Audio;

/// <summary>
/// The arguments of a native effect's <c>configure(PackedFloat32Array)</c>, reused between calls. Passing a
/// <c>float[]</c> leaves finalizer garbage on every call, which caused 12 to 30 ms collection pauses. Main thread only.
/// </summary>
internal sealed class EffectSettings
{
    private static readonly StringName Configure = "configure";
    private readonly Godot.Collections.Array _values = [];
    private readonly Variant[] _arguments = new Variant[1];

    public EffectSettings(int count)
    {
        _values.Resize(count);
        _arguments[0] = _values;
    }

    /// <summary>Sends <paramref name="values"/>; false when the effect refuses them.</summary>
    public bool Send(AudioEffect effect, ReadOnlySpan<float> values)
    {
        ArgumentNullException.ThrowIfNull(effect);
        ArgumentOutOfRangeException.ThrowIfNotEqual(values.Length, _values.Count);
        for (int i = 0; i < values.Length; i++)
        {
            _values[i] = values[i];
        }

        return effect.Call(Configure, _arguments).AsBool();
    }
}
