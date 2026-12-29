using System;
using System.Numerics;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.Animation;

/// <summary>A posed skeleton that <see cref="CrawlPose"/> can lay down. Every vector is in the skeleton's own space.</summary>
public interface ICrawlSkeleton
{
    bool TryPosition(string bone, out Vector3 position);

    /// <summary>Turns a bone and everything below it about the bone's own origin.</summary>
    void Turn(string bone, Quaternion rotation);

    void Move(Vector3 offset);
}

/// <summary>Where the crawling body lies: the floor point under the pawn's middle, and its axes with a length of 1 uu each.</summary>
public readonly record struct CrawlFrame(Vector3 Feet, Vector3 Forward, Vector3 Right, Vector3 Up)
{
    public Vector3 Dir(float forward, float right, float up) => Vector3.Normalize(Forward * forward + Right * right + Up * up);
}

/// <summary>
/// The crawling body on hands and knees. The game has no clip of it, and OpenSCCT ships none of Double Agent's. So the
/// crouched clips play on, and this lays the spy's own skeleton down after them: hips no higher than the chest, knees
/// apart and drawn up to the sides, palms and toes on the floor, opposite arm and leg moving together with the distance
/// crawled. The drawn body and the server's hit zones both use it.
/// </summary>
[Provenance(ProvenanceKind.Estimated, "OpenSCCT's own pose, fitted under 76 uu with the bone lengths of the spy's skeleton. Its heights and reaches follow what was measured on Double Agent's crawl (docs/CRAWLSPACES.md)")]
public static class CrawlPose
{
    /// <summary>How long getting down or up takes (s).</summary>
    private const float BlendSeconds = 0.3f;

    /// <summary>uu crawled for one cycle of both legs: what a planted palm travels back, over the part of the cycle it is planted.</summary>
    private const float Cycle = 2f * PalmSwing / Planted;

    /// <summary>The part of a cycle a hand or knee stays on the floor.</summary>
    private const float Planted = 0.56f;

    /// <summary>How far the arm of a pair is ahead of the opposite leg, in cycles.</summary>
    private const float ArmLead = 0.12f;

    private const float HipHeight = 37f, HipBack = 30f, HipBob = 1.5f;
    private const float KneeAhead = 6f, KneeSwing = 21f, KneeHeight = 7f, KneeLift = 12f, KneeOut = 28f;
    private const float AnkleHeight = 15f, AnkleOut = 13f;
    private const float PalmAhead = 7f, PalmSwing = 25f, PalmHeight = 5f, PalmLift = 8f, PalmOut = 17f;

    /// <summary>What is left of the stride's reach in a spy who lies still, so that he does not square up his limbs.</summary>
    private const float RestReach = 0.5f;

    /// <summary>One tick of the pawn's pose: called with the animation of every machine that has the pawn.</summary>
    public static void Advance(SBasePawn pawn, float dt)
    {
        ArgumentNullException.ThrowIfNull(pawn);
        bool down = pawn.IsCrawling && pawn.Health > 0 && !pawn.bLyingOnGround;
        // Another player's pawn is shown from samples, which counts as a replay. A real one replays its owner's moves.
        bool again = pawn.XLevel.World.IsReplaying && pawn.Role != ENetRole.ROLE_SimulatedProxy;
        if ((!down && pawn.CrawlBlend == 0f) || dt <= 0f || again)
        {
            return;
        }

        float step = dt / BlendSeconds;
        pawn.CrawlBlend = Math.Clamp(pawn.CrawlBlend + (down ? step : -step), 0f, 1f);
        float speed = pawn.Velocity | new FRotator(0, pawn.Rotation.Yaw, 0).Vector();
        pawn.CrawlPhase = (pawn.CrawlPhase + speed * dt / Cycle) % 1f;
        float stride = Math.Clamp(MathF.Abs(speed) / (Crawling.Speed * 0.5f), 0f, 1f);
        pawn.CrawlStride += Math.Clamp(stride - pawn.CrawlStride, -step, step);
    }

