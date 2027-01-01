using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Animation;
using OpenScct.Game.Equipment;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Net.Moves;

namespace OpenScct.Server;

/// <summary>Explicit pawn transforms and channel phases. Reliable play descriptors never block newer snapshots.</summary>
public sealed partial class PawnStateReplication : INetworkPawnPose, IPawnAnimationTransitions
{
    public const int History = 128;
    public const int TransitionCapacity = 512;
    private const int MaxExtrapolationTicks = 6;
    private const int PhaseRecoveryTicks = 4;
    private const string Snapshot = "SvmPawnSnapshot";
    private const string Animation = "SvmPawnAnimation";
    private const string Presentation = "SvmPawnPresentation";
    private const string Unseen = "SvmPawnUnseen";
    private readonly NetDriver _driver;
    private readonly MercShockStream _shock;
    private readonly Dictionary<SBasePawn, Track> _tracks = new(ReferenceEqualityComparer.Instance);
    private readonly List<SBasePawn> _gone = new();
    private readonly Dictionary<ActorChannel, Viewer> _viewers = new(ReferenceEqualityComparer.Instance);
    private readonly List<ActorChannel> _closed = new();
    private readonly Frame _discard = new();
    private long _sourceTick = -1;

    public PawnStateReplication(NetDriver driver)
    {
        _driver = driver;
        _shock = MercShockStream.For(driver);
        driver.World!.Level.SetService(this);
        if (!driver.IsServer) driver.World.Level.SetService<INetworkPawnPose>(this);
        else driver.World.Level.SetService<IPawnAnimationTransitions>(this);
    }

    public long RenderTimeFixed { get; set; } = -1;
    public long SnapshotsSent { get; private set; }
    public long SnapshotsReceived { get; private set; }
    /// <summary>Newest snapshot of a current pawn; a departed last peer must not leave a stale age forever.</summary>
    public long LatestSnapshotTick
    {
        get
        {
            long newest = -1;
            foreach (var track in _tracks)
                if (!track.Key.bDeleteMe) newest = Math.Max(newest, track.Value.Newest);
            return newest;
        }
    }
    internal long SourceTick => _sourceTick;
    public long AnimationRecords { get; private set; }
    public long SnapshotPayloadBytes { get; private set; }
    public long AnimationPayloadBytes { get; private set; }
    public long PresentationPayloadBytes { get; private set; }
    public long PresentationRecordsSent { get; private set; }
    public long PresentationRecordsReceived { get; private set; }
    public long ShockStatusRecordsSent => _shock.RecordsSent;
    /// <summary>Displayed intervals missing reliable body-state keys, counted once until recovered.</summary>
    public long StateGaps { get; private set; }
    public long MissingDescriptors { get; private set; }
    public long Resets { get; private set; }
    public long Underflows { get; private set; }
    public long[] RevisionChanges { get; } = new long[PawnAnimation.ChannelCount];
    public long BudgetDeferrals { get; private set; }
    public long ReliableDeferrals { get; private set; }
    public long HistoryResyncs { get; private set; }
    /// <summary>Snapshots sent as changes against one the viewer acknowledged.</summary>
    public long DeltaSnapshotsSent { get; private set; }
    /// <summary>Client: deltas whose baseline was not here. Always 0 unless the acknowledgement rule is broken.</summary>
    public long MissingBaselines => _driver.Guards[NetGuard.SnapshotBaselineMissing];
    /// <summary>Client: snapshots taken in after a newer one.</summary>
    public long LateSnapshots { get; private set; }
    /// <summary>Client: whether a snapshot of this pawn's present life has arrived.</summary>
    internal bool HasSnapshot(SBasePawn pawn) => _tracks.TryGetValue(pawn, out Track? t) && t.Newest >= 0;
    /// <summary>Tests and tools: send every snapshot whole.</summary>
    internal bool FullSnapshots { get; set; }
    /// <summary>Server: tells which enemies are behind walls; null sends everybody.</summary>
    public PawnVisibility? Visibility { get; set; }
    /// <summary>Diagnostic notification after the reliable receiver has deduplicated a transition.</summary>
    public event Action<SBasePawn, int, NetworkAnimChannel>? TransitionReceived;

    public long NewestTick(SBasePawn pawn) => _tracks.TryGetValue(pawn, out Track? t) ? t.Newest : -1;

    internal bool TryGetShockSample(SBasePawn pawn, long time, out MercShockSample sample)
    {
        sample = default;
        if (!_tracks.TryGetValue(pawn, out Track? track) || !track.Ready || track.Newest < 0 || track.ShockLocalReset != pawn.NetworkResetId) return false;
        Frame? frame = null;
        foreach (Frame candidate in track.Frames)
            if (candidate.Tick >= 0 && candidate.Epoch == track.Epoch && candidate.Tick * NetTimeline.Fraction <= time &&
                (frame is null || candidate.Tick > frame.Tick)) frame = candidate;
        frame ??= track.Frames[Slot(track.Newest)];
        sample = frame.Shock;
        return true;
    }

    /// <summary>Whether transform samples bracket display time, independent of animation phase delivery.</summary>
    public bool IsMotionBuffered(SBasePawn pawn, long time) => _tracks.TryGetValue(pawn, out Track? track) &&
        track.Motion.OldestTick >= 0 && track.Motion.OldestTick * NetTimeline.Fraction <= time &&
        track.Motion.NewestTick * NetTimeline.Fraction >= time;

    public bool TryGetMotionInterval(SBasePawn pawn, long fromTime, long toTime, out long firstTick, out long lastTick)
    {
        firstTick = lastTick = -1;
        return _tracks.TryGetValue(pawn, out Track? track) && track.Motion.TryGetInterval(fromTime, toTime, out firstTick, out lastTick);
    }

    /// <summary>Exact recorded motion for diagnostics that compare rendered placement with authoritative history.</summary>
    public bool TryGetRecordedMotion(SBasePawn pawn, long tick, out ProxyState motion, out FVector pivot, out EPhysics physics)
    {
        if (_tracks.TryGetValue(pawn, out Track? track) && track.Frames[Slot(tick)] is { } frame &&
            frame.Tick == tick && frame.Epoch == track.Epoch)
        {
            motion = frame.Motion; pivot = frame.PrePivot; physics = frame.Physics; return true;
        }
        motion = default; pivot = default; physics = default; return false;
    }

    /// <summary>Whether display time has resolved descriptors and tick samples, rather than an underflow estimate.</summary>
    public bool IsPoseBuffered(SBasePawn pawn, long time)
    {
        if (!_tracks.TryGetValue(pawn, out Track? track) || !track.Ready || track.Newest < 0) return false;
        // A newer snapshot can reveal an undelivered transition between the last body key and this
        // display time. Keep that interval uncertain until its reliable history has caught up.
        if (track.StateSequence < track.Frames[Slot(track.Newest)].StateSequence) return false;
        for (int i = 0; i < track.Channels.Length; i++)
            if (!track.Channels[i].Buffered(time, i is 0 or 4 or 5)) return false;
        return true;
    }

    public long OldestTick(SBasePawn pawn)
    {
        if (!_tracks.TryGetValue(pawn, out Track? t)) return -1;
        long oldest = long.MaxValue;
        foreach (Frame frame in t.Frames) if (frame.Tick >= 0) oldest = Math.Min(oldest, frame.Tick);
        return oldest == long.MaxValue ? -1 : oldest;
    }

    /// <summary>Pin authored changes to the host tick, even while movement temporarily uses a command clock.</summary>
    public void BeginServerTick() => _sourceTick = _driver.World!.TickCount + 1;

    /// <summary>Advance presentation and release the bounded histories of destroyed or irrelevant client pawns.</summary>
    public void AfterReceive(long renderTimeFixed)
    {
        RenderTimeFixed = renderTimeFixed;
        PruneDeleted();
    }

    private void PruneDeleted()
    {
        foreach (var kv in _tracks) if (kv.Key.bDeleteMe) _gone.Add(kv.Key);
        foreach (SBasePawn pawn in _gone)
        {
            pawn.StickyShockSfx(false);
            _tracks.Remove(pawn);
        }
        _gone.Clear();
    }

