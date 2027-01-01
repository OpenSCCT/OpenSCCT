namespace OpenScct.Core.Engine;

// OpenSCCT's match-size rules (spec/additions/match-size-rules.md).
public abstract partial class Actor
{
    /// <summary>
    /// Left out of this round by the map's match-size rules. It never ticks or hears events. An objective is
    /// deactivated by a Reset, any other actor is hidden without collision. Set at the round start.
    /// </summary>
    public bool MatchExcluded { get; set; }
}
