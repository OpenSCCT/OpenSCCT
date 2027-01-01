namespace OpenScct.Core.Engine;

// OpenSCCT's match-size rules (spec/additions/match-size-rules.md).
public partial class Mover
{
    /// <summary>
    /// Held at a key for this round by the map's match-size rules. UnLock leaves it locked in s_TemporaryInactive,
    /// because an alarm that ends unlocks every mover on its list.
    /// </summary>
    public bool MatchLocked { get; set; }
}