    public static RepExtension CreateExtension()
    {
        var ext = new RepExtension();
        ext.Functions.Add(new(Snapshot, false, false, "pawn-snapshot-24", ReceiveSnapshot) { AcceptReordered = true });
        ext.Functions.Add(new(Animation, true, false, "pawn-animation-5", ReceiveAnimation));
        ext.Functions.Add(new(Presentation, true, false, "pawn-presentation-8", ReceivePresentation));
        ext.Functions.Add(new(Unseen, true, false, "pawn-unseen-1", ReceiveUnseen));
        ext.Functions.Add(MercShockStream.Extension());
        return ext;
    }

    private sealed class Frame
    {
        public long Tick = -1;
        public uint Epoch;
        public ProxyState Motion;
        public EPhysics Physics;
        public byte Zone, Weapon, Ik, Btw, Pipe, MercVision;
        public int Health;
        public bool Crouched, Lying, Sleeping, Hidden;
        public bool ReadyBoost, ReadyHoist;
        public bool Grabbable, Terminable, StickyShocking, WakeProtected;
        public MercShockSample Shock;
        public bool StateChanged;
        public uint StateSequence;
        public uint BaseCode, TargetCode, AttackerCode, UsedCode, InteractionCode, ReleasedCode, TerminateCode;
        public NetworkPawnAttachments Attachments;
        public float Radius, Height;
        public FVector PrePivot;
        public Actor? Base, UsedObject;
        public SBasePawn? Target, Attacker, Interaction, Released, Terminate;
        public PawnRootMotion.State Root;
        public readonly NetworkAnimChannel[] Pose = new NetworkAnimChannel[PawnAnimation.ChannelCount];
        public readonly ushort[] Revisions = new ushort[PawnAnimation.ChannelCount];
        // Server: the channels exactly as every viewer decodes them, worked out once per recorded tick.
        public uint Active, Shared;
        public readonly WireChannel[] Wire = new WireChannel[PawnAnimation.ChannelCount];
    }

    private sealed class Track
    {
        // Visual lifecycle is independent of bStickySkinned: drying/phospho expiry can restore skins while
        // the seven electric emitters must survive until the sampled shock ends. Keep this across history resets.
        public bool ElectricFxActive;
        public uint Epoch;
        public uint ShockLocalReset;
        public long Newest = -1;
        /// <summary>Client: the tick from which the server says nothing of this enemy, or -1.</summary>
        public long UnseenTick = -1;
        public bool Ready;
        public bool StateGapActive;
        public readonly ProxyMotion Motion = new();
        public readonly CorrectionFade Fade = new();
        public readonly Frame[] Frames = new Frame[History];
        public readonly ChannelHistory[] Channels = new ChannelHistory[PawnAnimation.ChannelCount];
        public readonly Transition[]? Transitions;
        public long TransitionSequence;
        public uint StateSequence;
        public readonly NetworkAnimChannel[] LastPose = new NetworkAnimChannel[PawnAnimation.ChannelCount];
        public readonly ushort[] Revisions = new ushort[PawnAnimation.ChannelCount];
        public Track(bool server)
        {
            if (server) Transitions = new Transition[TransitionCapacity];
            for (int i = 0; i < History; i++) Frames[i] = new Frame();
            for (int i = 0; i < Channels.Length; i++) Channels[i] = new ChannelHistory();
        }
        /// <summary>Client: ticks its copy waited for clips.</summary>
        public int Waited;
        public void Reset(uint epoch)
        {
            // A body already on screen stays there in its last pose: the stream of a starved viewer starts again often.
            Epoch = epoch; Newest = UnseenTick = -1; Waited = 0; StateGapActive = false; Motion.Reset(); Fade.Reset();
            foreach (Frame f in Frames) f.Tick = -1;
            foreach (ChannelHistory c in Channels) c.Reset();
            TransitionSequence = 0; StateSequence = 0; Array.Clear(Revisions); Array.Clear(LastPose);
        }
    }

    private sealed class Viewer
    {
        public uint Epoch;
        public uint WireEpoch;
        public long SentTick = -1, Checkpoint = -1, SnapshotTick = -1;
        public int Channel;
        public bool Baseline;
        public long TransitionSequence;
        public long StateTick = -1;
        public bool StateBaseline;
        public EPhysics LastPhysics;
        public byte LastZone;
        public readonly ushort[] Revisions = new ushort[PawnAnimation.ChannelCount];
        public readonly SnapshotBaselines Baselines = new();
        public byte View;
        public bool Unseen;
        public PawnVisibility.Pair Sight;
    }

    private struct Transition
    {
        public long Sequence, Tick;
        public int Channel;
        public ushort Revision;
        public NetworkAnimChannel State;
        public bool Authored;
    }

    private struct Phase
    {
        public long Tick;
        public ushort Revision;
        public float Frame, Rate, Alpha, Tween;
        public bool Snapshot;
    }

    private sealed class ChannelHistory
    {
        private readonly NetworkAnimChannel[] _descriptors = new NetworkAnimChannel[History];
        private readonly ushort[] _versions = new ushort[History];
        private readonly bool[] _valid = new bool[History];
        private readonly long[] _descriptorTicks = new long[History];
        private readonly Phase[] _phases = new Phase[History];
        private int _count;
        public void Reset() { _count = 0; Array.Clear(_valid); }
        public void Describe(ushort revision, in NetworkAnimChannel state, long tick)
        {
            int i = revision % History;
            _descriptors[i] = state; _versions[i] = revision; _valid[i] = true;
            _descriptorTicks[i] = tick;
            Push(new Phase { Tick = tick, Revision = revision, Frame = state.Frame, Rate = state.Rate, Alpha = state.Alpha, Tween = state.TweenWeight });
        }
        public Name SequenceAt(long time)
        {
            Name name = default;
            long latest = -1;
            ushort revision = 0;
            for (int i = 0; i < History; i++)
                if (_valid[i] && (_descriptorTicks[i] > latest || (_descriptorTicks[i] == latest &&
                    (short)(_versions[i] - revision) > 0)) && _descriptorTicks[i] * NetTimeline.Fraction <= time)
                {
                    latest = _descriptorTicks[i]; revision = _versions[i]; name = _descriptors[i].Sequence;
                }
            return name;
        }
        public bool HasDescriptor(ushort revision) => revision == 0 ||
            (_valid[revision % History] && _versions[revision % History] == revision);
        public void Push(in Phase phase)
        {
            int i = _count;
            while (i > 0 && _phases[i - 1].Tick > phase.Tick) i--;
            if (i > 0 && _phases[i - 1].Tick == phase.Tick)
            {
                Phase prior = _phases[i - 1];
                // Snapshots describe the completed tick. A delayed intermediate descriptor at that same tick
                // must not overwrite its final phase, and duplicate/older descriptors cannot restart it.
                if ((prior.Snapshot && !phase.Snapshot) || (!phase.Snapshot &&
                    (short)(phase.Revision - prior.Revision) <= 0)) return;
                _phases[i - 1] = phase; return;
            }
            if (_count == History)
            {
                if (i == 0) return;
                Array.Copy(_phases, 1, _phases, 0, History - 1);
                _count--; i--;
            }
            if (i < _count) Array.Copy(_phases, i, _phases, i + 1, _count - i);
            _phases[i] = phase; _count++;
        }
        public bool TryPhase(long tick, out Phase phase)
        {
            for (int i = _count - 1; i >= 0 && _phases[i].Tick >= tick; i--)
                if (_phases[i].Tick == tick) { phase = _phases[i]; return true; }
            phase = default;
            return false;
        }
        private bool Resolve(in Phase phase, out NetworkAnimChannel state)
        {
            // Revision zero is an explicit invisible channel sample, independent of descriptor delivery.
            if (phase.Revision == 0) { state = default; return true; }
            int slot = phase.Revision % History;
            state = _descriptors[slot];
            if (!_valid[slot] || _versions[slot] != phase.Revision) return false;
            state.Frame = phase.Frame; state.Rate = phase.Rate; state.Alpha = phase.Alpha; state.TweenWeight = phase.Tween;
            return true;
        }
        public bool Buffered(long time, bool retainPhase)
        {
            long tick = time / NetTimeline.Fraction;
            long end = tick + (time % NetTimeline.Fraction == 0 ? 0 : 1);
            int before = -1;
            for (int i = 0; i < _count && _phases[i].Tick <= tick; i++) before = i;
            if (before < 0 || !Resolve(_phases[before], out NetworkAnimChannel state)) return false;
            if (state.Sequence.IsNone || (!retainPhase && state.Alpha <= 0)) return true;
            if (_phases[before].Tick != tick) return false;
            if (end == tick) return true;
            return before + 1 < _count && _phases[before + 1].Tick == end && Resolve(_phases[before + 1], out _);
        }
        public bool Sample(long time, float speed, SBasePawn pawn, out NetworkAnimChannel state)
        {
            state = default;
            int before = -1;
            for (int i = 0; i < _count && _phases[i].Tick * NetTimeline.Fraction <= time; i++)
                if (Resolve(_phases[i], out _)) before = i;
            if (before < 0) return false;
            Phase a = _phases[before];
            Resolve(a, out state);
            for (int j = before + 1; j < _count; j++)
            {
                Phase b = _phases[j];
                if (!Resolve(b, out NetworkAnimChannel next)) continue;
                if (a.Revision == b.Revision)
                {
                    float u = (time - a.Tick * NetTimeline.Fraction) / (float)((b.Tick - a.Tick) * NetTimeline.Fraction);
                    state = NetworkAnimChannel.Interpolate(state, next, Math.Clamp(u, 0f, 1f));
                    return true;
                }
                break;
            }
            float seconds = Math.Clamp((time - a.Tick * NetTimeline.Fraction) * (Sim.DeltaTime / NetTimeline.Fraction), 0f, 0.1f);
            PawnClip? clip = state.Sequence.IsNone ? null : PawnActions.Clip(pawn, state.Sequence);
            float lastFrame = clip is { Frames: > 1 } ? 1f - 1f / clip.Frames : 0f;
            state = state.Extrapolate(seconds, speed, lastFrame);
            // The walk blender sets its channels' frames itself each tick and leaves their rate 0, so the rate says
            // nothing about them: past the newest sample the legs stood still while the body moved on by its
            // velocity, then skipped to the next sample. They carry on at the pace of the last two samples.
            if (a.Rate == 0f && state.Frame >= 0f && seconds > 0f && ObservedRate(before, state.Loop) is var observed and not 0f)
            {
                state.Frame += seconds * observed;
                state.Frame = state.Loop ? state.Frame - MathF.Floor(state.Frame) : Math.Clamp(state.Frame, 0f, lastFrame);
            }
            return true;
        }

