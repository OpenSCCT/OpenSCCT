using System;
using System.Numerics;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.Animation;

/// <summary>
/// The upper body of a spy who hacks from a distance: the right forearm lies across in front of the face with the hacking
/// unit on it, the left hand supports it, and the fingers of the right hand type. OpenSCCT ships no clip of Double Agent's.
/// So the spy's own walk plays on, and this lays the arms over it. The drawn body and the server's hit zones both use it.
/// </summary>
[Provenance(ProvenanceKind.Measured, "Directions of the bones in Double Agent's clips 0WaitSTSpFd2, 0WaitCrSpFd2, AimUpStSpFd2 and Palm_* on SPY_01_SC4 (docs/REMOTE-HACKING.md)")]
public static class RemoteHackPose
{
    /// <summary>How far the arms follow a target above or below (radians).</summary>
    [Provenance(ProvenanceKind.Measured, "AimUpStSpFd2 frame 1 raises the right arm about this far")]
    private const float PitchLimit = 1.05f;

    /// <summary>The part of the way up or down to the target that the head turns. The eyes do the rest.</summary>
    [Provenance(ProvenanceKind.Estimated, "OpenSCCT's choice: far enough to look at the target without folding the neck")]
    private const float HeadShare = 0.6f;

    /// <summary>One press of a finger (s): the six frames of a Palm_* clip at 30 a second.</summary>
    [Provenance(ProvenanceKind.Measured, "Palm_Index_P and its siblings: 6 frames at 30 a second")]
    private const float PressSeconds = 0.2f;

    /// <summary>How far a pressing finger bends at its three joints (degrees).</summary>
    [Provenance(ProvenanceKind.Measured, "Palm_Index_P: 14, 39 and 44 degrees")]
    private static ReadOnlySpan<float> PressBend => [14f, 39f, 44f];

    [Provenance(ProvenanceKind.Estimated, "Double Agent draws the next Palm_* clip at random. A fixed order looks the same on every machine")]
    private static ReadOnlySpan<byte> Presses => [1, 2, 1, 3, 2, 4, 1, 2, 3, 1, 4, 2];

    private static readonly string[][] Fingers =
    [
        ["B R Finger1", "B R Finger11", "B R Finger12"],
        ["B R Finger2", "B R Finger21", "B R Finger22"],
        ["B R Finger3", "B R Finger31", "B R Finger32"],
        ["B R Finger4", "B R Finger41", "B R Finger42"],
    ];

    /// <summary>One tick of the pawn's pose: called with the animation of every machine that has the pawn.</summary>
    public static void Advance(SBasePawn pawn, float dt)
    {
        if (pawn is not SPawnAttaque spy || dt <= 0f || (pawn.XLevel.World.IsReplaying && pawn.Role != ENetRole.ROLE_SimulatedProxy))
        {
            return;
        }

        Actor? target = spy.Health > 0 && !spy.bLyingOnGround ? spy.RemoteHackSeen : null;
        if (target is not null)
        {
            spy.RemoteHackShown = target;
        }
        else if (spy.RemoteHackBlend <= 0f)
        {
            spy.RemoteHackShown = null;
            return;
        }

        float step = dt / RemoteHacking.RaiseSeconds;
        spy.RemoteHackBlend = Math.Clamp(spy.RemoteHackBlend + (target is not null ? step : -step), 0f, 1f);
        spy.RemoteHackTyping = spy.RemoteHackBlend >= 1f ? (spy.RemoteHackTyping + dt) % (PressSeconds * Presses.Length) : 0f;
    }

    /// <summary>How far up the target of a hack lies (radians).</summary>
    public static float PitchOf(SPawnAttaque spy)
    {
        if (spy.RemoteHackShown is not { } target)
        {
            return 0f;
        }

        FVector to = RemoteHacking.PointOf(target) - spy.Location - new FVector(0f, 0f, spy.BaseEyeHeight);
        return Math.Clamp(SvmMath.Atan2(to.Z, MathF.Max(1f, to.Size2D())), -PitchLimit, PitchLimit);
    }

