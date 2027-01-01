using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>The quiet time while every spy is dead. These are bot choices, not game values.</summary>
[Provenance(ProvenanceKind.Estimated, "Bot play choice: what a merc does while every spy waits to come back")]
public static class DowntimeK
{
    /// <summary>Shares of health and ammo below which an idle merc tops up.</summary>
    public const float HealthTopUp = 0.85f, AmmoTopUp = 0.75f;

    /// <summary>Scores: an urgent need comes before laying mines, a top-up after.</summary>
    public const float NeedScore = 1.5f, TopUpScore = 1f;

    /// <summary>A top-up must fit in the time left minus this slack (s), at this walking speed (uu/s).</summary>
    public const float SlackSeconds = 3f, Pace = 260f;

    /// <summary>Chance, times the gadget sense, of looking for a mine to move.</summary>
    public const float LiftChance = 0.8f;

    /// <summary>How long before and after the first spy's return the merc holds the post (s).</summary>
    public const float HoldBefore = 8f, HoldAfter = 6f;

    /// <summary>Extra weight of the walk to a post, so the merc arrives in time.</summary>
    public const float PostWalk = 0.75f;

    /// <summary>With fewer spies than mercs, gadgets are thrown less, down to this share.</summary>
    public const float LeastGadgets = 0.35f;
}

// Who is alive. Every player knows this from the kill feed, the scoreboard and the match's respawn time.
public sealed partial class AiWorld
{
    private readonly Queue<float> _spyDeaths = new();

    /// <summary>Spies and mercs alive. Clones do not count.</summary>
    public int SpiesUp { get; private set; }

    public int MercsUp { get; private set; }

    /// <summary>Time from death to respawn (s): the body lies and blinks, then the match's respawn time.</summary>
    private float RespawnWait => 7.5f + (Level.Info.Game?.GameReplicationInfo?.TimesRespawn ?? 0);

    /// <summary>Seconds until the first spy is due back while every spy is dead, else 0.</summary>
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
        // A spy who left the game does not come back.
        while (_spyDeaths.Count > 0 && Now - _spyDeaths.Peek() > RespawnWait + 5f) _spyDeaths.Dequeue();
        SpiesUp = spies;
        MercsUp = mercs;
    }
}