        /// <summary>
        /// Frames per second the play of the phase at <paramref name="index"/> moved since the sample before it (the
        /// shorter way round a loop); 0 when that sample is of another play, tweening, or too old to tell.
        /// </summary>
        private float ObservedRate(int index, bool loop)
        {
            if (index < 1) return 0f;
            Phase to = _phases[index], from = _phases[index - 1];
            long ticks = to.Tick - from.Tick;
            if (from.Revision != to.Revision || from.Frame < 0f || to.Frame < 0f || ticks is < 1 or > PhaseRecoveryTicks) return 0f;
            float moved = to.Frame - from.Frame;
            if (loop) moved -= MathF.Round(moved);
            return moved / (ticks * Sim.DeltaTime);
        }
    }

    private Track Get(SBasePawn pawn)
    {
        // A client's actor channel destroys its copy on relevancy loss. Retire that lifetime's bounded rings.
        if (!_driver.IsServer)
        {
            foreach (var kv in _tracks) if (kv.Key.bDeleteMe) _gone.Add(kv.Key);
            foreach (SBasePawn gone in _gone) _tracks.Remove(gone);
            _gone.Clear();
        }
        if (!_tracks.TryGetValue(pawn, out Track? track)) _tracks.Add(pawn, track = new Track(_driver.IsServer));
        return track;
    }

    public void Authored(SBasePawn pawn, int channel, in NetworkAnimChannel state)
    {
        if (!_driver.IsServer || _driver.Settings.PawnProxies != PawnProxyMode.Snapshots || pawn.bDeleteMe) return;
        Track t = Get(pawn);
        if (t.Epoch != pawn.NetworkResetId) t.Reset(pawn.NetworkResetId);
        AppendTransition(t, channel, state, _sourceTick >= 0 ? _sourceTick : pawn.XLevel.TickCount, authored: true);
    }

    private void AppendTransition(Track t, int channel, NetworkAnimChannel state, long tick, bool authored = false)
    {
        if (channel is >= 2 and <= 13) state.Serial = 0;
        ushort revision = (ushort)(t.Revisions[channel] + 1);
        if (revision == 0) revision = 1;
        t.Revisions[channel] = revision; t.LastPose[channel] = state; RevisionChanges[channel]++;
        long sequence = ++t.TransitionSequence;
        t.Transitions![(int)(sequence & (TransitionCapacity - 1))] = new Transition
        {
            Sequence = sequence, Tick = tick, Channel = channel, Revision = revision, State = state, Authored = authored,
        };
    }

    /// <summary>Record every world tick, including ticks between replication passes.</summary>
    public void Record()
    {
        _shock.Record();
        if (!_driver.IsServer || _driver.Settings.PawnProxies != PawnProxyMode.Snapshots) return;
        foreach (SBasePawn pawn in _driver.World!.Level.DynamicActors<SBasePawn>())
        {
            if (pawn.bDeleteMe) continue;
            Track t = Get(pawn);
            uint epoch = pawn.NetworkResetId;
            if (t.Newest >= 0 && (pawn.Location - t.Frames[Slot(t.Newest)].Motion.Location).SizeSquared() > 40000f)
            {
                pawn.ResetNetworkHistory(); epoch = pawn.NetworkResetId;
            }
            if (t.Epoch != epoch) t.Reset(epoch);
            long tick = pawn.XLevel.TickCount;
            Frame f = t.Frames[Slot(tick)];
            for (int i = 0; i < f.Pose.Length; i++)
            {
                f.Pose[i] = NetworkAnimChannel.Capture(pawn.PawnAnim[i]);
                // The locomotion blender copies its channels each tick. A copy serial is not a new authored play.
                if (i is >= 2 and <= 13) f.Pose[i].Serial = 0;
                // The journal catches intermediate plays; this comparison also catches direct channel-field
                // changes made by authored state code outside the animation API.
                bool becameVisible = i is >= 2 and <= 13 && i is not (4 or 5) &&
                    t.LastPose[i].Alpha <= 0f && f.Pose[i].Alpha > 0f;
                if (t.Revisions[i] == 0 || !f.Pose[i].SamePlay(t.LastPose[i]) || becameVisible)
                    AppendTransition(t, i, f.Pose[i], tick);
                t.LastPose[i] = f.Pose[i];
                f.Revisions[i] = t.Revisions[i];
            }
            Capture(pawn, f);
            f.StateChanged = t.Newest < 0 || !SameBody(f, t.Frames[Slot(t.Newest)]);
            f.StateSequence = f.StateChanged ? ++t.StateSequence : t.StateSequence;
            f.Tick = tick; f.Epoch = epoch; t.Newest = tick;
            PrepareWire(t, f);
        }
        PruneDeleted();
        foreach (var kv in _viewers) if (Gone(kv.Key)) _closed.Add(kv.Key);
        foreach (ActorChannel channel in _closed) _viewers.Remove(channel);
        _closed.Clear();
    }

    /// <summary>A channel no longer in use: closing, its connection closed, or released (the other side closed it).</summary>
    internal static bool Gone(ActorChannel channel) => channel.Closing || channel.Connection.State == EConnectionState.USOCK_Closed ||
        channel.Released;