    /// <summary>Lays the skeleton down. <paramref name="blend"/> 0 leaves it as it is.</summary>
    public static void Apply<T>(ref T s, in CrawlFrame f, float blend, float phase, float stride)
        where T : ICrawlSkeleton
    {
        if (blend <= 0f || !s.TryPosition("B Pelvis", out Vector3 hip))
        {
            return;
        }

        blend = blend * blend * (3f - 2f * blend);
        Limb legL = Step(phase, stride), legR = Step(phase + 0.5f, stride);
        Limb armL = Step(phase + 0.5f + ArmLead, stride), armR = Step(phase + ArmLead, stride);
        float bob = HipBob * stride * SvmMath.Cos(phase * 2f * MathF.Tau);
        s.Move((f.Feet + f.Up * (HipHeight + bob) - f.Forward * HipBack - hip) * blend);

        // The hips turn with the knees and the shoulders with the hands. The seat is tucked in, so that the back rises from
        // it to the chest and falls to the neck.
        Vector3 hips = f.Dir((legR.Reach - legL.Reach) * 0.1f, 1f, (legL.Lift - legR.Lift) * 0.06f);
        Vector3 shoulders = f.Dir((armR.Reach - armL.Reach) * 0.12f, 1f, (armR.Lift - armL.Lift) * 0.08f);
        Quaternion total = Align(ref s, "B Pelvis", "B Spine", "B L Thigh", "B R Thigh", f.Dir(1f, 0f, 0.5f), hips, blend);
        total = Align(ref s, "B Spine", "B Spine1", "B L UpperArm", "B R UpperArm", f.Dir(1f, 0f, 0.25f), shoulders, blend) * total;
        total = Align(ref s, "B Spine1", "B Spine2", "B L UpperArm", "B R UpperArm", f.Dir(1f, 0f, 0.05f), shoulders, blend) * total;
        total = Align(ref s, "B Spine2", "B Neck", "B L UpperArm", "B R UpperArm", f.Dir(1f, 0f, -0.12f), shoulders, blend) * total;
        total = Align(ref s, "B Neck", "B Head", null, null, f.Dir(1f, 0f, 0.4f), default, blend) * total;
        // The head keeps the look it has in the crouched clip.
        s.Turn("B Head", Quaternion.Normalize(Quaternion.Conjugate(total)));

        Side(ref s, f, blend, legL, armL, -1f, "B L Thigh", "B L Calf", "B L Foot", "B L Toe0", "B L UpperArm",
            "B L ForeArm", "B L Hand", "B L Finger1", "B L Finger2", "B L Finger3");
        Side(ref s, f, blend, legR, armR, 1f, "B R Thigh", "B R Calf", "B R Foot", "B R Toe0", "B R UpperArm",
            "B R ForeArm", "B R Hand", "B R Finger1", "B R Finger2", "B R Finger3");
    }

    /// <summary>Where a hand or knee is in its stride: 1 in front, -1 behind, and how far it is lifted (0 to 1).</summary>
    private readonly record struct Limb(float Reach, float Lift);

    /// <summary>Planted, it goes back as steadily as the floor. Lifted, it swings to the front again.</summary>
    private static Limb Step(float phase, float stride)
    {
        phase -= MathF.Floor(phase);
        float reach = RestReach + (1f - RestReach) * stride;
        if (phase < Planted)
        {
            return new Limb((1f - 2f * phase / Planted) * reach, 0f);
        }

        float swing = (phase - Planted) / (1f - Planted) * MathF.PI;
        return new Limb(-SvmMath.Cos(swing) * reach, SvmMath.Sin(swing) * stride);
    }

