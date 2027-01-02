using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScctGame.Play.Session;

namespace OpenScctGame.Options;

/// <summary>Applies <see cref="GameSettings"/> to Godot.</summary>
public static class SettingsApplier
{
    public const string MasterBus = "Master";
    public const string VoiceBus = "SvmVoice";
    /// <summary>3 dB of headroom for game and menu sounds. Voice keeps its gain and echo reference.</summary>
    public const float NonVoiceHeadroom = 0.70794576f;

    /// <summary>The refresh rate of the window's screen, 60 until it is read.</summary>
    public static double MonitorHz { get; private set; } = DisplayFrameCap.FallbackHz;

    /// <summary>The screen <see cref="MonitorHz"/> was read from, or -1.</summary>
    public static int MonitorScreen { get; private set; } = -1;

    /// <summary>Applies everything at start. Leaves the window alone until the player has saved settings.</summary>
    public static void ApplyAtStart(Viewport? viewport)
    {
        GameSettings s = SettingsStore.Current;
        if (SettingsStore.Exists)
        {
            ApplyDisplay(s, viewport);
        }
        else
        {
            ApplyPacing(s);
        }

        ApplyAudio(s);
        ApplyRendering(s, viewport);
        if (viewport is not null && DisplayServer.GetName() != "headless")
        {
            AddOnce<DisplayFramePacer>(viewport, DisplayFramePacer.NodeName);
            AddOnce<DynamicRenderScale>(viewport, DynamicRenderScale.NodeName);
        }
    }

    /// <summary>Adds a node unless it is there. Deferred because the tree may still be set up.</summary>
    private static void AddOnce<T>(Viewport viewport, string name)
        where T : Node, new()
    {
        if (viewport.GetNodeOrNull<T>(name) is null) viewport.CallDeferred(Node.MethodName.AddChild, new T());
    }

    /// <summary>Texture filtering, shadows and renderer. The last two change with the next map.</summary>
    public static void ApplyRendering(GameSettings s, Viewport? viewport)
    {
        ArgumentNullException.ThrowIfNull(s);
        Viewport.AnisotropicFiltering level = s.FilterLevel switch
        {
            0 => Viewport.AnisotropicFiltering.Disabled,
            2 => Viewport.AnisotropicFiltering.Anisotropy2X,
            4 => Viewport.AnisotropicFiltering.Anisotropy4X,
            8 => Viewport.AnisotropicFiltering.Anisotropy8X,
            _ => Viewport.AnisotropicFiltering.Anisotropy16X,
        };
        ProjectSettings.SetSetting("rendering/textures/default_filters/anisotropic_filtering_level", (int)level);
        if (viewport is not null)
        {
            viewport.AnisotropicFilteringLevel = level;
            ApplyAntiAliasing(s, viewport);
        }

        Render.Materials.MaterialCompiler.AlphaToCoverage = s.Msaa;

        Render.SpotShadowLight.MapSize = Render.SpotShadowLight.MapSizeFor(s.ShadowQuality);
        Render.SpotShadowLight.SoftRadius = s.ShadowEdgeSmoothing ? Render.RenderK.SpotShadowSoftRadius : 0f;
        Render.SpotShadowLight.HighQualityFilter = s.HighQualityShadows;
        Render.Post.BloomPrefilter.Filtering = s.StableBloom;
        Render.RenderK.HighQualityVision = s.HighQualityVision;
        Render.Rd.RdWorldRenderer.OwnFrameSetting = s.UsesFastRenderer(RenderingServer.GetVideoAdapterType() == RenderingDevice.DeviceType.IntegratedGpu);
    }

