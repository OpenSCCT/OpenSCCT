using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Animation;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Net;

namespace OpenScct.Server;

/// <summary>
/// The wire form of a pawn snapshot (docs/NETCODE.md, "Snapshot deltas"). A snapshot is whole, or holds the changes
/// against an earlier one the viewer acknowledged. Both forms carry the same quantised values: a field is left out only
/// when the viewer's copy of the baseline holds exactly what a whole snapshot would bring.
/// </summary>
public sealed partial class PawnStateReplication
{
    private const int BaselineAgeBits = 6;
    private const int EpochBits = 2;
    private const int VectorScale = NetQuantize.DefaultVectorScale;
    /// <summary>Everything, for teammates, spectators and recordings.</summary>
    private const byte WholeView = 0;
    /// <summary>What a living player gets of an enemy: alive or dead instead of the exact health.</summary>
    private const byte OpponentView = 1;

    /// <summary>One animation channel as its viewers decode it.</summary>
    private struct WireChannel
    {
        public ushort Frame;
        public ushort Rate;
        public float Alpha, Tween;
    }

    /// <summary>The snapshots of one viewer that may serve as a baseline, by the packet that carried them.</summary>
    private sealed class SnapshotBaselines
    {
        /// <summary>Oldest baseline of a snapshot, in ticks. The client keeps <see cref="History"/> ticks.</summary>
        public const int MaxAge = (1 << BaselineAgeBits) - 1;
        /// <summary>A reliable key can be resent for a while: its baseline must still be in the client's ring then.</summary>
        public const int MaxReliableAge = 40;
        /// <summary>A whole snapshot goes out this often, so a broken chain of deltas could never last.</summary>
        private const int WholeEvery = 120;
        private const int Size = 64;
        private readonly long[] _ticks = new long[Size];
        private readonly long[] _roots = new long[Size];
        private readonly ushort[] _packets = new ushort[Size];
        private long _count, _root, _whole;

        public SnapshotBaselines() => Clear();

        public void Clear() { _count = 0; _root = _whole = -1; }

        public bool WantsWhole(long tick) => _whole < 0 || tick - _whole >= WholeEvery;

        public void Sent(ushort packet, long tick, long baseline)
        {
            long root = tick;
            for (long i = _count - 1; baseline >= 0 && i >= Math.Max(0, _count - Size); i--)
                if (_ticks[i & (Size - 1)] == baseline) { root = _roots[i & (Size - 1)]; break; }
            if (baseline < 0) _whole = tick;
            long at = _count++ & (Size - 1);
            _ticks[at] = tick; _roots[at] = root; _packets[at] = packet;
        }

        /// <summary>The newest acknowledged snapshot before <paramref name="tick"/> of the newest acknowledged chain, or -1.</summary>
        public long Newest(NetConnection connection, long tick, int maxAge)
        {
            long found = -1;
            for (long i = _count - 1; i >= Math.Max(0, _count - Size); i--)
            {
                long at = i & (Size - 1);
                if (tick - _ticks[at] > maxAge) break;
                if (_ticks[at] >= tick || _roots[at] < _root || !connection.IsAcked(_packets[at])) continue;
                if (_roots[at] > _root) { _root = _roots[at]; found = _ticks[at]; }
                else if (found < 0) found = _ticks[at];
            }
            return found;
        }
    }

    private static Frame? BaselineFor(Track track, Viewer viewer, NetConnection connection, long tick, int maxAge)
    {
        long baseline = viewer.Baselines.Newest(connection, tick, maxAge);
        if (baseline < 0) return null;
        Frame frame = track.Frames[Slot(baseline)];
        return frame.Tick == baseline && frame.Epoch == track.Epoch ? frame : null;
    }

    // ---- the values as decoded ---------------------------------------------------------------------------------

    private static int Quantized(float value) => NetQuantize.QuantizeComponent(value, VectorScale);
    /// <summary>The number the client gets back from its decoded copy of <paramref name="value"/>.</summary>
    private static int Requantized(float value) => Quantized(NetQuantize.DequantizeComponent(Quantized(value), VectorScale));
    private static ushort FrameCode(float value) => (ushort)NetQuantize.QuantizeFloat(value, -1f, 1f, 16);
    private static float FrameOf(ushort code) => NetQuantize.DequantizeFloat(code, -1f, 1f, 16);
    private static ushort HalfCode(float value) => BitConverter.HalfToUInt16Bits((System.Half)value);
    private static float HalfOf(ushort code) => (float)BitConverter.UInt16BitsToHalf(code);
    private static float DecodedUnit(float value) => value is 0f or 1f ? value
        : NetQuantize.DequantizeFloat(NetQuantize.QuantizeFloat(value, 0f, 1f, 8), 0f, 1f, 8);
    private static float SpeedRate(float rate, FVector velocity) => rate < 0 ? Math.Max(0.3f, -rate * velocity.Size()) : rate;

    /// <summary>The frame a play that kept the baseline's pace has reached.</summary>
    private static ushort PredictedFrame(float baseline, float speedRate, int age)
    {
        if (baseline < 0f) return FrameCode(baseline);
        float frame = baseline + speedRate * (age * Sim.DeltaTime);
        return FrameCode(frame >= 1f ? frame - MathF.Floor(frame) : frame);
    }

