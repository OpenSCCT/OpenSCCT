using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Net;

namespace OpenScct.Server;

/// <summary>Where one door, lift or other mover was in the last seconds. A mover that never moves keeps no list.</summary>
internal sealed class MoverTrack(Mover mover)
{
    private const int Frames = 64;
    private const float TeleportDistance = 200f;

    private readonly record struct Pose(long Tick, FVector Location, FRotator Rotation);

    private Pose[]? _poses;
    private int _count;
    private FVector _location = mover.Location;
    private FRotator _rotation = mover.Rotation;

    public Mover Mover => mover;

    public long SeenTick { get; private set; }

    private Pose At(int back) => _poses![(_count - 1 - back) % Frames];

    private void Add(Pose pose) => _poses![_count++ % Frames] = pose;

    public void Record(long tick)
    {
        SeenTick = tick;
        if (mover.Location == _location && mover.Rotation == _rotation) return;

        _poses ??= new Pose[Frames];
        // Where it rested until the last tick, so that the first step blends too.
        if (_count == 0 || At(0).Tick != tick - 1) Add(new Pose(tick - 1, _location, _rotation));
        _location = mover.Location;
        _rotation = mover.Rotation;
        Add(new Pose(tick, _location, _rotation));
    }

    /// <summary>The pose at a server time; false when the mover has not moved since.</summary>
    public bool TryGet(long timeFixed, out FVector location, out FRotator rotation)
    {
        location = default;
        rotation = default;
        long tick = timeFixed / NetTimeline.Fraction;
        if (_count == 0 || tick >= At(0).Tick) return false;

        int kept = Math.Min(_count, Frames);
        int back = 1;
        while (back < kept - 1 && At(back).Tick > tick) back++;
        Pose a = At(back);
        location = a.Location;
        rotation = a.Rotation;
        Pose b = At(back - 1);
        long part = timeFixed - a.Tick * NetTimeline.Fraction;
        if (part <= 0 || b.Tick != a.Tick + 1 || FVector.Dist(a.Location, b.Location) >= TeleportDistance) return true;

        float u = part / (float)NetTimeline.Fraction;
        location = a.Location + (b.Location - a.Location) * u;
        rotation = new FRotator(Turn(a.Rotation.Pitch, b.Rotation.Pitch, u), Turn(a.Rotation.Yaw, b.Rotation.Yaw, u),
            Turn(a.Rotation.Roll, b.Rotation.Roll, u));
        return true;
    }

    private static int Turn(int a, int b, float u) => a + SvmMath.Trunc((short)(b - a) * u);
}