    private static void Side<T>(ref T s, in CrawlFrame f, float blend, Limb leg, Limb arm, float side, string thigh, string calf,
        string foot, string toe, string upper, string fore, string hand, string index, string middle, string ring)
        where T : ICrawlSkeleton
    {
        float unit = f.Up.Length();
        if (s.TryPosition(thigh, out Vector3 joint) && s.TryPosition(calf, out Vector3 knee) && s.TryPosition(foot, out Vector3 ankle))
        {
            // The knee goes as far to the side as the thigh's length leaves over.
            float length = (knee - joint).Length() / unit, shin = (ankle - knee).Length() / unit;
            float ahead = KneeAhead + leg.Reach * KneeSwing;
            float drop = KneeHeight + leg.Lift * KneeLift - Along(f, joint, f.Up);
            float outward = Math.Clamp(MathF.Sqrt(MathF.Max(0f, length * length - ahead * ahead - drop * drop)), 3f, KneeOut);
            Vector3 way = f.Dir(ahead, outward * side, drop);
            Vector3 at = joint + way * (length * unit);
            // The shin runs back and in, to a foot that stands on its toes.
            float rise = Math.Clamp((AnkleHeight + leg.Lift * 3f - Along(f, at, f.Up)) / shin, -0.3f, 0.6f);
            float inward = Math.Clamp((AnkleOut * side - Along(f, at, f.Right)) / shin, -0.6f, 0.6f);
            Vector3 back = f.Dir(-MathF.Sqrt(1f - rise * rise - inward * inward), inward, rise);
            Align(ref s, thigh, calf, calf, foot, way, back, blend);
            Align(ref s, calf, foot, null, null, back, default, blend);
            Align(ref s, foot, toe, null, null, f.Dir(-0.7f - leg.Lift * 0.3f, 0f, -0.7f), default, blend);
        }

        if (!s.TryPosition(upper, out Vector3 shoulder) || !s.TryPosition(fore, out Vector3 elbow) || !s.TryPosition(hand, out Vector3 wrist))
        {
            return;
        }

        float l1 = (elbow - shoulder).Length() / unit, l2 = (wrist - elbow).Length() / unit;
        float down = PalmHeight + arm.Lift * PalmLift - Along(f, shoulder, f.Up);
        float forward = PalmAhead + arm.Reach * PalmSwing, across = PalmOut * side - Along(f, shoulder, f.Right);
        // A palm stays on the floor. Where the arm is too short it lands nearer.
        float flat = MathF.Sqrt(forward * forward + across * across), most = (l1 + l2) * 0.985f;
        float near = MathF.Min(1f, MathF.Sqrt(MathF.Max(0f, most * most - down * down)) / MathF.Max(flat, 0.01f));
        var reach = new Vector3(forward * near, across * near, down);
        float d = Math.Clamp(reach.Length(), MathF.Abs(l1 - l2) + 0.01f, most);
        Vector3 aim = f.Dir(reach.X, reach.Y, reach.Z);
        // The elbow points back and out.
        Vector3 bend = f.Dir(-1f, 0.8f * side, 0.2f);
        bend = Vector3.Normalize(bend - aim * Vector3.Dot(bend, aim));
        float near1 = (l1 * l1 - l2 * l2 + d * d) / (2f * d);
        Vector3 bent = aim * near1 + bend * MathF.Sqrt(MathF.Max(0f, l1 * l1 - near1 * near1));
        Vector3 lower = Vector3.Normalize(aim * d - bent);
        Align(ref s, upper, fore, fore, hand, Vector3.Normalize(bent), lower, blend);
        Align(ref s, fore, hand, null, null, lower, default, blend);
        Align(ref s, hand, middle, index, ring, f.Dir(1f, 0.1f * side, -0.08f - arm.Lift * 0.3f), f.Right * side, blend);
    }

    /// <summary>How far a point lies from the floor point along one of the frame's axes, in uu.</summary>
    private static float Along(in CrawlFrame f, Vector3 point, Vector3 axis) => Vector3.Dot(point - f.Feet, axis) / axis.LengthSquared();

    /// <summary>
    /// Turns <paramref name="bone"/> so that the way to <paramref name="child"/> becomes <paramref name="want"/>, and, with
    /// a second pair of bones, so that the way between those lies toward <paramref name="across"/> as far as it can.
    /// </summary>
    internal static Quaternion Align<T>(ref T s, string bone, string child, string? from, string? to, Vector3 want, Vector3 across, float blend)
        where T : ICrawlSkeleton
    {
        if (!s.TryPosition(bone, out Vector3 at) || !s.TryPosition(child, out Vector3 end) || (end - at).LengthSquared() < 1e-10f)
        {
            return Quaternion.Identity;
        }

        Vector3 now = Vector3.Normalize(end - at);
        Quaternion turn;
        if (from is not null && s.TryPosition(from, out Vector3 a) && s.TryPosition(to!, out Vector3 b) && (b - a).LengthSquared() > 1e-10f &&
            Basis(now, Vector3.Normalize(b - a), out Matrix4x4 have) && Basis(want, Vector3.Normalize(across), out Matrix4x4 goal))
        {
            turn = Quaternion.CreateFromRotationMatrix(Matrix4x4.Transpose(have) * goal);
        }
        else
        {
            turn = Shortest(now, want);
        }

        turn = Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, turn, blend));
        s.Turn(bone, turn);
        return turn;
    }

    private static bool Basis(Vector3 x, Vector3 second, out Matrix4x4 m)
    {
        Vector3 y = second - x * Vector3.Dot(x, second);
        m = Matrix4x4.Identity;
        if (y.LengthSquared() < 0.01f)
        {
            return false;
        }

        y = Vector3.Normalize(y);
        Vector3 z = Vector3.Cross(x, y);
        m = new Matrix4x4(x.X, x.Y, x.Z, 0f, y.X, y.Y, y.Z, 0f, z.X, z.Y, z.Z, 0f, 0f, 0f, 0f, 1f);
        return true;
    }

    private static Quaternion Shortest(Vector3 from, Vector3 to)
    {
        float d = Vector3.Dot(from, to);
        if (d < -0.9999f)
        {
            Vector3 side = Vector3.Cross(from, MathF.Abs(from.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(side), MathF.PI);
        }

        return Quaternion.Normalize(new Quaternion(Vector3.Cross(from, to), 1f + d));
    }
}