    /// <summary>Works out what every viewer decodes for the channels of a newly recorded tick.</summary>
    private static void PrepareWire(Track track, Frame f)
    {
        uint active = 0;
        for (int i = 0; i < f.Pose.Length; i++)
            // The walk and run channels share the locomotion cycle even while one has zero weight. Retain their
            // phase for crossfades and traversal handoffs; other invisible channels need only their descriptors.
            if (!f.Pose[i].Sequence.IsNone && (i is 0 or 4 or 5 || f.Pose[i].Alpha > 0f)) active |= 1u << i;
        for (int offset = 1; offset <= PhaseRecoveryTicks; offset++)
        {
            Frame prior = track.Frames[Slot(f.Tick - offset)];
            if (prior.Tick != f.Tick - offset || prior.Epoch != f.Epoch) continue;
            for (int i = 0; i < prior.Pose.Length; i++)
                if (!prior.Pose[i].Sequence.IsNone && prior.Pose[i].Alpha > 0f && prior.Revisions[i] != f.Revisions[i])
                    active |= 1u << i;
        }
        f.Active = active; f.Shared = 0;
        int leader = -1;
        for (int i = 0; i < f.Pose.Length; i++)
        {
            ref NetworkAnimChannel c = ref f.Pose[i];
            ref WireChannel wire = ref f.Wire[i];
            wire.Frame = FrameCode(c.Frame); wire.Rate = HalfCode(c.Rate);
            wire.Alpha = DecodedUnit(c.Alpha); wire.Tween = DecodedUnit(c.TweenWeight);
            if ((active & (1u << i)) == 0) continue;
            // Channels of one cycle carry their phase once. The base channel's may differ by less than a step.
            if (leader >= 0 && wire.Rate == f.Wire[leader].Rate && (wire.Frame == f.Wire[leader].Frame ||
                (leader == 0 && Math.Abs(c.Frame - f.Pose[0].Frame) < 0.00001f)))
            {
                f.Shared |= 1u << i; wire.Frame = f.Wire[leader].Frame;
            }
            else leader = i;
        }
    }

    // ---- headers ------------------------------------------------------------------------------------------------

    private static void WriteFrame(FBitWriter w, Frame f, Frame? b, bool reliable, uint epoch, Track track, SBasePawn pawn, byte view)
    {
        w.WriteBit(b is not null);
        if (b is null) { w.WriteIntPacked(epoch); w.WriteIntPacked((uint)f.Tick); }
        else
        {
            w.WriteBits(epoch & ((1u << EpochBits) - 1), EpochBits);
            // An unreliable copy is read next to its packet's own tick; a resent reliable one can be much later.
            w.WriteBit(reliable);
            if (reliable) w.WriteIntPacked((uint)f.Tick); else w.WriteByte((byte)f.Tick);
            w.WriteBits((uint)(f.Tick - b.Tick), BaselineAgeBits);
        }
        if (b is null) w.WriteIntPacked(f.StateSequence);
        else
        {
            w.WriteBit(f.StateSequence != b.StateSequence);
            if (f.StateSequence != b.StateSequence) w.WriteIntPacked(f.StateSequence - b.StateSequence);
        }
        WriteBody(w, f, b, pawn, view);
        WriteChannels(w, f, b, track);
    }

    private static void ReadSnapshotHeader(FBitReader r, Track track, NetConnection connection, out uint epoch, out long tick, out long baseline)
    {
        baseline = -1;
        if (!r.ReadBit()) { epoch = r.ReadIntPacked(); tick = r.ReadIntPacked(); return; }
        uint low = (uint)r.ReadBits(EpochBits);
        // The viewer had acknowledged this epoch, so only its own newer one can differ: a stale delta.
        epoch = (track.Epoch & ((1u << EpochBits) - 1)) == low ? track.Epoch : 0;
        long near = connection.Driver.ReceivingTick;
        tick = r.ReadBit() ? r.ReadIntPacked() : near + (sbyte)(byte)(r.ReadByte() - near);
        baseline = Math.Max(0, tick - (long)r.ReadBits(BaselineAgeBits));
    }

    private static void WritePresentation(FBitWriter w, Frame f, Frame? b, uint epoch, SBasePawn pawn, byte view)
    {
        w.WriteIntPacked(epoch); w.WriteIntPacked((uint)f.Tick); w.WriteIntPacked(f.StateSequence);
        w.WriteBit(b is not null);
        if (b is not null) w.WriteBits((uint)(f.Tick - b.Tick), BaselineAgeBits);
        WriteBody(w, f, b, pawn, view);
    }

    // ---- the body -----------------------------------------------------------------------------------------------

    private static void WriteBody(FBitWriter w, Frame f, Frame? b, SBasePawn pawn, byte view)
    {
        int start = w.NumBits;
        if (b is not null) w.WriteBit(true);
        bool changed = WriteMotion(w, f, b);
        changed |= WriteStatus(w, f, b, pawn, view);
        changed |= WriteShock(w, f, b);
        changed |= WriteReferences(w, f, b, view);
        changed |= WriteRoot(w, f, b);
        if (b is null || changed) return;
        w.Rewind(start); w.WriteBit(false);
    }

    private static void ReadBody(FBitReader r, Frame f, Frame? b, NetConnection map, SBasePawn pawn, long tick)
    {
        bool changed = b is null || r.ReadBit();
        ReadMotion(r, f, b, changed, tick);
        ReadStatus(r, f, b, changed, pawn);
        ReadShock(r, f, b, changed, tick);
        ReadReferences(r, f, b, changed);
        ResolveReferences(f, map.Driver);
        ReadRoot(r, f, b, changed);
    }

