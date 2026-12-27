using System;
using OpenScct.Core;
using OpenScct.Provenance;

namespace OpenScct.Game.Equipment;

/// <summary>
/// OpenSCCT's damage model for the merc shotgun (spec/additions/shotgun-damage.md). The same aim at the same body does
/// the same damage: the pattern is fixed, all nine pellets are equal, the pellets that land add up, and an arm in the
/// way costs a little instead of most of the shot. The original counted one pellet of nine.
/// </summary>
[Provenance(ProvenanceKind.Estimated, "OpenSCCT design; the reach follows the original's distance bands")]
public static class ShotgunDamage
{
    /// <summary>The outer pellets' distance from the centre, as a share of the range: standing still, and at a full run.</summary>
    public const float SteadySpread = 0.045f, RunningSpread = 0.11f;

    /// <summary>The gun's accuracy value (<see cref="WeaponRules.Accuracy"/>) for a merc standing still, and at its worst.</summary>
    public const float SteadyAccuracy = 0.25f, WorstAccuracy = 0.7f;

    public const float Diagonal = 0.70710677f;

    /// <summary>One pellet up close. Five of the nine kill a healthy player.</summary>
    public const float PelletPoints = 20f;

    /// <summary>No more pellets than this count on one body, so an aim a little off the middle does as much as a perfect one.</summary>
    public const int CountedPellets = 6;

    /// <summary>Full damage up to here (the original's DistCac).</summary>
    public const float FullRange = 450f;

    /// <summary>The share of the damage left at the end of the original's middle and last distance bands.</summary>
    public const float MiddleRange = 950f, MiddleShare = 0.35f, FarRange = 1300f, FarShare = 0.1f;

    /// <summary>Head hits, and hits on arms, hands and feet, against 1 for the trunk and the legs.</summary>
    public const float HeadShare = 1.5f, ArmShare = 0.85f;

    /// <summary>
    /// The spread of a shot. Moving opens the pattern evenly, so a running merc has to be closer for the same damage. It
    /// never moves the pattern off the aim.
    /// </summary>
    public static float Spread(float accuracy) =>
        Between(Math.Clamp(accuracy, SteadyAccuracy, WorstAccuracy), SteadyAccuracy, SteadySpread, WorstAccuracy, RunningSpread);

    /// <summary>What is left of the damage at <paramref name="distance"/>: no steps, so one pace never decides a shot.</summary>
    public static float DistanceShare(float distance) => distance switch
    {
        <= FullRange => 1f,
        <= MiddleRange => Between(distance, FullRange, 1f, MiddleRange, MiddleShare),
        <= FarRange => Between(distance, MiddleRange, MiddleShare, FarRange, FarShare),
        _ => FarShare,
    };

    /// <summary>One pellet's damage on hit zone <paramref name="pill"/> (hit-zones.md; 0 for things without zones).</summary>
    public static float Pellet(float distance, int pill) => PelletPoints * DistanceShare(distance) * pill switch
    {
        1 => HeadShare,
        3 or 4 or 5 or 8 or 10 or 11 or 12 or 15 => ArmShare,
        _ => 1f,
    };

    /// <summary>The damage of the pellets that hit one body: its strongest <see cref="CountedPellets"/>, rounded once.</summary>
    public static int Total(Span<float> pellets)
    {
        pellets.Sort();
        float sum = 0f;
        for (int i = Math.Max(0, pellets.Length - CountedPellets); i < pellets.Length; i++) sum += pellets[i];
        return SvmMath.Trunc(sum + 0.5f);
    }

    private static float Between(float x, float x0, float y0, float x1, float y1) => y0 + ((y1 - y0) * (x - x0) / (x1 - x0));
}
