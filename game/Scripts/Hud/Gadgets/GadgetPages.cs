using System;
using System.Globalization;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScctGame.Hud.Magma;

namespace OpenScctGame.Hud.Gadgets;

/// <summary>
/// A full gadget page (spec/equipment/gadget-hud.md rule 5), active while the controller's HUD is in its view. Starts
/// afresh on every entry, because the original creates a new page each time.
/// </summary>
public abstract class GadgetViewPage : HudPage, IHudPageOverride
{
    private bool _active;

    protected GadgetViewPage(HudAssets assets, string pageName, HudOptions? options, GadgetView view)
        : base(assets, pageName, options)
    {
        View = view;
    }

    public GadgetView View { get; }

    /// <summary>How often the view was entered.</summary>
    public int Entries { get; private set; }

    protected SPlayerController? Controller { get; private set; }

    public HudPage? ActivePage(SPlayerController? pc, HudSnapshot s)
    {
        ArgumentNullException.ThrowIfNull(s);
        bool active = s.Valid && !s.Spectator.Active && GadgetHudRules.ViewOf(pc) == View;
        Controller = pc;
        if (active && !_active)
        {
            Entries++;
            Enter();
        }

        _active = active;
        return active ? this : null;
    }

    /// <summary>The native page init: resets and hides every area. Then starts the page's own.</summary>
    protected virtual void Enter()
    {
        foreach (MagmaNode child in Root.Children)
        {
            child.SetFrame(0);
            child.Playing = false;
            child.SetVisible(false);
            child.PositionOverride = null;
        }

        Hide(Area("GameInvite"));
    }

    /// <summary>The name of the key bound to <paramref name="action"/>, or the stock key without a layout.</summary>
    protected string KeyName(string action, string stockKey)
    {
        if (Options.KeyName is { } name)
        {
            return name(action) ?? "";
        }

        return stockKey.Length == 0 ? "" : Assets.KeyDisplayName(stockKey);
    }

    /// <summary>The zoom keys (rules 7 and 12).</summary>
    protected string ZoomKeys() =>
        string.Create(CultureInfo.InvariantCulture, $"{KeyName("WheelUp", "MouseWheelUp")} / {KeyName("WheelDown", "MouseWheelDown")}");

    /// <summary>The key bound to AltFire (stock: right mouse button), which exits.</summary>
    protected string ExitKey() => KeyName("AltFire", "RightMouse");

    /// <summary>The Use key (gas, next camera).</summary>
    protected string UseKey() => KeyName("bUsing", "Shift");
}

/// <summary>P_StickyCam, the spy's sticky cam view (gadget-hud.md rules 6 to 8). Only the key help changes.</summary>
public sealed class StickyCamPage : GadgetViewPage
{
    public const string PageName = "P_StickyCam";

    private static readonly string[] ConsoleWidgets =
        ["IconStickyCamUp", "IconStickyCamA", "IconStickyCamB", "textStickyCam1", "textStickyCam2", "textStickyCam3"];

    private string _keys = "";

    public StickyCamPage(HudAssets assets, HudOptions? options = null)
        : base(assets, PageName, options, GadgetView.StickyCam)
    {
        // Full-screen like the binoculars, not limited to the 4:3 middle.
        Renderer.StretchAll = true;
    }

    public override HudSide Side => HudSide.Spy;

    public MagmaNode? Frame => Area("StickyCam");

    protected override void Enter()
    {
        base.Enter();
        if (Frame is { } frame)
        {
            frame.Restart();
            foreach (string w in ConsoleWidgets)
            {
                frame.Widget(w).Hidden = true;
            }

            Hide(frame.Find("cadre"));
        }

        WriteBindings();
    }

    protected override void Drive(HudSnapshot s, float dt)
    {
        if (Keys() != _keys)
        {
            WriteBindings();
        }
    }

    private string Keys() => ZoomKeys() + "|" + UseKey() + "|" + ExitKey();

    private void WriteBindings()
    {
        _keys = Keys();
        SetText(Frame, "PCtextStickyCam1Binding", ZoomKeys());
        SetText(Frame, "PCtextStickyCam2Binding", UseKey());
        SetText(Frame, "PCtextStickyCam3Binding", ExitKey());
    }
}

/// <summary>
/// P_CamNetWork, the merc's camera network view (gadget-hud.md rules 9 to 13): camera name, ALERT box while a spy hacks
/// and key help.
/// </summary>
public sealed class CamNetworkPage : GadgetViewPage
{
    public const string PageName = "P_CamNetWork";

    private static readonly string[] ConsoleWidgets =
        ["IconStickyCamUp", "IconCamNetA", "IconCamNetB", "IconCamNetX", "textCamNetwork1", "textCamNetwork2", "textCamNetwork3", "textCamNetwork5"];

    private string _keys = "";

    public CamNetworkPage(HudAssets assets, HudOptions? options = null)
        : base(assets, PageName, options, GadgetView.CamNetwork)
    {
        // Full-screen like the sticky cam and binoculars.
        Renderer.StretchAll = true;
    }

    public override HudSide Side => HudSide.Merc;

    public MagmaNode? Frame => Area("Camnetwork");

    public string CameraName { get; private set; } = "";

    /// <summary>Whether the ALERT box is up.</summary>
    public bool Alert => Area("Alert") is { Visible: true };

    protected override void Enter()
    {
        base.Enter();
        CameraName = "";
        if (Frame is { } frame)
        {
            frame.Restart();
            foreach (string w in ConsoleWidgets)
            {
                frame.Widget(w).Hidden = true;
            }

            SetText(frame, "textCamNetwork4", "");
        }

        WriteBindings();
    }

    protected override void Drive(HudSnapshot s, float dt)
    {
        if (GadgetHudRules.CamNetworkName(Controller) is { } name && name != CameraName)
        {
            CameraName = name;
            SetText(Frame, "textCamNetwork4", name);
        }

        SetShown(Area("Alert"), GadgetHudRules.CamNetworkAlert(Controller?.myHUD as SHud));
        if (Keys() != _keys)
        {
            WriteBindings();
        }
    }

    /// <summary>The keys for next and previous camera: Use and back-to-wall if bound (rule 12).</summary>
    private string CameraKeys()
    {
        string use = UseKey();
        string btw = KeyName("bUseBackToWall", "");
        return btw.Length > 0 ? use + " / " + btw : use;
    }

    private string Keys() => ZoomKeys() + "|" + CameraKeys() + "|" + ExitKey();

    private void WriteBindings()
    {
        _keys = Keys();
        SetText(Frame, "PCtextCamNetwork1Binding", ZoomKeys());
        SetText(Frame, "PCtextCamNetwork2Binding", CameraKeys());
        SetText(Frame, "PCtextCamNetwork3Binding", ExitKey());
    }
}
