using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>The quiet time after the last spy has fallen (play choices).</summary>
[Provenance(ProvenanceKind.Estimated, "Bot play choice: what a merc does while every spy waits to come back")]
public static class DowntimeK
{
    /// <summary>With time on his hands he fills up below this share of his health and of his rounds.</summary>
    public const float HealthTopUp = 0.85f, AmmoTopUp = 0.75f;

    /// <summary>What he needs badly comes before his mines then. A top-up comes after them.</summary>
    public const float NeedScore = 1.5f, TopUpScore = 1f;

    /// <summary>A top-up has to fit in the time left and this much more (s), at the pace of a walk through the building (uu/s).</summary>
    public const float SlackSeconds = 3f, Pace = 260f;

    /// <summary>The chance, times his gadget sense, that he looks for a mine to move.</summary>
    public const float LiftChance = 0.8f;

    /// <summary>From this long before the first spy is back (s) until this long after it he stays at the post he has reached.</summary>
    public const float HoldBefore = 8f, HoldAfter = 6f;

    /// <summary>The walk to a post counts this much more: he wants to be there in time.</summary>
    public const float PostWalk = 0.75f;

    /// <summary>With fewer spies about than mercs he throws less, down to this share.</summary>
    public const float LeastGadgets = 0.35f;
}

// Who is up and who is down. The kill feed and the scoreboard tell every player; how long a respawn takes is in the match rules.
public sealed partial class AiWorld
{
    private readonly Queue<float> _spyDeaths = new();

    /// <summary>Spies and mercs alive. A clone is none.</summary>
    public int SpiesUp { get; private set; }

    public int MercsUp { get; private set; }

    /// <summary>From a death to the respawn (s): the body lies, blinks, then the time the match sets.</summary>
    private float RespawnWait => 7.5f + (Level.Info.Game?.GameReplicationInfo?.TimesRespawn ?? 0);

    /// <summary>Every spy is dead: the seconds until the first one is due back. Else 0.</summary>
    public float QuietSeconds => FreeForAll || SpiesUp > 0 || _spyDeaths.Count == 0 ? 0f : SvmMath.Max(0f, _spyDeaths.Peek() + RespawnWait - Now);

    private void CountSides()
    {
        int spies = 0, mercs = 0;
        foreach (SBasePawn p in Level.DynamicActors<SBasePawn>())
        {
            if (p.bDeleteMe || p.Health <= 0) continue;
            if (p is SPawnAttaque) spies++;
            else if (p is SPAWNDEFENSE) mercs++;
        }

        for (int i = SpiesUp; i > spies; i--) _spyDeaths.Enqueue(Now);
        for (int i = SpiesUp; i < spies && _spyDeaths.Count > 0; i++) _spyDeaths.Dequeue();
        // One who left the game does not come back.
        while (_spyDeaths.Count > 0 && Now - _spyDeaths.Peek() > RespawnWait + 5f) _spyDeaths.Dequeue();
        SpiesUp = spies;
        MercsUp = mercs;
    }
}
