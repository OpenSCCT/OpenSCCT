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

    // A view costs a copy of the moving colliders, and the two sides are built at once.
    private const int MaxThreads = 8;

    // The edges this part found, in the order found.
    private readonly List<(int From, int To, NavEdgeKind Kind, float Cost)> _foundEdges = new();

    private readonly ConcurrentBag<ICollisionWorld> _views = new();

    /// <summary>A builder for one slice: it reads <paramref name="whole"/>'s nodes and edges and keeps what it finds apart.</summary>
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

    /// <summary>
    /// Runs <paramref name="work"/> (collision, first, end) over 0..<paramref name="count"/> in slices, on every processor
    /// when the collision can be copied. A slice must not change what another one reads.
    /// </summary>
    private void InSlices(int count, int size, Action<ICollisionWorld, int, int> work)
    {
        int slices = (count + size - 1) / size;
        int threads = Math.Min(Environment.ProcessorCount, MaxThreads);
        if (OperatingSystem.IsBrowser() || slices < 2 || _world is not CollisionWorld) threads = 1;

        // The views are made here: copying reads what a query of this world may rewrite.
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
