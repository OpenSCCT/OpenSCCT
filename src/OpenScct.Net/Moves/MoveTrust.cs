using System;
using OpenScct.Core;

namespace OpenScct.Net.Moves;

/// <summary>
/// How much of what a big move claims the server takes on the owner's word: where he is, how fast he goes, and the
/// speed flag. An action (a grab, a crouch, a jump) puts the owner a little off the server's pawn, and the snap settles
/// that. Each allowance refills with the time of the moves that arrive, so claims cannot be repeated into free movement.
/// An OpenSCCT addition: the original takes any place within 100 uu, any velocity and the flag as they come.
/// </summary>
internal sealed class MoveTrust
{
    // A crouch or a stand moves the pawn's centre 36 uu, and a player can toggle it about three times a second.
    private const float PlaceCap = 300f, PlacePerSecond = 180f;

    // Below gravity (1500 uu/s a second) and above a jump on every landing (610 up, 0.8 s in the air).
    private const float LiftCap = 2000f, LiftPerSecond = 1000f, Gravity = 1500f;

    /// <summary>The fastest honest pace on the ground, which a jump or a roll carries on: a spy's roll with adrenaline.</summary>
    private const float FastestPace = MoveK.SpyRollCap * 1.2f;

    // A charge lasts a second and the shortest pause between two is two seconds.
    private const float SprintCap = 2.5f, SprintPerSecond = 0.8f;

    private float _place = PlaceCap, _lift = LiftCap, _sprint = SprintCap;

    public NetGuardStats? Guards { get; set; }

    /// <summary>Snaps refused because the allowance was used up.</summary>
    public long PlacesRefused { get; private set; }

    public void Elapse(float seconds)
    {
        _place = Math.Min(PlaceCap, _place + seconds * PlacePerSecond);
        _lift = Math.Min(LiftCap, _lift + seconds * LiftPerSecond);
        _sprint = Math.Min(SprintCap, _sprint + seconds * SprintPerSecond);
    }

    /// <summary>
    /// Whether the pawn may be put at a place <paramref name="off"/> from where it is. What it could have covered in the
    /// move's own time is free; the rest comes from the allowance.
    /// </summary>
    public bool TakePlace(FVector off, FVector velocity, float runningSpeed, bool falling, float seconds)
    {
        float flat = MathF.Sqrt(off.X * off.X + off.Y * off.Y);
        float pace = Math.Max(MathF.Sqrt(velocity.X * velocity.X + velocity.Y * velocity.Y), runningSpeed) * seconds;
        // Upward without a jump under way is never free, or a pawn could step up through the air.
        float rise = Math.Max(0f, velocity.Z) * seconds, drop = Math.Max(0f, -velocity.Z) * seconds + (falling ? Gravity * seconds * seconds : 0f);
        float cost = Math.Max(0f, flat - pace) + (off.Z > 0f ? Math.Max(0f, off.Z - rise) : Math.Max(0f, -off.Z - drop));
        // A snapped move is not simulated, so gravity does not act in it: staying up costs lift.
        float lift = falling ? Gravity * seconds : 0f;
        if (cost > _place || lift > _lift)
        {
            PlacesRefused++;
            Guards?.Count(NetGuard.MovePlace);
            return false;
        }

        _place -= cost;
        _lift -= lift;
        return true;
    }

    /// <summary>
    /// The velocity the server's pawn takes: the claim, no faster than an honest pawn goes (a slope or a drop attack turns a fall into pace) and no new lift past the
    /// allowance. What the server's pawn had <paramref name="before"/> the move's actions or has <paramref name="after"/>
    /// them needs no trust. In root motion the owner sends his yaw in X (move-protocol.md rule 13), which is no speed.
    /// </summary>
    public FVector TakeVelocity(FVector claimed, FVector before, FVector after, bool rootMotion = false)
    {
        float flat = MathF.Sqrt(claimed.X * claimed.X + claimed.Y * claimed.Y);
        float most = Math.Max(FastestPace, Math.Max(before.Size(), after.Size()));
        if (flat > most)
        {
            if (flat > most + 1f && !rootMotion) Guards?.Count(NetGuard.MoveVelocity);
            claimed.X *= most / flat;
            claimed.Y *= most / flat;
        }

        float gain = Math.Max(0f, claimed.Z) - Math.Max(0f, Math.Max(before.Z, after.Z));
        if (gain > 0f)
        {
            float granted = Math.Min(gain, _lift);
            if (gain > granted + 1f) Guards?.Count(NetGuard.MoveVelocity);
            _lift -= granted;
            claimed.Z -= gain - granted;
        }

        return claimed;
    }

    /// <summary>Whether a merc's charge pace may go on for <paramref name="seconds"/> more.</summary>
    public bool TakeSprint(float seconds)
    {
        if (_sprint < seconds) return false;
        // What the time itself gives back does not count while he charges.
        _sprint -= seconds * (1f + SprintPerSecond);
        return true;
    }
}
