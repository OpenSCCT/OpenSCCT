using OpenScct.Core.Engine;
using OpenScct.Provenance;

namespace OpenScct.Game.Combat;

/// <summary>
/// Fire prediction (rl:net.fireprediction, spec/net/lag-compensation.md): a client draws its own bullets' impacts at
/// once. Damage stays with the server.
/// </summary>
[Provenance(ProvenanceKind.Estimated, "Reloaded predicts impacts on the shooter's client (v4.0 strings and hooked names); this is our own design of it")]
public sealed class FirePrediction
{
    /// <summary>True on a client that predicts its own shots.</summary>
    public static bool IsOn(Actor A) => A.XLevel?.GetService<FirePrediction>() is not null;
}

/// <summary>
/// Spread numbers that client and server compute alike: the first two of a shot come from a hash of its number, aim and
/// side (spec/native/reloaded-hooks.md rule 1). The hash itself is ours.
/// </summary>
public static class ShotSpread
{
    /// <summary>Side tags mixed into the hash (Reloaded tags merc and spy shots 'M' and 'S').</summary>
    public const uint Merc = 'M';

    public const uint Spy = 'S';

    /// <summary>A number in [0, 1) for one random call of a shot. <paramref name="Aim"/> is the aim yaw.</summary>
    [PortOf("rl:Core.Object.FRand", Spec = "spec/native/reloaded-hooks.md#rules")]
    [Provenance(ProvenanceKind.Decoded, "Reloaded 0x100242f0: top 24 bits of the hash times 2^-24")]
    public static float Unit(int ShotId, int Aim, uint Side, int Call)
    {
        uint h = 0x9E3779B9u;
        h = Mix(h ^ (uint)ShotId);
        // Yaw repeats every 65536 units, so equal directions must give equal numbers.
        h = Mix(h ^ ((uint)Aim & 0xFFFFu));
        h = Mix(h ^ (uint)Call);
        h = Mix(h ^ Side);
        return (h >> 8) * (1f / 16777216f);
    }

    // A multiply-xorshift round (murmur3's finaliser).
    private static uint Mix(uint x)
    {
        x ^= x >> 16;
        x *= 0x85EBCA6Bu;
        x ^= x >> 13;
        x *= 0xC2B2AE35u;
        x ^= x >> 16;
        return x;
    }
}
