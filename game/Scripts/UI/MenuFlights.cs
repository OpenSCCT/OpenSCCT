using System.Collections.Generic;
using OpenScct.Core;

namespace OpenScctGame.UI;

/// <summary>
/// One slow camera move through a map (uu and degrees): straight from <see cref="From"/> to <see cref="To"/> while the view
/// turns by <see cref="Turn"/>. Only the part between <see cref="Start"/> and <see cref="End"/> (0 to 1) is flown.
/// </summary>
internal readonly record struct MenuFlight(FVector From, FVector To, float Yaw, float Turn, float Pitch, float Start, float End)
{
    public const float Fov = 84f;

    /// <summary>The whole move, 8 m, takes this long.</summary>
    private const float FullSeconds = 14f;

    public float Seconds => (End - Start) * FullSeconds;

    /// <summary>The camera at <paramref name="along"/> (0 to 1) of the part that is flown.</summary>
    public (FVector Location, FRotator Rotation) At(float along)
    {
        float t = Start + ((End - Start) * along);
        // The turn starts and ends gently.
        float eased = (t * t * (3f - (2f * t)) * 0.5f) + (t * 0.5f);
        return (From + ((To - From) * t), new FRotator(Units(Pitch), Units(Yaw + (Turn * eased)), 0));
    }

    private static int Units(float degrees) => (int)System.MathF.Round(degrees / 180f * 32768f);
}

/// <summary>
/// The flights behind the main menu, by map: moves that keep clear of every wall and have a deep view, chosen from
/// pictures. Another map only needs its rows here.
/// </summary>
internal static class MenuFlights
{
    public static readonly IReadOnlyDictionary<string, MenuFlight[]> ByMap = new Dictionary<string, MenuFlight[]>
    {
        ["AQU03"] =
        [
            new(new(3360f, 242f, 377f), new(2958f, 933f, 411f), 147.7f, -21.8f, -9.0f, 0.24f, 1.00f),
            new(new(2963f, 3228f, 227f), new(3745f, 3061f, 217f), -93.6f, -18.9f, 0.8f, 0.00f, 1.00f),
        ],
        ["BNK11"] =
        [
            new(new(-2313f, 50f, -539f), new(-2105f, 822f, -547f), 98.1f, 13.8f, 2.8f, 0.03f, 1.00f),
            new(new(-3124f, -1368f, -1540f), new(-3335f, -596f, -1539f), 83.0f, -2.6f, -10.2f, 0.47f, 1.00f),
        ],
        ["CLU04"] =
        [
            new(new(3927f, 2029f, -145f), new(3143f, 2187f, -110f), -121.9f, -5.8f, -1.2f, 0.00f, 1.00f),
            new(new(203f, 974f, 336f), new(-462f, 1418f, 301f), -128.6f, 12.3f, -13.7f, 0.00f, 0.67f),
        ],
        ["DTK09"] =
        [
            new(new(2126f, -3926f, 834f), new(1745f, -3224f, 871f), 134.3f, 11.7f, -7.3f, 0.00f, 1.00f),
            new(new(3809f, -2211f, 155f), new(4579f, -2428f, 152f), -88.2f, -10.2f, 1.6f, 0.13f, 0.67f),
        ],
        ["FAC05"] =
        [
            new(new(-1206f, -3811f, 323f), new(-1634f, -3135f, 311f), 26.8f, -6.7f, 2.4f, 0.00f, 1.00f),
            new(new(254f, -5920f, 244f), new(881f, -6417f, 244f), -66.2f, -12.4f, 2.5f, 0.00f, 1.00f),
        ],
        ["GAR01"] =
        [
            new(new(285f, -3044f, -283f), new(-48f, -3772f, -284f), -106.2f, 5.1f, -1.8f, 0.39f, 1.00f),
            new(new(-154f, -4482f, -312f), new(213f, -5193f, -312f), -43.1f, -1.1f, 3.5f, 0.00f, 1.00f),
        ],
        ["MIS02"] =
        [
            new(new(-1336f, 254f, 769f), new(-1775f, 923f, 779f), -154.7f, 3.5f, -8.8f, 0.00f, 1.00f),
            new(new(-6844f, 5287f, -1449f), new(-7476f, 4797f, -1445f), 148.1f, 0.4f, -5.6f, 0.00f, 1.00f),
        ],
        ["MUS08"] =
        [
            new(new(-4680f, -3232f, 173f), new(-4845f, -4014f, 213f), -104.5f, -12.3f, -3.0f, 0.39f, 1.00f),
            new(new(-983f, -3732f, 141f), new(-1417f, -4404f, 147f), -28.5f, 13.6f, -13.0f, 0.00f, 1.00f),
        ],
        ["Map12"] =
        [
            new(new(-1333f, -365f, 157f), new(-736f, 168f, 176f), 136.8f, 6.5f, -7.7f, 0.00f, 1.00f),
            new(new(-884f, -1671f, -441f), new(-1490f, -1149f, -469f), 126.1f, -15.2f, -8.5f, 0.37f, 1.00f),
        ],
        ["ORP06"] =
        [
            new(new(-384f, -1471f, -595f), new(167f, -892f, -593f), 62.5f, 14.6f, 2.5f, 0.00f, 1.00f),
            new(new(-3114f, 449f, -636f), new(-2553f, -120f, -650f), -68.1f, -14.0f, -4.5f, 0.09f, 1.00f),
        ],
        ["WAR10"] =
        [
            new(new(3533f, -1423f, 398f), new(3632f, -629f, 383f), 153.7f, 0.1f, -6.0f, 0.00f, 0.84f),
            new(new(1842f, 1957f, 373f), new(1079f, 2193f, 328f), 164.5f, 12.7f, 2.2f, 0.00f, 0.82f),
        ],
    };
}
