using System;
using System.Collections.Generic;
using System.IO;
using OpenScct.Core;

namespace OpenScct.Game.AI;

/// <summary>How an edge of the navigation graph is travelled.</summary>
public enum NavEdgeKind : byte
{
    /// <summary>Walk (or run) standing.</summary>
    Walk = 0,

    /// <summary>Walk crouched, where only a crouched pawn fits.</summary>
    Crouch = 1,

    /// <summary>Walk off a ledge and fall (one way).</summary>
    Drop = 2,

    /// <summary>Jump at a wall, catch its ledge (LG) and pull up.</summary>
    LedgeClimb = 3,

    /// <summary>Walk into a vertical pipe (PIPE), climb it and step off at the top.</summary>
    PipeClimb = 4,

    /// <summary>Jump at a zip line (ZL) under its high end and ride it down.</summary>
    ZipLine = 5,

    /// <summary>Walk into a ladder (LADDER) at its foot, climb it and step off at the top (both sides).</summary>
    LadderUp = 6,

    /// <summary>Get on a ladder (LADDER) from its top and climb down (both sides).</summary>
    LadderDown = 7,

    /// <summary>Jump at a horizontal pipe (HOH) from under it, go hand over hand to its far end and drop.</summary>
    HandOverHand = 8,

    /// <summary>Run into a climbable fence under its top (FENCE), climb over and down the far side.</summary>
    FenceClimb = 9,

    /// <summary>A collision-checked jump between supported floor points.</summary>
    Jump = 10,

    /// <summary>Jump at a low rail and vault to the floor beyond it (spies).</summary>
    BarrierHop = 11,

    /// <summary>Climb a vertical pipe, transfer to a bar and drop onto the destination floor.</summary>
    PipeToBar = 12,

    /// <summary>Catch a bar, continue onto a zip line and ride to the destination floor.</summary>
    BarToZip = 13,

    /// <summary>Climb a pipe, cross a bar and continue onto a zip line without touching floor.</summary>
    PipeToBarToZip = 14,

    /// <summary>Jump onto a step too high to walk up, or a low ledge (LG). Added in memory, never stored.</summary>
    HopUp = 15,

    /// <summary>Ride a lift to another floor (<see cref="NavLifts"/>). Added for a match, never stored.</summary>
    Lift = 16,

    /// <summary>Crawl through crawlspaces (<see cref="NavCrawls"/>, spies). Added for a match, never stored.</summary>
    Crawl = 17,
}

/// <summary>A node: a floor point where the walker fits, standing or only crouched.</summary>
public readonly record struct NavNode(FVector Floor, bool Standing);

/// <summary>A traversal link. Chains also store the GEs that follow and the bar exit (Transfer).</summary>
public readonly record struct NavLink(NavEdgeKind Kind, int From, int To, FVector Start, int Yaw, FVector End, int GE, float Height,
    int NextGE = -1, int ExitGE = -1, FVector Transfer = default, int TravelYaw = 0);

/// <summary>One step of a path: the node reached and the edge taken to it. Link is -1 for plain moves.</summary>
public readonly record struct NavStep(int Node, NavEdgeKind Kind, int Link, FVector Point);

/// <summary>What a pawn may use when the graph is built (one graph per side).</summary>
public sealed record NavProfile
{
    /// <summary>Spies climb ledges and pipes and ride zip lines; mercs do not.</summary>
    public bool Traversal { get; init; } = true;

    public float Radius { get; init; } = AiK.PawnRadius;

    public float StandingHeight { get; init; } = AiK.StandingHeight;

    public float CrouchHeight { get; init; } = AiK.SpyCrouchHeight;

    /// <summary>Highest step (MAXSTEPHEIGHT) and steepest floor (MINFLOORZ).</summary>
    public float StepUp { get; init; } = OpenScct.Physics.K.MAXSTEPHEIGHT;

    public float MinFloorNormalZ { get; init; } = OpenScct.Physics.K.MINFLOORZ;

    /// <summary>Longest planned drop (uu): up to 700 for a spy, below the damage height for a merc.</summary>
    public float MaxDrop { get; init; } = AiK.SpyMaxDrop;

    /// <summary>Drops deeper than this cost extra (the side's fall damage height).</summary>
    public float SafeDrop { get; init; } = AiK.SpyFallDamageHeight;

    public float Spacing { get; init; } = AiK.NavSpacing;

    /// <summary>Jump impulse and running speed for checking a jump's arc, on the safe side.</summary>
    public float JumpZ { get; init; } = 610f;

    public float JumpSpeed { get; init; } = 385f;

    public static NavProfile Spy { get; } = new();

    public static NavProfile Merc { get; } = new()
    {
        Traversal = false,
        CrouchHeight = AiK.MercCrouchHeight,
        MaxDrop = AiK.MercFallDamageHeight - 50f,
        SafeDrop = AiK.MercFallDamageHeight,
        JumpZ = 495f,
    };

