using OpenScct.Core;
using OpenScct.Provenance;

namespace OpenScct.Game.Combat;

/// <summary>
/// How much of a repeated action a remote owner has saved up, in seconds of the server's clock: time adds to it up to a
/// ceiling, and each action takes its own interval out. A batch of calls that the network delayed passes whole up to
/// the ceiling; the long run never beats the interval.
/// </summary>
[Provenance(ProvenanceKind.Estimated, "OpenSCCT server checks; the original applies owner calls as they arrive")]
public struct CallAllowance
{
    private float _saved;
    private float _at;
    private bool _started;

    /// <summary>Seconds saved after the last action.</summary>
    public readonly float Saved => _saved;

    /// <summary>Takes one action of <paramref name="interval"/> seconds, or refuses it and takes nothing.</summary>
    public bool Take(float now, float interval, float ceiling)
    {
        _saved = _started ? SvmMath.Min(ceiling, _saved + SvmMath.Max(0f, now - _at)) : ceiling;
        _at = now;
        _started = true;
        if (_saved + Tolerance < interval)
        {
            return false;
        }

        _saved -= interval;
        return true;
    }

    // Float steps of a long match's clock, and an owner whose interval ends on the tick before the server's.
    private const float Tolerance = 1.5f * Sim.DeltaTime;
}
