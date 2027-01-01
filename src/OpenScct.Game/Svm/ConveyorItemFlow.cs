using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Physics.Conveyors;
using OpenScct.Provenance;

namespace OpenScct.Game.Svm;

/// <summary>
/// The items riding a level's conveyors (spec/additions/conveyors.md#items), stepped once per server tick and only
/// drawn. Machines with the same belt history show the same items. When a belt change arrives late, the flow goes back
/// to a saved state and steps again.
/// </summary>
[Provenance(ProvenanceKind.Estimated, "OpenSCCT addition: spec/additions/conveyors.md#items")]
public sealed class ConveyorItemFlow
{
    // Another conveyor's end this close to an end of this one, along it, counts as end to end.
    private const float EndJoin = 16f;

    // How far another conveyor's end may be from this one's strip, sideways or in height, and still join.
    private const float JoinReach = 32f;

    /// <summary>
    /// A flow first drawn later than this starts this many ticks back, so a late joiner's first frame does not stall.
    /// Its queues can differ from other machines'.
    /// </summary>
    public const int WarmUpTicks = 20 * Sim.Hz;

    // Saved states for late belt changes: one every half second, the last four seconds.
    private const int SaveEvery = Sim.Hz / 2;
    private const int Saves = 8;

    private readonly Lane[] _lanes;
    private readonly Dictionary<Conveyor, int> _index = new(ReferenceEqualityComparer.Instance);
    private readonly List<Saved> _saved = [];
    private int _tick;
    private bool _started;

    /// <param name="conveyors">The level's conveyors in map order.</param>
    /// <param name="itemLength">
    /// The length an item of each conveyor takes up along the belt at its <see cref="Conveyor.ItemScale"/>. Items stop
    /// this far apart, centre to centre.
    /// </param>
    public ConveyorItemFlow(IReadOnlyList<Conveyor> conveyors, Func<Conveyor, float> itemLength)
    {
        ArgumentNullException.ThrowIfNull(conveyors);
        ArgumentNullException.ThrowIfNull(itemLength);
        _lanes = new Lane[conveyors.Count];
        for (int i = 0; i < conveyors.Count; i++)
        {
            Conveyor c = conveyors[i];
            _lanes[i] = new Lane(i, c, c.WorldPath, SvmMath.Max(1f, itemLength(c)));
            _index[c] = i;
        }

        Link();
        foreach (Lane lane in _lanes)
        {
            lane.Fill();
        }
    }

    /// <summary>The server tick the items are at.</summary>
    public int Tick => _tick;

    /// <summary>Items riding now, for reports.</summary>
    public int Count
    {
        get
        {
            int n = 0;
            foreach (Lane lane in _lanes)
            {
                n += lane.Items.Count;
            }

            return n;
        }
    }

    /// <summary>
    /// Steps the items up to server tick <paramref name="tick"/>, going back first if a belt change arrived late.
    /// </summary>
    public void AdvanceTo(int tick)
    {
        if (!_started)
        {
            _started = true;
            _tick = Math.Max(_tick, tick - WarmUpTicks);
            foreach (Lane lane in _lanes)
            {
                lane.LastPhase = lane.Conveyor.PhaseAt(_tick);
                lane.Seen = BeltState.Of(lane.Conveyor);
            }

            Save();
        }
        else
        {
            CatchUp();
        }

        while (_tick < tick)
        {
            Step();
            if (_tick % SaveEvery == 0)
            {
                Save();
            }
        }
    }

    /// <summary>Places every item at a fractional server tick within the last tick stepped.</summary>
    public void Place(double tick, List<ConveyorItemPlace> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        into.Clear();
        float frac = (float)Math.Clamp(tick - (_tick - 1), 0.0, 1.0);
        foreach (Lane lane in _lanes)
        {
            foreach (Item item in lane.Items)
            {
                float along = item.Prev + (item.Along - item.Prev) * frac;
                into.Add(lane.PlaceOf(item, _lanes[item.Origin].Conveyor, along));
            }
        }
    }

    /// <summary>
    /// Where along <paramref name="next"/> one end of <paramref name="path"/> meets it: the start when
    /// <paramref name="atStart"/>, else the end. False when too far away.
    /// </summary>
    public static bool HandsOnAt(ConveyorPath path, bool atStart, ConveyorPath next, float nextHalfWidth, out float along)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(next);
        along = 0f;
        if (path.IsLoop || path.Length <= 0f || next.Length <= 0f)
        {
            return false;
        }

        path.Evaluate(atStart ? 0f : path.Length, out FVector end, out _);
        if (!next.Project(end, nextHalfWidth + JoinReach, JoinReach, JoinReach, 0f, out ConveyorProjection at))
        {
            return false;
        }