    private static bool WriteMotion(FBitWriter w, Frame f, Frame? b)
    {
        ProxyState m = f.Motion;
        if (b is null)
        {
            w.WritePackedVector(m.Location); w.WritePackedVector(m.Velocity); w.WriteCompressedRotator(m.Rotation);
            AimWord(w, m.Aim, m.Rotation.Yaw);
            w.WriteBit(m.View == m.Aim);
            if (m.View != m.Aim) AimWord(w, m.View, m.Rotation.Yaw);
            return true;
        }
        ProxyState o = b.Motion;
        int age = (int)(f.Tick - b.Tick);
        int vx = Requantized(o.Velocity.X), vy = Requantized(o.Velocity.Y), vz = Requantized(o.Velocity.Z);
        bool changed = VectorDelta(w, m.Location, Carried(o.Location.X, vx, age), Carried(o.Location.Y, vy, age), Carried(o.Location.Z, vz, age));
        changed |= VectorDelta(w, m.Velocity, vx, vy, vz);
        changed |= AxisDelta(w, m.Rotation.Yaw, o.Rotation.Yaw);
        bool tilted = ((m.Rotation.Pitch ^ o.Rotation.Pitch) & 65535) != 0 || ((m.Rotation.Roll ^ o.Rotation.Roll) & 65535) != 0;
        w.WriteBit(tilted);
        if (tilted) { AxisDelta(w, m.Rotation.Pitch, o.Rotation.Pitch); AxisDelta(w, m.Rotation.Roll, o.Rotation.Roll); }
        changed |= tilted | AimDelta(w, m.Aim, o.Aim, m.Rotation.Yaw, o.Rotation.Yaw);
        bool viewIsAim = m.View == m.Aim;
        w.WriteBit(viewIsAim);
        if (!viewIsAim) changed |= AimDelta(w, m.View, o.View, m.Rotation.Yaw, o.Rotation.Yaw);
        return changed || viewIsAim != (o.View == o.Aim);
    }

    private static void ReadMotion(FBitReader r, Frame f, Frame? b, bool changed, long tick)
    {
        if (b is null)
        {
            f.Motion = new ProxyState { Location = r.ReadPackedVector(), Velocity = r.ReadPackedVector(), Rotation = r.ReadCompressedRotator() };
            f.Motion.Aim = AimWord(r, f.Motion.Rotation.Yaw);
            f.Motion.View = r.ReadBit() ? f.Motion.Aim : AimWord(r, f.Motion.Rotation.Yaw);
            return;
        }
        ProxyState o = b.Motion, m = default;
        int age = (int)(tick - b.Tick);
        int vx = Quantized(o.Velocity.X), vy = Quantized(o.Velocity.Y), vz = Quantized(o.Velocity.Z);
        int x = Carried(o.Location.X, vx, age), y = Carried(o.Location.Y, vy, age), z = Carried(o.Location.Z, vz, age);
        if (!changed)
        {
            m = o; m.Location = NetQuantize.DequantizeVector(x, y, z, VectorScale);
            // The aim follows the body's yaw where it did; nothing turned, so the words are the same.
            f.Motion = m;
            return;
        }
        m.Location = VectorDelta(r, x, y, z);
        m.Velocity = VectorDelta(r, vx, vy, vz);
        int yaw = AxisDelta(r, o.Rotation.Yaw), pitch = o.Rotation.Pitch, roll = o.Rotation.Roll;
        if (r.ReadBit()) { pitch = AxisDelta(r, pitch); roll = AxisDelta(r, roll); }
        m.Rotation = new FRotator(pitch, yaw, roll);
        m.Aim = AimDelta(r, o.Aim, yaw, o.Rotation.Yaw);
        m.View = r.ReadBit() ? m.Aim : AimDelta(r, o.View, yaw, o.Rotation.Yaw);
        f.Motion = m;
    }

    /// <summary>A baseline component moved on by its velocity (both in wire steps), in whole numbers.</summary>
    private static int Carried(float component, int velocity, int age) => Requantized(component) + (int)((long)velocity * age / Sim.Hz);

    private static bool VectorDelta(FBitWriter w, FVector value, int px, int py, int pz)
    {
        int x = Quantized(value.X), y = Quantized(value.Y), z = Quantized(value.Z);
        long dx = (long)x - px, dy = (long)y - py, dz = (long)z - pz;
        bool changed = (dx | dy | dz) != 0;
        w.WriteBit(changed);
        if (!changed) return false;
        long most = Math.Max(Math.Abs(dx), Math.Max(Math.Abs(dy), Math.Abs(dz)));
        bool near = most < 1 << 15;
        w.WriteBit(near);
        if (!near) { w.WritePackedVector(x, y, z); return true; }
        int bits = 1 + System.Numerics.BitOperations.Log2((uint)most);
        w.WriteBits((uint)bits - 1, 4);
        w.WriteBit((dx | dy) != 0); w.WriteBit(dz != 0);
        if ((dx | dy) != 0) { SignedBits(w, (int)dx, bits); SignedBits(w, (int)dy, bits); }
        if (dz != 0) SignedBits(w, (int)dz, bits);
        return true;
    }

    private static FVector VectorDelta(FBitReader r, int px, int py, int pz)
    {
        if (!r.ReadBit()) return NetQuantize.DequantizeVector(px, py, pz, VectorScale);
        if (!r.ReadBit()) return r.ReadPackedVector();
        int bits = (int)r.ReadBits(4) + 1;
        bool level = r.ReadBit(), height = r.ReadBit();
        if (level) { px += SignedBits(r, bits); py += SignedBits(r, bits); }
        if (height) pz += SignedBits(r, bits);
        return NetQuantize.DequantizeVector(px, py, pz, VectorScale);
    }

