using OpenScct.Core;
using OpenScct.Provenance;

namespace OpenScct.Game.Combat;

/// <summary>
/// Limits how often a remote owner may repeat an action. A batch the network delayed passes whole, but the long run
/// never beats the interval.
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

    // Covers float steps of a long match's clock, and an owner whose interval ends one tick before the server's.
    private const float Tolerance = 1.5f * Sim.DeltaTime;
}
