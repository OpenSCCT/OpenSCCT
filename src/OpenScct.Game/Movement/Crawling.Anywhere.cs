using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Game.Svm;
using OpenScct.Physics.Movement;
using OpenScct.Provenance;

namespace OpenScct.Game.Movement;

/// <summary>
/// Low openings nobody marked, on a map that lets spies crawl anywhere (<see cref="CrawlField.Anywhere"/>). They are
/// found from the walls themselves while he pushes against one, so every size works that the crawling body fits.
/// </summary>
public static partial class Crawling
{
    [Provenance(ProvenanceKind.Estimated, "OpenSCCT: how far to the side of him an opening is found, in uu")]
    private const float SideReach = 56f;

    /// <summary>
    /// A slab as wide as the body, less a little, at the height every crawling body fills whatever sill it lies on (up
    /// to a step high). Where it does not pass, no crawling body does, and one look tells.
    /// </summary>
    private const float SlabRadius = 31f, SlabHalf = 18f, SlabCentre = 56f;

    /// <summary>The slab moves this far from look to look: less than the room it has in the narrowest opening.</summary>
    private const float SideStep = 8f;

    private const float LiftStep = 2f;

    private static void TryEnterAnywhere(SBasePawn pawn, FVector push, ref FVector accel, float deltaTime)
    {
        if (!Wall(pawn, push, pawn.Location, out FVector axis))
        {
            return;
        }

        for (float side = 0f; side <= SideReach; side += SideStep)
        {
            for (int sign = side == 0f ? 1 : -1; sign <= 1; sign += 2)
            {
                if (!SlabPasses(pawn, axis, side * sign) || !Opening(pawn, axis, side * sign, out float off))
                {
                    continue;
                }

                if (off != 0f)
                {
                    float slide = Math.Clamp(off, -LineUpSpeed * deltaTime, LineUpSpeed * deltaTime);
                    Shift(pawn, Across(axis) * slide);
                    accel = default;
                    return;
                }

                pawn.SetCrawling(true);
                return;
            }
        }
    }

    /// <summary>He is down, could get up to a crouch here, and still pushes into something low.</summary>
    private static bool GoesOnUnder(SBasePawn pawn, CrawlField field, FVector accel)
    {
        var push = new FVector(accel.X, accel.Y, 0f);
        return field.Anywhere && push.SizeSquared() >= 1f &&
            Wall(pawn, push.SafeNormal(), pawn.Location + new FVector(0f, 0f, pawn.CrouchHeight - pawn.CollisionHeight), out FVector axis) &&
            Opening(pawn, axis, 0f, out float off) && off == 0f;
    }

    /// <summary>The crouched body at <paramref name="at"/> is stopped by a wall he pushes against. The axis leads straight into it.</summary>
    private static bool Wall(SBasePawn pawn, FVector push, FVector at, out FVector axis)
    {
        axis = push;
        var body = new FVector(pawn.CollisionRadius, pawn.CollisionRadius, pawn.CrouchHeight - 1f);
        if (MovementNatives.Driver(pawn) is not { } driver || !driver.BodyBlocked(pawn, at, at + push * Reach, body, out FVector normal) ||
            StepsOnto(driver, pawn, push, at, body))
        {
            return false;
        }

        var flat = new FVector(-normal.X, -normal.Y, 0f);
        if (flat.SizeSquared() > 0.25f)
        {
            axis = flat.SafeNormal();
        }

        return (axis | push) > Aligned;
    }

    /// <summary>
    /// What stops the crouched body at <paramref name="at"/> is a stair, a kerb or a slope: it goes on after the walk's
    /// step up and stands on it. Under something low the step up meets the wall above the opening, and a leaning wall is
    /// too steep to stand on.
    /// </summary>
    private static bool StepsOnto(PhysicsDriver driver, SBasePawn pawn, FVector push, FVector at, FVector body)
    {
        float met = driver.BodyWay(pawn, at, at + push * Reach, body) * Reach;
        var up = new FVector(0f, 0f, StepHeight);
        FVector high = at + up * driver.BodyWay(pawn, at, at + up, body);
        FVector over = high + push * (met + SillReach);
        return driver.BodyWay(pawn, high, over, body) >= 1f &&
            (!driver.BodyBlocked(pawn, over, over - (high - at), body, out FVector ground) || ground.Z >= Physics.K.MINFLOORZ);
    }

    private static FVector Across(FVector axis) => new(-axis.Y, axis.X, 0f);

    private static bool SlabPasses(SBasePawn pawn, FVector axis, float side)
    {
        FVector from = pawn.Feet + Across(axis) * side + new FVector(0f, 0f, SlabCentre);
        return MovementNatives.Driver(pawn) is { } driver &&
            !driver.BodyBlocked(pawn, from, from + axis * Reach, new FVector(SlabRadius, SlabRadius, SlabHalf), out _);
    }

