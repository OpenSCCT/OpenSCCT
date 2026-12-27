using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Godot;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScctGame.Diagnostics;
using OpenScctGame.Play;

namespace OpenScctGame.Smoke;

/// <summary>
/// Where in the map the frames of <see cref="PlayHitchSmoke"/> were slow. <c>SVM_HITCH_STOPS=x,y,z;...</c> gives the
/// tour its stops (an outdoor and an indoor route can be compared), <c>SVM_HITCH_CSV=file</c> writes every frame, and a
/// <c>SVM_HITCH place</c> line per zone of the map has the frame times, draw calls and GPU times there.
/// </summary>
public sealed partial class PlayHitchSmoke
{
    private readonly record struct PlaceFrame(double T, double Ms, double SimMs, double ViewMs, double GpuMs, double AuxGpuMs, int AuxViews,
        double RenderCpuMs, int Draws, int Objects, int Primitives, int Pipelines, long MainBytes, double PauseMs, double ServerMs, string Zone, FVector At, int Yaw);

    private readonly List<PlaceFrame> _places = new(1 << 16);
    private readonly double[] _auxGpu = new double[ViewportTimings.Kinds.Count];
    private readonly double[] _auxCpu = new double[ViewportTimings.Kinds.Count];
    private readonly int[] _auxCount = new int[ViewportTimings.Kinds.Count];

    private readonly bool _walk = System.Environment.GetEnvironmentVariable("SVM_HITCH_WALK") == "1";
    private KeyPilot? _keys;
    private bool _walking;

    /// <summary>
    /// <c>SVM_HITCH_WALK=1</c>: the forward key is held, so that with the tour's turning view the player walks in circles.
    /// Work that follows the camera's place (rain sheets, light choice) is not done for a player who only turns.
    /// </summary>
    private void KeepWalking(PlayRoot root)
    {
        if (!_walk)
        {
            return;
        }

        _keys ??= KeyPilot.Attach(root);
        _keys.Update();
        if (_keys.Ready && !_walking)
        {
            _walking = _keys.Press("BT_Up");
        }
    }

    private static readonly string? s_shots = System.Environment.GetEnvironmentVariable("SVM_HITCH_SHOTS") is { Length: > 0 } folder ? folder : null;
    private int _shotsTaken;
    private long _shotStop = -1;

    /// <summary>
    /// <c>SVM_HITCH_SHOTS=folder</c>: the view stands still and the window is saved near the end of each stop of the tour, for
    /// comparing two builds in play. Saving takes long: such a run measures nothing.
    /// </summary>
    private void SaveStop(Viewport window, long ticks)
    {
        if (s_shots is null || ticks / (2 * Sim.Hz) == _shotStop || ticks % (2 * Sim.Hz) < 7 * Sim.Hz / 4)
        {
            return;
        }

        _shotStop = ticks / (2 * Sim.Hz);
        Directory.CreateDirectory(s_shots);
        using Image shot = window.GetTexture().GetImage();
        shot.SavePng(Path.Combine(s_shots, $"stop{_shotsTaken++}.png"));
    }

    private static List<FVector>? StopsAsked()
    {
        if (System.Environment.GetEnvironmentVariable("SVM_HITCH_STOPS") is not { Length: > 0 } text)
        {
            return null;
        }

        var stops = new List<FVector>();
        foreach (string stop in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            float[] at = stop.Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            stops.Add(new FVector(at[0], at[1], at[2]));
        }

        return stops;
    }

    /// <summary><c>SVM_HITCH_SIZE=1920x1080</c>: the picture's size, which the window's default (1152 x 648) would hide costs of.</summary>
    private static void SizeWindow(Window root)
    {
        string[] size = (System.Environment.GetEnvironmentVariable("SVM_HITCH_SIZE") ?? string.Empty).Split('x');
        if (size.Length == 2 && DisplayServer.GetName() != "headless")
        {
            var pixels = new Vector2I(int.Parse(size[0], CultureInfo.InvariantCulture), int.Parse(size[1], CultureInfo.InvariantCulture));
            DisplayServer.WindowSetSize(pixels);
            root.Size = pixels;
        }
    }

