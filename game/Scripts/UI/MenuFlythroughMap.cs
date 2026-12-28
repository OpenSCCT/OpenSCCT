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

/// <summary>
/// The map behind the main menu (<see cref="MenuFlythrough"/>): built a few milliseconds a frame, drawn into a viewport
/// of its own. Nothing of a match runs, only the picture.
/// </summary>
internal sealed class MenuFlythroughMap : IDisposable
{
    /// <summary>The time a frame of the menu gives to the build.</summary>
    private const double StepMs = 3.0;

    /// <summary>Drawn this small until every shader pipeline the flights need is there.</summary>
    private static readonly Vector2I WarmSize = new(64, 36);

    /// <summary>Views along each flight that are drawn while warming up.</summary>
    private const int WarmViews = 4;

    /// <summary>Frames without a new pipeline before the picture is shown.</summary>
    private const int QuietFrames = 8;

    /// <summary>The scene time the flights start at: rain, steam and flags are already moving.</summary>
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

    /// <summary>The map is built and warmed up: <see cref="Texture"/> can be shown.</summary>
    public bool Ready { get; private set; }

    /// <summary>The longest single step of the build and what it was (diagnostics).</summary>
    public (double Ms, int Index) LongestStep { get; private set; }

    private int _index;

    public Texture2D? Texture => _view?.Viewport.GetTexture();

    /// <summary>Goes on with the build for the time a frame has for it.</summary>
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

            // Worker threads or the picture are waited for: the frame goes on.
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
        // The next menu visit, and the next match on this map, make their shaders on worker threads from the start.
        ResponsiveSmokeShaders.SaveList(first: true);
        if (Trace) OpenScctGame.Diagnostics.LoadTimer.Abandon(OpenScctGame.Diagnostics.LoadTimer.Id);
        _phase = "warm";
        while (_warmed < _flights.Length * WarmViews || _quiet < QuietFrames)
        {
            // Around the flights again and again until nothing new is compiled.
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

    /// <summary>Moves the camera to <paramref name="along"/> (0 to 1) of a flight and the scene on by a frame.</summary>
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

    /// <summary>Draws at <paramref name="size"/> pixels.</summary>
    public void Resize(Vector2I size)
    {
        if (_view is not null && _view.Viewport.Size != size) _view.Viewport.Size = size;
    }

    /// <summary>Draws, or holds the last picture at no cost.</summary>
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
        // At once, not at the end of the frame: a round may build its map in this one.
        if (_view is not null) _view.Viewport.Free();
        else if (_map is not null) _map.Root.Free();
        _view = null;
        _map = null;
        _spots = null;
        Ready = false;
    }
}
