using OpenScct.Provenance;

namespace OpenScct.Game.Combat;

/// <summary>
/// The blasts a remote owner still has to answer with his flight. Two grenades can go off before the first answer has
/// crossed the network, so each blast keeps its own window. One flight uses up the oldest.
/// </summary>
[Provenance(ProvenanceKind.Estimated, "OpenSCCT server checks; the original applies owner calls as they arrive")]
public struct PendingBlasts
{
    /// <summary>The blasts kept. A further one replaces the oldest.</summary>
    public const int Most = 4;

    [System.Runtime.CompilerServices.InlineArray(Most)]
    private struct Times
    {
        private float _first;
    }

    // Oldest first.
    private Times _until;
    private int _count;

    public void Add(float until)
    {
        if (_count == Most)
        {
            RemoveOldest();
        }

        _until[_count++] = until;
    }

    /// <summary>Uses up the oldest blast whose window is still open. False when there is none.</summary>
    public bool Take(float now)
    {
        while (_count > 0)
        {
            float until = _until[0];
            RemoveOldest();
            if (now <= until)
            {
                return true;
            }
        }

        return false;
    }

    private void RemoveOldest()
    {
        for (int i = 1; i < _count; i++)
        {
            _until[i - 1] = _until[i];
        }

        _count--;
    }
}
