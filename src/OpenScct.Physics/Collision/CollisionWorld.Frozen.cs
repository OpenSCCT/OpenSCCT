using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;

namespace OpenScct.Physics.Collision;

public sealed partial class CollisionWorld
{
    /// <summary>How far past a query the nearby list of a frozen view reaches (uu), so the next queries can use it too.</summary>
    private const float NearMargin = 128f;

    // A frozen view's moving colliders and actor cylinders near its last queries. Every query walks these lists, and a
    // map has hundreds of them.
    private bool _frozen;
    private int[] _nearColliders = [];
    private int _nearCount;
    private readonly List<Actor> _nearCylinders = new();
    private FVector _nearMin;
    private FVector _nearMax;

    /// <summary>
    /// A view of this world as it is now: the same geometry, bindings, transforms and enabled colliders, with buffers of
    /// its own, so another thread can query it. Its answers are this world's. Nothing in the level may change while
    /// the view is in use, which lets it skip what is not near a query.
    /// </summary>
    public CollisionWorld FrozenCopy()
    {
        var copy = new CollisionWorld(_model, Ps2WorldGeometryTrace)
        {
            KillZ = KillZ, GeometryRevision = GeometryRevision, GadgetMeshes = GadgetMeshes, _level = _level,
            _slots = (ActorSlot[])_slots.Clone(),
        };
        for (int ci = 0; ci < _colliders.Length; ci++)
        {
            copy._colliders[ci] = _colliders[ci].CopyForWorld();
        }

        _nextColliderOfActor.CopyTo(copy._nextColliderOfActor, 0);
        _zoneActors.CopyTo(copy._zoneActors, 0);
        copy._touchOwners.AddRange(_touchOwners);
        foreach (int di in _dynamicColliders)
        {
            copy.SyncCollider(copy._colliders[di]);
        }

        copy.RefreshCylinderCache();
        (copy._nearMin, copy._nearMax) = (new FVector(1f, 1f, 1f), default);
        copy._frozen = true;
        return copy;
    }

    /// <summary>The moving colliders a query within the box can meet, in their usual order.</summary>
    private ReadOnlySpan<int> DynamicNear(FVector min, FVector max)
    {
        if (!_frozen)
        {
            return _dynamicColliders;
        }

        SeeNear(min, max);
        return _nearColliders.AsSpan(0, _nearCount);
    }

    /// <summary>The actor cylinders a query within the box can meet, in their usual order.</summary>
    private List<Actor> CylindersNear(FVector min, FVector max)
    {
        if (!_frozen)
        {
            return CylinderActors;
        }

        SeeNear(min, max);
        return _nearCylinders;
    }

    // The lists reach over the whole height: many queries go up and down one column.
    private void SeeNear(FVector min, FVector max)
    {
        if (min.X >= _nearMin.X && min.Y >= _nearMin.Y && max.X <= _nearMax.X && max.Y <= _nearMax.Y)
        {
            return;
        }

        _nearMin = new FVector(min.X - NearMargin, min.Y - NearMargin, float.MinValue);
        _nearMax = new FVector(max.X + NearMargin, max.Y + NearMargin, float.MaxValue);
        if (_nearColliders.Length < _dynamicColliders.Length)
        {
            _nearColliders = new int[_dynamicColliders.Length];
        }

        _nearCount = 0;
        foreach (int di in _dynamicColliders)
        {
            ColliderState c = _colliders[di];
            if (c.Enabled && c.Set is not null && CollisionMath.BoxesTouch(c.Min, c.Max, _nearMin, _nearMax))
            {
                _nearColliders[_nearCount++] = di;
            }
        }

        _nearCylinders.Clear();
        foreach (Actor a in _cylinderActors)
        {
            GetCylinder(a, out float r, out float h, out _, out _, out _);
            var half = new FVector(r, r, h);
            if (CollisionMath.BoxesTouch(a.Location - half, a.Location + half, _nearMin, _nearMax))
            {
                _nearCylinders.Add(a);
            }
        }
    }
}
