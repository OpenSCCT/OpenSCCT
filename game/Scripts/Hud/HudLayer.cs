using System;
using System.Collections.Generic;
using Godot;
using OpenScct.Core;
using OpenScct.Game.SBase;
using OpenScct.Server;
using OpenScctGame.Hud.Magma;

namespace OpenScctGame.Hud;

/// <summary>Something drawn over the HUD with its font and atlas, such as the chat.</summary>
public interface IHudOverlay
{
    void Draw(MagmaDrawList into, Vector2 screen, WhiteRegion white);
}

/// <summary>
/// The in-game HUD. Each frame it picks the spy page (P_HudATT), the merc page (P_HudDEF), the spectator page
/// (P_SpectatorMode) or an <see cref="IHudPageOverride"/>. Then it adds markers, prompts, console lines and screen
/// effects. Add it with <see cref="Attach"/>, set <see cref="Projector"/> and call <see cref="Connect"/>.
/// </summary>
public partial class HudLayer : CanvasLayer
{
    public const string NodeName = "MagmaHud";
    public const int DefaultLayer = 10;

    private readonly List<MagmaDrawItem> _items = new();
    private readonly List<IHudPageOverride> _overrides = new();
    private readonly List<IHudAreaDriver> _drivers = new();
    private readonly List<IHudOverlay> _overlays = new();
    private readonly MagmaDrawList _overlayList = new();
    private readonly MagmaDrawList _canvasList = new();
    private readonly MagmaDrawList _sfxList = new();
    private readonly HudSnapshot _noPlayer = new();
    private MagmaCanvas? _canvas;
    private Func<SPlayerController?>? _controller;
    private WhiteRegion? _white;

    /// <summary>Recolours the finished frame (the hud_colour setting).</summary>
    public HudTintFilter Tint { get; } = new();

    /// <summary>Applies the Accessibility page to the finished frame.</summary>
    public HudAccessibilityFilter Accessibility { get; } = new();

    public HudCaptions Captions { get; } = new();
    private SPlayerController? _lastController;
    private SHud? _lastHud;
    private bool _mercAimRan;

    public HudLayer()
    {
        Layer = DefaultLayer;
        Receiver = new HudReceiver(this);
    }

    public HudAssets? Assets { get; private set; }

    public HudOptions Options { get; } = new();

    public IHudSource? Source { get; set; }

    public HudSnapshot Snapshot { get; } = new();

    public SpyHudPage? Spy { get; private set; }

    public MercHudPage? Merc { get; private set; }

    public SpectatorHudPage? Spectator { get; private set; }

    /// <summary>The end banner (P_EndGame) once the local controller is in GameEnded, else null.</summary>
    public EndGamePage? EndGame { get; private set; }

    public InteractionPage? Interaction { get; private set; }

    /// <summary>Whether the interaction prompt is on for this side (Options, HUD areas).</summary>
    private bool ShowsInteractionPrompt(HudSide side) =>
        Options.Layout.For(side == HudSide.Merc).GetValueOrDefault("Speak") is not { Visible: false };

    public HudBinocularPages? Binoculars { get; private set; }

    /// <summary>The gadget views: sticky cam, camera network, gadget menus, gas mask, heart sensor.</summary>
    public OpenScctGame.Hud.Gadgets.GadgetHudViews? GadgetViews { get; private set; }

    public HudMarkers Markers { get; } = new();
    public HudTeammateNames TeammateNames { get; } = new();

    /// <summary>The local merc's shock protection, shown on every merc page.</summary>
    public HudShockImmunity ShockImmunity { get; } = new();

    /// <summary>The merc's motion tracking, drawn after the markers.</summary>
    public HudMotionTracking Motion { get; } = new();

    public HudEffects Effects { get; } = new();

    public HudConsole Console { get; } = new();

    /// <summary>Recent match events, shown on every page.</summary>
    public HudActivityFeed Activity { get; } = new();

    public HudActivityFeedDrawer ActivityDrawer { get; } = new();

    /// <summary>Receives the server's HUD calls and chat lines (<see cref="Connect"/>).</summary>
    public HudReceiver Receiver { get; }