    /// <summary>A short key of the profile's values for cache file names.</summary>
    public string Key => string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"{(Traversal ? "t" : "w")}{Radius:F0}-{StandingHeight:F1}-{CrouchHeight:F0}-{StepUp:F0}-{MaxDrop:F0}-{Spacing:F0}-j{JumpZ:F0}-{JumpSpeed:F0}");
}

/// <summary>
/// A navigation graph of a map (<see cref="NavBuilder"/>): floor nodes, walk, crouch and drop edges, and links over the
/// GEs a spy can use. A* plans over it.
/// </summary>
public sealed class NavGraph
{
    /// <summary>Format of <see cref="Write"/>. A cache with another version is rebuilt.</summary>
    public const int FormatVersion = 18;

    private readonly NavNode[] _nodes;
    private readonly int[] _edgeStart;
    private readonly int[] _edgeTo;
    private readonly NavEdgeKind[] _edgeKind;
    private readonly float[] _edgeCost;
    private readonly int[] _edgeLink;
    private readonly NavLink[] _links;
    private readonly Dictionary<(int X, int Y), int[]> _columns = new();
    private readonly float[] _light;


    internal NavGraph(NavProfile profile, FVector origin, NavNode[] nodes, int[] edgeStart, int[] edgeTo, NavEdgeKind[] edgeKind,
        float[] edgeCost, int[] edgeLink, NavLink[] links)
    {
        Profile = profile;
        Origin = origin;
        _nodes = nodes;
        _edgeStart = edgeStart;
        _edgeTo = edgeTo;
        _edgeKind = edgeKind;
        _edgeCost = edgeCost;
        _edgeLink = edgeLink;
        _links = links;
        _light = new float[nodes.Length];
        Array.Fill(_light, -1f);
        var lists = new Dictionary<(int X, int Y), List<int>>();
        for (int i = 0; i < nodes.Length; i++)
        {
            var key = Cell(nodes[i].Floor);
            if (!lists.TryGetValue(key, out List<int>? list))
            {
                list = new List<int>(2);
                lists[key] = list;
            }

            list.Add(i);
        }

        foreach (var (cell, list) in lists)
        {
            _columns[cell] = list.ToArray();
        }
    }

    /// <summary>This graph with edges and links added. <paramref name="at"/> gives the new edges' indexes.</summary>
    internal NavGraph With(IReadOnlyList<(int From, int To, NavEdgeKind Kind, float Cost, int Link)> edges, IReadOnlyList<NavLink> links,
        out int[] at)
    {
        var order = new int[edges.Count];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        Array.Sort(order, (a, b) => edges[a].From != edges[b].From ? edges[a].From.CompareTo(edges[b].From) : a.CompareTo(b));
        at = new int[order.Length];
        int total = _edgeTo.Length + order.Length;
        var start = new int[_edgeStart.Length];
        var to = new int[total];
        var kind = new NavEdgeKind[total];
        var cost = new float[total];
        var link = new int[total];
        int next = 0, write = 0;
        for (int n = 0; n < _nodes.Length; n++)
        {
            start[n] = write;
            int from = _edgeStart[n], count = _edgeStart[n + 1] - from;
            Array.Copy(_edgeTo, from, to, write, count);
            Array.Copy(_edgeKind, from, kind, write, count);
            Array.Copy(_edgeCost, from, cost, write, count);
            Array.Copy(_edgeLink, from, link, write, count);
            write += count;
            for (; next < order.Length && edges[order[next]].From == n; next++, write++)
            {
                var edge = edges[order[next]];
                (to[write], kind[write], cost[write], link[write]) = (edge.To, edge.Kind, edge.Cost, edge.Link);
                at[order[next]] = write;
            }
        }

        start[_nodes.Length] = write;
        NavLink[] all = [.. _links, .. links];
        return new NavGraph(this, start, to, kind, cost, link, all);
    }

    /// <summary>This graph without the edges of some links. The links keep their numbers.</summary>
    internal NavGraph Without(Predicate<NavLink> drop)
    {
        var gone = new bool[_links.Length];
        bool any = false;
        for (int i = 0; i < gone.Length; i++) any |= gone[i] = drop(_links[i]);
        if (!any) return this;
        var start = new int[_edgeStart.Length];
        var to = new List<int>(_edgeTo.Length);
        var kind = new List<NavEdgeKind>(_edgeTo.Length);
        var cost = new List<float>(_edgeTo.Length);
        var link = new List<int>(_edgeTo.Length);
        for (int n = 0; n < _nodes.Length; n++)
        {
            start[n] = to.Count;
            for (int e = _edgeStart[n]; e < _edgeStart[n + 1]; e++)
            {
                if (_edgeLink[e] >= 0 && gone[_edgeLink[e]]) continue;
                to.Add(_edgeTo[e]);
                kind.Add(_edgeKind[e]);
                cost.Add(_edgeCost[e]);
                link.Add(_edgeLink[e]);
            }
        }

        start[_nodes.Length] = to.Count;
        return new NavGraph(this, start, [.. to], [.. kind], [.. cost], [.. link], _links);
    }

