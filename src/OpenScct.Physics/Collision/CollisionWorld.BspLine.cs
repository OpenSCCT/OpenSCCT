using System;
using OpenScct.Content.Collision;
using OpenScct.Core;
using OpenScct.Provenance;

namespace OpenScct.Physics.Collision;

public sealed partial class CollisionWorld
{
    /// <summary>The world collider whose BSP tree answers zero-extent traces, or -1 (no tree: its triangles do).</summary>
    private readonly int _bspCollider = -1;

    private readonly CollisionTriangle[] _bspTris = [];
    private readonly FVector[] _bspVerts = [];

    /// <summary>
    /// UModel::LineCheck with a zero extent on the world BSP. The line is split at every node plane and followed front
    /// half first. A CSG node (NodeFlags without 0x01 NotCsg or 0x20 IsNew) makes its front empty and its back solid.
    /// The first solid leaf is the hit, on the last plane crossed. Polygon winding plays no part: some converted floor
    /// polygons are wound the other way.
    /// </summary>
    [UcNative("UModel::LineCheck", Exe = 0x10a42f30, Editor = 0x111943e0)]
    [PortOf("eng:UModel::LineCheck", Spec = "spec/native/collision-primitives.md#umodellinecheck-bsp")]
    [Provenance(ProvenanceKind.Decoded, "Line walk editor 0x111925a0 (planes within 0.001 count as front, CSG test NumVertices and NodeFlags & 0x21, start in solid hits unless ExtraNodeFlags & 0x10), coplanar hit search 0x11192a30 (spec/native/ANSWERS-moveset.md W1)")]
    [Provenance(ProvenanceKind.Estimated, "svmap BSPN has no NumVertices: a node with triangles stands for one with a polygon (on SteeE every node has 3 or more vertices and every non-solid surface node carries NF_NotCsg)")]
    private void BspLineCheck(ref Query q)
    {
        if (_bspCollider < 0 || _bspRoot < 0 || !ColliderPasses(_bspCollider, ref q))
        {
            return;
        }

        // ExtraNodeFlags are 0 (ULevel::MultiLineCheck). The 0x10 bit, which lets a line start in solid, is never set,
        // so such a line hits at its start.
        FVector end = q.S + q.D;
        if (BspWalk(_bspRoot, _bspRoot, q.S, end, K.Bsp.LevelRootOutside, out FVector hitAt, out int hitNode))
        {
            return;
        }

        float dd = q.D | q.D;
        float time = ((hitAt - q.S) | q.D) / dd;
        int node = BspPolygonAt(hitNode, hitAt);
        if (node < 0)
        {
            node = hitNode;
        }

        CollisionBspNode n = _bsp[node];
        int material = n.TriCount > 0 ? _bspTris[(int)n.TriStart].Material : -1;
        Consider(ref q, SvmMath.Clamp(time, 0f, 1f), Key(_bspCollider, node), n.Plane.Normal, false, _bspCollider, node, material, null);
    }

    /// <summary>
    /// One call of the line walk (editor 0x111925a0). <paramref name="prev"/> is the last plane crossed. True when the
    /// segment ends in empty space, else the entry point and the plane's node at the first solid leaf.
    /// </summary>
    private bool BspWalk(int prev, int node, FVector start, FVector end, bool outside, out FVector hitAt, out int hitNode)
    {
        while (node >= 0)
        {
            CollisionBspNode n = _bsp[node];
            float ds = n.Plane.PlaneDot(start);
            float de = n.Plane.PlaneDot(end);
            bool csg = n.TriCount > 0 && (n.NodeFlags & K.Bsp.NotCsgFlags) == 0;
            if (ds > -K.Bsp.PlaneSlop && de > -K.Bsp.PlaneSlop)
            {
                outside |= csg;
                node = n.Front;
                continue;
            }

            if (ds < K.Bsp.PlaneSlop && de < K.Bsp.PlaneSlop)
            {
                outside &= !csg;
                node = n.Back;
                continue;
            }

            // Near half first, with prev still the last plane crossed. Then the far half, with this node as the plane
            // crossed.
            FVector middle = start + ((start - end) * (ds / (de - ds)));
            bool startFront = ds > 0f;
            bool near = startFront ? outside || csg : outside && !csg;
            if (!BspWalk(prev, startFront ? n.Front : n.Back, start, middle, near, out hitAt, out hitNode))
            {
                return false;
            }

            outside = startFront ? outside && !csg : outside || csg;
            prev = node;
            node = startFront ? n.Back : n.Front;
            start = middle;
        }

        hitAt = start;
        hitNode = prev;
        return outside;
    }

    /// <summary>
    /// The node of <paramref name="node"/>'s coplanar chain whose polygon holds <paramref name="p"/>, or -1 (editor
    /// 0x11192a30: every edge's side test agrees in sign, zero allowed).
    /// </summary>
    private int BspPolygonAt(int node, FVector p)
    {
        for (int guard = 0; node >= 0 && guard <= _bsp.Length; guard++)
        {
            CollisionBspNode n = _bsp[node];
            FVector nn = n.Plane.Normal;
            for (int t = (int)n.TriStart; t < (int)(n.TriStart + n.TriCount); t++)
            {
                CollisionTriangle tri = _bspTris[t];
                if (InsidePolygon(nn, p, _bspVerts[(int)tri.I0], _bspVerts[(int)tri.I1], _bspVerts[(int)tri.I2]))
                {
                    return node;
                }
            }

            node = n.Coplanar;
        }

        return -1;
    }

    private static bool InsidePolygon(FVector normal, FVector p, FVector a, FVector b, FVector c)
    {
        float last = 0f;
        FVector prev = c;
        foreach (FVector v in (ReadOnlySpan<FVector>)[a, b, c])
        {
            FVector side = (v - prev) ^ normal;
            float s = (side | p) - (side | v);
            if ((s < 0f && last > 0f) || (s > 0f && last < 0f))
            {
                return false;
            }

            last = s;
            prev = v;
        }

        return true;
    }
}