    /// <summary>The scope's aim point between ticks (<see cref="HudBinocularAim"/>). Null uses the last tick.</summary>
    public Func<FVector?>? DrawnAimLocation { get; set; }

    /// <summary>The level time between ticks, which keeps fades smooth. Null uses the last tick's.</summary>
    public Func<float>? DrawnTime { get; set; }

    /// <summary>The time of the last effects update, for the frame-rate smoke.</summary>
    public float EffectsTime { get; private set; }

    /// <summary>Projects a world point (uu) to screen pixels. Null behind the camera.</summary>
    public Func<FVector, Vector2?>? Projector
    {
        get => Markers.Projector;
        set => Markers.Projector = value;
    }

    public Func<SPlayerController?>? Controller
    {
        get => _controller;
        set => _controller = value;
    }

    /// <summary>The page drawn last frame, or null without a local player.</summary>
    public HudPage? ActivePage { get; private set; }

    /// <summary>Replaces the viewport's size, for headless checks.</summary>
    public Vector2? ScreenSize { get; set; }

    /// <summary>The screen size of the last frame, in pixels.</summary>
    public Vector2 DrawnScreen { get; private set; }

    /// <summary>Everything drawn last frame.</summary>
    public IReadOnlyList<MagmaDrawItem> Items => _items;

    /// <summary>The screen effects drawn last frame.</summary>
    public MagmaDrawList SfxDrawList => _sfxList;

    /// <summary>Adds a HUD under <paramref name="parent"/>. Null with the reason without UI content.</summary>
    public static HudLayer? Attach(Node parent, Func<SPlayerController?> controller, out string? error, string? contentRoot = null)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(controller);
        HudLayer? layer = Create(out error, contentRoot);
        if (layer is null)
        {
            return null;
        }

