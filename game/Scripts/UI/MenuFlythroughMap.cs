using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using OpenScctGame.Options;
using OpenScctGame.Render;
using OpenScctGame.Render.Characters;
using OpenScctGame.Render.Golden;
using OpenScctGame.Render.Materials;

namespace OpenScctGame.UI;

/// <summary>The map behind <see cref="MenuFlythrough"/>, built over many frames in its own viewport.</summary>
internal sealed class MenuFlythroughMap : IDisposable
{
    /// <summary>Milliseconds per frame for the build.</summary>
    private const double StepMs = 3.0;

    /// <summary>The picture's size until every shader pipeline the flights need is compiled.</summary>
    private static readonly Vector2I WarmSize = new(64, 36);

    /// <summary>Views along each flight that are drawn while warming up.</summary>
    private const int WarmViews = 4;

    /// <summary>Frames without a new pipeline before the picture is shown.</summary>
    private const int QuietFrames = 8;

    /// <summary>The scene time at the start so that rain, steam and flags already move.</summary>
    private const float StartTime = 5f;

    private readonly Node _parent;
    private readonly IEnumerator<bool> _steps;
    private readonly MenuFlight[] _flights;
    private RenderMap? _map;
    private OffscreenView? _view;
    private MapSpotLights? _spots;
    private float _time = StartTime;
    private int _warmed, _quiet;
    private ulong _pipelines;
    private bool _disposed;

    public MenuFlythroughMap(Node parent, string id, string folder, MenuFlight[] flights)
    {
        _parent = parent;
        _flights = flights;
        Id = id;
        _steps = Load(folder);
    }

    public string Id { get; }

    /// <summary>Whether the map is built and warmed up so that <see cref="Texture"/> can be shown.</summary>
    public bool Ready { get; private set; }

    /// <summary>The longest step of the build, for diagnostics.</summary>
    public (double Ms, int Index) LongestStep { get; private set; }

    private int _index;

    public Texture2D? Texture => _view?.Viewport.GetTexture();

    /// <summary>Continues the build for this frame's share of time.</summary>
    public void Step()
    {
        long started = Stopwatch.GetTimestamp();
        while (!Ready && Stopwatch.GetElapsedTime(started).TotalMilliseconds < StepMs)
        {
            long step = Stopwatch.GetTimestamp();
            bool more = _steps.MoveNext();
            double ms = Stopwatch.GetElapsedTime(step).TotalMilliseconds;
            _index++;
            if (ms > LongestStep.Ms) LongestStep = (ms, _index);
            if (Trace && ms > 6.0) GD.Print(FormattableString.Invariant($"SVM_MENU step {_index} {_phase} took {ms:F1} ms"));
            if (!more)
            {
                Ready = true;
                return;
            }

            // Waiting for worker threads or the picture. End this frame's work.
            if (!_steps.Current) return;
        }
    }

    /// <summary>SVM_MENU_TRACE=1 prints the slow steps of the build.</summary>
    private static readonly bool Trace = System.Environment.GetEnvironmentVariable("SVM_MENU_TRACE") == "1";

    private string _phase = "";

    private IEnumerator<bool> Load(string folder)
    {
        _phase = "shaders";
        if (Trace) OpenScctGame.Diagnostics.LoadTimer.Begin("menu " + Id);
        foreach (bool step in ResponsiveSmokeShaders.PrewarmInSteps(Id))
        {
            yield return step;
        }

        _phase = "build";
        using (IEnumerator<bool> build = MapBuilder.BuildInSteps(folder, new RenderOptions { GodotRenderer = true }, map => _map = map))
        {
            while (build.MoveNext())
            {
                yield return build.Current;
            }
        }

        RenderMap built = _map!;
        _phase = "props";
        AnimatedProps.Build(built, built.Root);
        yield return true;
        GameplayObjects.ShowMode(built, "Story");
        yield return true;
        _phase = "view";
        _view = new OffscreenView(_parent, built, WarmSize);
        _view.Viewport.PositionalShadowAtlasSize = _parent.GetTree().Root.PositionalShadowAtlasSize;
        SettingsApplier.ApplyAntiAliasing(SettingsStore.Current, _view.Viewport);
        _view.Viewport.AnisotropicFilteringLevel = _parent.GetTree().Root.AnisotropicFilteringLevel;
        yield return false;
        _phase = "spots";
        _spots = new MapSpotLights(built, _view.Viewport);
        // The next menu visit and the next match on this map compile their shaders on worker threads.
        ResponsiveSmokeShaders.SaveList(first: true);
        if (Trace) OpenScctGame.Diagnostics.LoadTimer.Abandon(OpenScctGame.Diagnostics.LoadTimer.Id);
        _phase = "warm";
        while (_warmed < _flights.Length * WarmViews || _quiet < QuietFrames)
        {
            // Repeat the flights until no new pipeline is compiled.
            int view = _warmed++ % (_flights.Length * WarmViews);
            Place(_flights[view / WarmViews], (view % WarmViews) / (float)(WarmViews - 1), 0.0, cut: true);
            ulong pipelines = Pipelines();
            _quiet = pipelines == _pipelines ? _quiet + 1 : 0;
            _pipelines = pipelines;
            yield return false;
        }
    }

    private static ulong Pipelines() =>
        RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsMesh) +
        RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsSurface) +
        RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsDraw) +
        RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsSpecialization);

    /// <summary>Moves the camera to <paramref name="along"/> (0 to 1) and advances the scene by a frame.</summary>
    public void Place(in MenuFlight flight, float along, double delta, bool cut)
    {
        if (_map is null || _view is null) return;
        _time += (float)delta;
        _map.SetTime(_time);
        (OpenScct.Core.FVector location, OpenScct.Core.FRotator rotation) = flight.At(along);
        _view.View.SetUeCamera(location, rotation, MenuFlight.Fov, cut);
        _spots?.Update(location);
        _map.LightBeams?.UpdateSlots();
    }

    public void Resize(Vector2I size)
    {
        if (_view is not null && _view.Viewport.Size != size) _view.Viewport.Size = size;
    }

    /// <summary>Turns drawing on or off. Off keeps the last picture at no cost.</summary>
    public void Draw(bool on)
    {
        if (_view is null) return;
        SubViewport.UpdateMode mode = on ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        if (_view.Viewport.RenderTargetUpdateMode != mode) _view.Viewport.RenderTargetUpdateMode = mode;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _steps.Dispose();
        _spots?.Dispose();
        // Free it now rather than at the end of the frame, because a round may build its map in this one.
        if (_view is not null) _view.Viewport.Free();
        else if (_map is not null) _map.Root.Free();
        _view = null;
        _map = null;
        _spots = null;
        Ready = false;
    }
}
