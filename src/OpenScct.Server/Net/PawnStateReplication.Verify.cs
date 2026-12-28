using System;
using OpenScct.Core;
using OpenScct.Game.Animation;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Net;

namespace OpenScct.Server;

public sealed partial class PawnStateReplication
{
    /// <summary>Tests: a snapshot of this tick is about to go to this viewer.</summary>
    internal event Action<SBasePawn, NetConnection, long>? SnapshotWritten;
    /// <summary>Tests: a snapshot of this tick was taken in.</summary>
    internal event Action<SBasePawn, long>? SnapshotRead;
    private Frame? _wholeFrame;
    private Track? _wholeTrack;

    /// <summary>The whole snapshot this viewer would have got at this tick.</summary>
    internal void WriteWhole(SBasePawn pawn, NetConnection connection, long tick, FBitWriter writer)
    {
        Viewer viewer = _viewers[connection.FindActorChannel(pawn)!];
        Track track = _tracks[pawn];
        WriteFrame(writer, track.Frames[Slot(tick)], null, true, viewer.WireEpoch, track, pawn, viewer.View);
    }

    /// <summary>Decodes a whole snapshot beside the one received for the tick and names the first difference.</summary>
    internal string? DifferenceFromWhole(SBasePawn pawn, long tick, FBitReader reader, NetConnection connection)
    {
        Track real = _tracks[pawn];
        Track track = _wholeTrack ??= new Track(server: false);
        track.Reset(1);
        Frame whole = _wholeFrame ??= new Frame(), got = real.Frames[Slot(tick)];
        ReadSnapshotHeader(reader, track, connection, out uint epoch, out long wholeTick, out _);
        ReadFrame(reader, whole, null, connection, pawn, track, tick);
        if (reader.IsError || epoch != got.Epoch || wholeTick != got.Tick) return $"header {epoch}/{wholeTick} against {got.Epoch}/{got.Tick}";
        if (whole.StateSequence != got.StateSequence) return "state sequence";
        if (whole.Motion.Location != got.Motion.Location) return $"location {got.Motion.Location} for {whole.Motion.Location}";
        if (whole.Motion.Velocity != got.Motion.Velocity) return $"velocity {got.Motion.Velocity} for {whole.Motion.Velocity}";
        if (whole.Motion.Rotation != got.Motion.Rotation) return $"rotation {got.Motion.Rotation} for {whole.Motion.Rotation}";
        if (whole.Motion.Aim != got.Motion.Aim || whole.Motion.View != got.Motion.View) return "aim";
        if (!SameBody(whole, got)) return "body";
        if (whole.BaseCode != got.BaseCode || whole.TargetCode != got.TargetCode || whole.AttackerCode != got.AttackerCode ||
            whole.UsedCode != got.UsedCode || whole.InteractionCode != got.InteractionCode || whole.ReleasedCode != got.ReleasedCode ||
            whole.TerminateCode != got.TerminateCode) return "references";
        if (whole.Shock != got.Shock) return "shock";
        if (whole.Root != got.Root) return "root";
        for (int i = 0; i < whole.Pose.Length; i++)
        {
            NetworkAnimChannel a = whole.Pose[i], b = got.Pose[i];
            if (whole.Revisions[i] != got.Revisions[i] || a.Frame != b.Frame || a.Rate != b.Rate || a.Alpha != b.Alpha || a.TweenWeight != b.TweenWeight)
                return $"channel {i}";
            for (int offset = 1; offset <= PhaseRecoveryTicks; offset++)
                if (track.Channels[i].TryPhase(tick - offset, out Phase p) != real.Channels[i].TryPhase(tick - offset, out Phase q) && p.Snapshot ||
                    p.Snapshot && (p.Revision != q.Revision || p.Frame != q.Frame || p.Rate != q.Rate || p.Alpha != q.Alpha || p.Tween != q.Tween))
                    return $"channel {i} recovered tick -{offset}";
        }
        return null;
    }
}
