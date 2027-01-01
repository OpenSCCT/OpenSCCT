using System;
using OpenScct.Core;

namespace OpenScct.Net;

/// <summary>
/// Eases a player in when new data shows that the place guessed for them was wrong. The server tests a shot against
/// the true place, so what is drawn may differ from it by <see cref="MaxOffset"/> at most. The rest of a larger
/// correction shows at once.
/// </summary>
public sealed class CorrectionFade
{
    /// <summary>In uu: about one tick of running, and half the radius of a chest.</summary>
    public const float MaxOffset = 6f;

    public const int Ticks = 6;

    // A correction this far is a new place, not a wrong guess.
    private const float TeleportDistance = 200f;

    private FVector _offset;
    private int _left;
    private FVector _guess;
    private long _guessTime = -1;
    private long _guessedFrom;

    /// <summary>What to add to <paramref name="location"/>, the sample of <paramref name="motion"/> at this tick's display time. Call once per tick.</summary>
    public FVector Next(ProxyMotion motion, long timeFixed, int maxExtrapolationTicks, FVector location)
    {
        ArgumentNullException.ThrowIfNull(motion);
        if (_guessTime >= 0 && motion.NewestTick > _guessedFrom &&
            motion.Sample(_guessTime, maxExtrapolationTicks, out ProxyState known))
        {
            Begin(_offset + _guess - known.Location);
        }

        bool guessed = timeFixed > motion.NewestTick * NetTimeline.Fraction;
        _guessTime = guessed ? timeFixed : -1;
        _guessedFrom = motion.NewestTick;
        _guess = location;
        if (_left == 0) return default;
        _offset -= _offset * (1f / _left);
        _left--;
        return _offset;
    }

    public void Reset()
    {
        _offset = default;
        _left = 0;
        _guessTime = -1;
    }

    private void Begin(FVector offset)
    {
        float size = offset.Size();
        if (size >= TeleportDistance)
        {
            Reset();
            return;
        }

        _offset = size > MaxOffset ? offset * (MaxOffset / size) : offset;
        _left = Ticks;
    }
}
