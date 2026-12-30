using System;
using OpenScct.Core;

namespace OpenScct.Physics.Collision;

/// <summary>
/// The room test of a round body: an upright capsule (a cylinder whose two ends are half balls) swept along a line
/// against a convex set of points, a triangle or a hull. Everything the capsule's axis passes on the way is a flat
/// four-cornered patch, so the body is clear when that patch keeps its radius from the set.
/// </summary>
internal static class RoundBody
{
    private readonly record struct Vec(double X, double Y, double Z)
    {
        public static Vec Of(FVector v) => new(v.X, v.Y, v.Z);
        public static Vec operator -(Vec a, Vec b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec operator +(Vec a, Vec b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec operator *(Vec a, double k) => new(a.X * k, a.Y * k, a.Z * k);
        public static Vec operator -(Vec a) => new(-a.X, -a.Y, -a.Z);
        public double Dot(Vec b) => X * b.X + Y * b.Y + Z * b.Z;
        public Vec Cross(Vec b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
    }

    /// <summary>
    /// True when the body gets nearer to <paramref name="set"/> than its radius. A body that starts within it is only
    /// stopped by going deeper, so it can always move out, unless <paramref name="solid"/> says that the set is a
    /// closed body, which nothing may start in.
    /// </summary>
    public static bool Meets(ReadOnlySpan<FVector> set, FVector from, FVector delta, float radius, float halfHeight, bool solid)
    {
        float axis = SvmMath.Max(0f, halfHeight - radius);
        var up = new FVector(0f, 0f, axis);
        Span<FVector> patch = [from - up, from + up, from + delta - up, from + delta + up];
        double nearest = Distance(patch, set);
        if (nearest >= radius) return false;
        if (solid) return true;
        double start = Distance(patch[..2], set);
        return start >= radius || nearest < start - StartSlack;
    }

    /// <summary>How much deeper than at its start a body may get into a thing it touches at the start.</summary>
    private const double StartSlack = 0.05;

    private static Vec Support(ReadOnlySpan<FVector> points, Vec d)
    {
        Vec best = Vec.Of(points[0]);
        double most = best.Dot(d);
        for (int i = 1; i < points.Length; i++)
        {
            Vec p = Vec.Of(points[i]);
            double at = p.Dot(d);
            if (at > most)
            {
                most = at;
                best = p;
            }
        }

        return best;
    }

    /// <summary>The distance of two convex sets of points, 0 when they meet (Gilbert, Johnson and Keerthi).</summary>
    public static double Distance(ReadOnlySpan<FVector> a, ReadOnlySpan<FVector> b)
    {
        Span<Vec> simplex = stackalloc Vec[4];
        int count = 1;
        simplex[0] = Vec.Of(a[0]) - Vec.Of(b[0]);
        Vec near = simplex[0];
        for (int step = 0; step < 48; step++)
        {
            double sq = near.Dot(near);
            if (sq < 1e-10) return 0;
            Vec w = Support(a, -near) - Support(b, near);
            // No point of the difference lies further along: this is the nearest.
            if (sq - near.Dot(w) <= 1e-7 * sq) break;
            bool known = false;
            for (int i = 0; i < count; i++) known |= simplex[i] == w;
            if (known) break;
            simplex[count++] = w;
            near = Nearest(simplex, ref count);
            if (count == 4) return 0;
        }

        return Math.Sqrt(near.Dot(near));
    }

    /// <summary>The point of the simplex nearest to the origin. Keeps the corners that carry it; four mean the origin is inside.</summary>
    private static Vec Nearest(Span<Vec> s, ref int count)
    {
        if (count == 2) return OnSegment(s, ref count);
        if (count == 3) return OnTriangle(s, ref count);
        Span<Vec> kept = stackalloc Vec[3];
        Span<Vec> face = stackalloc Vec[3];
        int keptCount = 0;
        double least = double.MaxValue;
        Vec best = default;
        bool outside = false;
        for (int k = 0; k < 4; k++)
        {
            Vec a = s[(k + 1) & 3], b = s[(k + 2) & 3], c = s[(k + 3) & 3], o = s[k];
            Vec n = (b - a).Cross(c - a);
            double inner = n.Dot(o - a), origin = -n.Dot(a);
            // A flat simplex has no inside.
            if (inner * origin > 0 && Math.Abs(inner) > 1e-9) continue;
            outside = true;
            face[0] = a;
            face[1] = b;
            face[2] = c;
            int m = 3;
            Vec p = OnTriangle(face, ref m);
            double sq = p.Dot(p);
            if (sq >= least) continue;
            least = sq;
            best = p;
            keptCount = m;
            face[..m].CopyTo(kept);
        }

        if (!outside) return default;
        kept[..keptCount].CopyTo(s);
        count = keptCount;
        return best;
    }

    private static Vec OnSegment(Span<Vec> s, ref int count)
    {
        Vec ab = s[1] - s[0];
        double len = ab.Dot(ab), t = len > 0 ? -s[0].Dot(ab) / len : 0;
        if (t <= 0)
        {
            count = 1;
            return s[0];
        }

        if (t >= 1)
        {
            s[0] = s[1];
            count = 1;
            return s[0];
        }

        count = 2;
        return s[0] + ab * t;
    }

    private static Vec OnTriangle(Span<Vec> s, ref int count)
    {
        Vec a = s[0], b = s[1], c = s[2], ab = b - a, ac = c - a, n = ab.Cross(ac);
        double nn = n.Dot(n);
        if (nn > 1e-18)
        {
            // Inside all three edges: the foot of the origin on the plane.
            double u = n.Dot(b.Cross(c)), v = n.Dot(c.Cross(a)), w = n.Dot(a.Cross(b));
            if (u > 0 && v > 0 && w > 0)
            {
                count = 3;
                return n * (n.Dot(a) / nn);
            }
        }

        Span<Vec> edge = stackalloc Vec[2];
        Span<Vec> kept = stackalloc Vec[2];
        double least = double.MaxValue;
        Vec best = default;
        int keptCount = 0;
        for (int k = 0; k < 3; k++)
        {
            edge[0] = k == 0 ? a : k == 1 ? b : c;
            edge[1] = k == 0 ? b : k == 1 ? c : a;
            int m = 2;
            Vec p = OnSegment(edge, ref m);
            double sq = p.Dot(p);
            if (sq >= least) continue;
            least = sq;
            best = p;
            keptCount = m;
            edge[..m].CopyTo(kept);
        }

        kept[..keptCount].CopyTo(s);
        count = keptCount;
        return best;
    }
}