    /// <summary>Ticks since this viewer was last sent a snapshot of <paramref name="pawn"/>; long.MaxValue before the first.</summary>
    public long SnapshotAge(SBasePawn pawn, ActorChannel channel) =>
        _tracks.TryGetValue(pawn, out Track? t) && _viewers.TryGetValue(channel, out Viewer? viewer) && viewer.SnapshotTick >= 0
            ? t.Newest - viewer.SnapshotTick : long.MaxValue;

    public void Send(SBasePawn pawn, NetConnection connection, int snapshotInterval = 2)
    {
        pawn.bCompressedPosition = true;
        if (!_tracks.TryGetValue(pawn, out Track? t) || t.Newest < 0 || connection.FindActorChannel(pawn) is not { OpenAcked: true, Closing: false } channel) return;
        if (!_viewers.TryGetValue(channel, out Viewer? viewer)) _viewers.Add(channel, viewer = new Viewer());
        byte view = ViewOf(pawn, connection);
        if (HoldsBack(pawn, connection, channel, viewer, t, view)) return;
        bool exhausted = viewer.WireEpoch != 0 && viewer.Epoch == t.Epoch &&
            ((viewer.Baseline && viewer.SentTick + 1 < t.Newest - History + 1) ||
            viewer.TransitionSequence < t.TransitionSequence - TransitionCapacity ||
            viewer.StateTick + 1 < t.Newest - History + 1);
        if (viewer.Epoch != t.Epoch || viewer.WireEpoch == 0 || exhausted)
        {
            viewer.Epoch = t.Epoch; viewer.SentTick = t.Newest - 1; viewer.Checkpoint = -1;
            viewer.WireEpoch++; viewer.SnapshotTick = -1;
            if (exhausted) { HistoryResyncs++; _driver.Guards.Count(NetGuard.SnapshotHistoryResync); }
            viewer.Channel = 0; Array.Clear(viewer.Revisions);
            viewer.Baseline = true; viewer.TransitionSequence = t.TransitionSequence;
            viewer.StateTick = t.Newest - 1; viewer.StateBaseline = true;
            viewer.Baselines.Clear();
        }
        if (view != viewer.View)
        {
            // What this viewer may know changed (it now watches this pawn, or a side changed): start from a whole one.
            viewer.View = view; viewer.Baselines.Clear(); viewer.StateBaseline = true;
            viewer.StateTick = Math.Min(viewer.StateTick, t.Newest - 1);
        }
        // Reserve alternating passes for a pending descriptor. At a low configured rate, a snapshot can otherwise
        // consume every refill forever and leave a newly visible pawn without its first clip.
        if ((t.Newest & 1) != 0) SendTransitions(t, viewer, channel, connection, 1);
        bool checkpoint = t.Newest - viewer.Checkpoint >= 30;
        bool reliableCheckpoint = checkpoint && channel.NumOutRec < 96;
        // Phase checkpoints reference descriptors already sent reliably. Repeating all clip names and parameters
        // every half second would starve movement on the very links this buffer is intended to support.
        Frame current = t.Frames[Slot(t.Newest)];
        bool changedMode = current.Physics != viewer.LastPhysics || current.Zone != viewer.LastZone;
        if ((t.Newest - viewer.SnapshotTick >= snapshotInterval || changedMode) && connection.IsNetReady)
        {
            Frame newest = t.Frames[Slot(t.Newest)];
            FOutBunch snapshot = channel.BeginFunction(channel.Layout!.FindFunction(Snapshot)!, reliableCheckpoint);
            bool whole = FullSnapshots || connection.IsRecorder || viewer.Baselines.WantsWhole(t.Newest);
            Frame? baseline = whole ? null : BaselineFor(t, viewer, connection, t.Newest, SnapshotBaselines.MaxAge);
            WriteFrame(snapshot.Writer, newest, baseline, reliableCheckpoint, viewer.WireEpoch, t, pawn, viewer.View);
            SnapshotWritten?.Invoke(pawn, connection, t.Newest);
            int packet = channel.SendFunction(snapshot);
            if (packet >= 0)
            {
                // A reliable copy can wait behind a gap after its packet was acknowledged, so it is never a baseline.
                if (!reliableCheckpoint) viewer.Baselines.Sent((ushort)packet, t.Newest, baseline?.Tick ?? -1);
                if (baseline is not null) DeltaSnapshotsSent++;
                viewer.SnapshotTick = t.Newest; SnapshotsSent++;
                SnapshotPayloadBytes += (snapshot.Writer.NumBits + 7) / 8;
                viewer.LastPhysics = current.Physics; viewer.LastZone = current.Zone;
                if (reliableCheckpoint) viewer.Checkpoint = t.Newest;
            }
        }
        SendTransitions(t, viewer, channel, connection, int.MaxValue);
        SendPresentation(t, viewer, channel, connection, pawn);
    }

    /// <summary>
    /// An enemy's exact health and what he is about to use stay on the server. Teammates, spectators, recordings and
    /// whoever watches through this pawn's eyes get everything.
    /// </summary>
    private byte ViewOf(SBasePawn pawn, NetConnection connection)
    {
        if (connection.IsRecorder || connection.Actor is not SPlayerController { PlayerReplicationInfo: { bOnlySpectator: false } } viewer) return WholeView;
        if (viewer.PlayerReplicationInfo.Team is not { } mine || pawn.Controller?.PlayerReplicationInfo?.Team is not { } his) return WholeView;
        if (mine.TeamIndex == his.TeamIndex && !viewer.IsMercDeathMatch) return WholeView;
        return ReferenceEquals(_driver.ViewActor?.Invoke(connection), pawn) ? WholeView : OpponentView;
    }

    /// <summary>
    /// Nothing goes out about an enemy no line reaches. The client puts his body away, and he starts again from a whole
    /// snapshot. Without the setting that happens only once he is no longer relevant and his channel is about to close.
    /// </summary>
    private bool HoldsBack(SBasePawn pawn, NetConnection connection, ActorChannel channel, Viewer viewer, Track track, byte view)
    {
        if (view != OpponentView || Visibility is null ||
            !(_driver.Settings.HideUnseenPawns || NotRelevant(pawn, connection, channel)) ||
            !Visibility.Hidden(ref viewer.Sight, pawn, connection, track.Newest))
        {
            viewer.Unseen = false;
            return false;
        }

        if (viewer.Unseen) return true;
        if (!connection.IsNetReady || channel.NumOutRec >= 96) return false;
        FOutBunch bunch = channel.BeginFunction(channel.Layout!.FindFunction(Unseen)!, true);
        uint epoch = Math.Max(1, viewer.WireEpoch);
        bunch.Writer.WriteIntPacked(epoch); bunch.Writer.WriteIntPacked((uint)track.Newest);
        if (channel.SendFunction(bunch) < 0) return false;
        viewer.WireEpoch = epoch; viewer.Epoch = uint.MaxValue; viewer.Unseen = true;
        _driver.Guards.Count(NetGuard.SnapshotUnseen);
        return true;
    }

    /// <summary>The relevance test failed for a second (NetDriver tests again then) and fails now. A match's pawns are always relevant.</summary>
    private bool NotRelevant(SBasePawn pawn, NetConnection connection, ActorChannel channel)
    {
        if (pawn.bAlwaysRelevant || _driver.Time - channel.RelevantTime <= RelevanceLapsedMicros) return false;
        _driver.Relevancy.BeginPass();
        return !_driver.Relevancy.IsRelevant(pawn, _driver.ViewerFor(connection));
    }

    private const long RelevanceLapsedMicros = 1_250_000;

    /// <summary>Server: whether this player's machine has been told that the pawn is out of sight.</summary>
    internal bool IsUnseen(SBasePawn pawn, NetConnection connection) =>
        connection.FindActorChannel(pawn) is { } channel && _viewers.TryGetValue(channel, out Viewer? viewer) && viewer.Unseen;

