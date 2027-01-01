namespace OpenScct.Core;

/// <summary>
/// An actor's place in its state machine (UE2 FStateFrame), as plain data that snapshots and replays can copy.
/// <see cref="StateId"/> and <see cref="LabelId"/> are stable hashes of the names, so they mean the same in every
/// process. <see cref="Pc"/> is the resume point in the latent code of the state that owns the label, 0 for none.
/// </summary>
public record struct LatentFrame
{
    /// <summary>Pc value meaning "no latent code" (UE2 Code == NULL).</summary>
    public const int NoCode = 0;

    /// <summary>Id of the current state, 0 when the actor is in no state.</summary>
    public int StateId;

    /// <summary>Id of the label the code was last entered at, 0 when no code is running.</summary>
    public int LabelId;

    /// <summary>Resume point in the code owner's latent code. Label entry points are always 1 or more.</summary>
    public int Pc;

    /// <summary>Current latent wait, or None.</summary>
    public LatentWait Wait;

    /// <summary>Sleep: first tick on which the code runs again. long.MaxValue means never.</summary>
    public long UntilTick;

    /// <summary>FinishAnim: the animation channel waited on.</summary>
    public int Channel;
}