    private NavGraph(NavGraph nodes, int[] edgeStart, int[] edgeTo, NavEdgeKind[] edgeKind, float[] edgeCost, int[] edgeLink, NavLink[] links)
    {
        Profile = nodes.Profile;
        Origin = nodes.Origin;
        _nodes = nodes._nodes;
        _columns = nodes._columns;
        _light = nodes._light;
        HasLight = nodes.HasLight;
        _edgeStart = edgeStart;
        _edgeTo = edgeTo;
        _edgeKind = edgeKind;
        _edgeCost = edgeCost;
        _edgeLink = edgeLink;
        _links = links;
    }

    /// <summary>The same nodes with every edge reversed and no links. A sweep from a node gives the walks to it.</summary>
    internal NavGraph Reversed()
    {
        var start = new int[_nodes.Length + 1];
        foreach (int to in _edgeTo) start[to + 1]++;
        for (int n = 0; n < _nodes.Length; n++) start[n + 1] += start[n];
        var next = start.AsSpan(0, _nodes.Length).ToArray();
        var back = new int[_edgeTo.Length];
        var kind = new NavEdgeKind[_edgeTo.Length];
        var cost = new float[_edgeTo.Length];
        var link = new int[_edgeTo.Length];
        Array.Fill(link, -1);
        for (int n = 0; n < _nodes.Length; n++)
        {
            for (int e = _edgeStart[n]; e < _edgeStart[n + 1]; e++)
            {
                int at = next[_edgeTo[e]]++;
                back[at] = n;
                kind[at] = _edgeKind[e];
                cost[at] = _edgeCost[e];
            }
        }

        return new NavGraph(this, start, back, kind, cost, link, []);
    }

    /// <summary>True when both have the same edges and links in the same order, over the same nodes.</summary>
    internal bool SameEdges(NavGraph other) => ReferenceEquals(_nodes, other._nodes) &&
        _edgeTo.AsSpan().SequenceEqual(other._edgeTo) && _edgeStart.AsSpan().SequenceEqual(other._edgeStart) &&
        _edgeCost.AsSpan().SequenceEqual(other._edgeCost) && _links.AsSpan().SequenceEqual(other._links);

    public NavProfile Profile { get; }

    /// <summary>An empty graph for uses that only need perception.</summary>
    public static NavGraph Empty(NavProfile profile) => new(profile ?? throw new ArgumentNullException(nameof(profile)),
        default, [], [0], [], [], [], [], []);

    /// <summary>The grid origin (the sampled box's minimum corner).</summary>
    public FVector Origin { get; }

    public int NodeCount => _nodes.Length;

    public int EdgeCount => _edgeTo.Length;

    public IReadOnlyList<NavLink> Links => _links;

    public NavNode Node(int i) => _nodes[i];

    /// <summary>The edges of node <paramref name="n"/>: (to, kind, cost, link).</summary>
    public IEnumerable<(int To, NavEdgeKind Kind, float Cost, int Link)> EdgesOf(int n)
    {
        for (int e = _edgeStart[n]; e < _edgeStart[n + 1]; e++)
        {
            yield return (_edgeTo[e], _edgeKind[e], _edgeCost[e], _edgeLink[e]);
        }
    }

    /// <summary>Index of the first edge from node <paramref name="n"/>. The others follow in order.</summary>
    internal int FirstEdge(int n) => _edgeStart[n];

    /// <summary>The node that edge <paramref name="e"/> leads to.</summary>
    internal int EdgeEnd(int e) => _edgeTo[e];

    /// <summary>Number of links of each kind.</summary>
    public int CountLinks(NavEdgeKind kind)
    {
        int n = 0;
        foreach (NavLink l in _links)
        {
            if (l.Kind == kind)
            {
                n++;
            }
        }

        return n;
    }

    /// <summary>Number of edges of each kind.</summary>
    public int CountEdges(NavEdgeKind kind)
    {
        int n = 0;
        foreach (NavEdgeKind k in _edgeKind)
        {
            if (k == kind)
            {
                n++;
            }
        }

        return n;
    }

    // ---- light -----------------------------------------------------------------------------------------------

    /// <summary>The static light level at a node, or -1 until set.</summary>
    public float LightOf(int node) => _light[node];

    public bool HasLight { get; private set; }