    /// <summary>A sign and <paramref name="bits"/> bits of size.</summary>
    private static void SignedBits(FBitWriter w, int value, int bits) { w.WriteBit(value < 0); w.WriteBits((uint)Math.Abs(value), bits); }
    private static int SignedBits(FBitReader r, int bits) { bool negative = r.ReadBit(); int size = (int)r.ReadBits(bits); return negative ? -size : size; }

    /// <summary>A 16-bit angle or phase against its earlier value: the same, a small step, or in full.</summary>
    private static bool AxisDelta(FBitWriter w, int value, int old, int smallBits = 9)
    {
        short step = (short)(value - old);
        w.WriteBit(step != 0);
        if (step == 0) return false;
        bool small = Math.Abs((int)step) < 1 << smallBits;
        w.WriteBit(small);
        if (small) SignedBits(w, step, smallBits); else w.WriteUInt16((ushort)value);
        return true;
    }

    private static int AxisDelta(FBitReader r, int old, int smallBits = 9) => !r.ReadBit() ? old & 65535 :
        r.ReadBit() ? (old + SignedBits(r, smallBits)) & 65535 : r.ReadUInt16();

    private static bool AimDelta(FBitWriter w, int value, int old, int bodyYaw, int oldBodyYaw)
    {
        bool follows = ((value ^ bodyYaw) & 65535) == 0;
        w.WriteBit(follows);
        bool changed = follows != (((old ^ oldBodyYaw) & 65535) == 0);
        if (!follows) changed |= AxisDelta(w, value, old);
        return changed | AxisDelta(w, value >> 16, old >> 16);
    }

    private static int AimDelta(FBitReader r, int old, int bodyYaw, int oldBodyYaw)
    {
        int yaw = r.ReadBit() ? bodyYaw & 65535 : AxisDelta(r, old);
        return yaw | (AxisDelta(r, old >> 16) << 16);
    }

    private static int ShownHealth(int health, byte view) => view != OpponentView ? health : health > 0 ? 100 : 0;

    /// <summary>Which camera of the network an enemy looks through shows on its lamp and beam. The rest of what he uses does not.</summary>
    private static uint ShownUse(Frame f, byte view) => view != OpponentView || f.UsedObject is SCamNetwork ? f.UsedCode : 0;
    private static uint ShownInteraction(Frame f, byte view) => view != OpponentView ? f.InteractionCode : 0;

    private static bool WriteStatus(FBitWriter w, Frame f, Frame? b, SBasePawn pawn, byte view)
    {
        int health = ShownHealth(f.Health, view);
        // Offering a boost is a question to teammates only.
        bool boost = f.ReadyBoost && view != OpponentView, hoist = f.ReadyHoist && view != OpponentView;
        if (b is not null)
        {
            bool changed = f.Physics != b.Physics || f.Zone != b.Zone || f.Radius != b.Radius || f.Height != b.Height || f.PrePivot != b.PrePivot ||
                f.Crouched != b.Crouched || f.Lying != b.Lying || f.Sleeping != b.Sleeping || f.Hidden != b.Hidden ||
                (view != OpponentView && (f.ReadyBoost != b.ReadyBoost || f.ReadyHoist != b.ReadyHoist)) || f.Grabbable != b.Grabbable || f.Terminable != b.Terminable ||
                f.StickyShocking != b.StickyShocking || f.WakeProtected != b.WakeProtected || health != ShownHealth(b.Health, view) ||
                f.Weapon != b.Weapon || f.Ik != b.Ik || f.Btw != b.Btw || f.Pipe != b.Pipe || f.MercVision != b.MercVision || f.Attachments != b.Attachments;
            w.WriteBit(changed);
            if (!changed) return false;
        }
        SmallByte(w, (byte)f.Physics, 5); SmallByte(w, f.Zone, 2);
        DefaultShape(pawn, f.Zone, out float radius, out float height, out FVector prePivot);
        bool authoredShape = f.Radius != radius || f.Height != height || f.PrePivot != prePivot;
        w.WriteBit(authoredShape);
        if (authoredShape)
        {
            Half(w, f.Radius); Half(w, f.Height);
            uint pivot = (f.PrePivot.X != 0 ? 1u : 0u) | (f.PrePivot.Y != 0 ? 2u : 0u) | (f.PrePivot.Z != 0 ? 4u : 0u);
            w.WriteBits(pivot, 3);
            if ((pivot & 1) != 0) w.WriteFloat(f.PrePivot.X);
            if ((pivot & 2) != 0) w.WriteFloat(f.PrePivot.Y);
            if ((pivot & 4) != 0) w.WriteFloat(f.PrePivot.Z);
        }
        w.WriteBit(f.Crouched); w.WriteBit(f.Lying); w.WriteBit(f.Sleeping); w.WriteBit(f.Hidden);
        w.WriteBit(boost); w.WriteBit(hoist);
        w.WriteBit(f.Grabbable); w.WriteBit(f.Terminable); w.WriteBit(f.StickyShocking); w.WriteBit(f.WakeProtected);
        w.WriteBit(health != 100);
        if (health != 100) Signed(w, health);
        SmallByte(w, f.Weapon, 2); SmallByte(w, f.Ik, 3); SmallByte(w, f.Btw, 4); SmallByte(w, f.Pipe, 3);
        w.WriteBits(f.MercVision, 2);
        SmallByte(w, f.Attachments.ActiveSlot, 1);
        w.WriteBit(f.Attachments.WeaponInHand.HasValue);
        if (f.Attachments.WeaponInHand is { } inHand) w.WriteBit(inHand);
        return true;
    }

