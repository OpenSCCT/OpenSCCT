using System.Collections.Generic;

namespace OpenScct.Game.AI;

/// <summary>
/// The kit a host chose for a bot (docs/AI.md, "Customized bots"): class paths of a merc's primary weapon ("" for the
/// usual one) and the gadgets (null for the usual ones), for the side it was chosen for. <c>Loadouts</c> reads it at
/// each spawn and applies the round's restrictions to it, as it does to a player's own kit.
/// </summary>
public sealed record BotGear(bool Spy, string Weapon, IReadOnlyList<string>? Gadgets);