    private static void ReceiveUnseen(Actor actor, FBitReader r, NetConnection connection)
    {
        uint epoch = r.ReadIntPacked(); long tick = r.ReadIntPacked();
        if (r.IsError || actor is not SBasePawn pawn || connection.Driver.World?.Level.GetService<PawnStateReplication>() is not { } stream) return;
        Track track = stream.Get(pawn);
        if (epoch < track.Epoch) return;
        if (epoch > track.Epoch) { track.Reset(epoch); pawn.ResetNetworkHistory(); }
        track.UnseenTick = tick;
    }

    /// <summary>An unseen enemy's body waits far below the map, where nothing meets, sees or draws it.</summary>
    private static void PutAway(SBasePawn pawn, Track track)
    {
        pawn.NetworkPoseReady = track.Ready = false;
        if (pawn.NetworkUnseen) return;
        pawn.NetworkUnseen = true;
        if (track.ElectricFxActive) { pawn.RestoreSkins(); pawn.StickyShockSfx(false); track.ElectricFxActive = false; }
        pawn.SetBase(null, bNotifyActor: false);
        pawn.Velocity = pawn.Acceleration = pawn.ReceivedVelocity = default;
        MovementNatives.FarMoveActor(pawn, new FVector(pawn.Location.X, pawn.Location.Y, PutAwayHeight));
    }

    private const float PutAwayHeight = -200000f;

    private void SendPresentation(Track track, Viewer viewer, ActorChannel channel, NetConnection connection, SBasePawn pawn)
    {
        for (long tick = viewer.StateTick + 1; tick <= track.Newest; tick++)
        {
            Frame frame = track.Frames[Slot(tick)];
            if (frame.Tick != tick) { viewer.Epoch = uint.MaxValue; return; }
            if (viewer.StateBaseline || frame.StateChanged)
            {
                if (!connection.IsNetReady || channel.NumOutRec >= 96) return;
                FOutBunch bunch = channel.BeginFunction(channel.Layout!.FindFunction(Presentation)!, true);
                Frame? baseline = FullSnapshots || connection.IsRecorder || viewer.StateBaseline ? null
                    : BaselineFor(track, viewer, connection, tick, SnapshotBaselines.MaxReliableAge);
                WritePresentation(bunch.Writer, frame, baseline, viewer.WireEpoch, pawn, viewer.View);
                if (channel.SendFunction(bunch) < 0) return;
                PresentationRecordsSent++;
                PresentationPayloadBytes += (bunch.Writer.NumBits + 7) / 8;
                viewer.StateBaseline = false;
            }
            viewer.StateTick = tick;
        }
    }

    private static bool SameBody(Frame a, Frame b) =>
        a.Physics == b.Physics && a.Zone == b.Zone && a.Crouched == b.Crouched && a.Lying == b.Lying && a.Sleeping == b.Sleeping && a.Hidden == b.Hidden &&
        a.ReadyBoost == b.ReadyBoost && a.ReadyHoist == b.ReadyHoist && a.Grabbable == b.Grabbable && a.Terminable == b.Terminable &&
        a.StickyShocking == b.StickyShocking && a.WakeProtected == b.WakeProtected && a.Shock.SameStatus(b.Shock) && a.Health == b.Health && a.Radius == b.Radius && a.Height == b.Height && a.PrePivot == b.PrePivot &&
        a.Weapon == b.Weapon && a.Ik == b.Ik && a.Btw == b.Btw && a.Pipe == b.Pipe && a.MercVision == b.MercVision && a.Attachments == b.Attachments &&
        ReferenceEquals(a.Base, b.Base) && ReferenceEquals(a.Target, b.Target) && ReferenceEquals(a.Attacker, b.Attacker) &&
        ReferenceEquals(a.UsedObject, b.UsedObject) && ReferenceEquals(a.Interaction, b.Interaction) &&
        ReferenceEquals(a.Released, b.Released) && ReferenceEquals(a.Terminate, b.Terminate) &&
        a.Root.LockType == b.Root.LockType && (a.Root.LockType == 0 ||
            (a.Root.Serial == b.Root.Serial && a.Root.LockYaw == b.Root.LockYaw && a.Root.LockedRoot == b.Root.LockedRoot));

    private void SendTransitions(Track t, Viewer viewer, ActorChannel channel, NetConnection connection, int limit)
    {
        // The first baseline is pinned to a recorded frame while it is spread across budgeted sends.
        // Journal entries that follow it remain ordered even when several plays share a tick/channel.
        if (viewer.Baseline)
        {
            long tick = viewer.SentTick + 1;
            Frame frame = t.Frames[Slot(tick)];
            if (frame.Tick != tick)
            {
                viewer.Epoch = uint.MaxValue; return;
            }
            for (int i = viewer.Channel; i < frame.Pose.Length; i++)
            {
                if (viewer.Revisions[i] == frame.Revisions[i]) continue;
                if (i is >= 2 and <= 13 && i is not (4 or 5) && frame.Pose[i].Alpha <= 0f && !frame.Pose[i].Sequence.IsNone)
                    continue;
                if (viewer.Revisions[i] == 0 && frame.Pose[i].Sequence.IsNone)
                {
                    // A baseline's empty channels are already represented by the snapshot visibility mask.
                    viewer.Revisions[i] = frame.Revisions[i];
                    continue;
                }
                if (!connection.IsNetReady || channel.NumOutRec >= 96)
                {
                    if (!connection.IsNetReady) BudgetDeferrals++; else ReliableDeferrals++;
                    viewer.Channel = i; return;
                }
                FOutBunch b = channel.BeginFunction(channel.Layout!.FindFunction(Animation)!, true);
                b.Writer.WriteIntPacked(viewer.WireEpoch); b.Writer.WriteIntPacked((uint)tick);
                b.Writer.WriteByte((byte)i); b.Writer.WriteIntPacked(frame.Revisions[i]);
                WriteChannel(b.Writer, frame.Pose[i]);
                if (channel.SendFunction(b) < 0) { viewer.Channel = i; return; }
                viewer.Revisions[i] = frame.Revisions[i]; AnimationRecords++;
                AnimationPayloadBytes += (b.Writer.NumBits + 7) / 8;
                if (--limit == 0) { viewer.Channel = i + 1; return; }
            }
            viewer.Channel = 0; viewer.SentTick = tick; viewer.Baseline = false;
        }
        for (long sequence = viewer.TransitionSequence + 1; sequence <= t.TransitionSequence; sequence++)
        {
            Transition transition = t.Transitions![(int)(sequence & (TransitionCapacity - 1))];
            int i = transition.Channel;
            if (!transition.Authored && i is >= 2 and <= 13 && i is not (4 or 5) && transition.State.Alpha <= 0f && !transition.State.Sequence.IsNone)
            {
                viewer.TransitionSequence = sequence; continue;
            }
            if (!connection.IsNetReady || channel.NumOutRec >= 96)
            {
                if (!connection.IsNetReady) BudgetDeferrals++; else ReliableDeferrals++;
                return;
            }
            FOutBunch b = channel.BeginFunction(channel.Layout!.FindFunction(Animation)!, true);
            b.Writer.WriteIntPacked(viewer.WireEpoch); b.Writer.WriteIntPacked((uint)transition.Tick);
            b.Writer.WriteByte((byte)i); b.Writer.WriteIntPacked(transition.Revision);
            WriteChannel(b.Writer, transition.State);
            if (channel.SendFunction(b) < 0) return;
            viewer.Revisions[i] = transition.Revision; viewer.TransitionSequence = sequence; AnimationRecords++;
            AnimationPayloadBytes += (b.Writer.NumBits + 7) / 8;
            if (--limit == 0) return;
        }
    }