    private static void ReadStatus(FBitReader r, Frame f, Frame? b, bool changed, SBasePawn pawn)
    {
        if (b is not null && !(changed && r.ReadBit()))
        {
            f.Physics = b.Physics; f.Zone = b.Zone; f.Radius = b.Radius; f.Height = b.Height; f.PrePivot = b.PrePivot;
            f.Crouched = b.Crouched; f.Lying = b.Lying; f.Sleeping = b.Sleeping; f.Hidden = b.Hidden;
            f.ReadyBoost = b.ReadyBoost; f.ReadyHoist = b.ReadyHoist; f.Grabbable = b.Grabbable; f.Terminable = b.Terminable;
            f.StickyShocking = b.StickyShocking; f.WakeProtected = b.WakeProtected; f.Health = b.Health;
            f.Weapon = b.Weapon; f.Ik = b.Ik; f.Btw = b.Btw; f.Pipe = b.Pipe; f.MercVision = b.MercVision; f.Attachments = b.Attachments;
            return;
        }
        f.Physics = (EPhysics)SmallByte(r, 5); f.Zone = SmallByte(r, 2);
        if (r.ReadBit())
        {
            f.Radius = Half(r); f.Height = Half(r);
            uint pivot = (uint)r.ReadBits(3);
            f.PrePivot = new FVector((pivot & 1) != 0 ? r.ReadFloat() : 0f,
                (pivot & 2) != 0 ? r.ReadFloat() : 0f, (pivot & 4) != 0 ? r.ReadFloat() : 0f);
        }
        else DefaultShape(pawn, f.Zone, out f.Radius, out f.Height, out f.PrePivot);
        f.Crouched = r.ReadBit(); f.Lying = r.ReadBit(); f.Sleeping = r.ReadBit(); f.Hidden = r.ReadBit();
        f.ReadyBoost = r.ReadBit(); f.ReadyHoist = r.ReadBit();
        f.Grabbable = r.ReadBit(); f.Terminable = r.ReadBit(); f.StickyShocking = r.ReadBit(); f.WakeProtected = r.ReadBit();
        f.Health = r.ReadBit() ? Signed(r) : 100;
        f.Weapon = SmallByte(r, 2); f.Ik = SmallByte(r, 3); f.Btw = SmallByte(r, 4); f.Pipe = SmallByte(r, 3);
        f.MercVision = (byte)r.ReadBits(2);
        byte activeSlot = SmallByte(r, 1);
        f.Attachments = new NetworkPawnAttachments(activeSlot, r.ReadBit() ? r.ReadBit() : null);
    }

    /// <summary>A running immunity timer re-anchors its game clock every tick; the rest of it stays.</summary>
    private static bool WriteShock(FBitWriter w, Frame f, Frame? b)
    {
        MercShockSample s = f.Shock;
        if (b is null) { s.Write(w); return true; }
        MercShockSample o = b.Shock;
        bool same = s.State.TimerBlocked == o.State.TimerBlocked && s.State.StateProtected == o.State.StateProtected &&
            (!s.State.TimerBlocked || (s.State == o.State && s.Seconds == o.Seconds && s.Step == o.Step));
        w.WriteBit(!same);
        if (same) return false;
        bool running = s.State.TimerBlocked && s.State == o.State;
        w.WriteBit(running);
        if (!running) { s.Write(w); return true; }
        w.WriteFloat(s.Seconds);
        w.WriteBit(s.Step != o.Step);
        if (s.Step != o.Step) w.WriteFloat(s.Step);
        return true;
    }

    private static void ReadShock(FBitReader r, Frame f, Frame? b, bool changed, long tick)
    {
        if (b is null) { f.Shock = MercShockSample.Read(r, tick); return; }
        if (!changed || !r.ReadBit()) { f.Shock = b.Shock with { Tick = tick }; return; }
        if (!r.ReadBit()) { f.Shock = MercShockSample.Read(r, tick); return; }
        float seconds = r.ReadFloat(), step = r.ReadBit() ? r.ReadFloat() : b.Shock.Step;
        if (!float.IsFinite(seconds) || !float.IsFinite(step) || step < 0f) { r.SetError(); return; }
        f.Shock = b.Shock with { Tick = tick, Seconds = seconds, Step = step };
    }

    private static bool WriteReferences(FBitWriter w, Frame f, Frame? b, byte view)
    {
        uint used = ShownUse(f, view), interaction = ShownInteraction(f, view);
        if (b is not null)
        {
            bool changed = f.BaseCode != b.BaseCode || f.TargetCode != b.TargetCode || f.AttackerCode != b.AttackerCode || used != ShownUse(b, view) ||
                interaction != ShownInteraction(b, view) || f.ReleasedCode != b.ReleasedCode || f.TerminateCode != b.TerminateCode;
            w.WriteBit(changed);
            if (!changed) return false;
        }
        Reference(w, f.BaseCode); Reference(w, f.TargetCode); Reference(w, f.AttackerCode); Reference(w, used);
        Reference(w, interaction); Reference(w, f.ReleasedCode); Reference(w, f.TerminateCode);
        return true;
    }

