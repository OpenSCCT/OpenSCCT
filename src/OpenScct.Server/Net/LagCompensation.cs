using System;
using System.Collections.Generic;
using System.Globalization;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Provenance;

namespace OpenScct.Server;

/// <summary>
/// Server-side lag compensation (Reloaded's rl:net.lagcomp, spec/net/lag-compensation.md, docs/NETCODE.md "Lag
/// compensation"). After every world tick the server records each pawn's hit pills (and where it stood); a combat call
/// from a client carries the server time that client was showing other players (<see cref="ClientSession.ViewTimeFixed"/>),
/// and while the call runs the bone traces it makes (the merc guns, the spy pistol, the shotgun's pellets) see the
/// other pawns at that time, never further back than <see cref="CeilingMs"/>. Nothing is moved: the trace only reads the
/// recorded pills. Doors, lifts and other movers stand where the client showed them while a bone trace runs and are back
/// before anything else looks at them.
/// <para>Enabled by default through <see cref="ServerSettings.LagCompensation"/>; configurable with the console's
/// <c>lagcomp</c> and the chat command <c>!lagcomp</c>.</para>
/// </summary>
[Provenance(ProvenanceKind.Estimated, "Our design of Reloaded's server-side lag compensation; only its switch, its ceiling and its messages are observed")]
public sealed class LagCompensation : IPillHistory, IPawnPoseHistory, IMoverHistory
{
    /// <summary>The ceiling a fresh server (and <c>!lagcomp reset</c>) uses.</summary>
    [Provenance(ProvenanceKind.Estimated, "OpenSCCT tuning: a round trip of 300 ms is compensated in full")]
    public const int DefaultCeilingMs = 300;

    /// <summary>A rewind beyond this also needs a measured round trip that long, so a short link gains nothing from a high ceiling.</summary>
    [Provenance(ProvenanceKind.Estimated, "OpenSCCT tuning")]
    public const int AnyPingCeilingMs = 200;

    /// <summary>The presentation delay every client is allowed on top of <see cref="CeilingMs"/>.</summary>
    [Provenance(ProvenanceKind.Estimated, "PresentationClock's longest delay without much jitter")]
    public const int PresentationTicks = 6;

    /// <summary>The most a client is allowed whose calls show that it waits longer, as one does on a link with jitter.</summary>
    [Provenance(ProvenanceKind.Estimated, "PresentationClock's longest delay")]
    public const int LongestPresentationTicks = PresentationClock.MaxDelayTicks;

    /// <summary>The largest ceiling accepted (the history holds more than this).</summary>
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core !lagcomp <n> (0x10076435): below 0 gives 0, above 500 gives 500")]
    public const int MaxCeilingMs = 500;

    /// <summary>
    /// Recorded ticks per pawn: two seconds at 60 Hz and a few more. After a stall of the server a shot can wait a
    /// second for its movement command.
    /// </summary>
    private const int Frames = 128;

    private readonly Level _level;
    private readonly Dictionary<SBasePawn, Track> _tracks = new(ReferenceEqualityComparer.Instance);
    private readonly List<SBasePawn> _gone = [];
    private int _ceilingMs = DefaultCeilingMs;
    private bool _enabled;
    private long _targetFixed = -1;
    private long _moverFixed = -1;
    private bool _overCeiling;
    private readonly Dictionary<Mover, MoverTrack> _movers = new(ReferenceEqualityComparer.Instance);
    private readonly List<Mover> _goneMovers = [];
    private readonly List<(Mover Mover, FVector Location, FRotator Rotation)> _moved = [];

    private LagCompensation(Level level)
    {
        _level = level;
    }

    /// <summary>Installs lag compensation on a server level (off until <see cref="Enabled"/> is set).</summary>
    public static LagCompensation Install(Level level)
    {
        ArgumentNullException.ThrowIfNull(level);
        var lag = new LagCompensation(level);
        level.SetService(lag);
        level.SetService<IPillHistory>(lag);
        level.SetService<IPawnPoseHistory>(lag);
        level.SetService<IMoverHistory>(lag);
        return lag;
    }