    private void Capture(SBasePawn pawn, Frame f)
    {
        f.Shock = _shock.Capture(pawn);
        f.Motion = new ProxyState { Location = pawn.Location, Rotation = pawn.Rotation, Velocity = pawn.Velocity, Aim = pawn.iDesiredYawPitch, View = pawn.iYawPitchFromView };
        f.Physics = pawn.Physics; f.Zone = pawn.ZoneConfig; f.Radius = pawn.CollisionRadius; f.Height = pawn.CollisionHeight;
        f.PrePivot = pawn.PrePivot; f.Crouched = pawn.bIsCrouched; f.Lying = pawn.bLyingOnGround; f.Sleeping = pawn.bSleeping; f.Hidden = pawn.bHidden; f.Health = pawn.Health;
        f.ReadyBoost = pawn.bReadyForShortLadder; f.ReadyHoist = pawn.bReadyForHoistClimb;
        f.Grabbable = pawn.bCanBeGrabbed; f.Terminable = pawn.bCanBeTerminated; f.StickyShocking = pawn.bStickyShocking;
        f.WakeProtected = !(pawn.Level.TimeSeconds - pawn.iLastWakeTime > OpenScct.Game.Combat.K.GrabWakeProtection);
        f.Weapon = pawn.WeaponLoaded; f.Ik = (byte)pawn.IK_Type; f.Btw = (byte)pawn.BTW; f.Pipe = (byte)pawn.PipHFire;
        f.MercVision = PawnVision.MercGlowMode(pawn);
        f.Attachments = NetworkPawnAttachments.Capture(pawn);
        f.Base = pawn.Base; f.Target = pawn.m_AttackTarget; f.Attacker = pawn.m_AttackedBy;
        f.UsedObject = pawn.UsedObject; f.Interaction = pawn.m_InteractionTarget;
        f.Released = pawn.m_PawnNoMoreGrabbed; f.Terminate = pawn.m_PawnToTerminate;
        f.Root = pawn.NetworkRootMotion.Capture();
        f.BaseCode = ReferenceCode(f.Base, _driver); f.TargetCode = ReferenceCode(f.Target, _driver);
        f.AttackerCode = ReferenceCode(f.Attacker, _driver); f.UsedCode = ReferenceCode(f.UsedObject, _driver);
        f.InteractionCode = ReferenceCode(f.Interaction, _driver); f.ReleasedCode = ReferenceCode(f.Released, _driver);
        f.TerminateCode = ReferenceCode(f.Terminate, _driver);
    }

    private static void ReceiveAnimation(Actor actor, FBitReader r, NetConnection connection)
    {
        uint epoch = r.ReadIntPacked(); long tick = r.ReadIntPacked(); int channel = r.ReadByte(); uint version = r.ReadIntPacked();
        if (version > ushort.MaxValue) { connection.Close("Malformed animation revision"); return; }
        ushort revision = (ushort)version;
        NetworkAnimChannel state = ReadChannel(r);
        if (r.IsError || actor is not SBasePawn pawn || channel >= PawnAnimation.ChannelCount || connection.Driver.World?.Level.GetService<PawnStateReplication>() is not { } stream) return;
        Track t = stream.Get(pawn);
        if (epoch < t.Epoch) return;
        if (epoch > t.Epoch) { t.Reset(epoch); pawn.ResetNetworkHistory(); stream.Resets++; }
        t.Channels[channel].Describe(revision, state, tick); stream.AnimationRecords++;
        stream.TransitionReceived?.Invoke(pawn, channel, state);
    }

    private static void ReceivePresentation(Actor actor, FBitReader r, NetConnection connection)
    {
        if (actor is not SBasePawn pawn || connection.Driver.World?.Level.GetService<PawnStateReplication>() is not { } stream) return;
        uint epoch = r.ReadIntPacked(); long tick = r.ReadIntPacked();
        uint sequence = r.ReadIntPacked();
        long baselineTick = r.ReadBit() ? tick - (long)r.ReadBits(BaselineAgeBits) : -1;
        Track track = stream.Get(pawn);
        bool accept = epoch >= track.Epoch && (epoch > track.Epoch || tick > track.Newest - History);
        if (epoch > track.Epoch) { track.Reset(epoch); pawn.ResetNetworkHistory(); stream.Resets++; }
        Frame? baseline = baselineTick < 0 ? null : track.Frames[Slot(baselineTick)];
        if (!accept || baseline is not null && (baseline.Tick != baselineTick || baseline.Epoch != epoch))
        {
            // Too late to be displayed (the baseline has left the ring), but the key itself did arrive.
            if (accept && !r.IsError) track.StateSequence = Math.Max(track.StateSequence, sequence);
            r.Skip(r.BitsLeft);
            return;
        }
        Frame frame = track.Frames[Slot(tick)];
        if (frame.Tick != tick) Array.Clear(frame.Revisions);
        frame.StateSequence = sequence;
        ReadBody(r, frame, baseline, connection, pawn, tick);
        if (r.IsError) return;
        frame.Tick = tick; frame.Epoch = epoch;
        if (tick >= track.Newest) track.ShockLocalReset = pawn.NetworkResetId;
        track.StateSequence = Math.Max(track.StateSequence, frame.StateSequence);
        track.Motion.Recover(tick, MeshAnchorMotion(frame));
        stream.PresentationRecordsReceived++;
    }

    private static void ReceiveSnapshot(Actor actor, FBitReader r, NetConnection connection)
    {
        if (actor is not SBasePawn pawn || connection.Driver.World?.Level.GetService<PawnStateReplication>() is not { } stream) return;
        Track t = stream.Get(pawn);
        ReadSnapshotHeader(r, t, connection, out uint epoch, out long tick, out long baselineTick);
        // One that was overtaken fills its place in the history. The server may use it as a baseline, since its packet
        // is acknowledged. Too old for the ring is too old for a baseline as well.
        Frame frame = t.Frames[Slot(tick)];
        bool accept = epoch > t.Epoch || epoch == t.Epoch && tick != t.Newest && tick > t.Newest - History && frame.Tick <= tick;
        if (!accept)
        {
            // Always consume a stale call: other calls may follow in the same actor bunch. A delta is always alone.
            if (baselineTick >= 0) r.Skip(r.BitsLeft);
            else ReadFrame(r, stream._discard, null, connection, pawn);
            return;
        }
        if (epoch > t.Epoch) { t.Reset(epoch); pawn.ResetNetworkHistory(); stream.Resets++; }
        Frame? baseline = baselineTick < 0 ? null : t.Frames[Slot(baselineTick)];
        if (baseline is not null && (baseline.Tick != baselineTick || baseline.Epoch != epoch))
        {
            // A baseline already overwritten makes this one too old to matter. One that never came cannot happen while
            // an acknowledgement means "taken in"; the next whole snapshot repairs it.
            if (baseline.Epoch != epoch || baseline.Tick < baselineTick) stream._driver.Guards.Count(NetGuard.SnapshotBaselineMissing);
            r.Skip(r.BitsLeft);
            return;
        }
        ReadFrame(r, frame, baseline, connection, pawn, t, tick);
        if (r.IsError) return;
        frame.Tick = tick; frame.Epoch = epoch;
        for (int i = 0; i < frame.Pose.Length; i++)
        {
            NetworkAnimChannel c = frame.Pose[i];
            t.Channels[i].Push(new Phase { Tick = tick, Revision = frame.Revisions[i], Frame = c.Frame, Rate = c.Rate, Alpha = c.Alpha, Tween = c.TweenWeight, Snapshot = true });
        }
        t.Motion.Recover(tick, MeshAnchorMotion(frame)); stream.SnapshotsReceived++;
        if (tick > t.Newest)
        {
            t.Newest = tick; t.ShockLocalReset = pawn.NetworkResetId;
            // Gameplay readers such as the disk-carrier radar use the last server velocity, not the delayed
            // presentation velocity. Keep this contract shared with the legacy proxy sample receiver.
            pawn.ReceivedVelocity = frame.Motion.Velocity;
        }
        else stream.LateSnapshots++;
        stream.SnapshotRead?.Invoke(pawn, tick);
    }