    private static void ReadReferences(FBitReader r, Frame f, Frame? b, bool changed)
    {
        if (b is not null && !(changed && r.ReadBit()))
        {
            f.BaseCode = b.BaseCode; f.TargetCode = b.TargetCode; f.AttackerCode = b.AttackerCode; f.UsedCode = b.UsedCode;
            f.InteractionCode = b.InteractionCode; f.ReleasedCode = b.ReleasedCode; f.TerminateCode = b.TerminateCode;
            return;
        }
        f.BaseCode = Reference(r); f.TargetCode = Reference(r); f.AttackerCode = Reference(r); f.UsedCode = Reference(r);
        f.InteractionCode = Reference(r); f.ReleasedCode = Reference(r); f.TerminateCode = Reference(r);
    }

    private static void Reference(FBitWriter w, uint code) { w.WriteBit(code != 0); if (code != 0) w.WriteIntPacked(code); }
    private static uint Reference(FBitReader r) => r.ReadBit() ? r.ReadIntPacked() : 0;

    private static bool WriteRoot(FBitWriter w, Frame f, Frame? b)
    {
        PawnRootMotion.State s = f.Root;
        if (b is not null)
        {
            PawnRootMotion.State o = b.Root;
            bool changed = s.LockType != o.LockType || (s.LockType != 0 && s != o);
            w.WriteBit(changed);
            if (!changed) return false;
        }
        SmallByte(w, (byte)s.LockType, 2);
        if (s.LockType == 0) return true;
        if (b is not null)
        {
            // The lock itself holds for a whole action while the root it follows moves on.
            bool held = s.LockType == b.Root.LockType && s.LockedRoot == b.Root.LockedRoot && s.LockYaw == b.Root.LockYaw && s.Serial == b.Root.Serial;
            w.WriteBit(held);
            if (held) { Vec(w, s.LastRoot); Scalar(w, s.LastYaw); Signed(w, s.Carried); return true; }
        }
        Vec(w, s.LockedRoot); Vec(w, s.LastRoot); Scalar(w, s.LastYaw);
        Signed(w, s.LockYaw); Signed(w, s.Carried); Signed(w, s.Serial);
        return true;
    }

    private static void ReadRoot(FBitReader r, Frame f, Frame? b, bool changed)
    {
        if (b is not null && !(changed && r.ReadBit())) { f.Root = b.Root; return; }
        int type = SmallByte(r, 2);
        if (type == 0) f.Root = default;
        else if (b is not null && r.ReadBit())
            f.Root = b.Root with { LastRoot = Vec(r), LastYaw = Scalar(r), Carried = Signed(r) };
        else f.Root = new PawnRootMotion.State(type, Vec(r), Vec(r), Scalar(r), Signed(r), Signed(r), Signed(r));
    }

    // ---- the animation channels ----------------------------------------------------------------------------------

    private static void WriteChannels(FBitWriter w, Frame f, Frame? b, Track track)
    {
        int recovered = 0;
        for (int offset = 1; offset <= PhaseRecoveryTicks; offset++)
        {
            Frame prior = track.Frames[Slot(f.Tick - offset)];
            if (prior.Tick != f.Tick - offset || prior.Epoch != f.Epoch) break;
            recovered++;
        }
        w.WriteBit(recovered == PhaseRecoveryTicks);
        if (recovered != PhaseRecoveryTicks) w.WriteBits((uint)recovered, 2);
        if (b is not null) w.WriteBit(f.Active != b.Active);
        if (b is null || f.Active != b.Active) w.WriteIntPacked(f.Active);
        FVector velocity = NetQuantize.RoundTripVector(f.Motion.Velocity);
        int leader = -1;
        for (int i = 0; i < f.Pose.Length; i++)
        {
            if ((f.Active & (1u << i)) == 0) continue;
            ref WireChannel c = ref f.Wire[i];
            bool known = b is not null && (b.Active & (1u << i)) != 0;
            bool sameRevision = known && f.Revisions[i] == b!.Revisions[i];
            if (known)
            {
                bool same = sameRevision && c.Alpha == b!.Wire[i].Alpha && c.Tween == b.Wire[i].Tween;
                w.WriteBit(same);
                if (!same)
                {
                    w.WriteBit(sameRevision);
                    if (!sameRevision) w.WriteIntPacked((ushort)(f.Revisions[i] - b!.Revisions[i]));
                    Unit(w, f.Pose[i].Alpha); Unit(w, f.Pose[i].TweenWeight);
                }
            }
            else { w.WriteIntPacked(f.Revisions[i]); Unit(w, f.Pose[i].Alpha); Unit(w, f.Pose[i].TweenWeight); }

            bool shared = (f.Shared & (1u << i)) != 0;
            if (leader >= 0) w.WriteBit(shared);
            if (!shared)
            {
                if (known) w.WriteBit(c.Rate == b!.Wire[i].Rate);
                if (!known || c.Rate != b!.Wire[i].Rate) w.WriteUInt16(c.Rate);
                if (sameRevision)
                    AxisDelta(w, c.Frame, PredictedFrame(FrameOf(b!.Wire[i].Frame), SpeedRate(HalfOf(c.Rate), velocity), (int)(f.Tick - b.Tick)), RecoverySmallBits);
                else w.WriteUInt16(c.Frame);
            }
            WritePhaseRecovery(w, track, f, i, shared ? leader : -1, recovered, velocity);
            if (!shared) leader = i;
        }
    }

