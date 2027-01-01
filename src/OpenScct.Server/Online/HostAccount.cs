namespace OpenScct.Server.Online;

/// <summary>
/// A listen server's own signed-in account, as the master last told the host's game. The rank is packed without a title
/// (OpenScct.Net.Cosmetics.PlayerRank).
/// </summary>
public sealed record HostAccount(long AccountId, string Name, System.Collections.Generic.IReadOnlyList<string>? Unlocked = null,
    int Rank = 0, System.Collections.Generic.IReadOnlyList<string>? Titles = null, int[]? WeaponKills = null);