    /// <summary>Whether clients' shots are traced at their view time. Turning it off forgets the history.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            if (!value)
            {
                _tracks.Clear();
                _movers.Clear();
            }
        }
    }

    /// <summary>
    /// The longest rewind for the network's part, in milliseconds (0 to <see cref="MaxCeilingMs"/>; 0 rewinds nothing).
    /// The client's presentation delay, up to <see cref="LongestPresentationTicks"/>, comes on top.
    /// </summary>
    public int CeilingMs
    {
        get => _ceilingMs;
        set => _ceilingMs = Math.Clamp(value, 0, MaxCeilingMs);
    }

    /// <summary>The ceiling for a client with this presentation delay and round trip, all in ticks times <see cref="NetTimeline.Fraction"/>.</summary>
    internal long CeilingFor(long presentationDelay, long roundTrip)
    {
        long network = Math.Min(Fixed(_ceilingMs), Math.Max(Fixed(AnyPingCeilingMs), roundTrip));
        return network + Math.Clamp(presentationDelay, PresentationTicks * NetTimeline.Fraction, LongestPresentationTicks * NetTimeline.Fraction);
    }

    private static long Fixed(int milliseconds) => (long)milliseconds * Sim.Hz * NetTimeline.Fraction / 1000;

    /// <summary>Shots traced in the past so far, and the last one's rewind in milliseconds (diagnostics).</summary>
    public long RewoundShots { get; private set; }

    public float LastRewindMs { get; private set; }

    /// <summary>Shots whose view time lay further back than the ceiling allows (they were traced at the ceiling).</summary>
    public long CeilingShots { get; private set; }

    /// <summary>The setting in Reloaded's words: "lagcomp: on - ceiling 120ms" or "lagcomp: off".</summary>
    public string Describe() => _enabled
        ? string.Create(CultureInfo.InvariantCulture, $"lagcomp: on - ceiling {_ceilingMs}ms")
        : "lagcomp: off";

    /// <summary>
    /// Runs a <c>lagcomp</c> command (<c>on</c>, <c>off</c>, <c>reset</c> for the default ceiling, or a ceiling in ms,
    /// which also turns it on); an empty argument only reports. Returns the line to show, or null for a bad argument.
    /// </summary>
    public string? Command(string argument)
    {
        string a = (argument ?? string.Empty).Trim().ToLowerInvariant();
        switch (a)
        {
            case "":
                break;
            case "on" or "1" or "true":
                Enabled = true;
                break;
            case "off" or "0" or "false":
                Enabled = false;
                break;
            case "reset":
                CeilingMs = DefaultCeilingMs;
                break;
            default:
                if (!int.TryParse(a.TrimEnd('m', 's'), NumberStyles.None, CultureInfo.InvariantCulture, out int ms))
                {
                    return null;
                }

                CeilingMs = ms;
                Enabled = true;
                break;
        }

        return Describe();
    }

    /// <summary>Records every pawn's pills for the tick just run (call after each world step).</summary>
    public void Record()
    {
        if (!_enabled)
        {
            return;
        }

        long tick = _level.TickCount;
        IPillPose pose = _level.GetService<IPillPose>() ?? EstimatedPillPose.Instance;
        foreach (Pawn p in _level.DynamicActors<Pawn>())
        {
            if (p is not SBasePawn { bDeleteMe: false } pawn)
            {
                continue;
            }

            if (!_tracks.TryGetValue(pawn, out Track? track))
            {
                track = new Track();
                _tracks[pawn] = track;
            }

            track.Add(tick, pawn, pose);
        }

        // Pawns that are gone (destroyed, not seen this tick) lose their history.
        _gone.Clear();
        foreach ((SBasePawn pawn, Track track) in _tracks)
        {
            if (pawn.bDeleteMe || track.NewestTick != tick)
            {
                _gone.Add(pawn);
            }
        }

        foreach (SBasePawn pawn in _gone)
        {
            _tracks.Remove(pawn);
        }

        RecordMovers(tick);
    }

    private void RecordMovers(long tick)
    {
        int seen = 0;
        foreach (Mover mover in _level.DynamicActors<Mover>())
        {
            if (mover.bDeleteMe) continue;
            if (!_movers.TryGetValue(mover, out MoverTrack? track)) _movers[mover] = track = new MoverTrack(mover);
            track.Record(tick);
            seen++;
        }

        if (seen == _movers.Count) return;
        _goneMovers.Clear();
        foreach ((Mover mover, MoverTrack track) in _movers)
        {
            if (track.SeenTick != tick) _goneMovers.Add(mover);
        }

        foreach (Mover mover in _goneMovers) _movers.Remove(mover);
    }

    /// <summary>Puts every mover where the client of the running call showed it, except those under the shooter.</summary>
    public void Rewind(Actor Shooter)
    {
        CountCeiling();
        if (_moverFixed < 0) return;
        foreach ((Mover mover, MoverTrack track) in _movers)
        {
            // The shooter's own place is live, so the lift that carries him is too.
            if (mover.bDeleteMe || !track.TryGet(_moverFixed, out FVector location, out FRotator rotation) ||
                Carries(mover, Shooter)) continue;
            _moved.Add((mover, mover.Location, mover.Rotation));
            mover.Location = location;
            mover.Rotation = rotation;
        }
    }

    // Once per call, and only for one that traces.
    private void CountCeiling()
    {
        if (!_overCeiling) return;
        _overCeiling = false;
        CeilingShots++;
    }

    /// <summary>Puts the movers back.</summary>
    public void Restore()
    {
        foreach ((Mover mover, FVector location, FRotator rotation) in _moved)
        {
            mover.Location = location;
            mover.Rotation = rotation;
        }

        _moved.Clear();
    }

    private static bool Carries(Mover mover, Actor shooter)
    {
        for (Actor? b = shooter.Base; b is not null; b = b.Base)
        {
            if (ReferenceEquals(b, mover)) return true;
        }

        return false;
    }

    /// <summary>
    /// Starts a client's call: its traces see the pawns at <paramref name="ViewTimeFixed"/> (server ticks times
    /// <see cref="NetTimeline.Fraction"/>), at most <see cref="CeilingMs"/> and the presentation delay
    /// back. Off, without a view time or with nothing to rewind, the live pose applies.
    /// <paramref name="PresentationDelay"/> is the client's, as learned from its calls. Movers have none on the client,
    /// so they are shown that much later than the pawns. <paramref name="RoundTrip"/> is the longest this client's link explains.
    /// <paramref name="WaitedTicks"/> is how long the call has waited here for its movement command.
    /// </summary>
    public void BeginShot(long ViewTimeFixed, long PresentationDelay = 0, long WaitedTicks = 0, long RoundTrip = 0)
    {
        _targetFixed = _moverFixed = -1;
        _overCeiling = false;
        if (!_enabled || ViewTimeFixed < 0 || _ceilingMs == 0)
        {
            return;
        }

        // Owner combat calls execute inside the movement command's clock. Its input tick starts when that
        // client joined, while view times and recorded pills use the server's lifetime clock.
        long nowFixed = _level.WorldTickCount * NetTimeline.Fraction;
        long ceilingFixed = CeilingFor(PresentationDelay, RoundTrip) + Math.Max(0, WaitedTicks) * NetTimeline.Fraction;
        ceilingFixed = Math.Min(ceilingFixed, (Frames - 2) * NetTimeline.Fraction);
        if (ViewTimeFixed > nowFixed) return;
        long rewind = Math.Clamp(nowFixed - ViewTimeFixed, 0, ceilingFixed);
        if (rewind == 0)
        {
            return;
        }

        _overCeiling = nowFixed - ViewTimeFixed > ceilingFixed;
        _targetFixed = nowFixed - rewind;
        _moverFixed = Math.Min(nowFixed, _targetFixed + Math.Clamp(PresentationDelay, 0, LongestPresentationTicks * NetTimeline.Fraction));
        RewoundShots++;
        LastRewindMs = rewind * 1000f / (Sim.Hz * NetTimeline.Fraction);
    }

    /// <summary>Ends the call: the live pose again.</summary>
    public void EndShot() => _targetFixed = _moverFixed = -1;

    /// <summary>The pills at the shot's time: between the two recorded ticks around it, or the oldest one kept.</summary>
    public bool TryGetPills(SBasePawn Pawn, List<PillShape> Shapes, out FVector Origin)
    {
        Origin = default;
        CountCeiling();
        return _targetFixed >= 0 && _tracks.TryGetValue(Pawn, out Track? track) && track.Sample(_targetFixed, Shapes, out Origin);
    }

    /// <summary>Where the pawn stood and faced at the call's time (the recorded tick at or just before it).</summary>
    public bool TryGetPose(SBasePawn Pawn, out FVector Location, out FRotator Rotation)
    {
        Location = default;
        Rotation = default;
        return _targetFixed >= 0 && _tracks.TryGetValue(Pawn, out Track? track) && track.SamplePose(_targetFixed, out Location, out Rotation);
    }

    /// <summary>One pawn's recorded ticks, a ring indexed by tick.</summary>
    private sealed class Track
    {
        // A pawn that moved further than this between two ticks teleported (a respawn): no blend across it.
        private const float TeleportDistance = 200f;

        private readonly long[] _ticks = new long[Frames];
        private readonly FVector[] _origins = new FVector[Frames];
        private readonly FRotator[] _rotations = new FRotator[Frames];
        private readonly List<PillShape>[] _pills = new List<PillShape>[Frames];

        public Track()
        {
            Array.Fill(_ticks, -1L);
            for (int i = 0; i < Frames; i++)
            {
                _pills[i] = new List<PillShape>(PillTable.Rows.Length);
            }
        }

        private long _firstTick = -1;
        private uint _reset;

        public long NewestTick { get; private set; } = -1;

        /// <summary>The oldest tick still in the ring (a pawn is recorded every tick, so the ticks are contiguous).</summary>
        private long OldestTick => Math.Max(_firstTick, NewestTick - Frames + 1);

        public void Add(long tick, SBasePawn pawn, IPillPose pose)
        {
            if (_reset != pawn.NetworkResetId || (NewestTick >= 0 && FVector.Dist(_origins[Slot(NewestTick)], pawn.Location) >= TeleportDistance))
            {
                _firstTick = tick;
                _reset = pawn.NetworkResetId;
            }
            int i = Slot(tick);
            _ticks[i] = tick;
            _origins[i] = pawn.Location;
            _rotations[i] = pawn.Rotation;
            _pills[i].Clear();
            pose.GetPills(pawn, _pills[i]);
            NewestTick = tick;
            if (_firstTick < 0)
            {
                _firstTick = tick;
            }
        }

        public bool SamplePose(long targetFixed, out FVector location, out FRotator rotation)
        {
            location = default;
            rotation = default;
            long tick = targetFixed / NetTimeline.Fraction;
            if (NewestTick < 0 || tick >= NewestTick || tick < OldestTick || _ticks[Slot(tick)] != tick)
            {
                return false;
            }

            location = _origins[Slot(tick)];
            rotation = _rotations[Slot(tick)];
            return true;
        }

        public bool Sample(long targetFixed, List<PillShape> shapes, out FVector origin)
        {
            origin = default;
            if (NewestTick < 0)
            {
                return false;
            }

            long tick = targetFixed / NetTimeline.Fraction;
            int fraction = (int)(targetFixed % NetTimeline.Fraction);
            if (tick >= NewestTick)
            {
                // Not in the past at all: the live pose.
                return false;
            }

            if (tick < OldestTick) return false;

            int a = Slot(tick);
            if (_ticks[a] != tick)
            {
                return false;
            }

            int b = Slot(tick + 1);
            bool blend = fraction > 0 && _ticks[b] == tick + 1 && _pills[b].Count == _pills[a].Count &&
                FVector.Dist(_origins[a], _origins[b]) < TeleportDistance;
            if (!blend)
            {
                origin = _origins[a];
                shapes.AddRange(_pills[a]);
                return true;
            }

            // Recorded ticks blended by the view time's fixed fraction (whole numbers, the same on every run).
            float u = fraction / (float)NetTimeline.Fraction;
            origin = Lerp(_origins[a], _origins[b], u);
            List<PillShape> from = _pills[a];
            List<PillShape> to = _pills[b];
            for (int i = 0; i < from.Count; i++)
            {
                PillShape s = from[i];
                shapes.Add(s with { A = Lerp(s.A, to[i].A, u), B = Lerp(s.B, to[i].B, u) });
            }

            return true;
        }

        private static int Slot(long tick) => (int)(tick % Frames);

        private static FVector Lerp(FVector a, FVector b, float u) => a + (b - a) * u;
    }
}
