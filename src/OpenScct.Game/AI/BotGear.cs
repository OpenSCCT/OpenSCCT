using System.Collections.Generic;

namespace OpenScct.Game.AI;

/// <summary>
/// The kit a host chose for a bot (docs/AI.md, "Customized bots"), as class paths. An empty weapon or null gadgets mean
/// the standard ones. <c>Loadouts</c> applies the round's restrictions at each spawn.
/// </summary>
public sealed record BotGear(bool Spy, string Weapon, IReadOnlyList<string>? Gadgets);
