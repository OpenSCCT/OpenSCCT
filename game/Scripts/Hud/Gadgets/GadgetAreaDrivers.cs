using System;
using System.Collections.Generic;
using Godot;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScctGame.Hud.Magma;

namespace OpenScctGame.Hud.Gadgets;

/// <summary>A sound a gadget view asks for, played on the local machine.</summary>
public readonly record struct GadgetHudSound(Actor Source, AssetRef Sound);

/// <summary>
/// The gadget menus (spec/equipment/gadget-hud.md rules 14 to 17). Restarts the area when the menu opens, fills the
/// lines and puts the arrow beside the selected one.
/// </summary>
public abstract class GadgetMenuDriver : IHudAreaDriver
{
    public static readonly Color SelectedColour = new(1f, 1f, 1f, 1f);

    /// <summary>Unselected line colour (200,200,200).</summary>
    public static readonly Color NormalColour = new(200f / 255f, 200f / 255f, 200f / 255f, 1f);

    /// <summary>Unavailable line colour (128,128,128,128).</summary>
    public static readonly Color UnavailableColour = new(128f / 255f, 128f / 255f, 128f / 255f, 128f / 255f);

    private readonly string _area;
    private readonly string _linePrefix;
    private GadgetMenu? _menu;

    protected GadgetMenuDriver(string area, string linePrefix)
    {
        _area = area;
        _linePrefix = linePrefix;
        Areas = [area];
    }

    public abstract HudSide? Side { get; }

    public IReadOnlyCollection<string> Areas { get; }

    /// <summary>The menu shown last frame, or null.</summary>
    public GadgetMenu? Menu => _menu;

    public void Read(SPlayerController? pc, HudSnapshot s) => _menu = Build(pc);

    protected abstract GadgetMenu? Build(SPlayerController? pc);

    /// <summary>The node that holds the lines: the page instance or one inside it.</summary>
    protected virtual MagmaNode? Lines(MagmaNode area) => area;

    public void Drive(HudPage page, HudSnapshot s, float dt)
    {
        ArgumentNullException.ThrowIfNull(page);
        MagmaNode? area = page.Area(_area);
        if (area is null)
        {
            return;
        }

        if (_menu is null || !s.HasPawn)
        {
            HudPage.Hide(area);
            return;
        }

        if (!area.Visible)
        {
            area.Restart();
        }

        MagmaNode lines = Lines(area) ?? area;
        lines.Widget("A_button").Hidden = true;
        for (int i = 0; i < _menu.Lines.Count; i++)
        {
            string widget = _linePrefix + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (lines.Area.WidgetIndex(widget) < 0)
            {
                continue;
            }

            GadgetMenuLine line = _menu.Lines[i];
            MagmaOverride o = lines.Widget(widget);
            o.Text = line.Text;
            switch (line.Look)
            {
                case GadgetMenuLineLook.Untouched:
                    continue;
                case GadgetMenuLineLook.Unavailable:
                    o.Color = UnavailableColour;
                    break;
                case GadgetMenuLineLook.Selected:
                    o.Color = SelectedColour;
                    MoveArrow(lines, widget);
                    break;
                default:
                    o.Color = NormalColour;
                    break;
            }
        }
    }

    /// <summary>Moves the arrow to the selected line's height.</summary>
    private static void MoveArrow(MagmaNode lines, string widget)
    {
        int arrow = lines.Area.WidgetIndex("PC_button");
        int line = lines.Area.WidgetIndex(widget);
        if (arrow < 0 || line < 0 || lines.Area.Widgets[arrow].Keys.Count == 0 || lines.Area.Widgets[line].Keys.Count == 0)
        {
            return;
        }

        Rect4 home = lines.Area.Widgets[arrow].Keys[0].Rect;
        Rect4 to = lines.Area.Widgets[line].Keys[0].Rect;
        lines.Widget("PC_button").Pos = new Vector2(home.L, to.T);
    }
}

/// <summary>The sticky cam menu on P_HudATT (rules 14 and 15).</summary>
public sealed class StickyCamMenuDriver : GadgetMenuDriver
{
    public StickyCamMenuDriver()
        : base("StickyCamInteraction", "textSticky")
    {
    }