        along = at.Along;
        return true;
    }

    /// <summary>
    /// Finds where each conveyor hands its items on and which ends are fed. End to end joins work both ways.
    /// </summary>
    private void Link()
    {
        foreach (Lane lane in _lanes)
        {
            if (lane.Path.IsLoop || lane.Path.Length <= 0f || lane.Conveyor.Next is not { } next || ReferenceEquals(next, lane.Conveyor) ||
                !_index.TryGetValue(next, out int target) || _lanes[target].Path.Length <= 0f)
            {
                continue;
            }

            Lane to = _lanes[target];
            if (HandsOnAt(lane.Path, false, to.Path, to.Conveyor.HalfWidth, out float along))
            {
                lane.OutEnd = new Exit(target, along);
            }

            if (HandsOnAt(lane.Path, true, to.Path, to.Conveyor.HalfWidth, out along))
            {
                lane.OutStart = new Exit(target, along);
            }
        }

        foreach (Lane lane in _lanes)
        {
            if (lane.OutEnd is { } exit && !_lanes[exit.Lane].Path.IsLoop && exit.Along <= EndJoin)
            {
                _lanes[exit.Lane].OutStart ??= new Exit(lane.Index, lane.Path.Length);
            }
        }

        foreach (Lane lane in _lanes)
        {
            Feed(lane.OutEnd);
            Feed(lane.OutStart);
        }
    }

    /// <summary>Marks the conveyor end that an exit lands on as fed.</summary>
    private void Feed(Exit? exit)
    {
        if (exit is not { } e || _lanes[e.Lane].Path.IsLoop)
        {
            return;
        }

        Lane to = _lanes[e.Lane];
        to.FedAtStart |= e.Along <= EndJoin;
        to.FedAtEnd |= e.Along >= to.Path.Length - EndJoin;
    }

    /// <summary>Goes back to the newest saved state from before the earliest belt change the flow missed.</summary>
    private void CatchUp()
    {
        int from = int.MaxValue;
        foreach (Lane lane in _lanes)
        {
            var now = BeltState.Of(lane.Conveyor);
            if (now != lane.Seen)
            {
                lane.Seen = now;
                if (now.ChangeTick < _tick)
                {
                    from = Math.Min(from, now.ChangeTick);
                }
            }
        }

        if (from == int.MaxValue || _saved.Count == 0)
        {
            return;
        }

        int back = _saved.FindLastIndex(s => s.Tick <= from);
        Saved saved = _saved[Math.Max(back, 0)];
        _saved.RemoveRange(Math.Max(back, 0) + 1, _saved.Count - Math.Max(back, 0) - 1);
        _tick = saved.Tick;
        for (int i = 0; i < _lanes.Length; i++)
        {
            _lanes[i].Restore(saved.Lanes[i]);
            _lanes[i].LastPhase = _lanes[i].Conveyor.PhaseAt(_tick);
        }
    }

    private void Save()
    {
        if (_saved.Count > 0 && _saved[^1].Tick == _tick)
        {
            return;
        }

        var lanes = new Lane.State[_lanes.Length];
        for (int i = 0; i < _lanes.Length; i++)
        {
            lanes[i] = _lanes[i].Save();
        }

        _saved.Add(new Saved(_tick, lanes));
        if (_saved.Count > Saves)
        {
            _saved.RemoveAt(0);
        }
    }

    private void Step()
    {
        int tick = ++_tick;
        foreach (Lane lane in _lanes)
        {
            double phase = lane.Conveyor.PhaseAt(tick);
            lane.Move = (float)(phase - lane.LastPhase);
            lane.LastPhase = phase;
            if (lane.Move != 0f)
            {
                lane.Forward = lane.Move > 0f;
            }
        }

        foreach (Lane lane in _lanes)
        {
            foreach (Item item in lane.Items)
            {
                if (item.Stamp != tick)
                {
                    item.Prev = item.Along;
                }
            }

            if (lane.Move != 0f && lane.Path.Length > 0f)
            {
                MoveLane(lane, tick);
                lane.Spawn(tick);
            }
        }
    }

    /// <summary>Moves a conveyor's items, front one first. Each stops behind the one ahead.</summary>
    private void MoveLane(Lane lane, int tick)
    {
        List<Item> items = lane.Items;
        float d = lane.Move, length = lane.Path.Length;
        bool forward = d > 0f;
        int n = items.Count;
        // On a loop the front item is held back by the rearmost one.
        Item? ahead = lane.Path.IsLoop && n > 1 ? items[forward ? 0 : n - 1] : null;
        float wrap = lane.Path.IsLoop ? (forward ? length : -length) : 0f;
        for (int k = 0; k < n; k++)
        {
            int i = forward ? n - 1 - k : k;
            Item item = items[i];
            if (item.Stamp == tick)
            {
                ahead = item;
                wrap = 0f;
                continue;
            }

            item.Stamp = tick;
            float target = item.Along + d;
            if (ahead is not null)
            {
                float gap = Gap(item, ahead);
                float limit = ahead.Along + wrap - (forward ? gap : -gap);
                // Never pushed back: items handed on too close only stop.
                target = forward ? SvmMath.Min(target, SvmMath.Max(item.Along, limit)) : SvmMath.Max(target, SvmMath.Min(item.Along, limit));
            }

            wrap = 0f;
            item.Along = target;
            ahead = item;
            if (lane.Path.IsLoop)
            {
                item.Along = ConveyorPath.Wrap(item.Along, length);
                continue;
            }

            if (target > length || target < 0f)
            {
                Exit? exit = forward ? lane.OutEnd : lane.OutStart;
                if (exit is null)
                {
                    item.Gone = true;
                    ahead = null;
                }
                else if (TryHandOn(item, exit.Value, tick))
                {
                    ahead = null;
                }
                else
                {
                    item.Along = SvmMath.Clamp(target, 0f, length);
                }
            }
        }

        items.RemoveAll(static i => i.Gone || i.Moved);
        if (lane.Path.IsLoop)
        {
            items.Sort(static (a, b) => a.Along.CompareTo(b.Along));
        }
    }

    /// <summary>
    /// Hands <paramref name="item"/> on when there is room and the next belt would not carry it straight back.
    /// </summary>
    private bool TryHandOn(Item item, Exit exit, int tick)
    {
        Lane to = _lanes[exit.Lane];
        float length = to.Path.Length;
        if (!to.Path.IsLoop && ((exit.Along >= length - EndJoin && to.Forward && to.Move != 0f) ||
                                (exit.Along <= EndJoin && !to.Forward && to.Move != 0f)))
        {
            return false;
        }

        foreach (Item other in to.Items)
        {
            float apart = SvmMath.Abs(other.Along - exit.Along);
            if (to.Path.IsLoop)
            {
                apart = SvmMath.Min(apart, length - apart);
            }

            if (apart < Gap(item, other))
            {
                return false;
            }
        }

        var moved = new Item(item.Origin, item.Id, item.Length) { Along = exit.Along, Prev = exit.Along, Stamp = tick };
        to.Insert(moved);
        item.Moved = true;
        return true;
    }

    /// <summary>How close two items' centres come: half of each one's length.</summary>
    private static float Gap(Item a, Item b) => (a.Length + b.Length) * 0.5f;

    /// <summary>Where an item leaving through an end goes: a conveyor and the distance along it.</summary>
    private readonly record struct Exit(int Lane, float Along);

    /// <summary>A belt's replicated running state. A new value is a change the flow has not stepped with.</summary>
    private readonly record struct BeltState(int ChangeTick, float PhaseAtChange, float Speed, float SpeedBefore)
    {
        public static BeltState Of(Conveyor c) => new(c.ChangeTick, c.PhaseAtChange, c.SurfaceSpeed, c.SpeedBeforeChange);
    }

    /// <summary>The flow at a tick, to go back to.</summary>
    private sealed record Saved(int Tick, Lane.State[] Lanes);

    private sealed class Item(int origin, uint id, float length)
    {
        /// <summary>The conveyor it came from: its meshes, size and seed.</summary>
        public int Origin { get; } = origin;

        /// <summary>Its number on that conveyor, which seeds its mesh, turn and spacing.</summary>
        public uint Id { get; } = id;

        /// <summary>The length it takes up along a belt.</summary>
        public float Length { get; } = length;

        public float Along;
        public float Prev;
        public int Stamp = -1;
        public bool Gone;
        public bool Moved;

        public Item Copy() => new(Origin, Id, Length) { Along = Along, Prev = Prev, Stamp = Stamp };
    }

    private sealed class Lane(int index, Conveyor conveyor, ConveyorPath path, float itemLength)
    {
        private float _sinceSpawn;
        private uint _spawned;

        public int Index { get; } = index;
        public Conveyor Conveyor { get; } = conveyor;
        public ConveyorPath Path { get; } = path;
        public float ItemLength { get; } = itemLength;

        /// <summary>Items in order along the path.</summary>
        public List<Item> Items { get; } = [];

        public Exit? OutEnd;
        public Exit? OutStart;

        /// <summary>Another conveyor hands items on at this one's start or end.</summary>
        public bool FedAtStart, FedAtEnd;

        public BeltState Seen;
        public double LastPhase;
        public float Move;
        public bool Forward = true;

        /// <summary>The items at tick 0, spread along the path by the spacing and seed without overlaps.</summary>
        public void Fill()
        {
            int count = ConveyorLayout.ItemCount(Conveyor, Path);
            float length = Path.Length;
            for (uint i = 0; i < count; i++)
            {
                float at = i * (length / count) + Jitter(i);
                Items.Add(new Item(Index, i, ItemLength) { Along = Path.IsLoop ? ConveyorPath.Wrap(at, length) : SvmMath.Clamp(at, 0f, length) });
            }

            Items.Sort(static (a, b) => a.Along.CompareTo(b.Along));
            for (int k = Items.Count - 1; k > 0; k--)
            {
                if (Items[k].Along - Items[k - 1].Along < ItemLength)
                {
                    Items.RemoveAt(k);
                }
            }

            foreach (Item item in Items)
            {
                item.Prev = item.Along;
            }

            _spawned = (uint)count;
        }

        /// <summary>Adds an item at an end nothing feeds, one spacing after the last, when there is room.</summary>
        public void Spawn(int tick)
        {
            if (Path.IsLoop || Conveyor.ItemMeshes.Count == 0 || Conveyor.ItemSpacing <= 0f || (Forward ? FedAtStart : FedAtEnd))
            {
                return;
            }

            _sinceSpawn += SvmMath.Abs(Move);
            float spacing = SvmMath.Max(ItemLength, Conveyor.ItemSpacing + Jitter(_spawned));
            if (_sinceSpawn < spacing)
            {
                return;
            }

            float entry = Forward ? 0f : Path.Length;
            float into = SvmMath.Min(_sinceSpawn - spacing, Path.Length);
            Item? nearest = Items.Count == 0 ? null : Forward ? Items[0] : Items[^1];
            if (nearest is not null && SvmMath.Abs(nearest.Along - entry) - into < (ItemLength + nearest.Length) * 0.5f)
            {
                // The queue reaches the entry, so the next item waits.
                _sinceSpawn = spacing;
                return;
            }

            _sinceSpawn -= spacing;
            float at = Forward ? into : Path.Length - into;
            Insert(new Item(Index, _spawned++, ItemLength) { Along = at, Prev = at, Stamp = tick });
        }

        public void Insert(Item item)
        {
            int i = Items.FindIndex(o => o.Along > item.Along);
            Items.Insert(i < 0 ? Items.Count : i, item);
        }

        public State Save() => new(Items.ConvertAll(static i => i.Copy()), _sinceSpawn, _spawned, Move, Forward);

        public void Restore(State state)
        {
            Items.Clear();
            Items.AddRange(state.Items.ConvertAll(static i => i.Copy()));
            _sinceSpawn = state.SinceSpawn;
            _spawned = state.Spawned;
            Move = state.Move;
            Forward = state.Forward;
        }

        /// <summary>Where an item is drawn at <paramref name="along"/> this path.</summary>
        public ConveyorItemPlace PlaceOf(Item item, Conveyor origin, float along)
        {
            Path.Evaluate(along, out FVector location, out FVector tangent);
            float flat = SvmMath.Sqrt(tangent.X * tangent.X + tangent.Y * tangent.Y);
            var belt = new FRotator(SvmMath.Round(SvmMath.Atan2(tangent.Z, flat) * SvmMath.RadToUnr) & 0xFFFF,
                SvmMath.Round(SvmMath.Atan2(tangent.Y, tangent.X) * SvmMath.RadToUnr) & 0xFFFF, 0);
            uint h = ConveyorLayout.Hash((uint)origin.ItemSeed, item.Id);
            int spin = (int)(ConveyorLayout.Unit(ConveyorLayout.Hash(h, 1u)) * origin.ItemYawJitter) & 0xFFFF;
            int mesh = (int)(ConveyorLayout.Hash(h, 2u) % (uint)Math.Max(1, origin.ItemMeshes.Count));
            return new ConveyorItemPlace(location, belt, spin, origin.ItemScale * Fade(along), mesh, origin);
        }

        /// <summary>
        /// 0 to 1 over <see cref="Conveyor.ItemFade"/> from an end that is not joined to another conveyor.
        /// </summary>
        private float Fade(float along)
        {
            float fade = Conveyor.ItemFade;
            if (Path.IsLoop || fade <= 0f)
            {
                return 1f;
            }

            bool atStart = Forward ? !FedAtStart : OutStart is null;
            bool atEnd = Forward ? OutEnd is null : !FedAtEnd;
            float near = SvmMath.Min(atStart ? along : float.MaxValue, atEnd ? Path.Length - along : float.MaxValue);
            return SvmMath.Clamp(near / fade, 0f, 1f);
        }

        // Random spacing per item, up to a quarter of the spacing either way.
        private float Jitter(uint id) => (ConveyorLayout.Unit(ConveyorLayout.Hash((uint)Conveyor.ItemSeed, id)) - 0.5f) * Conveyor.ItemSpacing * 0.5f;

        /// <summary>A lane's items and counters at a saved tick.</summary>
        public sealed record State(List<Item> Items, float SinceSpawn, uint Spawned, float Move, bool Forward);
    }
}
