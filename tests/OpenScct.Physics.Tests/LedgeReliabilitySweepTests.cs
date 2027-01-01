using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Physics.Collision;
using OpenScct.Physics.Movement;
using OpenScct.Physics.Traversal;
using Xunit;
using static OpenScct.Physics.Tests.Geo;

namespace OpenScct.Physics.Tests;

/// <summary>
/// Counts refused grabs, falls and stuck places on every ledge of converted maps, with the physics alone. Runs only
/// when <c>SVM_REACH_MAPS</c> names maps. They come from <c>SVM_CONTENT</c>, else from the downloaded packs. The
/// report goes to <c>local/test-results/ledge-reliability</c>, one file for each map, so two versions can be compared.
/// It has no pass mark. <c>LedgeSweepTests</c> plays the same ledges with a server and a client.
/// </summary>
public sealed class LedgeReliabilitySweepTests(ITestOutputHelper output)
{
    private const float SampleStep = 12f;

    private static readonly float[] s_heights = [0f, 10f, 20f, 30f];

    [Fact]
    public void CountRefusedGrabsFallsAndStuckPlaces()
    {
        string[] maps = (Environment.GetEnvironmentVariable("SVM_REACH_MAPS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        Assert.SkipWhen(maps.Length == 0, "SVM_REACH_MAPS names no converted maps.");
        foreach (string map in maps)
        {
            string folder = FindMap(map) ?? throw new DirectoryNotFoundException(map);
            var sweep = new Sweep(SvMap.Load(folder));
            sweep.Run();
            string reports = Path.Combine(TestPaths.RepoRoot, "local", "test-results", "ledge-reliability");
            Directory.CreateDirectory(reports);
            File.WriteAllLines(Path.Combine(reports, map + ".txt"), sweep.Lines);
            output.WriteLine($"{map}: {string.Join(", ", sweep.Counts.Select(c => $"{c.Key} {c.Value}"))}");
        }
    }

    private static string? FindMap(string map)
    {
        string packs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenSCCT", "packs");
        return new[] { Environment.GetEnvironmentVariable("SVM_CONTENT"), packs }.Where(r => !string.IsNullOrEmpty(r))
            .Select(r => Path.Combine(r!, "svmap", map)).FirstOrDefault(Directory.Exists);
    }

    private sealed class Sweep
    {
        private readonly Scene _scene;
        private readonly GERecord[] _ledges;
        private readonly TestController _controller = new();
        private readonly TestSBasePawn _pawn;

        public Sweep(SvMap map)
        {
            _scene = Scene.Create(map.Collision, ges: map.Traversal.Ges, roundClimber: map.Traversal.RoundClimber);
            _pawn = _scene.SpawnSpy(default, EPhysics.PHYS_None, _controller);
            _pawn.Level.GEActivationMask = map.Gameplay.GEActivationMask;
            _ledges = map.Traversal.Ges.Where(g => g.Kind == GEKind.LG && g.IsActive(_pawn.Level.GEActivationMask) && (g.P1 - g.P0).Size2D() > 1f).ToArray();
        }

        public SortedDictionary<string, int> Counts { get; } = new(StringComparer.Ordinal);

        public List<string> Lines { get; } = [];

        // Every place a spy can hold, in cells along the ledge, and where he goes on to from there.
        private readonly SortedSet<string> _reached = new(StringComparer.Ordinal);
        private readonly Queue<(GERecord Ge, int Side, float At)> _landings = new();
        private readonly HashSet<(GERecord, int, int)> _landed = [];

        public void Run()
        {
            foreach (GERecord ge in _ledges)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    List<float> held = Grabs(ge, side);
                    if (held.Count == 0) continue;
                    Count("ledge sides held");
                    Idle(ge, side, held);
                    foreach (float at in held) _reached.Add(Cell(ge, side, at));
                    for (int i = 0; i < held.Count; i++)
                    {
                        // Both ends of each stretch that can be held.
                        if (i == 0 || i == held.Count - 1 || held[i] - held[i - 1] > SampleStep * 1.5f || held[i + 1] - held[i] > SampleStep * 1.5f) Land(ge, side, held[i]);
                    }

                    foreach (float at in new[] { held[0], held[held.Count / 2], held[^1] }.Distinct())
                    {
                        foreach (float way in new[] { -1f, 1f }) Shimmy(ge, side, at, way);
                    }
                }
            }

            _quiet = true;
            while (_landings.TryDequeue(out (GERecord Ge, int Side, float At) start))
            {
                foreach (float way in new[] { -1f, 1f })
                {
                    Shimmy(start.Ge, start.Side, start.At, way);
                    Shimmy(start.Ge, start.Side, start.At, way, rest: 0);
                }
            }

            Lines.AddRange(_reached);
            Counts["places reached"] = _reached.Count;
        }

        private bool _quiet;

        private static string Cell(GERecord ge, int side, float at) => $"reached: {ge.Id} side {side} cell {(int)(at / SampleStep)}";

        private void Land(GERecord ge, int side, float at)
        {
            if (_landed.Add((ge, side, (int)(at / SampleStep)))) _landings.Enqueue((ge, side, at));
        }

        /// <summary>Notes the places under the hands on every ledge that is there.</summary>
        private void Reach()
        {
            FVector fwd = _pawn.Rotation.Vector(), hands = _pawn.Location + fwd * 39f + V(0f, 0f, 117f);
            foreach (GERecord ge in _ledges)
            {
                if (FVector.Dist((ge.P0 + ge.P1) * 0.5f, hands) > FVector.Dist(ge.P0, ge.P1) * 0.5f + 1f) continue;
                FVector c = GEIndex.ClosestPointOnSegment(ge.P0, ge.P1, hands, out _);
                if (FVector.Dist(c, hands) > 1f) continue;
                (FVector along, _, FVector n) = Line(ge, 1);
                if (MathF.Abs(n | fwd) > 0.99f) _reached.Add(Cell(ge, (n | fwd) < 0f ? 1 : -1, (c - ge.P0) | along));
            }
        }

        private string? NearestPipe() => Enumerable.Range(0, _scene.Driver.GEs.Count).Select(i => _scene.Driver.GEs[i]).Where(g => g.Kind == GEKind.PIPE)
            .MinBy(g => FVector.Dist(GEIndex.ClosestPointOnSegment(g.P0, g.P1, _pawn.Location, out _), _pawn.Location))?.Id;

        /// <summary>Goes on from the corner he took: 39 from it on the next ledge, with that wall in front.</summary>
        private void Turned(float way)
        {
            GERecord next = _ledges.First(g => g.P0 == _controller.LastChangeLedge.P1 && g.P1 == _controller.LastChangeLedge.P2);
            _pawn.Rotation.GetAxes(out FVector fwd, out FVector right, out _);
            FVector hands = _pawn.Location + fwd * 39f + V(0f, 0f, 117f);
            bool first = FVector.Dist(next.P0, hands) < FVector.Dist(next.P1, hands);
            (FVector along, float length, FVector n) = Line(next, 1);
            FVector outward = right * (way * (((first ? along : -along) | fwd) > 0f ? 1f : -1f));
            int side = (n | outward) > 0f ? 1 : -1;
            float at = MathF.Min(39f, length * 0.5f);
            _reached.Add($"corner: {next.Id} side {side}");
            Land(next, side, first ? at : length - at);
        }

        private void Count(string what, string? line = null)
        {
            if (_quiet) return;
            Counts[what] = Counts.GetValueOrDefault(what) + 1;
            if (line is not null) Lines.Add($"{what}: {line}");
        }

        private static (FVector Along, float Length, FVector Out) Line(GERecord ge, int side)
        {
            FVector along = (ge.P1 - ge.P0) with { Z = 0f };
            float length = along.Size();
            along *= 1f / length;
            return (along, length, new FVector(-along.Y, along.X, 0f) * side);
        }

        private void Put(GERecord ge, int side, float at, EPhysics physics, float height)
        {
            (FVector along, _, FVector n) = Line(ge, side);
            _pawn.Location = ge.P0 + along * at + n * 39f - V(0f, 0f, 117f - height);
            _pawn.Rotation = new FRotator(0, (-n).Rotation().Yaw & ~3, 0);
            _pawn.Velocity = physics == EPhysics.PHYS_Falling ? V(0f, 0f, -60f) : default;
            _pawn.Acceleration = default;
            _pawn.Physics = physics;
            _pawn.m_CurrentArmsZone = V(0f, 0f, 44.45f);
            _pawn.m_CurrentArmsRadius = 139.7f;
        }

        /// <summary>The places along a ledge where a falling spy takes hold of it. Reports the refusals with room for the body.</summary>
        private List<float> Grabs(GERecord ge, int side)
        {
            (FVector along, float length, _) = Line(ge, side);
            var held = new List<float>();
            for (float at = MathF.Min(1f, length * 0.5f); at < length; at += SampleStep)
            {
                bool own = false, other = false;
                foreach (float height in s_heights)
                {
                    Put(ge, side, at, EPhysics.PHYS_Falling, height);
                    (int ledges, int waists, int pipes, int bars) = (_controller.Ledges, _controller.WaistLedges, _controller.Pipes, _controller.ZipLines);
                    _scene.Driver.CheckArmsZone(_pawn);
                    bool any = _controller.Ledges > ledges || _controller.WaistLedges > waists;
                    own |= any && _pawn.ZipP1 == ge.P0 && _pawn.ZipP2 == ge.P1;
                    other |= any || _controller.Pipes > pipes || _controller.ZipLines > bars;
                }

                if (own)
                {
                    held.Add(at);
                    Count("grab ok");
                    continue;
                }

                if (other)
                {
                    Count("grab of a neighbour");
                    continue;
                }

                // Would he hold it with nothing else there, and with this ledge a little longer?
                if (!Alone(ge, ge.P0, ge.P1, side, at))
                {
                    bool joined = _ledges.Any(g => g != ge && GoesOn(ge, g, along, at < length * 0.5f));
                    if (joined && MathF.Min(at, length - at) < 24.5f && Alone(ge, ge.P0 - along * 40f, ge.P1 + along * 40f, side, at))
                        Count("grab refused at a joint", $"{ge.Id} side {side} at {at:F0} of {length:F0}");
                    else Count("grab without room");
                    continue;
                }

                Put(ge, side, at, EPhysics.PHYS_Falling, 10f);
                _scene.Driver.FindArmsGE(_pawn, out GERecord? best, out _);
                Count("grab hidden by a nearer GE", $"{ge.Id} side {side} at {at:F0} of {length:F0} by {best?.Id} {best?.Kind}");
            }

            if (held.Count > 0) Lines.Add($"held: {ge.Id} side {side}");
            return held;
        }

        private bool Alone(GERecord ge, FVector a, FVector b, int side, float at)
        {
            var only = new GERecord(0, ge.Id, GEKind.LG, [a, b], 0, GEPlatform.Common, GESource.Synthetic());
            var driver = new PhysicsDriver(_scene.Collision, new GEIndex(new TraversalDoc("1.2.0", "Alone", [only]) { RoundClimber = _scene.Driver.GEs.RoundClimber }));
            foreach (float height in s_heights)
            {
                Put(ge, side, at, EPhysics.PHYS_Falling, height);
                int before = _controller.Ledges + _controller.WaistLedges;
                driver.CheckArmsZone(_pawn);
                if (_controller.Ledges + _controller.WaistLedges > before) return true;
            }

            return false;
        }

        private static bool GoesOn(GERecord ge, GERecord other, FVector along, bool atP0)
        {
            FVector end = atP0 ? ge.P0 : ge.P1;
            FVector v = FVector.Dist(other.P0, end) < 2f ? other.P1 - other.P0 : FVector.Dist(other.P1, end) < 2f ? other.P0 - other.P1 : default;
            return ((v with { Z = 0f }).SafeNormal() | along * (atP0 ? -1f : 1f)) > 0.9999f;
        }

        private void Hang(GERecord ge, int side, float at)
        {
            Put(ge, side, at, EPhysics.PHYS_Ledge, 0f);
            _pawn.ZipP1 = ge.P0;
            _pawn.ZipP2 = ge.P1;
            _pawn.bCollideWorld = true;
            _scene.Collision.NotifyCollisionChanged();
        }

        private void Idle(GERecord ge, int side, List<float> held)
        {
            (_, float length, _) = Line(ge, side);
            foreach (float at in new[] { held[0], held[^1] }.Distinct())
            {
                Hang(ge, side, at);
                int lost = _controller.NoGEs, pipes = _controller.TopPipes;
                float most = 0f;
                for (int i = 0; i < 40; i++)
                {
                    FVector before = _pawn.Location;
                    _scene.Step(1);
                    if (i > 20) most = MathF.Max(most, (_pawn.Location - before).Size());
                }

                if (_controller.NoGEs > lost) Count("idle fall", $"{ge.Id} side {side} at {at:F0} of {length:F0} {Place()}");
                else if (most > 0.5f && _controller.TopPipes == pipes) Count("idle shaking", $"{ge.Id} side {side} at {at:F0} of {length:F0} by {most:F1}");
            }
        }

        private void Shimmy(GERecord ge, int side, float at, float way, int rest = 5)
        {
            string from = $"{ge.Id} side {side} from {at:F0} way {way}";
            Hang(ge, side, at);
            _scene.Step(rest);
            (int lost, int corners, int pipes) = (_controller.NoGEs, _controller.ChangeLedges, _controller.TopPipes);
            (FVector, FVector) line = (_pawn.ZipP1, _pawn.ZipP2);
            int still = 0;
            for (int i = 0; i < 60 * 60 && still < 15; i++)
            {
                _pawn.Rotation.GetAxes(out _, out FVector right, out _);
                _pawn.Acceleration = right * (80f * way);
                FVector before = _pawn.Location;
                _scene.Step(1);
                if (_controller.NoGEs == lost && _pawn.Physics == EPhysics.PHYS_Ledge) Reach();
                if (_controller.NoGEs > lost)
                {
                    Count("fall", $"{from} {Place()}");
                    return;
                }

                if (_controller.ChangeLedges > corners)
                {
                    Count("corner taken", from);
                    Turned(way);
                    return;
                }

                if (_controller.TopPipes > pipes)
                {
                    Count("pipe taken", from);
                    _reached.Add($"pipe: {NearestPipe()}");
                    return;
                }

                if (line != (_pawn.ZipP1, _pawn.ZipP2))
                {
                    line = (_pawn.ZipP1, _pawn.ZipP2);
                    Count("merge", from);
                }

                still = (_pawn.Location - before).Size() > 0.2f ? 0 : still + 1;
            }

            Stopped(from, way);
        }

        /// <summary>Where the hands are on the held line, and how far the body is from its place under it.</summary>
        private string Place()
        {
            FVector fwd = _pawn.Rotation.Vector(), hands = _pawn.Location + fwd * 39f + V(0f, 0f, 117f);
            FVector c = GEIndex.ClosestPointOnSegment(_pawn.ZipP1, _pawn.ZipP2, hands, out _);
            GERecord? near = _ledges.OrderBy(g => FVector.Dist(GEIndex.ClosestPointOnSegment(g.P0, g.P1, hands, out _), hands)).FirstOrDefault();
            return $"at {_pawn.Location} ends {FVector.Dist(c, _pawn.ZipP1):F1} {FVector.Dist(c, _pawn.ZipP2):F1} off {FVector.Dist(c, hands):F2} walls {_controller.HitWalls} nearest {near?.Id}";
        }

        /// <summary>Why he stopped: the end, an end where another ledge starts, no head room, or something solid.</summary>
        private void Stopped(string from, float way)
        {
            _pawn.Rotation.GetAxes(out FVector fwd, out FVector right, out _);
            FVector go = right * way, hands = _pawn.Location + fwd * 39f + V(0f, 0f, 117f), here = _pawn.Location;
            FVector end = ((_pawn.ZipP1 - hands) | go) > ((_pawn.ZipP2 - hands) | go) ? _pawn.ZipP1 : _pawn.ZipP2;
            float left = (end - hands) | go;
            if (left < 38f)
            {
                GERecord[] next = _ledges.Where(g => (FVector.Dist(g.P0, end) < 2f || FVector.Dist(g.P1, end) < 2f) && LeadsOn(g)).ToArray();
                string names = string.Join(" ", next.Select(g => g.Id));
                if (next.Length == 0) Count("end");
                else if (next.Any(g => MathF.Abs(Direction(g) | go) > 0.1f && MathF.Abs(Direction(g) | go) < 0.9999f)) Count("end at an oblique corner", $"{from} next {names}");
                else Count("end at a corner or joint", $"{from} next {names} room {Room(here, here + go * 75f) && Room(here + go * 75f, here + go * 75f + fwd * 75f)}");
                return;
            }

            bool ahead = Room(here, here + go * 4f), above = Room(here + go * 4f, here + go * 4f + V(0f, 0f, 50f)), aboveHere = Room(here, here + V(0f, 0f, 50f));
            string what = !aboveHere ? "stuck without head room" : !ahead ? "wall" : !above ? "low place ahead" : "stuck with room";
            Count(what, $"{from} at {here} with {left:F0} left");

            bool Room(FVector a, FVector b) => !_scene.Collision.LineCheck(out _, _pawn, b, a, K.LedgeClearanceExtent, K.Flags.Clearance);

            static FVector Direction(GERecord g) => ((g.P1 - g.P0) with { Z = 0f }).SafeNormal();

            bool LeadsOn(GERecord g) => MathF.Abs(Direction(g) | go) < 0.9999f || MathF.Max((g.P0 - end) | go, (g.P1 - end) | go) > 3f;
        }
    }
}