    public override HudSide? Side => HudSide.Spy;

    protected override GadgetMenu? Build(SPlayerController? pc) => GadgetHudRules.StickyCamMenu(pc);
}

/// <summary>The mine menu on P_HudDEF (rules 16 and 17).</summary>
public sealed class MineMenuDriver : GadgetMenuDriver
{
    public MineMenuDriver()
        : base("MineInteraction", "textMine")
    {
    }

    public override HudSide? Side => HudSide.Merc;

    protected override GadgetMenu? Build(SPlayerController? pc) => GadgetHudRules.MineMenu(pc);

    protected override MagmaNode? Lines(MagmaNode area) => area.Find("Element");
}

/// <summary>
/// The gas mask, MaskGas on P_HudDEF (rules 18 to 21): the frame and air gauge while it is selected, the breathing
/// loops while air flows.
/// </summary>
public sealed class GasMaskDriver : IHudAreaDriver
{
    private GasMaskView _view;
    private bool _lowAirLatch;

    public HudSide? Side => HudSide.Merc;

    public IReadOnlyCollection<string> Areas { get; } = ["MaskGas"];

    /// <summary>Last frame's inputs.</summary>
    public GasMaskView View => _view;

    public void Read(SPlayerController? pc, HudSnapshot s) => _view = GadgetHudRules.GasMask(pc);

    public void Drive(HudPage page, HudSnapshot s, float dt)
    {
        ArgumentNullException.ThrowIfNull(page);
        MagmaNode? area = page.Area("MaskGas");
        if (area is null)
        {
            return;
        }

        MagmaNode? mask = area.Find("Mask");
        MagmaNode? gauge = area.Find("Jauge");
        if (!_view.Shown || !s.HasPawn)
        {
            HudPage.Hide(area);
            return;
        }

        if (!area.Visible || mask is not { Visible: true })
        {
            area.SetVisible(true, children: false);
            area.SetFrame(0);
            area.Playing = false;
            mask?.Restart();
            gauge?.SetVisible(true);
            _lowAirLatch = false;
        }

        MagmaNode? normal = mask?.Find("RespirationMask");
        MagmaNode? fast = mask?.Find("RespirationMask2");
        if (_view.Worn)
        {
            if (_view.LowAir && !_lowAirLatch)
            {
                _lowAirLatch = true;
                if (fast is { Visible: false })
                {
                    HudPage.Hide(normal);
                    fast.Restart();
                }
            }
            else if (normal is { Visible: false })
            {
                HudPage.Hide(fast);
                normal.Restart();
            }
        }
        else
        {
            HudPage.Hide(normal);
            HudPage.Hide(fast);
        }

        if (gauge is not null)
        {
            gauge.SetFrame(_view.GaugeFrame);
            gauge.Playing = false;
        }
    }
}

/// <summary>
/// The heart sensor in the spy's radar (rules 22 to 28) and the mercs it marks. Radar/Heart scans. Radar/Heart1 shows
/// while something is in the cone. When they change over, one continues at the other's frame.
/// </summary>
public sealed class HeartSensorDriver : IHudAreaDriver
{
    private HeartCone _cone;
    private SGadHeartBeatSensor? _sensor;
    private SBasePawn? _radarOwner;
    private bool _detectedLastFrame;
    private float _now;
    private float _lastDetectedSound;
    private int _lastFrame;
    private MagmaNode? _shown;

    public HudSide? Side => HudSide.Spy;

    /// <summary>None: the cones are inside the radar, which the spy page drives.</summary>
    public IReadOnlyCollection<string> Areas { get; } = [];

    /// <summary>The cone shown last frame.</summary>
    public HeartCone Cone => _cone;

    /// <summary>Plays the detected heartbeat and the scan ping.</summary>
    public Action<GadgetHudSound>? PlaySound { get; set; }

    /// <summary>How many scan pings were played.</summary>
    public int CheckSounds { get; private set; }

    public int DetectedSounds { get; private set; }