    public bool Tick(SBasePawn pawn, float deltaTime)
    {
        if (_tracks.TryGetValue(pawn, out Track? t) && t.UnseenTick >= 0 && RenderTimeFixed >= t.UnseenTick * NetTimeline.Fraction)
        {
            PutAway(pawn, t);
            return true;
        }
        if (t is null || t.Newest < 0 || RenderTimeFixed < 0)
        {
            pawn.NetworkPoseReady = false;
            return false;
        }
        Frame f = DisplayFrame(t, RenderTimeFixed);
        // Snapshots normally precede the reliable body key in the same send pass. Only a key still
        // missing when its state reaches display time is a gap, not that harmless receive ordering.
        bool stateGap = f.Tick * NetTimeline.Fraction <= RenderTimeFixed && f.StateSequence > t.StateSequence;
        if (stateGap && !t.StateGapActive) StateGaps++;
        t.StateGapActive = stateGap;
        if (!t.Ready)
        {
            // The newest clip of a busy pawn is always still on its way over a slow link, so any earlier pose will do.
            // After half a second any clip at all will do: a body that lacks one is better than an unseen player.
            bool any = ++t.Waited > PoseWaitTicks;
            t.Ready = Described(t, t.Frames[Slot(t.Newest)], any);
            for (int i = 0; i < History && !t.Ready; i++)
                t.Ready = t.Frames[i].Tick >= 0 && t.Frames[i].Tick * NetTimeline.Fraction <= RenderTimeFixed && Described(t, t.Frames[i], any);
        }
        pawn.NetworkPoseReady = t.Ready;
        t.Motion.Sample(RenderTimeFixed, MaxExtrapolationTicks, out ProxyState motion);
        motion.Location += t.Fade.Next(t.Motion, RenderTimeFixed, MaxExtrapolationTicks, motion.Location);
        // Interpolate the mesh anchor, then reconstruct the cylinder centre using the displayed stance.
        // Interpolating centre height while switching PrePivot discretely sinks/floats crouch transitions.
        motion.Location -= f.PrePivot;
        if (RenderTimeFixed > t.Newest * NetTimeline.Fraction) Underflows++;
        bool wasReplaying = pawn.XLevel.World.IsReplaying;
        pawn.XLevel.World.IsReplaying = true;
        try { ApplyPresentation(pawn, deltaTime, t, f, motion, RenderTimeFixed); }
        finally { pawn.XLevel.World.IsReplaying = wasReplaying; }
        // Snapshot proxies consume authored poses instead of replaying SA_DMG_ELECTRIC actions. Keep their
        // persistent visual side effects on the same sampled timeline, without replaying gameplay or notifies.
        if (!wasReplaying && !pawn.bDeleteMe && t.ElectricFxActive != pawn.bStickyShocking)
        {
            if (pawn.bStickyShocking) pawn.BeginStickySkin();
            else pawn.RestoreSkins();
            pawn.StickyShockSfx(pawn.bStickyShocking);
            t.ElectricFxActive = pawn.bStickyShocking;
        }
        return true;
    }

    /// <summary>
    /// The wake protection of another player's pawn (spy-grab.md rule 4, melee rule 5). A snapshot proxy shows the
    /// stand-up from sampled poses and never runs AnimateStandUp, so its iLastWakeTime stayed 0: the owner's grab and
    /// elbow tests passed on a merc the server still protected, and every press sent a request the server refused.
    /// The clocks of the two machines differ, so the server tells whether the protection runs and the wake time is
    /// put where this machine's tests give the same answer.
    /// </summary>
    private static void ApplyWakeProtection(SBasePawn pawn, bool wakeProtected)
    {
        int now = SvmMath.Trunc(pawn.Level.TimeSeconds);
        if (wakeProtected)
        {
            pawn.iLastWakeTime = now + 1;
        }
        else if (pawn.iLastWakeTime > now - WakeTimeLongPast)
        {
            pawn.iLastWakeTime = now - WakeTimeLongPast;
        }
    }

    /// <summary>Whole seconds ago that pass both wake tests (3.8 s for the grab, 4 s for the elbow) at any fraction of a second.</summary>
    private const int WakeTimeLongPast = 5;

    private void ApplyPresentation(SBasePawn pawn, float deltaTime, Track t, Frame f, in ProxyState motion, long time,
        bool presentationOnly = true)
    {
        ResolveReferences(f, _driver);
        pawn.NetworkUnseen = false;
        pawn.Physics = f.Physics; pawn.bIsCrouched = f.Crouched; pawn.bLyingOnGround = f.Lying; pawn.Health = f.Health;
        pawn.bSleeping = f.Sleeping; pawn.bHidden = f.Hidden;
        pawn.bReadyForShortLadder = f.ReadyBoost; pawn.bReadyForHoistClimb = f.ReadyHoist;
        pawn.bCanBeGrabbed = f.Grabbable; pawn.bCanBeTerminated = f.Terminable; pawn.bStickyShocking = f.StickyShocking;
        ApplyWakeProtection(pawn, f.WakeProtected);
        pawn.ZoneConfig = pawn.ZoneConfigForClient = f.Zone; pawn.PrePivot = f.PrePivot;
        MovementNatives.SetCollisionSize(pawn, f.Radius, f.Height);
        MovementNatives.FarMoveActor(pawn, motion.Location); pawn.Rotation = motion.Rotation;
        pawn.Velocity = motion.Velocity; pawn.Acceleration = motion.Velocity.SafeNormal();
        pawn.iDesiredYawPitch = motion.Aim; pawn.iYawPitchFromView = motion.View;
        pawn.WeaponLoaded = f.Weapon; pawn.IK_Type = (IK_Type_)f.Ik;
        // Snapshot proxies consume authored poses without replaying goggle actions/notifies. Restore their
        // persistent lens colour on the same sampled timeline, including the first baseline for a late joiner.
        PawnVision.RestoreMercGlow(pawn, f.MercVision);
        pawn.NetworkAttachments = f.Attachments;
        pawn.BTW = (BTW_)f.Btw; pawn.PipHFire = (PipHFire_)f.Pipe;
        pawn.SetBase(f.Base, bNotifyActor: false); pawn.m_AttackTarget = f.Target; pawn.m_AttackedBy = f.Attacker;
        pawn.UsedObject = f.UsedObject; pawn.m_InteractionTarget = f.Interaction;
        pawn.m_PawnNoMoreGrabbed = f.Released; pawn.m_PawnToTerminate = f.Terminate;
        pawn.NetworkRootMotion.Restore(f.Root); pawn.iLockRootMotionType = f.Root.LockType;
        pawn.PawnAnim.Aim.Update(deltaTime);
        PawnMovementAnimation.TurnHead(pawn, deltaTime);
        for (int i = 0; i < PawnAnimation.ChannelCount; i++)
        {
            // Motion reports zero velocity after the extrapolation limit. Keep the last authoritative speed for
            // phase prediction, otherwise a speed-scaled clip jumps backward when the held body stops reporting it.
            if (t.Channels[i].Sample(time, f.Motion.Velocity.Size(), pawn, out NetworkAnimChannel state)) state.Apply(pawn, i, presentationOnly);
            else MissingDescriptors++;
        }
        Name forward = t.Channels[5].SequenceAt(time), run = t.Channels[4].SequenceAt(time);
        if (!forward.IsNone) pawn.ForwardAnim = forward;
        if (!run.IsNone) pawn.RunAnim = run;
        pawn.PawnAnim.Owner = pawn; pawn.OldRotYaw = pawn.Rotation.Yaw;
        ZoneRegions.SetActorZone(pawn);
    }

    /// <summary>Longest a copy waits, undrawn, for all the clips of one pose, in ticks.</summary>
    private const int PoseWaitTicks = 30;

    /// <summary>Whether every clip this frame plays has arrived, or with <paramref name="any"/> one that shows. A frame that came without its pose names none.</summary>
    private static bool Described(Track track, Frame frame, bool any)
    {
        bool shows = false, all = true, none = true;
        for (int i = 0; i < frame.Revisions.Length; i++)
        {
            if (frame.Revisions[i] == 0) continue;
            none = false;
            // The base channel fills the whole body whatever its alpha says.
            if (track.Channels[i].HasDescriptor(frame.Revisions[i])) shows |= i == 0 || frame.Pose[i].Alpha > 0f;
            else all = false;
        }
        return !none && (all || (any && shows));
    }

