using System;

namespace OpenScct.Server.Online;

/// <summary>What a check of the round a player dropped out of found.</summary>
public enum RejoinAnswer
{
    /// <summary>The server still plays a round.</summary>
    Playing,

    /// <summary>The server answered, and no round is on.</summary>
    Over,

    /// <summary>The master answered that it does not list the server.</summary>
    NotListed,

    /// <summary>Nobody answered: the player's own line may still be down.</summary>
    NoAnswer,
}

/// <summary>What to do about it.</summary>
public enum RejoinStep
{
    Offer,
    Forget,
    AskAgain,

    /// <summary>Stop asking for now; the round is kept and asked about again when the game next starts.</summary>
    Rest,
}

/// <summary>
/// Decides whether a remembered round is offered, forgotten or asked about again (docs/ONLINE.md, "Rejoining a round").
/// Only an answer forgets a round: a player whose connection dropped often has none yet when the menu shows.
/// </summary>
public sealed class RejoinRetry
{
    private const int LongestWaitSeconds = 30;
    private const int MaxTries = 20;

    /// <summary>A server that lost its own line for a moment is off the list until its next heartbeat.</summary>
    private const int NotListedToForget = 3;

    private int _tries;
    private int _notListed;

    /// <summary>Seconds until the next question, after <see cref="RejoinStep.AskAgain"/>.</summary>
    public int WaitSeconds { get; private set; }

    public RejoinStep Decide(RejoinAnswer answer)
    {
        switch (answer)
        {
            case RejoinAnswer.Playing:
                return RejoinStep.Offer;
            case RejoinAnswer.Over:
                return RejoinStep.Forget;
            case RejoinAnswer.NotListed when ++_notListed >= NotListedToForget:
                return RejoinStep.Forget;
        }

        if (++_tries >= MaxTries)
        {
            return RejoinStep.Rest;
        }

        WaitSeconds = Math.Min(LongestWaitSeconds, 1 << Math.Min(_tries, 5));
        return RejoinStep.AskAgain;
    }
}