    public void Read(SPlayerController? pc, HudSnapshot s)
    {
        ArgumentNullException.ThrowIfNull(s);
        _cone = GadgetHudRules.Heart(pc);
        _sensor = pc?.SBPawn?.SelectedGadget as SGadHeartBeatSensor;
        _now = pc?.Level.TimeSeconds ?? 0f;
        if (!ReferenceEquals(_radarOwner, pc?.SBPawn))
        {
            _radarOwner = pc?.SBPawn;
            _detectedLastFrame = false;
        }

        if (!_detectedLastFrame || pc?.XLevel is null || pc.SBPawn is not { SPawnType: 0 } own)
        {
            return;
        }

        // The native radar 0x10b2d410 runs first and uses the previous detection. Keep the simulation's marks between
        // frames, or they flicker above 60 Hz. Spy-bulleted mercs already have a blip.
        foreach (SBasePawn q in pc.XLevel.AllActors<SBasePawn>())
        {
            if (!ReferenceEquals(q, own) && q.SPawnType != 0 && q.bDetectedByHBS && !(q.bSpyBulletOn && q.iTeamSpying == 0f))
            {
                s.Blips.Add(new HudBlip(HudBlipKind.Enemy, q.Location));
            }
        }
    }

    public void Drive(HudPage page, HudSnapshot s, float dt)
    {
        ArgumentNullException.ThrowIfNull(page);
        MagmaNode? idle = page.Area("Radar/Heart");
        MagmaNode? hit = page.Area("Radar/Heart1");
        if (idle is null || hit is null)
        {
            _detectedLastFrame = false;
            return;
        }

        _detectedLastFrame = _cone == HeartCone.Detected;
        // In the original both cones keep their clocks running while hidden. Stopping one changes the wave and ping
        // when it shows again.
        idle.TickWhenHidden = true;
        hit.TickWhenHidden = true;
        // An unplaced spot at (0, 0). HudRadar already draws the detected enemies.
        hit.Widget("spot").Hidden = true;

        // The radar hides both cones before this runs. Show them without a restart to keep their clocks.
        switch (_cone)
        {
            case HeartCone.Hidden:
                // Only a visible Heart stops when the gadget is deselected. A hidden one keeps running, like Heart1.
                if (ReferenceEquals(_shown, idle))
                {
                    idle.Playing = false;
                }

                idle.SetVisible(false);
                hit.SetVisible(false);
                _shown = null;
                return;
            case HeartCone.Idle:
                hit.SetVisible(false);
                idle.SetVisible(true);
                idle.SetFrame(0);
                idle.Playing = false;
                _shown = idle;
                // A drawn gun resets both clocks and the wrap check. Holstering resets only Heart. The next scan
                // continues Heart1's loop.
                if (_sensor?.OwnerPawn is { WeaponLoaded: not 0 })
                {
                    hit.SetFrame(0);
                    hit.Playing = false;
                    _lastFrame = 0;
                }

                return;
            case HeartCone.Detected:
                ShowPlaying(hit, idle);
                if (GadgetHudRules.HeartDetectedSoundDue(_now, _lastDetectedSound))
                {
                    _lastDetectedSound = _now;
                    DetectedSounds++;
                    Play(_sensor?.Snd_DetectedPawn);
                }

                break;
            default:
                ShowPlaying(idle, hit);
                break;
        }

        int frame = HeartFrame(_shown!);
        if (frame < _lastFrame)
        {
            CheckSounds++;
            Play(_sensor?.Snd_Check);
        }

        _lastFrame = frame;
    }

    /// <summary>Shows a cone. If it was not up last frame it starts at the other one's frame.</summary>
    private void ShowPlaying(MagmaNode to, MagmaNode other)
    {
        if (!ReferenceEquals(_shown, to) || !to.Playing)
        {
            // Do not reset the wrap check here: a change at the loop's wrap would lose the scan ping.
            to.SetFrame(HeartFrame(other));
        }

        other.SetVisible(false);
        to.SetVisible(true);
        to.Playing = true;
        _shown = to;
    }

    // The native GetFrame 0x10ba48a0 rounds halfway up. MagmaNode.Frame floors, for the keyframe actions.
    private static int HeartFrame(MagmaNode node) => (int)MathF.Floor(node.FrameF + .5f);

    private void Play(AssetRef? sound)
    {
        if (_sensor is not null && sound is { IsNone: false } s)
        {
            PlaySound?.Invoke(new GadgetHudSound(_sensor, s));
        }
    }
}