    private const int RecoverySmallBits = 6;

    /// <summary>What the four ticks before a snapshot need besides the snapshot itself.</summary>
    private struct Recovery
    {
        public uint Changed;
        /// <summary>Two bits a tick: the snapshot's frame, the nearer tick's, one step before it, or its own.</summary>
        public uint Phases;
        /// <summary>Some changed tick differs in more than its frame.</summary>
        public bool Attributes;
    }

    private static Recovery Recover(Track track, Frame current, int channel)
    {
        Recovery result = default;
        NetworkAnimChannel c = current.Pose[channel];
        float rate = SpeedRate(c.Rate, current.Motion.Velocity);
        float nearer = c.Frame;
        for (int offset = 1; offset <= PhaseRecoveryTicks; offset++)
        {
            Frame prior = track.Frames[Slot(current.Tick - offset)];
            if (prior.Tick != current.Tick - offset || prior.Epoch != current.Epoch) break;
            NetworkAnimChannel p = prior.Pose[channel];
            float expected = c.Frame - offset * Sim.DeltaTime * (c.Frame < 0 ? c.TweenRate : rate);
            bool attributes = prior.Revisions[channel] != current.Revisions[channel] || Math.Abs(c.Rate - p.Rate) > 0.0005f ||
                Math.Abs(c.Alpha - p.Alpha) > 0.0005f || Math.Abs(c.TweenWeight - p.TweenWeight) > 0.0005f;
            if (attributes || c.Frame < 0 || p.Frame < 0 || Math.Abs(expected - p.Frame) > 0.0005f)
            {
                result.Changed |= 1u << (offset - 1);
                result.Attributes |= attributes;
                // Burst input processing often holds several adjacent host ticks at the same phase. Preserve the
                // samples while encoding that hold, or their common linear step, once rather than four full floats.
                float stepped = nearer - Sim.DeltaTime * (nearer < 0 ? c.TweenRate : rate);
                uint phase = Math.Abs(p.Frame - c.Frame) < 0.00005f ? 0u :
                    Math.Abs(p.Frame - nearer) < 0.00005f ? 1u :
                    c.Frame >= 0 && nearer >= 0 && Math.Abs(p.Frame - stepped) < 0.00005f ? 2u : 3u;
                result.Phases |= phase << (2 * (offset - 1));
            }
            nearer = p.Frame;
        }
        return result;
    }

    private static void WritePhaseRecovery(FBitWriter w, Track track, Frame current, int channel, int leader, int recovered, FVector velocity)
    {
        Recovery recovery = Recover(track, current, channel);
        if (leader >= 0)
        {
            // Channels of one cycle went through the same ticks. Say so once instead of repeating them.
            Recovery other = Recover(track, current, leader);
            bool same = !recovery.Attributes && !other.Attributes && recovery.Changed == other.Changed && recovery.Phases == other.Phases;
            for (int offset = 1; same && offset <= recovered; offset++)
                if ((recovery.Changed & (1u << (offset - 1))) != 0 && ((recovery.Phases >> (2 * (offset - 1))) & 3) == 3)
                {
                    Frame prior = track.Frames[Slot(current.Tick - offset)];
                    same = FrameCode(prior.Pose[channel].Frame) == FrameCode(prior.Pose[leader].Frame);
                }
            w.WriteBit(same);
            if (same) return;
        }
        w.WriteBit(recovery.Changed != 0);
        if (recovery.Changed == 0) return;
        w.WriteBits(recovery.Changed, PhaseRecoveryTicks);
        w.WriteBit(recovery.Attributes);
        NetworkAnimChannel c = current.Pose[channel];
        // Follow the reader's own decoded frames: a frame of its own is sent as the step from where they lead.
        float shown = FrameOf(current.Wire[channel].Frame), rate = SpeedRate(HalfOf(current.Wire[channel].Rate), velocity);
        float nearer = shown, before = shown;
        for (int offset = 1; offset <= recovered; offset++)
        {
            float frame = shown - offset * Sim.DeltaTime * rate;
            if ((recovery.Changed & (1u << (offset - 1))) != 0)
            {
                Frame prior = track.Frames[Slot(current.Tick - offset)];
                NetworkAnimChannel p = prior.Pose[channel];
                bool attributes = false, revised = false, rateChanged = false, alphaChanged = false, tweenChanged = false;
                if (recovery.Attributes)
                {
                    revised = prior.Revisions[channel] != current.Revisions[channel];
                    rateChanged = Math.Abs(p.Rate - c.Rate) > 0.0005f;
                    alphaChanged = Math.Abs(p.Alpha - c.Alpha) > 0.0005f;
                    tweenChanged = Math.Abs(p.TweenWeight - c.TweenWeight) > 0.0005f;
                    attributes = revised || rateChanged || alphaChanged || tweenChanged;
                    w.WriteBit(attributes);
                }
                if (attributes)
                {
                    w.WriteBit(revised);
                    if (revised) w.WriteUInt16(prior.Revisions[channel]);
                }
                uint phase = (recovery.Phases >> (2 * (offset - 1))) & 3;
                w.WriteBits(phase, 2);
                if (phase == 3) AxisDelta(w, FrameCode(p.Frame), Continued(nearer, before), RecoverySmallBits);
                frame = phase switch { 0 => shown, 1 => nearer, 2 => nearer - Sim.DeltaTime * rate, _ => FrameOf(FrameCode(p.Frame)) };
                if (attributes)
                {
                    w.WriteBit(rateChanged); if (rateChanged) Half(w, p.Rate);
                    w.WriteBit(alphaChanged); if (alphaChanged) Unit(w, p.Alpha);
                    w.WriteBit(tweenChanged); if (tweenChanged) Unit(w, p.TweenWeight);
                }
            }
            before = nearer; nearer = frame;
        }
    }