        HudAssets assets = layer.Assets!;
        layer.Controller = controller;
        layer.Source = new HudSimReader(controller, (section, key, fallback) => assets.Localize("MagmaDynamic", section, key, fallback), layer.Effects);
        parent.AddChild(layer);
        return layer;
    }

    /// <summary>A HUD without a source, or null with the reason without UI content.</summary>
    public static HudLayer? Create(out string? error, string? contentRoot = null)
    {
        HudAssets? assets = HudAssets.TryLoad(contentRoot, out error);
        if (assets is null)
        {
            return null;
        }

        var layer = new HudLayer { Name = NodeName };
        layer.Init(assets);
        return layer;
    }

    private void Init(HudAssets assets)
    {
        Assets = assets;
        Spy = new SpyHudPage(assets, Options);
        Merc = new MercHudPage(assets, Options);
        Spectator = assets.Hud.Pages.ContainsKey(SpectatorHudPage.PageName) ? new SpectatorHudPage(assets, Options) : null;
        Interaction = new InteractionPage(assets);
        Binoculars = new HudBinocularPages(assets, Options);
        _overrides.Insert(0, Binoculars);
        GadgetViews = OpenScctGame.Hud.Gadgets.GadgetHudViews.Attach(this);
        _white = WhiteRegion.Find(assets);
        Fps.Configure(assets);
        Net.Configure(assets);
        ActivityDrawer.Configure(assets);
        if (assets.TextureSize(HudMarkers.Package, HudMarkers.Atlas) is { } size)
        {
            Markers.AtlasSize = new Vector2(size.X, size.Y);
        }

        _canvas = new MagmaCanvas { Name = "Canvas", Assets = assets };
        AddChild(_canvas);
    }

    /// <summary>Connects the HUD to the server's HUD calls and the chat.</summary>
    public void Connect(ClientSession client)
    {
        ArgumentNullException.ThrowIfNull(client);
        Receiver.Connect(client);
    }

    /// <summary>Adds a driver for areas of another module to the player pages.</summary>
    public void AddDriver(IHudAreaDriver driver)
    {
        ArgumentNullException.ThrowIfNull(driver);
        _drivers.Add(driver);
        foreach (HudPage? page in new HudPage?[] { Spy, Merc })
        {
            page?.Drivers.Add(driver);
        }
    }

    /// <summary>Adds something drawn over the HUD.</summary>
    public void AddOverlay(IHudOverlay overlay)
    {
        ArgumentNullException.ThrowIfNull(overlay);
        _overlays.Add(overlay);
    }

    /// <summary>Adds a page that replaces the player page while it is active.</summary>
    public void AddPageOverride(IHudPageOverride page)
    {
        ArgumentNullException.ThrowIfNull(page);
        _overrides.Add(page);
    }

    /// <summary>Shows the frame-rate readout.</summary>
    public bool ShowFps { get; set; }

    /// <summary>The frame-rate readout.</summary>
    public HudFps Fps { get; } = new();

    /// <summary>Shows the network readout (rl:net.stats).</summary>
    public bool ShowNet { get; set; }

    /// <summary>The network readout. The play scene sets its <see cref="HudNet.Source"/>.</summary>
    public HudNet Net { get; } = new();

    /// <summary>Shows the location above the radar (rl:qol.location, show_location).</summary>
    public bool ShowLocation { get; set; } = true;

    /// <summary>Shows match events as the original's message lines instead of in the feed.</summary>
    public bool ClassicEvents
    {
        get => _classicEvents;
        set
        {
            if (value && !_classicEvents) Activity.Clear();
            _classicEvents = value;
        }
    }

    private bool _classicEvents;

    /// <summary>Shows objective and alarm icons (<see cref="Markers"/>) while Enhanced Reality is on.</summary>
    public bool ShowObjectiveMarkers { get; set; } = true;

    /// <summary>Shows the team's pings (<see cref="TeamPingHud"/>).</summary>
    public bool ShowTeamPings { get; set; } = true;

    public HudLocation Location { get; } = new();

    public Func<string?>? MapName { get; set; }

    /// <summary>The profile's bInFeet: distances in feet (SHud.HudUnit). Applies at once.</summary>
    public bool DistanceInFeet
    {
        get => _feet;
        set
        {
            _feet = value;
            _lastHud?.HudUnit(value);
        }
    }

    private bool _feet;

    public override void _Process(double delta) => Step((float)delta);

    public override void _ExitTree() => Receiver.Disconnect();

    /// <summary>
    /// SHud.PostRender's spectator branch: empties the alarm list and the object markers while the player spectates a
    /// pawn. Not on a dedicated server.
    /// </summary>
    [OpenScct.Provenance.PortOf("uc:SBase.SHud:PostRender", Spec = "spec/hud/counters-and-prompts.md#rules")]
    private static void SpectatorClearsAlarms(SPlayerController pc, SHud hud)
    {
        if (pc.ViewTarget is SBasePawn && HudK.IsSpectating(pc) && pc.Level.GRI is { ServerOnly: false })
        {
            hud.EmptyAlarmsList();
        }
    }

    /// <summary>Updates and draws one HUD frame.</summary>
    public void Step(float dt)
    {
        if (Spy is null || Merc is null || Interaction is null)
        {
            return;
        }

        SPlayerController? pc = _controller?.Invoke() is { bDeleteMe: false } c ? c : null;
        // A message can arrive before the first frame. Bind here too. No controller yet does not mean the session
        // ended.
        if (pc is not null || _lastController is not null)
        {
            Activity.Bind(pc, pc?.Level.TimeSeconds ?? 0f);
        }
        if (!ReferenceEquals(pc, _lastController))
        {
            _lastController = pc;
            Effects.Reset();
            Console.Clear();
            Spectator?.Reset();
            EndGame = null;
        }

        if (pc?.myHUD is SHud fresh && !ReferenceEquals(fresh, _lastHud))
        {
            _lastHud = fresh;
            HudBegin(fresh);
        }

        if (pc is not null)
        {
            HudEventTap.Ensure(pc.XLevel.World, Effects);
            EffectsTime = DrawnTime?.Invoke() ?? pc.Level.TimeSeconds;
            Effects.Update(pc, EffectsTime);
            if (pc.myHUD is SHud shud)
            {
                HudMessages.Tick(shud, shud.sTutoMap.Length > 4);
                SpectatorClearsAlarms(pc, shud);
            }

            // Before the snapshot reads the merc's aim point (spec/hud/merc-reticle.md rule 3).
            _mercAimRan = HudMercAim.Update(pc, ScreenSize ?? GetViewport()?.GetVisibleRect().Size ?? new Vector2(MagmaRenderer.PageWidth, MagmaRenderer.PageHeight));
        }
        else
        {
            _mercAimRan = false;
        }

        // A hidden layer still runs. Keep effects and messages going but draw nothing, like the original's bHideHUD.
        if (!Visible)
        {
            return;
        }

        Snapshot.Clear();
        Source?.Fill(Snapshot);
        Snapshot.EnhancedReality |= Options.EnhancedReality;
        foreach (IHudAreaDriver d in _drivers)
        {
            d.Read(pc, Snapshot);
        }

        // SpawnMagmaHud opens the page once the PRI has a team or only spectates. Until then show nothing, or an online
        // round starts with the spy page and 0 lives.
        if (pc is not null && !MagmaHudOpen(pc))
        {
            Snapshot.Valid = false;
        }

        if (pc is not null && DrawnTime is { } drawnTime)
        {
            Snapshot.TimeSeconds = drawnTime();
        }

        Vector2 screen = ScreenSize ?? GetViewport()?.GetVisibleRect().Size ?? new Vector2(MagmaRenderer.PageWidth, MagmaRenderer.PageHeight);
        DrawnScreen = screen;
        if (Snapshot.Binoculars.Mode == HudBinocularMode.Merc &&
            HudBinocularPages.AimPoint(DrawnAimLocation?.Invoke() ?? Snapshot.Binoculars.AimLocation, Projector, screen, Options.StretchHud) is { } spot)
        {
            Snapshot.SpotReticule = spot;
        }

        if (Binoculars?.Spy is { } binoculars)
        {
            binoculars.Projector = Projector;
        }

        HudPage page = ChoosePage(pc);
        foreach (HudPage? other in new HudPage?[] { Spy, Merc, Spectator })
        {
            if (other is not null && !ReferenceEquals(other, page))
            {
                other.Root.SetVisible(false, children: false);
            }
        }

        page.Update(Snapshot, dt);
        bool playerPage = ReferenceEquals(page, Spy) || ReferenceEquals(page, Merc);
        if (playerPage)
        {
            Interaction.Update(Snapshot, dt, ShowsInteractionPrompt(Snapshot.Side));
        }
        else
        {
            Interaction.Update(_noPlayer, dt);
        }

        Markers.Update(Snapshot, dt);
        ActivePage = Snapshot.Valid ? page : null;

        page.Draw(screen, Snapshot);
        Interaction.Draw(screen);
        if (playerPage && ShowObjectiveMarkers)
        {
            Markers.Draw(Snapshot, screen);
        }
        else
        {
            Markers.DrawList.Clear();
        }

        // The laser's target name shows on the merc page and in the camera network.
        bool mercPage = playerPage && Snapshot.Side == HudSide.Merc;
        bool mercShutdown = ReferenceEquals(page, Merc) && Merc!.ShuttingDown;
        bool camNetwork = IsCamNetworkPage(page);
        SCamNetwork? disabledCamera = camNetwork && pc?.SBPawn?.UsedObject is SCamNetwork { IsShotDisabled: true } camera ? camera : null;
        bool targetName = camNetwork || (mercPage && _mercAimRan && pc?.myHUD is SHud aimHud && aimHud.TargetNameInAimHelper());
        Motion.Update((mercPage || camNetwork) && disabledCamera is null && !mercShutdown ? pc : null, screen, Projector, Options.StretchHud, Assets, targetName, Options.Ultrawide);
        _canvasList.Clear();
        ShockImmunity.Draw(screen, Snapshot, _white, Options.StretchHud,
            suppressed: pc is { bGameEnded: true } || mercShutdown);
        TeammateNames.Draw(playerPage && Snapshot.Valid && !Snapshot.HideHud && !mercShutdown ? pc : null, Projector, screen);
        if (Snapshot.RespawnWeapon is { } weapon && !Snapshot.HideHud && Assets?.TextureSize(HudRespawnWeaponDrawer.Package, HudRespawnWeaponDrawer.Atlas) is { } atlas)
        {
            // BeginRespawnWeaponPick names the key bound to Use.
            HudRespawnWeapon shown = Options.KeyName?.Invoke("bUsing") is { Length: > 0 } key ? weapon with { Key = key } : weapon;
            HudRespawnWeaponDrawer.Draw(_canvasList, screen, shown, new Vector2(atlas.X, atlas.Y));
        }

        Console.Draw(screen, Snapshot.TimeSeconds, !Snapshot.Valid);
        _sfxList.Clear();
        if (_white is { } white && Snapshot.Valid)
        {
            Effects.Sfx.Draw(_sfxList, screen, white, Snapshot.SleepingText, Snapshot.SleepSeconds);
        }

        // GameEnded.BeginState opens P_EndGame over the HUD at once (spec/game/end-of-round.md rule 17).
        if (pc is { bGameEnded: true } && Assets is { } endAssets && endAssets.Hud.Pages.ContainsKey(EndGamePage.PageName))
        {
            EndGame ??= new EndGamePage(endAssets);
            EndGame.Show(EndGamePage.AreaFor(pc, pc.myHUD is SHud endHud && endHud.sTutoMap.Length > 4));
            EndGame.Update(dt, screen);
        }
        else if (pc is not { bGameEnded: true })
        {
            EndGame = null;
        }

        var editorLayout = Options.Layout.For(Snapshot.Side == HudSide.Merc);
        MagmaDrawItem? disabledFeed = null;
        _overlayList.Clear();
        if (_white is { } overlayWhite)
        {
            if (Snapshot.Valid && disabledCamera is not null)
            {
                Color black = Colors.Black;
                disabledFeed = new MagmaDrawItem
                {
                    Path = "CamNetwork/Disabled", Kind = MagmaWidgetKind.Image,
                    Package = overlayWhite.Package, Texture = overlayWhite.Texture,
                    Points = [Vector2.Zero, new Vector2(screen.X, 0), screen, new Vector2(0, screen.Y)],
                    Uvs = [overlayWhite.Uv, overlayWhite.Uv, overlayWhite.Uv, overlayWhite.Uv],
                    Colors = [black, black, black, black],
                };
                float height = 24f * screen.Y / MagmaRenderer.PageHeight;
                string message = string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"CAMERA DISABLED - RECONNECTING IN {disabledCamera.DisabledSeconds}s");
                _overlayList.Items.Add(HudText.Item("CamNetwork/Countdown", message,
                    new Rect2(0, (screen.Y - height) / 2, screen.X, height), height, MagmaAlign.Center, Colors.White));
            }

            Captions.Draw(_overlayList, screen, overlayWhite, editorLayout.GetValueOrDefault("Captions"));
            foreach (IHudOverlay o in _overlays)
            {
                o.Draw(_overlayList, screen, overlayWhite);
            }
        }

        // The performance readouts come first, because the activity feed avoids them.
        Fps.Add(dt);
        Fps.Draw(screen, ShowFps, editorLayout.GetValueOrDefault("Fps"));
        Net.FpsBounds = Fps.Bounds;
        Net.Draw(screen, dt, ShowNet, Fps.DrawList.Items.Count > 0, editorLayout.GetValueOrDefault("Network"));
        ActivityDrawer.Draw(screen, Activity.Entries, Snapshot.TimeSeconds,
            page, Fps.DrawList.Items, Net.DrawList.Items,
            Snapshot.Valid && !Snapshot.HideHud && !mercShutdown, editorLayout.GetValueOrDefault("Activity"),
            layoutPage: Snapshot.Side == HudSide.Merc ? Merc : Spy);

        HudEditorTransform.Apply(Console.DrawList.Items, editorLayout, screen);
        _items.Clear();
        if (Snapshot.Valid)
        {
            // Hide only the camera picture. Its frame, controls and readouts stay on top.
            if (disabledFeed is not null) _items.Add(disabledFeed);
            // Below the page's gas mask, shock, foam and flash layers.
            _items.AddRange(ShockImmunity.DrawList.Items);
            bool activityDrawn = false;
            foreach (MagmaDrawItem item in page.DrawList.Items)
            {
                // The merc's white-out is part of the page, not of the effects drawn later.
                if (!activityDrawn && item.Path.StartsWith("Flash/", StringComparison.Ordinal))
                {
                    _items.AddRange(ActivityDrawer.DrawList.Items);
                    activityDrawn = true;
                }
                _items.Add(item);
            }
            _items.AddRange(Interaction.DrawList.Items);
            _items.AddRange(Markers.DrawList.Items);
            _items.AddRange(TeammateNames.DrawList.Items);
            _items.AddRange(Motion.DrawList.Items);
            _items.AddRange(_canvasList.Items);
            _items.AddRange(Console.DrawList.Items);
            if (!activityDrawn) _items.AddRange(ActivityDrawer.DrawList.Items);
            _items.AddRange(_sfxList.Items);
        }

        if (EndGame is not null)
        {
            _items.AddRange(EndGame.DrawList.Items);
        }

        _items.AddRange(_overlayList.Items);
        _items.AddRange(Fps.DrawList.Items);
        _items.AddRange(Net.DrawList.Items);
        string place = Snapshot.Valid && !Snapshot.HideHud && !mercShutdown && pc is not null
            ? HudLocation.NameAt(pc.ViewTarget as OpenScct.Core.Engine.Pawn ?? pc.Pawn) : "";
        Location.Draw(screen, Location.Readable(MapName?.Invoke(), place), ShowLocation, page);
        HudEditorTransform.Apply(Location.DrawList.Items, editorLayout, screen);
        _items.AddRange(Location.DrawList.Items);

        IReadOnlyList<MagmaDrawItem> frame = Tint.Apply(_items, OpenScctGame.Options.SettingsStore.Current.HudColour);
        _canvas?.Submit(Accessibility.Apply(frame, screen, _white, _canvas.Assets));
    }

    /// <summary>
    /// The HUD's part of <c>SHud.PostNetBeginPlay</c>: Enhanced Reality on (level 1), the distance unit from the
    /// settings and the connected players list hidden.
    /// </summary>
    [OpenScct.Provenance.Uc("SBase.SHud.PostNetBeginPlay", Sha1 = "8a024f36ed1c77b91eca0c49848710adb3540a12")]
    private void HudBegin(SHud hud)
    {
        hud.EnhancedRealityLevel = 1;
        hud.HudUnit(DistanceInFeet);
        hud.bShowConnectedPlayers = false;
    }

    /// <summary>
    /// SPlayerController.SpawnMagmaHud's condition: a pure spectator gets the spectator page, others their team's.
    /// Without a team yet there is no page.
    /// </summary>
    [OpenScct.Provenance.Uc("SBase.SPlayerController.SpawnMagmaHud", Sha1 = "c9df8bea76411484296edf8ca5f1ca80cc48b894")]
    [OpenScct.Provenance.Provenance(OpenScct.Provenance.ProvenanceKind.Decoded, "SPlayerController.PlayerAreReady calls SpawnMagmaHud; it reads PRI.bOnlySpectator and PRI.Team.TeamIndex")]
    public static bool MagmaHudOpen(SPlayerController pc) =>
        pc?.PlayerReplicationInfo is { } pri && (pri.bOnlySpectator || pri.Team is not null);

    /// <summary>Whether this is the camera network's page, which also draws motion tracking.</summary>
    private bool IsCamNetworkPage(HudPage page) => ReferenceEquals(page, GadgetViews?.CamNetwork);

    /// <summary>Picks the page: an active override, the spectator page, else the side's.</summary>
    private HudPage ChoosePage(SPlayerController? pc)
    {
        foreach (IHudPageOverride o in _overrides)
        {
            if (o.ActivePage(pc, Snapshot) is { } p)
            {
                return p;
            }
        }

        if (Snapshot.Spectator.Active && Spectator is not null)
        {
            return Spectator;
        }

        return Snapshot.Side == HudSide.Merc ? Merc! : Spy!;
    }
}
