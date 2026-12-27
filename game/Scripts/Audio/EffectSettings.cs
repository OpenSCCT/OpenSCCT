using System;
using Godot;

namespace OpenScctGame.Audio;

/// <summary>
/// The arguments of a native audio effect's <c>configure(PackedFloat32Array)</c>, kept from call to call. Every voice
/// near the player sends its filters new levels each frame. Passing a <c>float[]</c> made a packed array, a method name
/// and their tracking entries for each call, all left to the finalizer: tens of thousands of them made every garbage
/// collection stop the game for 12 to 30 ms. A Godot array of plain numbers is written in place and converted by the
/// engine to the same packed floats. Main thread only, like the sound system.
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
