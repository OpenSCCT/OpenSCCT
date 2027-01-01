using System;

namespace OpenScctGame.Play;

/// <summary>
/// The level time at the drawn moment between two ticks (docs/RENDERING.md, frame pacing), for materials, light types,
/// emitters and HUD fades. Like the rest of the picture it is one tick behind the simulation. Godot-free.
/// </summary>
public sealed class DrawnTime
{
    private float _previous;
    private float _current;
    private bool _started;

    /// <summary>The level time after the last tick.</summary>
    public float Current => _current;

    /// <summary>The level time after the tick before it.</summary>
    public float Previous => _previous;

    /// <summary>After each client tick: its Level.TimeSeconds (a time going back, a new level, starts again from it).</summary>
    public void OnTick(float levelSeconds)
    {
        _previous = _started && levelSeconds >= _current ? _current : levelSeconds;
        _current = levelSeconds;
        _started = true;
    }

    /// <summary>The time drawn at <paramref name="alpha"/> (0: the tick before the last, 1: the last).</summary>
    public float At(float alpha) => _previous + ((_current - _previous) * Math.Clamp(alpha, 0f, 1f));
}