    /// <summary>The game viewport's anti-aliasing (rl:gfx.aa): MSAA first, SMAA after the vision modes.</summary>
    public static void ApplyAntiAliasing(GameSettings s, Viewport viewport)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(viewport);
        viewport.Msaa3D = !s.Msaa ? Viewport.Msaa.Disabled : s.MsaaSamples switch
        {
            2 => Viewport.Msaa.Msaa2X,
            4 => Viewport.Msaa.Msaa4X,
            _ => Viewport.Msaa.Msaa8X,
        };
        viewport.ScreenSpaceAA = s.Smaa ? Viewport.ScreenSpaceAAEnum.Smaa : Viewport.ScreenSpaceAAEnum.Disabled;
    }

    /// <summary>The settings file the engine reads at start (project.godot's project_settings_override).</summary>
    public const string StartOverridePath = "user://render_override.cfg";

    /// <summary>Writes the driver and latency settings for the next start, or deletes the file.</summary>
    [OpenScct.Provenance.Provenance(OpenScct.Provenance.ProvenanceKind.Estimated, "rl:gfx.pacing open question: Godot 4.7 offers frame queue 2 to 3 and 2 to 4 swap chain images; Reloaded's latency modes are not decoded")]
    public static void WriteStartOverrides(GameSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        // Always written on Windows, to replace a Direct3D 12 choice from an older build.
        string? driver = OperatingSystem.IsWindows() ? "vulkan" : null;
        bool lowLatency = s.LowLatencyMode != "Off";
        string path = ProjectSettings.GlobalizePath(StartOverridePath);
        try
        {
            if (driver is null && !lowLatency)
            {
                if (System.IO.File.Exists(path))
                {
                    System.IO.File.Delete(path);
                }

                return;
            }

            System.IO.File.WriteAllText(path,
                "; Written by OpenSCCT from settings.json.\n[rendering]\n\n" +
                (driver is not null ? $"rendering_device/driver.windows=\"{driver}\"\n" : "") +
                (lowLatency ? "rendering_device/vsync/swapchain_image_count=2\n" : ""));
        }
        catch (System.IO.IOException e)
        {
            GD.PushWarning($"Could not write {StartOverridePath}: {e.Message}");
        }
        catch (UnauthorizedAccessException e)
        {
            GD.PushWarning($"Could not write {StartOverridePath}: {e.Message}");
        }
    }

    /// <summary>Reads the refresh rate of a new screen. True when the rate or screen changed.</summary>
    public static bool RefreshMonitor(bool force = false)
    {
        if (DisplayServer.GetName() == "headless")
        {
            return false;
        }

        int screen = DisplayServer.WindowGetCurrentScreen();
        if (!force && screen == MonitorScreen)
        {
            return false;
        }

        double hz = RefreshRateForScreen(screen);

        bool changed = screen != MonitorScreen || Math.Abs(hz - MonitorHz) > 0.01;
        MonitorScreen = screen;
        MonitorHz = hz;
        return changed;
    }

    /// <summary>Reads one screen's rate without changing the window's pacing, also for the options.</summary>
    public static double RefreshRateForScreen(int screen)
    {
        if (DisplayServer.GetName() == "headless" || screen < 0 || screen >= DisplayServer.GetScreenCount())
            return DisplayFrameCap.FallbackHz;
        double hz = DisplayServer.ScreenGetRefreshRate(screen);
        return double.IsFinite(hz) && hz >= 1.0 ? hz : DisplayFrameCap.FallbackHz;
    }

    /// <summary>Applies vertical sync and the frame cap. Nothing when headless.</summary>
    public static void ApplyPacing(GameSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (DisplayServer.GetName() == "headless")
        {
            return;
        }

        DisplayServer.VSyncMode vsync = s.VSync ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled;
        if (DisplayServer.WindowGetVsyncMode() != vsync)
        {
            DisplayServer.WindowSetVsyncMode(vsync);
        }

        RefreshMonitor(force: true);
        ApplyFrameCap(s);
    }

    /// <summary>The Monitor setting's screen: 1 is the primary one, then left to right and top to bottom.</summary>
    public static int ScreenForMonitor(int monitor)
    {
        int screens = DisplayServer.GetScreenCount();
        if (screens <= 1)
        {
            return 0;
        }

        int primary = DisplayServer.GetPrimaryScreen();
        List<int> order = Enumerable.Range(0, screens)
            .OrderBy(i => i == primary ? 0 : 1)
            .ThenBy(i => DisplayServer.ScreenGetPosition(i).X)
            .ThenBy(i => DisplayServer.ScreenGetPosition(i).Y)
            .ToList();
        return order[Math.Clamp(monitor - 1, 0, screens - 1)];
    }

    /// <summary>Godot's window mode. Only the exclusive one lets the driver bypass the compositor.</summary>
    public static DisplayServer.WindowMode WindowModeOf(string displayMode) => displayMode switch
    {
        "Fullscreen" => DisplayServer.WindowMode.ExclusiveFullscreen,
        "Windowed" => DisplayServer.WindowMode.Windowed,
        _ => DisplayServer.WindowMode.Fullscreen,
    };

    /// <summary>Applies the window settings. Nothing when headless.</summary>
    public static void ApplyDisplay(GameSettings s, Viewport? viewport = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (DisplayServer.GetName() == "headless")
        {
            return;
        }

        int screen = ScreenForMonitor(s.Monitor);
        DisplayServer.WindowMode mode = WindowModeOf(s.DisplayMode);
        if (DisplayServer.WindowGetCurrentScreen() != screen)
        {
            DisplayServer.WindowSetCurrentScreen(screen);
        }

        DisplayServer.WindowSetMode(mode);
        // Leaving fullscreen can put the window back on the previous screen. Set the screen again after the mode
        // change.
        if (DisplayServer.WindowGetCurrentScreen() != screen)
        {
            DisplayServer.WindowSetCurrentScreen(screen);
        }
        if (mode == DisplayServer.WindowMode.Windowed)
        {
            PlaceWindow(s, screen);
        }

        FitPicture(s, screen);
        if (viewport is not null)
        {
            // DynamicRenderScale owns the scale while it is on. The setting is its upper limit.
            viewport.Scaling3DScale = s.AutoScaleFps > 0 ? Math.Min(viewport.Scaling3DScale, s.RenderScale) : s.RenderScale;
        }

        ApplyRendering(s, viewport);
        ApplyPacing(s);
    }

    /// <summary>The fullscreen picture's size and shape. The monitor's mode stays, which is always safe.</summary>
    private static void FitPicture(GameSettings s, int screen)
    {
        Vector2I area = DisplayServer.ScreenGetSize(screen);
        (int Width, int Height)? chosen = s.DisplayMode == "Windowed" ? null : GameSettings.ParseResolution(s.FullscreenResolution);
        if (chosen is { } size)
        {
            size = ScreenSizes.FitWithin(size, area.X, area.Y);
            // The console or an edited file can set a smaller one, where the menus do not fit.
            chosen = size == (area.X, area.Y) || !ScreenSizes.Allowed(size.Width, size.Height, area.X, area.Y) ? null : size;
        }

        Render.WindowPicture.Resolution = chosen;
        Render.WindowPicture.Aspect = ScreenSizes.AspectOf(s.AspectRatio);
        Render.WindowPicture.KeepShape = s.PictureFit == "Keep";
        if (Engine.GetMainLoop() is SceneTree { Root: { } root })
        {
            Render.WindowPicture.Fit(root);
        }
    }

    /// <summary>Places a window (window_position, rl:gfx.modes). Default leaves the place to the system.</summary>
    private static void PlaceWindow(GameSettings s, int screen)
    {
        if (s.WindowPosition == "Stretched")
        {
            Rect2I usable = DisplayServer.ScreenGetUsableRect(screen);
            DisplayServer.WindowSetSize(usable.Size);
            DisplayServer.WindowSetPosition(usable.Position);
            return;
        }

        if (GameSettings.ParseResolution(s.Resolution) is not { } size)
        {
            return;
        }

        // A size kept from a larger monitor would put the title bar out of reach.
        Vector2I room = DisplayServer.ScreenGetSize(screen);
        size = ScreenSizes.FitWithin(size, room.X, room.Y);
        var wanted = new Vector2I(size.Width, size.Height);
        DisplayServer.WindowSetSize(wanted);
        if (s.WindowPosition == "Centered")
        {
            Vector2I area = DisplayServer.ScreenGetSize(screen);
            Vector2I origin = DisplayServer.ScreenGetPosition(screen);
            DisplayServer.WindowSetPosition(origin + (area - wanted) / 2);
        }
    }

    /// <summary>Sets the volume of every bus. Buses the sound system adds later need another call.</summary>
    public static void ApplyAudio(GameSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        // Headphone positioning is useless in mono and would change the sound.
        Audio.AudioOutput.Configure(s.Accessibility.MonoAudio ? "Speakers" : s.AudioOutputMode, s.AudioOutputDevice);
        ApplyMono(s.Accessibility.MonoAudio);
        EnsureBus(VoiceBus);
        for (int i = 0; i < AudioServer.BusCount; i++)
        {
            string name = AudioServer.GetBusName(i);
            float? volume = name switch
            {
                MasterBus => s.MasterVolume,
                Audio.ReverbBuses.MusicBus => s.MusicVolume,
                Audio.ReverbBuses.MenuMusicBus => s.MenuMusicVolume,
                Audio.ReverbBuses.ObjectiveBus => s.ObjectiveVolume,
                Audio.ReverbBuses.MenuSoundBus => s.MenuSoundVolume,
                VoiceBus => s.VoiceVolume,
                Audio.ReverbBuses.WorldBus or Audio.ReverbBuses.FlatBus => s.SoundVolume,
                _ when name.StartsWith("SvmReverb", StringComparison.Ordinal) => s.SoundVolume,
                _ => null,
            };
            if (volume is { } v)
            {
                if (name is not (MasterBus or VoiceBus)) v *= NonVoiceHeadroom;
                AudioServer.SetBusVolumeDb(i, v <= 0f ? -80f : Mathf.LinearToDb(v));
                if (name == MasterBus) Audio.TestMute.Apply();
            }
        }
    }

    private static AudioEffectStereoEnhance? s_mono;

    /// <summary>Plays the average of both sides on both, last on the master bus.</summary>
    private static void ApplyMono(bool on)
    {
        int master = AudioServer.GetBusIndex(MasterBus);
        if (on == (s_mono is not null) || master < 0) return;
        if (on)
        {
            s_mono = new AudioEffectStereoEnhance { PanPullout = 0f, TimePulloutMs = 0f, Surround = 0f };
            AudioServer.AddBusEffect(master, s_mono);
            return;
        }

        for (int i = AudioServer.GetBusEffectCount(master) - 1; i >= 0; i--)
            if (AudioServer.GetBusEffect(master, i) == s_mono) AudioServer.RemoveBusEffect(master, i);
        s_mono = null;
    }

    private static void EnsureBus(string name)
    {
        if (AudioServer.GetBusIndex(name) >= 0)
        {
            return;
        }

        AudioServer.AddBus();
        int index = AudioServer.BusCount - 1;
        AudioServer.SetBusName(index, name);
        AudioServer.SetBusSend(index, MasterBus);
    }

    /// <summary>Applies the frame cap for the window's screen and vertical sync.</summary>
    public static void ApplyFrameCap(GameSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        int fps = DisplayFrameCap.EngineMaxFps(s.FpsLimit, MonitorHz, s.VSync);
        if (Engine.MaxFps != fps)
        {
            Engine.MaxFps = fps;
        }
    }

    /// <summary>The session's mouse look. Keeps the clutch, which <see cref="OptionsRuntime"/> sets.</summary>
    /// <param name="pad">Uses the controller groups' multipliers.</param>
    public static MouseLook MouseLookOf(GameSettings s, MouseLook? current = null, bool pad = false)
    {
        ArgumentNullException.ThrowIfNull(s);
        MouseLook basis = current ?? new MouseLook();
        LookSettings spy = s.LookOf(merc: false, pad);
        LookSettings merc = s.LookOf(merc: true, pad);
        return basis with
        {
            Pad = pad,
            SpyFreeLookResponse = spy.LookResponse,
            SpyFreeLook = spy.FreeLook,
            SpyGunLook = spy.Look,
            SpyScope = spy.Scope,
            SpyVertical = spy.Vertical,
            SpyCam = spy.Cam,
            MercLook = merc.Look,
            MercScope = merc.Scope,
            MercScopeVertical = merc.ScopeVertical,
            MercVertical = merc.Vertical,
            MercCam = merc.Cam,
            InvertY = s.InvertY,
            InvertXSpy = s.InvertXSpy,
        };
    }
}