    /// <summary>Reads each node's light level (at a crouched spy's centre) from <paramref name="field"/>.</summary>
    public void ApplyLight(AiLightField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (!field.HasData)
        {
            return;
        }

        for (int i = 0; i < _nodes.Length; i++)
        {
            _light[i] = field.LevelAround(_nodes[i].Floor + new FVector(0f, 0f, Profile.CrouchHeight), Profile.Radius);
        }

        HasLight = true;
    }

    // ---- lookup ----------------------------------------------------------------------------------------------

    private (int, int) Cell(FVector p) =>
        ((int)MathF.Round((p.X - Origin.X) / Profile.Spacing), (int)MathF.Round((p.Y - Origin.Y) / Profile.Spacing));

    /// <summary>
    /// The horizontally nearest node within 5 cells, or -1. Its floor is at most <paramref name="below"/> under and 40
    /// above the feet, which are <paramref name="footOffset"/> below <paramref name="p"/>.
    /// </summary>
    public int NearestNode(FVector p, float footOffset = 0f, float below = 200f)
    {
        (int cx, int cy) = Cell(p);
        float feet = p.Z - footOffset;
        int best = -1;
        float bestScore = float.MaxValue;
        for (int r = 0; r <= 5 && best < 0; r++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r || !_columns.TryGetValue((cx + dx, cy + dy), out int[]? column))
                    {
                        continue;
                    }

                    foreach (int n in column)
                    {
                        FVector q = _nodes[n].Floor;
                        float dz = feet - q.Z;
                        if (dz < -40f || dz > below)
                        {
                            continue;
                        }

                        float score = (q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y) + dz * dz * 0.25f;
                        if (score < bestScore)
                        {
                            bestScore = score;
                            best = n;
                        }
                    }
                }
            }
        }

        return best;
    }

    /// <summary>Nodes within <paramref name="radius"/> of a point horizontally and 120 uu in height.</summary>
    public void NodesNear(FVector p, float radius, List<int> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        into.Clear();
        int cells = (int)MathF.Ceiling(radius / Profile.Spacing);
        (int cx, int cy) = Cell(p);
        for (int dx = -cells; dx <= cells; dx++)
        {
            for (int dy = -cells; dy <= cells; dy++)
            {
                if (!_columns.TryGetValue((cx + dx, cy + dy), out int[]? column))
                {
                    continue;
                }

                foreach (int n in column)
                {
                    FVector q = _nodes[n].Floor;
                    float h2 = (q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y);
                    if (h2 <= radius * radius && MathF.Abs(q.Z - p.Z) <= 120f)
                    {
                        into.Add(n);
                    }
                }
            }
        }

        into.Sort();
    }

    // ---- planning --------------------------------------------------------------------------------------------

    /// <summary>
    /// A* between two nodes. An edge costs its length (or time for traversal) times <c>1 + stealth x light</c>, plus
    /// <paramref name="penalty"/>. False when unreachable. With <paramref name="allowPartial"/> the path may end short
    /// of the goal, and the caller must check where.
    /// </summary>
    public bool FindPath(int from, int to, List<NavStep> path, float stealth = 0f, Func<int, float>? penalty = null,
        IReadOnlySet<int>? badLinks = null, float maxCost = float.MaxValue, IReadOnlySet<int>? badEdges = null, bool allowPartial = false,
        Func<int, int, float>? walkScale = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        path.Clear();
        PathSearch search = SharedSearch;
        if (!BeginPath(search, from, to, stealth, penalty, badLinks, maxCost, badEdges, allowPartial, walkScale))
        {
            return false;
        }

        StepPath(search, int.MaxValue);
        return EndPath(search, path);
    }

    /// <summary>
    /// One path search and its storage, for a caller that spreads it over ticks (<see cref="BeginPath"/>,
    /// <see cref="StepPath"/>, <see cref="EndPath"/>).
    /// </summary>
    public sealed class PathSearch
    {
        internal float[] G = [];
        internal int[] Came = [];
        internal int[] CameEdge = [];
        internal int[] Stamp = [];
        internal float[]? Penalties;
        internal int[]? PenaltyStamp;
        internal int Mark;
        internal readonly PriorityQueue<int, float> Open = new();
        internal int From;
        internal int To;
        internal int Closest;
        internal float ClosestLeft;
        internal float Stealth;
        internal float MaxCost;
        internal Func<int, float>? Penalty;
        internal IReadOnlySet<int>? BadLinks;
        internal IReadOnlySet<int>? BadEdges;
        internal bool AllowPartial;
        internal Func<int, int, float>? WalkScale;
        internal bool Found;

        /// <summary>True when the search has started and <see cref="StepPath"/> has more to do.</summary>
        public bool Running { get; internal set; }

        /// <summary>How often the search asked its penalty since the last read.</summary>
        public int TakePenaltyCalls()
        {
            int calls = PenaltyCalls;
            PenaltyCalls = 0;
            return calls;
        }

        internal int PenaltyCalls;

        /// <summary>The penalty this search got for node <paramref name="n"/>.</summary>
        internal float PenaltyAt(int n) => Penalty is not null && PenaltyStamp![n] == Mark ? Penalties![n] : 0f;
    }

    private readonly System.Threading.ThreadLocal<PathSearch> _sync = new(() => new PathSearch());

    /// <summary>The search for <see cref="FindPath"/>, one per thread, because matches share a graph.</summary>
    internal PathSearch SharedSearch => _sync.Value!;

    /// <summary>Starts a search for <see cref="FindPath"/>'s path. False when an end is not a node.</summary>
    public bool BeginPath(PathSearch search, int from, int to, float stealth = 0f, Func<int, float>? penalty = null,
        IReadOnlySet<int>? badLinks = null, float maxCost = float.MaxValue, IReadOnlySet<int>? badEdges = null, bool allowPartial = false,
        Func<int, int, float>? walkScale = null)
    {
        ArgumentNullException.ThrowIfNull(search);
        search.Running = false;
        search.Found = false;
        if (from < 0 || to < 0 || from >= _nodes.Length || to >= _nodes.Length)
        {
            return false;
        }

        int count = _nodes.Length;
        if (search.G.Length != count)
        {
            search.G = new float[count];
            search.Came = new int[count];
            search.CameEdge = new int[count];
            search.Stamp = new int[count];
            search.Penalties = null;
            search.PenaltyStamp = null;
            search.Mark = 0;
        }

        // A node's penalty is the same over every edge into it. Ask once per search, because a spy's penalty goes
        // through all known mines, cameras and contacts.
        if (penalty is not null && search.Penalties is null)
        {
            search.Penalties = new float[count];
            search.PenaltyStamp = new int[count];
        }

        // An empty set would only cost a lookup per edge.
        search.BadLinks = badLinks is { Count: 0 } ? null : badLinks;
        search.BadEdges = badEdges is { Count: 0 } ? null : badEdges;
        search.From = from;
        search.To = to;
        search.Stealth = stealth;
        search.MaxCost = maxCost;
        search.Penalty = penalty;
        search.AllowPartial = allowPartial;
        search.WalkScale = walkScale;
        search.Mark++;
        search.Open.Clear();
        search.G[from] = 0f;
        search.Came[from] = -1;
        search.CameEdge[from] = -1;
        search.Stamp[from] = search.Mark;
        search.Closest = from;
        search.ClosestLeft = Heuristic(from, to);
        search.Open.Enqueue(from, search.ClosestLeft);
        search.Found = from == to;
        search.Running = !search.Found;
        return true;
    }

    /// <summary>Expands some nodes of <paramref name="search"/>. True when it is over.</summary>
    public bool StepPath(PathSearch search, int maxExpansions)
    {
        ArgumentNullException.ThrowIfNull(search);
        if (!search.Running)
        {
            return true;
        }

        float[] g = search.G;
        int[] came = search.Came;
        int[] cameEdge = search.CameEdge;
        int[] stamp = search.Stamp;
        float[]? penalties = search.Penalties;
        int[]? penaltyStamp = search.PenaltyStamp;
        int mark = search.Mark;
        int to = search.To;
        float stealth = search.Stealth;
        float maxCost = search.MaxCost;
        Func<int, float>? penalty = search.Penalty;
        Func<int, int, float>? walkScale = search.WalkScale;
        IReadOnlySet<int>? badLinks = search.BadLinks;
        IReadOnlySet<int>? badEdges = search.BadEdges;
        PriorityQueue<int, float> open = search.Open;
        int expanded = 0;
        while (expanded < maxExpansions)
        {
            if (!open.TryDequeue(out int n, out float priority))
            {
                search.Running = false;
                t_expanded += expanded;
                return true;
            }

            if (n == to)
            {
                search.Found = true;
                search.Running = false;
                t_expanded += expanded;
                return true;
            }

            float left = Heuristic(n, to);
            if (priority - left > g[n] + 0.01f)
            {
                continue;
            }

            expanded++;
            if (search.AllowPartial && left < search.ClosestLeft)
            {
                search.Closest = n;
                search.ClosestLeft = left;
            }

            for (int e = _edgeStart[n]; e < _edgeStart[n + 1]; e++)
            {
                int link = _edgeLink[e];
                if ((link >= 0 && badLinks is not null && badLinks.Contains(link)) || (badEdges is not null && badEdges.Contains(e)))
                {
                    continue;
                }

                int m = _edgeTo[e];
                float cost = _edgeCost[e];
                if (walkScale is not null && link < 0)
                {
                    cost *= walkScale(n, m);
                }

                if (stealth > 0f && HasLight)
                {
                    cost *= 1f + stealth * 3f * SvmMath.Max(0f, _light[m]);
                }

                if (penalty is not null)
                {
                    if (penaltyStamp![m] != mark)
                    {
                        penaltyStamp[m] = mark;
                        penalties![m] = penalty(m);
                        search.PenaltyCalls++;
                    }

                    cost += penalties![m];
                }

                float total = g[n] + cost;
                if (total > maxCost)
                {
                    continue;
                }

                if (stamp[m] != mark || total < g[m])
                {
                    stamp[m] = mark;
                    g[m] = total;
                    came[m] = n;
                    cameEdge[m] = e;
                    open.Enqueue(m, total + Heuristic(m, to));
                }
            }
        }

        t_expanded += expanded;
        return false;
    }

    /// <summary>Fills <paramref name="path"/> after a search, without the start. False without a route.</summary>
    public bool EndPath(PathSearch search, List<NavStep> path)
    {
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(path);
        path.Clear();
        search.Running = false;
        int to = search.To;
        if (!search.Found)
        {
            if (!search.AllowPartial || search.Closest == search.From)
            {
                return false;
            }

            to = search.Closest;
        }

        for (int n = to; n != search.From; n = search.Came[n])
        {
            int e = search.CameEdge[n];
            path.Add(new NavStep(n, _edgeKind[e], _edgeLink[e], _nodes[n].Floor));
        }

        path.Reverse();
        LastCost = search.G[to];
        return true;
    }

    /// <summary>The cost of the last path found.</summary>
    public float LastCost { get; private set; }

    /// <summary>Nodes expanded on this thread. Per thread, as matches sharing a graph have own budgets.</summary>
    public static long ExpandedHere => t_expanded;

    [ThreadStatic]
    private static long t_expanded;

    /// <summary>Costs to every node up to <paramref name="maxCost"/>. Unreached nodes are infinity.</summary>
    public float[] CostsFrom(int from, float maxCost = float.MaxValue, IReadOnlySet<int>? badLinks = null, IReadOnlySet<int>? badEdges = null)
    {
        var costs = new float[_nodes.Length];
        CostsFrom(from, costs.AsSpan(), maxCost, badLinks, badEdges);
        return costs;
    }

    /// <summary>The same into the caller's storage of exactly <see cref="NodeCount"/> entries.</summary>
    public void CostsFrom(int from, Span<float> costs, float maxCost = float.MaxValue,
        IReadOnlySet<int>? badLinks = null, IReadOnlySet<int>? badEdges = null)
    {
        CostSweep sweep = _syncSweep.Value!;
        BeginCosts(sweep, from, costs, maxCost, badLinks, badEdges);
        StepCosts(sweep, costs, int.MaxValue);
    }

    /// <summary>
    /// One cost sweep's queue and settings, for a caller that spreads it over ticks (<see cref="BeginCosts"/>,
    /// <see cref="StepCosts"/>).
    /// </summary>
    public sealed class CostSweep
    {
        internal readonly PriorityQueue<int, float> Open = new();
        internal float MaxCost;
        internal IReadOnlySet<int>? BadLinks;
        internal IReadOnlySet<int>? BadEdges;

        /// <summary>True when the sweep has started and <see cref="StepCosts"/> has more to do.</summary>
        public bool Running { get; internal set; }
    }

    private readonly System.Threading.ThreadLocal<CostSweep> _syncSweep = new(() => new CostSweep());

    /// <summary>Starts a cost sweep into <paramref name="costs"/>, which has one entry per node.</summary>
    public void BeginCosts(CostSweep sweep, int from, Span<float> costs, float maxCost = float.MaxValue,
        IReadOnlySet<int>? badLinks = null, IReadOnlySet<int>? badEdges = null)
    {
        ArgumentNullException.ThrowIfNull(sweep);
        if (costs.Length != _nodes.Length)
            throw new ArgumentException("The cost buffer must have one entry per navigation node.", nameof(costs));

        sweep.BadLinks = badLinks is { Count: 0 } ? null : badLinks;
        sweep.BadEdges = badEdges is { Count: 0 } ? null : badEdges;
        sweep.MaxCost = maxCost;
        costs.Fill(float.PositiveInfinity);
        sweep.Open.Clear();
        sweep.Running = from >= 0;
        if (from < 0)
        {
            return;
        }

        costs[from] = 0f;
        sweep.Open.Enqueue(from, 0f);
    }

    /// <summary>Starts a sweep from several nodes, so every node gets the cost from the nearest of them.</summary>
    internal void BeginCosts(CostSweep sweep, IReadOnlyList<int> from, Span<float> costs)
    {
        BeginCosts(sweep, -1, costs);
        foreach (int n in from)
        {
            costs[n] = 0f;
            sweep.Open.Enqueue(n, 0f);
        }

        sweep.Running = from.Count > 0;
    }

    /// <summary>Expands some nodes of a sweep into the same costs. True when it is over.</summary>
    public bool StepCosts(CostSweep sweep, Span<float> costs, int maxExpansions)
    {
        ArgumentNullException.ThrowIfNull(sweep);
        if (!sweep.Running)
        {
            return true;
        }

        PriorityQueue<int, float> open = sweep.Open;
        IReadOnlySet<int>? badLinks = sweep.BadLinks;
        IReadOnlySet<int>? badEdges = sweep.BadEdges;
        float maxCost = sweep.MaxCost;
        int expanded = 0;
        while (expanded < maxExpansions)
        {
            if (!open.TryDequeue(out int n, out float c))
            {
                sweep.Running = false;
                t_expanded += expanded;
                return true;
            }

            if (c > costs[n])
            {
                continue;
            }

            expanded++;
            for (int e = _edgeStart[n]; e < _edgeStart[n + 1]; e++)
            {
                if ((_edgeLink[e] >= 0 && badLinks is not null && badLinks.Contains(_edgeLink[e])) || (badEdges is not null && badEdges.Contains(e)))
                {
                    continue;
                }

                int m = _edgeTo[e];
                float total = c + _edgeCost[e];
                if (total < costs[m] && total <= maxCost)
                {
                    costs[m] = total;
                    open.Enqueue(m, total);
                }
            }
        }

        t_expanded += expanded;
        return false;
    }

    /// <summary>The neighbour with the lowest cost in a finished sweep, or -1: one step back.</summary>
    public int StepBack(ReadOnlySpan<float> costs, int node)
    {
        int best = -1;
        float least = costs[node];
        for (int e = _edgeStart[node]; e < _edgeStart[node + 1]; e++)
        {
            int m = _edgeTo[e];
            if (costs[m] < least)
            {
                least = costs[m];
                best = m;
            }
        }

        return best;
    }

    /// <summary>
    /// Fills <paramref name="into"/> (cleared, sorted) with the edges that cross a line seen from above. With
    /// <paramref name="from"/> only those from the side it points to. Leaves out links, which fail on their own.
    /// </summary>
    public void EdgesAcross(FVector a, FVector b, float floorZ, float zRange, List<int> into, FVector from = default)
    {
        ArgumentNullException.ThrowIfNull(into);
        into.Clear();
        FVector mid = (a + b) * 0.5f;
        float half = MathF.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y)) * 0.5f;
        var near = new List<int>();
        NodesNear(new FVector(mid.X, mid.Y, floorZ), half + Profile.Spacing * 4f, near);
        foreach (int n in near)
        {
            FVector p = _nodes[n].Floor;
            if (((p - mid) | from) < 0f)
            {
                continue;
            }

            for (int e = _edgeStart[n]; e < _edgeStart[n + 1]; e++)
            {
                if (_edgeLink[e] >= 0)
                {
                    continue;
                }

                FVector q = _nodes[_edgeTo[e]].Floor;
                if ((MathF.Abs(p.Z - floorZ) <= zRange || MathF.Abs(q.Z - floorZ) <= zRange) && Crosses(p, q, a, b))
                {
                    into.Add(e);
                }
            }
        }

        into.Sort();
    }

    /// <summary>True when the segments p-q and a-b cross in the horizontal plane.</summary>
    private static bool Crosses(FVector p, FVector q, FVector a, FVector b)
    {
        float d1 = Side(a, b, p);
        float d2 = Side(a, b, q);
        float d3 = Side(p, q, a);
        float d4 = Side(p, q, b);
        return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) && ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
    }

    private static float Side(FVector a, FVector b, FVector p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);

    private float Heuristic(int a, int b)
    {
        FVector d = _nodes[b].Floor - _nodes[a].Floor;
        return MathF.Sqrt(d.X * d.X + d.Y * d.Y);
    }

    // ---- cache file ------------------------------------------------------------------------------------------

    /// <summary>Writes the graph (nodes, edges, links) for the per-map cache.</summary>
    public void Write(Stream stream, string mapKey)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(mapKey);
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write("SVMNAV");
        w.Write(FormatVersion);
        w.Write(mapKey);
        w.Write(Profile.Key);
        WriteVector(w, Origin);
        w.Write(_nodes.Length);
        foreach (NavNode n in _nodes)
        {
            WriteVector(w, n.Floor);
            w.Write(n.Standing);
        }

        w.Write(_edgeStart.Length);
        foreach (int s in _edgeStart)
        {
            w.Write(s);
        }

        w.Write(_edgeTo.Length);
        for (int e = 0; e < _edgeTo.Length; e++)
        {
            w.Write(_edgeTo[e]);
            w.Write((byte)_edgeKind[e]);
            w.Write(_edgeCost[e]);
            w.Write(_edgeLink[e]);
        }

        w.Write(_links.Length);
        foreach (NavLink l in _links)
        {
            w.Write((byte)l.Kind);
            w.Write(l.From);
            w.Write(l.To);
            WriteVector(w, l.Start);
            w.Write(l.Yaw);
            WriteVector(w, l.End);
            w.Write(l.GE);
            w.Write(l.Height);
            w.Write(l.NextGE);
            w.Write(l.ExitGE);
            WriteVector(w, l.Transfer);
            w.Write(l.TravelYaw);
        }
    }

    /// <summary>Reads a graph, or null when the file is for another map, profile or version.</summary>
    public static NavGraph? Read(Stream stream, string mapKey, NavProfile profile)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(profile);
        using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        try
        {
            if (!MatchesHeader(r, mapKey, profile))
            {
                return null;
            }

            FVector origin = ReadVector(r);
            var nodes = new NavNode[ReadCount(r, 13)];
            for (int i = 0; i < nodes.Length; i++)
            {
                nodes[i] = new NavNode(ReadVector(r), r.ReadBoolean());
            }

            int startCount = ReadCount(r, sizeof(int));
            if (startCount != nodes.Length + 1)
            {
                return null;
            }

            var starts = new int[startCount];
            for (int i = 0; i < starts.Length; i++)
            {
                starts[i] = r.ReadInt32();
                if (i == 0 ? starts[i] != 0 : starts[i] < starts[i - 1])
                {
                    return null;
                }
            }

            int edges = ReadCount(r, 13);
            if (starts[^1] != edges)
            {
                return null;
            }

            var to = new int[edges];
            var kinds = new NavEdgeKind[edges];
            var costs = new float[edges];
            var linkOf = new int[edges];
            for (int e = 0; e < edges; e++)
            {
                to[e] = r.ReadInt32();
                kinds[e] = (NavEdgeKind)r.ReadByte();
                costs[e] = r.ReadSingle();
                linkOf[e] = r.ReadInt32();
                if ((uint)to[e] >= (uint)nodes.Length || kinds[e] > NavEdgeKind.PipeToBarToZip ||
                    !float.IsFinite(costs[e]) || costs[e] < 0f || linkOf[e] < -1)
                {
                    return null;
                }
            }

            var links = new NavLink[ReadCount(r, 69)];
            for (int i = 0; i < links.Length; i++)
            {
                links[i] = new NavLink((NavEdgeKind)r.ReadByte(), r.ReadInt32(), r.ReadInt32(), ReadVector(r), r.ReadInt32(), ReadVector(r),
                    r.ReadInt32(), r.ReadSingle(), r.ReadInt32(), r.ReadInt32(), ReadVector(r), r.ReadInt32());
                if (links[i].Kind is < NavEdgeKind.LedgeClimb or > NavEdgeKind.PipeToBarToZip ||
                    (uint)links[i].From >= (uint)nodes.Length || (uint)links[i].To >= (uint)nodes.Length)
                {
                    return null;
                }
            }

            foreach (int link in linkOf)
            {
                if (link >= links.Length) return null;
            }

            return new NavGraph(profile, origin, nodes, starts, to, kinds, costs, linkOf, links);
        }
        catch (Exception error) when (error is EndOfStreamException or InvalidDataException or FormatException)
        {
            return null;
        }
    }

    /// <summary>Checks a cache identity without loading its nodes and edges.</summary>
    public static bool MatchesHeader(Stream stream, string mapKey, NavProfile profile)
    {
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        return MatchesHeader(reader, mapKey, profile);
    }

    private static bool MatchesHeader(BinaryReader reader, string mapKey, NavProfile profile) =>
        MatchString(reader, "SVMNAV") && reader.ReadInt32() == FormatVersion &&
        MatchString(reader, mapKey) && MatchString(reader, profile.Key);

    private static bool MatchString(BinaryReader reader, string expected)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(expected);
        return reader.Read7BitEncodedInt() == bytes.Length && reader.ReadBytes(bytes.Length).AsSpan().SequenceEqual(bytes);
    }

    private static int ReadCount(BinaryReader reader, int recordSize)
    {
        int count = reader.ReadInt32();
        Stream stream = reader.BaseStream;
        if (count < 0 || stream.CanSeek && count > (stream.Length - stream.Position) / recordSize)
        {
            throw new InvalidDataException("Invalid navigation record count.");
        }

        return count;
    }

    /// <summary>A digest of the graph's content (nodes, edges, links), equal for equal builds.</summary>
    public ulong ContentDigest()
    {
        using var ms = new MemoryStream();
        Write(ms, "digest");
        ulong h = 14695981039346656037UL;
        foreach (byte b in ms.GetBuffer().AsSpan(0, (int)ms.Length))
        {
            h = (h ^ b) * 1099511628211UL;
        }

        return h;
    }

    private static void WriteVector(BinaryWriter w, FVector v)
    {
        w.Write(v.X);
        w.Write(v.Y);
        w.Write(v.Z);
    }

    private static FVector ReadVector(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
}