    // A stop written by hand can lie in a wall or under the floor: the nearest free spot round it is taken.
    private static void PlaceNear(Pawn pawn, FVector stop)
    {
        foreach (float up in (ReadOnlySpan<float>)[0f, 60f, 120f, 240f, -60f])
        {
            for (int ring = 0; ring <= 4; ring++)
            {
                for (int side = 0; side < (ring == 0 ? 1 : 8); side++)
                {
                    double angle = side * Math.PI / 4;
                    var at = new FVector(stop.X + (float)(Math.Cos(angle) * ring * 80), stop.Y + (float)(Math.Sin(angle) * ring * 80), stop.Z + up);
                    if (pawn.SetLocation(at))
                    {
                        return;
                    }
                }
            }
        }

        GD.Print($"SVM_HITCH no free spot near {stop}");
    }

    private void NotePlace(Viewport viewport, double t, double ms, double simMs, double viewMs, long mainBytes, double pauseMs, double pipelines, double serverMs, Pawn pawn, int yaw)
    {
        Array.Clear(_auxGpu);
        Array.Clear(_auxCpu);
        Array.Clear(_auxCount);
        ViewportTimings.Sample(_auxGpu, _auxCpu, _auxCount);
        Rid rid = viewport.GetViewportRid();
        ZoneInfo? zone = pawn.Region.Zone;
        _places.Add(new PlaceFrame(t, ms, simMs, viewMs, RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid), _auxGpu.Sum(), _auxCount.Sum(),
            RenderingServer.ViewportGetMeasuredRenderTimeCpu(rid), (int)Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame),
            (int)Performance.GetMonitor(Performance.Monitor.RenderTotalObjectsInFrame), (int)Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame),
            (int)pipelines, mainBytes, pauseMs, serverMs, zone is null ? "none" : $"{zone.LocationName}", pawn.Location, yaw & 0xffff));
    }

    private void ReportPlaces()
    {
        foreach (IGrouping<string, PlaceFrame> g in _places.GroupBy(p => p.Zone).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            double[] ms = g.Select(p => p.Ms).Order().ToArray();
            GD.Print(string.Create(CultureInfo.InvariantCulture,
                $"SVM_HITCH place \"{g.Key}\" frames={ms.Length} ms mean={ms.Average():F2} p50={ms[ms.Length / 2]:F2} p99={ms[(int)(ms.Length * 0.99)]:F2} max={ms[^1]:F1} sim={g.Average(p => p.SimMs):F2} view={g.Average(p => p.ViewMs):F2} gpu={g.Average(p => p.GpuMs):F2} gpuMax={g.Max(p => p.GpuMs):F1} auxGpu={g.Average(p => p.AuxGpuMs):F2} auxViews={g.Average(p => p.AuxViews):F2} draws={g.Average(p => p.Draws):F0} drawsMax={g.Max(p => p.Draws)} prims={g.Average(p => p.Primitives):F0} pipelines={g.Sum(p => p.Pipelines)} mainKB={g.Average(p => p.MainBytes) / 1024.0:F1}"));
        }

        if (System.Environment.GetEnvironmentVariable("SVM_HITCH_CSV") is not { Length: > 0 } path)
        {
            return;
        }

        var csv = new StringBuilder("t,ms,sim_ms,view_ms,gpu_ms,aux_gpu_ms,aux_views,render_cpu_ms,draws,objects,primitives,pipelines,main_bytes,pause_ms,server_ms,zone,x,y,z,yaw\n");
        foreach (PlaceFrame p in _places)
        {
            csv.Append(CultureInfo.InvariantCulture, $"{p.T:F4},{p.Ms:F3},{p.SimMs:F3},{p.ViewMs:F3},{p.GpuMs:F3},{p.AuxGpuMs:F3},{p.AuxViews},{p.RenderCpuMs:F3},{p.Draws},{p.Objects},{p.Primitives},{p.Pipelines},{p.MainBytes},{p.PauseMs:F2},{p.ServerMs:F2},{p.Zone},{p.At.X:F0},{p.At.Y:F0},{p.At.Z:F0},{p.Yaw}\n");
        }

        File.WriteAllText(path, csv.ToString());
    }
}
