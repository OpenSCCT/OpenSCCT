using Godot;
using OpenScct.Game.Objectives;
using OpenScct.Provenance;
using OpenScctGame.Hud.Magma;

namespace OpenScctGame.Hud;

/// <summary>
/// P_HudATT, the spy's page (docs/HUD.md): health and energy gauges, radar, objectives count, countdown and alarm
/// boxes, gadget box, time limit, message areas, the sneak icon, the throw charge, the Speak/Hack prompt, the coop
/// icons, the tutorial message and the connected players.
/// </summary>
public sealed class SpyHudPage : HudPage
{
    public const string PageName = "P_HudATT";

    private static readonly string[] CoopAreas = ["Coop1", "Coop2", "Coop3", "Coop4"];

    private static readonly Color LowEnergyTint = new(1f, 182f / 255f, 68f / 255f, 1f);
    // Remove the fill's authored blue before applying amber; multiplying keeps its animated alpha intact.
    private static readonly Color LowEnergyFillTint = new(255f / 45f, 182f / 149f, 68f / 210f, 1f);

    private readonly HudRadar? _radar;

    public SpyHudPage(HudAssets assets, HudOptions? options = null)
        : base(assets, PageName, options)
    {
        if (Area("Radar") is { } radar)
        {
            _radar = new HudRadar(radar, merc: false);
        }

        // Console-only button art of the prompt is hidden by the spy init.
        if (Area("Speak") is { } speak)
        {
            foreach (string element in new[] { "Element1", "Element2", "Element3", "Element4" })
            {
                speak.Widget(element).Hidden = true;
            }
        }
    }

    public override HudSide Side => HudSide.Spy;

    public HudRadar? Radar => _radar;

    protected override void Drive(HudSnapshot s, float dt)
    {
        DriveHealth(s, dt);
        DriveEnergy(s);
        DriveObjectives(s);
        DriveChrono(s);
        DriveCountdowns(s);
        DriveGadget(s);
        DriveMessages(s);
        DriveTutorial(s);
        DrivePlayers(s);
        DriveBallistic(Area("Ballistic"), s.Ballistic);
        _radar?.Update(s);
        DriveCoop(s);

        // The sneak icon fades in while not running fast; the game rewinds it to its invisible first frame otherwise.
        SetShown(Area("Spy_Speed"), s.HasPawn && !s.FastSpeed);

        MagmaNode? speak = Area("Speak");
        SetShown(speak, s.SpeakPrompt.Length > 0);
        SetText(speak, "_TextSpeakATT", s.SpeakPrompt);

        HideAll("StickyCamInteraction", "GameInvite");
    }

    /// <summary>Energie: shown below maximum energy or throughout cloak activation and its fade.</summary>
    private void DriveEnergy(HudSnapshot s)
    {
        MagmaNode? energy = Area("Energie");
        bool shown = s.HasPawn && s.EnergyLevelMax > 0 && (s.EnergyLevel < s.EnergyLevelMax || s.CloakEngaged);
        SetShown(energy, shown, restart: false);
        if (shown && energy is not null)
        {
            float percent = s.EnergyLevel * 100f / s.EnergyLevelMax;
            DriveGauge(energy, percent);
            bool low = percent <= 20f;
            energy.Widget("jaugeinterne").Tint = low ? LowEnergyFillTint : null;
            energy.Widget("jaugeindicator_gauche").Tint = low ? LowEnergyTint : null;
            energy.Widget("jaugeindicator_droite").Tint = low ? LowEnergyTint : null;
        }
    }

    /// <summary>
    /// Coop icons (spec/hud/counters-and-prompts.md rules 4 to 6): one of Move_coop..4 plays from frame 0 when it
    /// appears, its console button art hidden; the others hide.
    /// </summary>
    private void DriveCoop(HudSnapshot s)
    {
        MagmaNode? coop = Area("Coop");
        SetShown(coop, true, restart: false);
        int shown = s.Coop switch
        {
            HudCoopIcon.OfferLadder => 0,
            HudCoopIcon.ClimbMate => 1,
            HudCoopIcon.LedgeHoist => 2,
            HudCoopIcon.BoostedUp => 3,
            _ => -1,
        };
        for (int i = 0; i < CoopAreas.Length; i++)
        {
            MagmaNode? icon = coop?.Find(CoopAreas[i]);
            if (i != shown)
            {
                Hide(icon);
                continue;
            }

            if (icon is { Visible: false })
            {
                icon.Restart();
                icon.Find("button_white")?.SetVisible(false);
            }
        }
    }

