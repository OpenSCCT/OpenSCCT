using System;
using OpenScct.Core;

namespace OpenScctGame.Audio;

/// <summary>A sound that became audible. <paramref name="Place"/> is null for 2D and the player's own sounds.</summary>
public readonly record struct HeardSound(string Call, string? Leaf, bool Own, HeardPlace? Place = null);

/// <summary>Where an audible sound is heard from. Behind a wall this is the opening it comes through.</summary>
public sealed class HeardPlace(FVector location)
{
    public FVector Location { get; set; } = location;
}

/// <summary>Where the player listens from. <paramref name="Height"/> is the viewed pawn's, not the camera's.</summary>
public readonly record struct Listener(FVector Location, FRotator Rotation, float Height);

/// <summary>
/// The direction of a sound from the player's view. <paramref name="Turn"/> is radians clockwise from ahead, null when
/// straight above or below. <paramref name="Level"/> is 1 above, 0 level, -1 below.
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
