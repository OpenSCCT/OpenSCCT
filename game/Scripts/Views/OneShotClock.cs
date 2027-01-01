using OpenScct.Core;

namespace OpenScctGame.Views;

/// <summary>
/// The time left in a view model one-shot between two client ticks, so it moves every frame. Godot-free.
/// </summary>
public static class OneShotClock
{
    /// <summary>
    /// The seconds left at <paramref name="alpha"/> between the two ticks. A clip that started at the current tick is
    /// drawn from its start (<paramref name="full"/> seconds left).
    /// </summary>
    public static float Remaining(bool hasPrevious, Name previousSequence, float previousRemaining, Name sequence, float remaining, float full, float alpha)
    {
        float t = alpha < 0f ? 0f : alpha > 1f ? 1f : alpha;
        if (!hasPrevious)
        {
            return remaining;
        }

        if (previousSequence != sequence || remaining > previousRemaining + 1e-4f)
        {
            float start = full > remaining ? full : remaining;
            return start + ((remaining - start) * t);
        }

        return previousRemaining + ((remaining - previousRemaining) * t);
    }
}