    protected override void DrawCanvas(Vector2 screen, HudSnapshot s)
    {
        const MagmaAnchor anchor = MagmaAnchor.Center;
        if (s.RemoteHack is { } hack)
        {
            DrawRemoteHack(hack, anchor);
        }

        DrawModem(s.Modem, anchor);

        if (s.Gadget is { } gadget) DrawMineHack(gadget, anchor);
    }

    /// <summary>The progress of a mine hack, or how to start one while a mine is in reach.</summary>
    private void DrawMineHack(HudGadget gadget, MagmaAnchor anchor)
    {
        bool running = gadget.MineHackPercent > 0;
        if (!running && !gadget.MineInReach) return;
        string use = KeyName("AltFire", "RightMouse");
        string text = running ? "Hacking mine" : use.Length > 0 ? $"Hold {use} - Hack mine" : "Hack mine";
        ExtraText("MineHack/Label", text, new Rect4(160f, 271f, 480f, 286f), anchor, MagmaAlign.Center, HudK.SpyColour);
        if (running) ProgressBar("MineHack", new Vector2(276f, 289f), 88f, gadget.MineHackPercent / 100f, anchor, HudK.SpyColour);
    }

    /// <summary>
    /// The key that starts the hack, or its progress, with three signal bars: the nearer, the more, and the faster.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "Double Agent shows \"Hack\" (HUD_text HUD_INTERACTION_HACK), a progress strip and one signal bar for each zone")]
    [Provenance(ProvenanceKind.Estimated, "Double Agent draws strip and bars on the unit in the spy's hand. Here they stand on the HUD")]
    private void DrawRemoteHack(HudRemoteHack hack, MagmaAnchor anchor)
    {
        string use = KeyName("bUsing", "Shift");
        string text = !hack.Running ? (use.Length > 0 ? use + " - Hack" : "Hack") :
            hack.Percent >= 0 ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Hacking {hack.Percent}%") : "Hacking";
        ExtraText("RemoteHack/Label", text, new Rect4(240f, 386f, 400f, 401f), anchor, MagmaAlign.Center, HudK.SpyColour);
        for (int i = 0; i < 3; i++)
        {
            bool lit = i < 3 - hack.Zone;
            ProgressBar("RemoteHack/Signal" + i, new Vector2(302f + i * 13f, 406f), 10f, lit ? 1f : 0f, anchor, HudK.SpyColour);
        }

        if (hack is { Running: true, Percent: >= 0 })
        {
            ProgressBar("RemoteHack", new Vector2(276f, 414f), 88f, hack.Percent / 100f, anchor, HudK.SpyColour);
        }
    }

    /// <summary>At a PS2 bomb target: how to select the modem, how to place it, or where to stand for it.</summary>
    private void DrawModem(Ps2ModemStep step, MagmaAnchor anchor)
    {
        string text = step switch
        {
            Ps2ModemStep.Select => Bound("bUsing", "Shift") + "Select modem",
            Ps2ModemStep.Place => Bound("AltFire", "RightMouse") + "Place modem",
            Ps2ModemStep.FaceWall => "Face a wall close to the target",
            Ps2ModemStep.Fetch => "Take another modem at an ammo crate",
            _ => "",
        };
        // Above the line of the hack from a distance.
        ExtraText("Modem/Label", text, new Rect4(160f, 368f, 480f, 383f), anchor, MagmaAlign.Center, HudK.SpyColour);

        string Bound(string command, string stockKey)
        {
            string key = KeyName(command, stockKey);
            return key.Length > 0 ? key + " - " : "";
        }
    }

    protected override void DrawExtras(HudSnapshot s)
    {
        // Above the gadget box (462, 369), right anchored like it.
        ExtraText("Vision/Name", s.VisionName, new Rect4(462f, 350f, 591f, 366f), MagmaAnchor.Right, MagmaAlign.Center,
            HudK.SpyColour);
    }
}
