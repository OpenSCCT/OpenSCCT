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
/// crouched clips play on, and this lays the spy's own skeleton down after them: trunk level, knees and hands on the
/// floor, opposite arm and leg moving together with the distance crawled. The drawn body and the server's hit zones
/// both use it.
/// </summary>
[Provenance(ProvenanceKind.Estimated, "OpenSCCT's own pose, fitted under 76 uu with the bone lengths of the spy's skeleton")]
public static class CrawlPose
{
    /// <summary>How long getting down or up takes (s).</summary>
    private const float BlendSeconds = 0.3f;

    /// <summary>uu crawled for one cycle of both legs.</summary>
    private const float Cycle = 78f;

    private const float HipHeight = 48f, HipBack = 30f, Swing = 0.42f;

    /// <summary>One tick of the pawn's pose: called with the animation of every machine that has the pawn.</summary>
    public static void Advance(SBasePawn pawn, float dt)
    {
        ArgumentNullException.ThrowIfNull(pawn);
        bool down = pawn.IsCrawling && pawn.Health > 0 && !pawn.bLyingOnGround;
        if ((!down && pawn.CrawlBlend == 0f) || dt <= 0f || pawn.XLevel.World.IsReplaying)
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
        float wave = MathF.Sin(phase * MathF.Tau), lift = MathF.Cos(phase * MathF.Tau);
        s.Move((f.Feet + f.Up * HipHeight - f.Forward * HipBack - hip) * blend);

        Vector3 trunk = f.Dir(1f, 0.05f * wave * stride, -0.04f);
        Quaternion total = Align(ref s, "B Pelvis", "B Spine", "B L Thigh", "B R Thigh", trunk, f.Right, blend);
        total = Align(ref s, "B Spine1", "B Spine2", "B L UpperArm", "B R UpperArm", trunk, f.Right, blend) * total;
        total = Align(ref s, "B Spine2", "B Neck", "B L UpperArm", "B R UpperArm", trunk, f.Right, blend) * total;
        total = Align(ref s, "B Neck", "B Head", null, null, f.Dir(1f, 0f, 0.35f), default, blend) * total;
        // The head keeps the look it has in the crouched clip.
        s.Turn("B Head", Quaternion.Normalize(Quaternion.Conjugate(total)));

        Side(ref s, f, blend, wave * stride, lift * stride, -1f, "B L Thigh", "B L Calf", "B L Foot", "B L Toe0", "B L UpperArm",
            "B L ForeArm", "B L Hand", "B L Finger1", "B L Finger2", "B L Finger3");
        Side(ref s, f, blend, -wave * stride, -lift * stride, 1f, "B R Thigh", "B R Calf", "B R Foot", "B R Toe0", "B R UpperArm",
            "B R ForeArm", "B R Hand", "B R Finger1", "B R Finger2", "B R Finger3");
    }

    private static void Side<T>(ref T s, in CrawlFrame f, float blend, float leg, float lift, float side, string thigh, string calf,
        string foot, string toe, string upper, string fore, string hand, string index, string middle, string ring)
        where T : ICrawlSkeleton
    {
        float up = MathF.Max(0f, lift);
        float a = leg * Swing;
        Vector3 back = f.Dir(-1f, 0.05f * side, 0.02f + 0.12f * up);
        Align(ref s, thigh, calf, calf, foot, f.Dir(MathF.Sin(a) + 0.06f * up, 0.22f * side, -MathF.Cos(a)), back, blend);
        Align(ref s, calf, foot, null, null, back, default, blend);
        Align(ref s, foot, toe, null, null, f.Dir(-1f, 0f, -0.25f), default, blend);

        // The arm of a side goes the other way than its leg. It lifts a little on the way forward.
        float reach = -leg * 0.45f, high = MathF.Max(0f, -lift) * 0.12f;
        Vector3 elbow = f.Dir(-0.3f + reach, 0.28f * side, -0.9f + high);
        Vector3 wrist = f.Dir(0.36f + reach, -0.1f * side, -0.92f + high);
        Align(ref s, upper, fore, fore, hand, elbow, wrist, blend);
        Align(ref s, fore, hand, null, null, wrist, default, blend);
        Align(ref s, hand, middle, index, ring, f.Dir(1f, 0.1f * side, -0.08f), f.Right * side, blend);
    }

    /// <summary>
    /// Turns <paramref name="bone"/> so that the way to <paramref name="child"/> becomes <paramref name="want"/>, and, with
    /// a second pair of bones, so that the way between those lies toward <paramref name="across"/> as far as it can.
    /// </summary>
    private static Quaternion Align<T>(ref T s, string bone, string child, string? from, string? to, Vector3 want, Vector3 across, float blend)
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
