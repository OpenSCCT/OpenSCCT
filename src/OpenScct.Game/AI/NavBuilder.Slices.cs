using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using OpenScct.Core;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

public sealed partial class NavBuilder
{
    private const int SliceNodes = 256;

    // Each view copies the moving colliders, and both sides are built at the same time.
    private const int MaxThreads = 8;

    // The edges this slice found, in order.
    private readonly List<(int From, int To, NavEdgeKind Kind, float Cost)> _foundEdges = new();

    private readonly ConcurrentBag<ICollisionWorld> _views = new();

    /// <summary>A builder for one slice. Reads <paramref name="whole"/> and keeps its own results.</summary>
    private NavBuilder(NavBuilder whole, ICollisionWorld world)
        : this(world, whole._profile, whole._min, whole._max)
    {
        _nodes = whole._nodes;
        _columns = whole._columns;
        _edges = whole._edges;
        _shifted = whole._shifted;
        _ladders = whole._ladders;
        _found = new List<(NavLink Link, float Cost)>();
    }

    private NavBuilder PartOn(ICollisionWorld world) => new(this, world);

    private static int Slices(int count) => (count + SliceNodes - 1) / SliceNodes;

    /// <summary>Runs work over a range in parallel slices. A slice must not change what another reads.</summary>
    private void InSlices(int count, int size, Action<ICollisionWorld, int, int> work)
    {
        int slices = (count + size - 1) / size;
        int threads = Math.Min(Environment.ProcessorCount, MaxThreads);
        if (slices < 2 || _world is not CollisionWorld) threads = 1;

        // Make the views here, on one thread: copying reads what a query may rewrite.
        while (_views.Count < threads) _views.Add(_world is CollisionWorld world ? world.FrozenCopy() : _world);
        if (threads == 1)
        {
            _views.TryPeek(out ICollisionWorld? only);
            for (int i = 0; i < slices; i++) work(only!, i * size, Math.Min(count, (i + 1) * size));
            return;
        }

        Parallel.For(0, slices, new ParallelOptions { MaxDegreeOfParallelism = threads }, i =>
        {
            if (!_views.TryTake(out ICollisionWorld? view)) throw new InvalidOperationException("More slices ran than there are views.");
            try
            {
                work(view, i * size, Math.Min(count, (i + 1) * size));
            }
            finally
            {
                _views.Add(view);
            }
        });
    }
}