    /// <summary>The frame one more tick back at the pace of the last two, wrapped into a play's range.</summary>
    private static ushort Continued(float nearer, float before)
    {
        float frame = nearer - (before - nearer);
        if (nearer >= 0f) frame -= MathF.Floor(frame);
        return FrameCode(frame);
    }

    private static void ReadFrame(FBitReader r, Frame f, Frame? b, NetConnection map, SBasePawn pawn, Track? track = null, long tick = -1)
    {
        f.StateSequence = b is null ? r.ReadIntPacked() : r.ReadBit() ? b.StateSequence + r.ReadIntPacked() : b.StateSequence;
        ReadBody(r, f, b, map, pawn, tick);
        int recovered = r.ReadBit() ? PhaseRecoveryTicks : (int)r.ReadBits(2);
        uint known = 0;
        if (b is not null)
            for (int i = 0; i < b.Revisions.Length; i++) if (b.Revisions[i] != 0) known |= 1u << i;
        uint active = b is null || r.ReadBit() ? r.ReadIntPacked() : known;
        if ((active >> PawnAnimation.ChannelCount) != 0) { map.Close("Malformed animation channel mask"); return; }
        Span<Phase> leading = stackalloc Phase[PhaseRecoveryTicks];
        int leader = -1;
        for (int i = 0; i < f.Pose.Length; i++)
        {
            if ((active & (1u << i)) == 0) { f.Revisions[i] = 0; f.Pose[i] = default; continue; }
            Frame? old = (known & (1u << i)) != 0 ? b : null;
            bool sameRevision = false;
            var c = new NetworkAnimChannel();
            uint revisionValue;
            if (old is not null && r.ReadBit())
            {
                sameRevision = true; revisionValue = old.Revisions[i];
                c.Alpha = old.Pose[i].Alpha; c.TweenWeight = old.Pose[i].TweenWeight;
            }
            else
            {
                if (old is null) revisionValue = r.ReadIntPacked();
                else
                {
                    sameRevision = r.ReadBit();
                    revisionValue = sameRevision ? old.Revisions[i] : (ushort)(old.Revisions[i] + r.ReadIntPacked());
                }
                c.Alpha = Unit(r); c.TweenWeight = Unit(r);
            }
            if (revisionValue > ushort.MaxValue) { map.Close("Malformed snapshot animation revision"); return; }
            f.Revisions[i] = (ushort)revisionValue;
            bool shared = leader >= 0 && r.ReadBit();
            if (shared) { c.Frame = f.Pose[leader].Frame; c.Rate = f.Pose[leader].Rate; }
            else
            {
                c.Rate = old is not null && r.ReadBit() ? old.Pose[i].Rate : Half(r);
                c.Frame = FrameOf(sameRevision
                    ? (ushort)AxisDelta(r, PredictedFrame(old!.Pose[i].Frame, SpeedRate(c.Rate, f.Motion.Velocity), (int)(tick - old.Tick)), RecoverySmallBits)
                    : r.ReadUInt16());
            }
            f.Pose[i] = c;
            ReadPhaseRecovery(r, f, i, shared, recovered, tick, leading, track);
            if (!shared) leader = i;
        }
    }

    private static void ReadPhaseRecovery(FBitReader r, Frame f, int channel, bool shared, int recovered, long tick, Span<Phase> leading, Track? track)
    {
        NetworkAnimChannel c = f.Pose[channel];
        bool same = shared && r.ReadBit();
        uint changed = !same && r.ReadBit() ? (uint)r.ReadBits(PhaseRecoveryTicks) : 0;
        bool anyAttributes = changed != 0 && r.ReadBit();
        float rate = SpeedRate(c.Rate, f.Motion.Velocity), nearer = c.Frame, before = c.Frame;
        for (int offset = 1; offset <= recovered; offset++)
        {
            var phase = new Phase
            {
                Tick = tick - offset, Revision = f.Revisions[channel], Frame = c.Frame - offset * Sim.DeltaTime * rate,
                Rate = c.Rate, Alpha = c.Alpha, Tween = c.TweenWeight, Snapshot = true,
            };
            if (same) phase.Frame = leading[offset - 1].Frame;
            else if ((changed & (1u << (offset - 1))) != 0)
            {
                bool attributes = anyAttributes && r.ReadBit();
                if (attributes && r.ReadBit()) phase.Revision = r.ReadUInt16();
                phase.Frame = r.ReadBits(2) switch
                {
                    0 => c.Frame,
                    1 => nearer,
                    2 => nearer - Sim.DeltaTime * rate,
                    _ => FrameOf((ushort)AxisDelta(r, Continued(nearer, before), RecoverySmallBits)),
                };
                if (attributes)
                {
                    if (r.ReadBit()) phase.Rate = Half(r);
                    if (r.ReadBit()) phase.Alpha = Unit(r);
                    if (r.ReadBit()) phase.Tween = Unit(r);
                }
            }
            before = nearer; nearer = phase.Frame;
            if (!shared) leading[offset - 1] = phase;
            if (!r.IsError) track?.Channels[channel].Push(phase);
        }
    }
}