    /// <summary>Lays the arms over the pose. <paramref name="blend"/> 0 leaves it as it is.</summary>
    public static void Apply<T>(ref T s, in CrawlFrame f, float blend, float typing, float pitch)
        where T : ICrawlSkeleton
    {
        if (blend <= 0f)
        {
            return;
        }

        blend = blend * blend * (3f - 2f * blend);
        // The chest is upright and square to the target. It leans a little with the aim, and the arms do the rest.
        float lean = pitch * 0.2f;
        Quaternion total = CrawlPose.Align(ref s, "B Spine2", "B Neck", "B L UpperArm", "B R UpperArm", Raised(f, 0.02f, 0f, 1f, lean), f.Dir(0f, 1f, 0f), blend);
        total = CrawlPose.Align(ref s, "B Neck", "B Head", null, null, Raised(f, 0.25f, 0f, 1f, lean), default, blend) * total;
        // A crouched chest straightens by a lot. The head keeps the level look of the clip and turns to the target.
        var nod = Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(f.Forward, f.Up)), pitch * HeadShare * blend);
        s.Turn("B Head", Quaternion.Normalize(nod * Quaternion.Conjugate(total)));
        ApplyArms(ref s, f, blend, typing, pitch * 0.8f);
    }

    /// <summary>Only the arms, from wherever the shoulders are (the first-person view has no chest).</summary>
    public static void ApplyArms<T>(ref T s, in CrawlFrame f, float blend, float typing, float arms)
        where T : ICrawlSkeleton
    {
        CrawlPose.Align(ref s, "B R UpperArm", "B R ForeArm", null, null, Raised(f, 18.2f, 15.8f, -1f, arms), default, blend);
        CrawlPose.Align(ref s, "B R ForeArm", "B R Hand", null, null, Raised(f, 7.1f, -23f, 5.9f, arms), default, blend);
        CrawlPose.Align(ref s, "B R Hand", "B R Finger2", "B R Finger3", "B R Finger1", Raised(f, 0.7f, -9.2f, 4.7f, arms),
            Raised(f, 0.8f, 1f, 7.6f, arms), blend);

        CrawlPose.Align(ref s, "B L UpperArm", "B L ForeArm", null, null, Raised(f, 13.2f, -5.3f, -19.5f, arms), default, blend);
        CrawlPose.Align(ref s, "B L ForeArm", "B L Hand", null, null, Raised(f, -5.3f, 20.4f, 13f, arms), default, blend);
        CrawlPose.Align(ref s, "B L Hand", "B L Finger2", "B L Finger3", "B L Finger1", Raised(f, -2.9f, 3.6f, 9.3f, arms),
            Raised(f, 0f, -5.8f, 5f, arms), blend);

        Press(ref s, f, blend, typing, arms);
    }

    /// <summary>The finger that presses now bends toward the palm, which faces the spy.</summary>
    private static void Press<T>(ref T s, in CrawlFrame f, float blend, float typing, float pitch)
        where T : ICrawlSkeleton
    {
        int press = (int)(typing / PressSeconds);
        float bent = SvmMath.Sin((typing / PressSeconds - press) * MathF.PI) * blend;
        string[] finger = Fingers[Presses[press % Presses.Length] - 1];
        if (bent <= 0f || !s.TryPosition("B R Hand", out Vector3 wrist) || !s.TryPosition("B R Finger2", out Vector3 knuckle) ||
            (knuckle - wrist).LengthSquared() < 1e-10f)
        {
            return;
        }

        Vector3 axis = Vector3.Cross(Vector3.Normalize(knuckle - wrist), Raised(f, -1f, 0f, 0f, pitch));
        if (axis.LengthSquared() < 1e-4f)
        {
            return;
        }

        axis = Vector3.Normalize(axis);
        for (int i = 0; i < finger.Length; i++)
        {
            s.Turn(finger[i], Quaternion.CreateFromAxisAngle(axis, PressBend[i] * bent * (MathF.PI / 180f)));
        }
    }

    /// <summary>A direction in the frame, tilted up by <paramref name="pitch"/>.</summary>
    private static Vector3 Raised(in CrawlFrame f, float forward, float right, float up, float pitch)
    {
        float c = SvmMath.Cos(pitch), n = SvmMath.Sin(pitch);
        return f.Dir(forward * c - up * n, right, forward * n + up * c);
    }
}
