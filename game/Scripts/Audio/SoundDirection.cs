using System;
using OpenScct.Core;

namespace OpenScctGame.Audio;

/// <summary>
/// A sound that got loud enough to be heard: the call's path, the played sound's own path, whether the local player's
/// pawn made it, and its place, or null for a sound without one (2D, or made by the player).
/// </summary>
public readonly record struct HeardSound(string Call, string? Leaf, bool Own, HeardPlace? Place = null);

/// <summary>
/// Where a sound is heard from. The sound system moves it only while the sound plays loud enough to be heard, so a
/// source that moves on in silence leaves it where it was. Behind a wall this is the opening the sound comes through.
/// </summary>
public sealed class HeardPlace(FVector location)
{
    public FVector Location { get; set; } = location;
}

/// <summary>
/// Where the player listens from. <paramref name="Height"/> is the height of the pawn in view, which a camera over its
/// shoulder is not at.
/// </summary>
public readonly record struct Listener(FVector Location, FRotator Rotation, float Height);

/// <summary>
/// The direction of a sound from where the player looks. <paramref name="Turn"/> is in radians clockwise from straight
/// ahead, or null for a sound straight above or below. <paramref name="Level"/> is 1 above, -1 below and 0 level.
/// </summary>
public readonly record struct SoundDirection(float? Turn, int Level)
{
    /// <summary>Less than a storey, more than the difference between standing and crouching (uu, 100 to the metre).</summary>
    public const float LevelHeight = 200f;

    /// <summary>A sound nearer than this is where the player is.</summary>
    public const float Here = 50f;

    // A sound this steep above or below has no side worth telling, and one this flat is on the same level far away.
    private const float SteepSlope = 3.5f, FlatSlope = 0.15f;

    /// <summary>The direction, or null for a sound where the player is.</summary>
    public static SoundDirection? Of(in Listener listener, FVector source)
    {
        double yaw = listener.Rotation.Yaw * (Math.Tau / 65536d);
        double x = source.X - listener.Location.X, y = source.Y - listener.Location.Y;
        double away = Math.Sqrt(x * x + y * y), up = source.Z - listener.Height;
        int level = Math.Abs(up) >= LevelHeight && Math.Abs(up) >= away * FlatSlope ? Math.Sign(up) : 0;
        if (level != 0 && Math.Abs(up) > away * SteepSlope) return new SoundDirection(null, level);
        if (away < Here) return level == 0 ? null : new SoundDirection(null, level);
        double ahead = x * Math.Cos(yaw) + y * Math.Sin(yaw), right = y * Math.Cos(yaw) - x * Math.Sin(yaw);
        return new SoundDirection((float)Math.Atan2(right, ahead), level);
    }
}