    /// <summary>The crawling body fits <see cref="Reach"/> ahead, near <paramref name="side"/> and on a sill of at most a step.</summary>
    private static bool Opening(SBasePawn pawn, FVector axis, float side, out float off)
    {
        off = 0f;
        ReadOnlySpan<float> nudges = [0f, -2f, 2f, -4f, 4f];
        for (float up = 0f; up <= StepHeight; up += LiftStep)
        {
            foreach (float nudge in nudges)
            {
                FVector at = pawn.Feet + Across(axis) * (side + nudge) + new FVector(0f, 0f, HalfHeight + up);
                if (!Blocked(pawn, at, at + axis * Reach, HalfHeight))
                {
                    off = side + nudge;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// A sill or a step in front of a crawling spy with something low above it. The walk's step up rises a whole step
    /// first and would meet the ceiling, so he is put onto it here, only as high as it is.
    /// </summary>
    private static void OntoSill(SBasePawn pawn, FVector accel)
    {
        var push = new FVector(accel.X, accel.Y, 0f);
        if (push.SizeSquared() < 1f)
        {
            return;
        }

        FVector at = pawn.Location, ahead = push.SafeNormal() * SillReach;
        var step = new FVector(0f, 0f, StepHeight);
        if (!Blocked(pawn, at, at + ahead, HalfHeight) ||
            (!Blocked(pawn, at, at + step, HalfHeight) && !Blocked(pawn, at + step, at + step + ahead, HalfHeight)))
        {
            return;
        }

        for (float up = LiftStep; up <= StepHeight; up += LiftStep)
        {
            var lift = new FVector(0f, 0f, up);
            if (Blocked(pawn, at, at + lift, HalfHeight))
            {
                return;
            }

            if (!Blocked(pawn, at + lift, at + lift + ahead, HalfHeight))
            {
                Shift(pawn, lift);
                Shift(pawn, ahead);
                return;
            }
        }
    }

    /// <summary>How near a sill is before he goes onto it, and how far onto it that takes him.</summary>
    private const float SillReach = 6f;

    /// <summary>
    /// He hangs from a ledge with too little room for a crouch above it, and the crawling body goes in there.
    /// <paramref name="up"/> is how far his feet rise.
    /// </summary>
    public static bool FitsAboveLedge(SBasePawn pawn, out float up)
    {
        up = SBasePawn.C_LEDGE_UPCR_Z;
        if (pawn is not SPawnAttaque || pawn.XLevel.GetService<CrawlField>() is not { Anywhere: true })
        {
            return false;
        }

        FVector ahead = new FRotator(0, pawn.Rotation.Yaw, 0).Vector() * SBasePawn.C_LEDGE_UPCR_X;
        FVector low = pawn.Feet + new FVector(0f, 0f, HalfHeight);
        for (; up >= SBasePawn.C_LEDGE_UPCR_Z - LedgeSlack; up -= LiftStep)
        {
            if (Fits(up)) return true;
        }

        for (up = SBasePawn.C_LEDGE_UPCR_Z + LiftStep; up <= SBasePawn.C_LEDGE_UPCR_Z + LedgeLip; up += LiftStep)
        {
            if (Fits(up)) return true;
        }

        return false;

        bool Fits(float rise)
        {
            FVector top = low + new FVector(0f, 0f, rise);
            return !Blocked(pawn, low, top, HalfHeight) && !Blocked(pawn, top, top + ahead, HalfHeight);
        }
    }

    /// <summary>
    /// How much higher or lower than usual a crouched pull-up ends here: over the frame of a window, or for a vent that
    /// <see cref="FitsAboveLedge"/> finds.
    /// The action asks for it, so the server ends the move where the player's own game does.
    /// </summary>
    public static float PullUpLift(SBasePawn pawn) =>
        MovementNatives.Driver(pawn) is not { } driver ? 0f :
        driver.CrouchPullUp(pawn, out float lift) ? lift :
        pawn.XLevel.GetService<CrawlField>() is { Anywhere: true } && FitsAboveLedge(pawn, out float up) ? up - SBasePawn.C_LEDGE_UPCR_Z : 0f;

    [Provenance(ProvenanceKind.Estimated, "OpenSCCT: a pull-up ends this far above the ledge's floor, which a low vent has no room for")]
    private const float LedgeSlack = 12f;

    [Provenance(ProvenanceKind.Estimated, "OpenSCCT: the frames of the wall vents stand 2 uu over their ledges. The original's round body slides over that")]
    private const float LedgeLip = 6f;
}
