using OpenScct.Core.Engine;

namespace OpenScct.Game.Modes;

/// <summary>
/// Rules a host can change for one level (OpenSCCT addition). Install the same rules on the server and every client, or
/// a client starts attacks its server refuses.
/// </summary>
public sealed record PlayRules
{
    /// <summary>The original game's rules.</summary>
    public static readonly PlayRules Original = new();

    /// <summary>False drops every damage call on the server (PawnTakeDamage) before any reaction.</summary>
    public bool PawnsTakeDamage { get; init; } = true;

    /// <summary>False makes every pawn refuse a grab, an elbow, a melee shock and a drop attack.</summary>
    public bool PawnsAttackPawns { get; init; } = true;

    /// <summary>The rules of <paramref name="actor"/>'s level.</summary>
    public static PlayRules Of(Actor actor) => actor.XLevel?.GetService<PlayRules>() ?? Original;
}