    private static Frame DisplayFrame(Track track, long time)
    {
        Frame? shown = null;
        foreach (Frame candidate in track.Frames)
            if (candidate.Tick >= 0 && candidate.Tick * NetTimeline.Fraction <= time &&
                (shown is null || candidate.Tick > shown.Tick)) shown = candidate;
        return shown ?? track.Frames[Slot(track.Newest)];
    }

    private static ProxyState MeshAnchorMotion(Frame frame)
    {
        ProxyState motion = frame.Motion;
        motion.Location += frame.PrePivot;
        return motion;
    }

    private static int Slot(long tick) => (int)(tick & (History - 1));
    private static void Vec(FBitWriter w, FVector v) { Scalar(w, v.X); Scalar(w, v.Y); Scalar(w, v.Z); }
    private static FVector Vec(FBitReader r) => new(Scalar(r), Scalar(r), Scalar(r));
    private static void Signed(FBitWriter w, int value) => w.WriteIntPacked((uint)((value << 1) ^ (value >> 31)));
    private static int Signed(FBitReader r) { uint value = r.ReadIntPacked(); return (int)(value >> 1) ^ -(int)(value & 1); }
    private static void Half(FBitWriter w, float f) => w.WriteUInt16(BitConverter.HalfToUInt16Bits((System.Half)f));
    private static float Half(FBitReader r) => (float)BitConverter.UInt16BitsToHalf(r.ReadUInt16());

    private static void DefaultShape(SBasePawn pawn, byte zone, out float radius, out float height, out FVector pivot)
    {
        (radius, height, pivot) = NetworkPawnShape.Defaults(pawn, zone);
    }

    private static uint ReferenceCode(Actor? actor, NetDriver driver)
    {
        if (actor is null || actor.bDeleteMe) return 0;
        int index = actor.bStatic || actor.bNoDelete ? driver.MapBinding.IndexOf(actor) : -1;
        return index >= 0 ? (uint)(index * 2 + 1) : (uint)actor.ActorId * 2u + 2u;
    }

    private static Actor? ResolveReference(uint code, NetDriver driver)
    {
        if (code == 0) return null;
        Actor? actor = (code & 1) != 0 ? driver.MapBinding.Get((int)((code - 1) / 2)) : driver.FindActorByNetGuid((code - 2) / 2);
        return actor is { bDeleteMe: false } ? actor : null;
    }

    private static void ResolveReferences(Frame frame, NetDriver driver)
    {
        frame.Base = ResolveReference(frame.BaseCode, driver);
        frame.Target = ResolveReference(frame.TargetCode, driver) as SBasePawn;
        frame.Attacker = ResolveReference(frame.AttackerCode, driver) as SBasePawn;
        frame.UsedObject = ResolveReference(frame.UsedCode, driver);
        frame.Interaction = ResolveReference(frame.InteractionCode, driver) as SBasePawn;
        frame.Released = ResolveReference(frame.ReleasedCode, driver) as SBasePawn;
        frame.Terminate = ResolveReference(frame.TerminateCode, driver) as SBasePawn;
    }

    private static void Unit(FBitWriter w, float value)
    {
        bool endpoint = value is 0f or 1f;
        w.WriteBit(endpoint);
        if (endpoint) w.WriteBit(value == 1f);
        else w.WriteQuantizedFloat(value, 0f, 1f, 8);
    }

    private static float Unit(FBitReader r) => r.ReadBit() ? r.ReadBit() ? 1f : 0f : r.ReadQuantizedFloat(0f, 1f, 8);

    private static void AimWord(FBitWriter w, int value, int bodyYaw)
    {
        uint yaw = (uint)value & 65535, pitch = (uint)value >> 16;
        bool sharedYaw = yaw == ((uint)bodyYaw & 65535);
        w.WriteBit(sharedYaw);
        if (!sharedYaw) { w.WriteBit(yaw != 0); if (yaw != 0) w.WriteBits(yaw, 16); }
        w.WriteBit(pitch != 0); if (pitch != 0) w.WriteBits(pitch, 16);
    }

    private static int AimWord(FBitReader r, int bodyYaw)
    {
        uint yaw = r.ReadBit() ? (uint)bodyYaw & 65535 : r.ReadBit() ? (uint)r.ReadBits(16) : 0;
        uint pitch = r.ReadBit() ? (uint)r.ReadBits(16) : 0;
        return (int)(yaw | (pitch << 16));
    }

    private static void SmallByte(FBitWriter w, byte value, int bits)
    {
        bool extended = value >= (1 << bits);
        w.WriteBit(extended);
        if (extended) w.WriteByte(value);
        else w.WriteBits(value, bits);
    }

    private static byte SmallByte(FBitReader r, int bits) => r.ReadBit() ? r.ReadByte() : (byte)r.ReadBits(bits);

    private static void WriteChannel(FBitWriter w, in NetworkAnimChannel c)
    {
        w.WriteBit(!c.Sequence.IsNone);
        if (c.Sequence.IsNone) return;
        w.WriteString(c.Sequence.ToString()); w.WriteInt32(c.Serial); WriteName(w, c.StartBone);
        Scalar(w, c.Frame); Scalar(w, c.Rate); Scalar(w, c.Alpha); Scalar(w, c.TweenRate); Scalar(w, c.TweenWeight);
        Scalar(w, c.BlendIn); Scalar(w, c.BlendOut); Scalar(w, c.BlendTarget); Scalar(w, c.BlendTimer);
        w.WriteBit(c.Loop); w.WriteBit(c.Backward); w.WriteBit(c.Mirror); w.WriteBit(c.GlobalPose); w.WriteBit(c.TimedBlend);
        w.WriteBit(c.NotifyIgnore);
        WriteName(w, c.QueuedSequence);
        if (!c.QueuedSequence.IsNone)
        { Scalar(w, c.QueuedRate); Scalar(w, c.QueuedTween); w.WriteBit(c.QueuedLoop); w.WriteBit(c.QueuedBackward); }
    }

    private static NetworkAnimChannel ReadChannel(FBitReader r)
    {
        if (!r.ReadBit()) return default;
        var channel = new NetworkAnimChannel
        {
            Sequence = r.ReadName(128), Serial = r.ReadInt32(), StartBone = ReadName(r),
            Frame = Scalar(r), Rate = Scalar(r), Alpha = Scalar(r), TweenRate = Scalar(r), TweenWeight = Scalar(r),
            BlendIn = Scalar(r), BlendOut = Scalar(r), BlendTarget = Scalar(r), BlendTimer = Scalar(r),
            Loop = r.ReadBit(), Backward = r.ReadBit(), Mirror = r.ReadBit(), GlobalPose = r.ReadBit(), TimedBlend = r.ReadBit(),
            NotifyIgnore = r.ReadBit(), QueuedSequence = ReadName(r),
        };
        if (!channel.QueuedSequence.IsNone)
        { channel.QueuedRate = Scalar(r); channel.QueuedTween = Scalar(r); channel.QueuedLoop = r.ReadBit(); channel.QueuedBackward = r.ReadBit(); }
        return channel;
    }

    private static void Scalar(FBitWriter w, float value)
    {
        uint kind = value == 0f ? 0u : value == 1f ? 1u : value == -1f ? 2u : 3u;
        w.WriteBits(kind, 2);
        if (kind == 3) w.WriteFloat(value);
    }
    private static float Scalar(FBitReader r) => r.ReadBits(2) switch { 0 => 0f, 1 => 1f, 2 => -1f, _ => r.ReadFloat() };
    private static void WriteName(FBitWriter w, Name name) { w.WriteBit(!name.IsNone); if (!name.IsNone) w.WriteString(name.ToString()); }
    private static Name ReadName(FBitReader r) => r.ReadBit() ? r.ReadName(128) : Name.None;
}
