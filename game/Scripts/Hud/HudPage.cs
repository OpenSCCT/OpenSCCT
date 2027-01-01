using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using OpenScctGame.Controls;
using OpenScctGame.Hud.Magma;
using OpenScctGame.Play.Session;

namespace OpenScctGame.Hud;

/// <summary>HUD switches the original pages do not have.</summary>
public sealed class HudOptions
{
    public OpenScctGame.Options.HudEditorSettings Layout { get; set; } = new();

    /// <summary>
    /// Adds the merc's fire mode under the ammunition count and the vision mode above the gadget box. The original
    /// shows them only on the rifle's sight screen and through the picture.
    /// </summary>
    public bool SliceExtras { get; set; } = true;

    /// <summary>Forces the objective markers on until the player uses SwitchEnhancedReality.</summary>
    public bool EnhancedReality { get; set; } = true;

    /// <summary>Stretches the pages over the whole screen (Reloaded's widescreen off).</summary>
    public bool StretchHud { get; set; }

    /// <summary>Uses the screen's whole width past 16:9 (the ultrawide setting).</summary>
    public bool Ultrawide { get; set; }

    /// <summary>Reloaded's classic_crosshair: the reticle at the original off-centre spot (rl:qol.crosshair).</summary>
    public bool ClassicCrosshair { get; set; }

    /// <summary>The merc's custom crosshair. Off, the original reticle draws.</summary>
    public OpenScctGame.Options.CrosshairSettings Crosshair { get; set; } = new();

    /// <summary>The name of the key bound to a command, or null.</summary>
    public Func<string, string?>? KeyName { get; set; }

    /// <summary>The name of the controller button for a command while a controller is in use, or null.</summary>
    public Func<string, string?>? PadName { get; set; }

    /// <summary>The same for an action of the key bindings page, by its id.</summary>
    public Func<string, string?>? PadActionName { get; set; }

    /// <summary>The button a prompt names while a controller is in use, else the key. Null when unbound.</summary>
    public string? InputName(string command) => PadName?.Invoke(command) ?? KeyName?.Invoke(command);

    /// <summary>The current key layout.</summary>
    public Func<InputBindings?>? CurrentBindings { get; set; }
}

/// <summary>Drives page areas of another module, such as the gadget overlays. Runs after the page's own.</summary>
public interface IHudAreaDriver
{
    /// <summary>The side it runs on, or null for both.</summary>
    HudSide? Side { get; }

    /// <summary>The top-level areas it drives. The page does not hide them.</summary>
    IReadOnlyCollection<string> Areas { get; }

    /// <summary>Reads the local controller (or null) once a frame before the pages run.</summary>
    void Read(OpenScct.Game.SBase.SPlayerController? pc, HudSnapshot s);

    /// <summary>Updates its areas of <paramref name="page"/>.</summary>
    void Drive(HudPage page, HudSnapshot s, float dt);
}

/// <summary>A full page that replaces the spy or merc page while it is active, such as the binoculars.</summary>
public interface IHudPageOverride
{
    /// <summary>The page to draw instead of the player page, or null.</summary>
    HudPage? ActivePage(OpenScct.Game.SBase.SPlayerController? pc, HudSnapshot s);
}

/// <summary>
/// A Magma page driven from a <see cref="HudSnapshot"/>. Sets areas, texts and widgets, runs the page clock and draws
/// into a <see cref="MagmaDrawList"/>.
/// </summary>
public abstract class HudPage
{
    private readonly Dictionary<string, string> _lastTexts = new(StringComparer.Ordinal);

    protected HudPage(HudAssets assets, string pageName, HudOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(assets);
        Assets = assets;
        Options = options ?? new HudOptions();
        MagmaPackage package = assets.Hud;
        if (!package.Pages.TryGetValue(pageName, out int area))
        {
            throw new InvalidOperationException($"page {pageName} is not in the Hud package");
        }

        Root = new MagmaNode(package, area);
        Renderer = new MagmaRenderer
        {
            TextureSize = assets.TextureSize,
            MeasureText = (font, text, height, tracking) => assets.Font(font)?.Measure(text, height, 1f, tracking) ?? 0f,
            ExpandText = text => Options.CurrentBindings?.Invoke() is { } bindings
                ? KeyTokens.ExpandHint(text, bindings.Layout, bindings.Side == PlaySide.Merc, assets.KeyDisplayName, Options.PadActionName)
                : text,
        };
        // Everything starts hidden at frame 0. Each driver shows what it needs.
        foreach (MagmaNode child in Root.Children)
        {
            child.SetFrame(0);
            child.Playing = false;
            child.SetVisible(false);
        }
    }

    /// <summary>
    /// The button or key for <paramref name="command"/>, or empty when the player bound none. Without a layout it is
    /// the stock key.
    /// </summary>
    protected string KeyName(string command, string stockKey)
    {
        if (Options.InputName(command) is { } name) return name;
        return Options.KeyName is not null || stockKey.Length == 0 ? "" : Assets.KeyDisplayName(stockKey);
    }

    public HudAssets Assets { get; }

    public HudOptions Options { get; }

    public MagmaNode Root { get; }

    public MagmaRenderer Renderer { get; }

    public MagmaDrawList DrawList { get; } = new();

    private bool? _ownStretch;

    public abstract HudSide Side { get; }

    /// <summary>Drivers of other modules' areas, run after the page's own.</summary>
    public List<IHudAreaDriver> Drivers { get; } = new();

    /// <summary>Updates the areas from <paramref name="s"/> and advances the clocks by <paramref name="dt"/>.</summary>
    public void Update(HudSnapshot s, float dt)
    {
        ArgumentNullException.ThrowIfNull(s);
        Root.SetVisible(s.Valid && !s.HideHud, children: false);
        if (Root.Visible)
        {
            Drive(s, dt);
            foreach (IHudAreaDriver d in Drivers)
            {
                if (d.Side is null || d.Side == Side)
                {
                    d.Drive(this, s, dt);
                }
            }
        }

        Root.Tick(dt);
    }

    public void Draw(Vector2 screen, HudSnapshot s)
    {
        DrawList.Clear();
        _ownStretch ??= Renderer.StretchAll;
        Renderer.StretchAll = _ownStretch.Value || Options.StretchHud;
        Renderer.DrawPage(Root, screen, DrawList);
        if (Root.Visible)
        {
            DrawModemIcon(s);
            DrawGadgetCross(s);
            DrawGadgetRecharge(s);
            DrawCanvas(screen, s);
        }

        if (Root.Visible && Options.SliceExtras)
        {
            DrawExtras(s);
        }

        var layout = Options.Layout.For(Side == HudSide.Merc);
        if (layout.Count > 0)
            HudEditorTransform.Apply(DrawList.Items, layout, screen, LayoutBounds(screen));
    }

    /// <summary>The elements' bounds for the HUD editor, steady for animated ones.</summary>
    public Dictionary<string, Rect2> LayoutBounds(Vector2 screen)
    {
        var bounds = HudEditorTransform.Bounds(DrawList.Items);
        if (bounds.ContainsKey("Radar") && HudRadar.LayoutBounds(this, screen) is { } radar)
            bounds["Radar"] = radar;
        return bounds;
    }

    protected abstract void Drive(HudSnapshot s, float dt);

    protected virtual void DrawExtras(HudSnapshot s)
    {
    }

    /// <summary>Draws what belongs on the canvas over the page, such as the binocular markers.</summary>
    protected virtual void DrawCanvas(Vector2 screen, HudSnapshot s)
    {
    }

    /// <summary>The node at a path below the page ("Gadget", "Reticule/Reticule").</summary>
    public MagmaNode? Area(string path) => Root.Find(path);

    /// <summary>Shows a node. Restarts it if it was hidden (native SetVisible + SetTime(0) + Play).</summary>
    public static void Show(MagmaNode? node, bool restart = true)
    {
        if (node is null || node.Visible)
        {
            return;
        }

        node.SetVisible(true);
        if (restart)
        {
            node.SetFrame(0);
            node.Playing = true;
        }
    }

    public static void Hide(MagmaNode? node)
    {
        if (node is { Visible: true })
        {
            node.SetVisible(false);
        }
    }

    public static void SetShown(MagmaNode? node, bool shown, bool restart = true)
    {
        if (shown)
        {
            Show(node, restart);
        }
        else
        {
            Hide(node);
        }
    }

    public static void SetText(MagmaNode? node, string widget, string text)
    {
        if (node is not null)
        {
            node.Widget(widget).Text = text;
        }
    }

    /// <summary>Whether <paramref name="text"/> differs from the last one for <paramref name="key"/>.</summary>
    protected bool Changed(string key, string text)
    {
        if (_lastTexts.TryGetValue(key, out string? last) && last == text)
        {
            return false;
        }

        _lastTexts[key] = text;
        return true;
    }

    // ---- shared drivers ---------------------------------------------------------------------------------------

    private float _shownHealth = -1f;

    /// <summary>Sets a gauge (native 0x10b30090): the fill's top is min(133, 137 - value / 100 x 133).</summary>
    protected static void DriveGauge(MagmaNode gauge, float percent)
    {
        float top = Math.Min(HudK.GaugeBottom, HudK.GaugeTopOffset - Math.Clamp(percent, 0f, 100f) / 100f * HudK.GaugeSpan);
        gauge.Widget("jaugeinterne").Top = top;
        gauge.Widget("jaugeindicator_gauche").MoveTop = top - HudK.GaugeArrowLift;
        gauge.Widget("jaugeindicator_droite").MoveTop = top - HudK.GaugeArrowLift;
    }

    protected void DriveHealth(HudSnapshot s, float dt)
    {
        MagmaNode? vie = Area("Vie");
        MagmaNode? poison = vie?.Find("poison");
        bool poisonWasVisible = vie is { Visible: true } && poison is { Visible: true };
        SetShown(vie, s.HasPawn && !s.LifeOff, restart: false);
        if (vie is null || !s.HasPawn)
        {
            _shownHealth = -1f;
            return;
        }

        // The native gauge (0x10b30090) means to ease the change but truncates its factor to 0. It shows health at
        // once.
        _shownHealth = Math.Max(0, s.Health);
        DriveGauge(vie, _shownHealth);
        if (poison is not null)
        {
            // Full-screen layers inside the gauge. They must not move it or follow its edited place.
            poison.Widget("effet01").Anchor = MagmaAnchor.Stretch;
            poison.Widget("effet02_dodge").Anchor = MagmaAnchor.Stretch;
            if (s.Poisoned && (!poisonWasVisible || !poison.Playing || poison.Frame == 0))
            {
                poison.SetVisible(true);
                // Start at frame 1: frame 0 has a Stop, frames 1 to 10 loop.
                poison.SetFrame(1);
                poison.Playing = true;
            }
            else if (!s.Poisoned)
            {
                Hide(poison);
            }
        }
    }

    public float ShownHealth => _shownHealth;

    /// <summary>
    /// The objective counter (spec/hud/counters-and-prompts.md rule 2): the Story count, team lives in a deathmatch,
    /// disks in Disk Hunt or the player's kills in Merc Deathmatch. Restarts when its value changes.
    /// </summary>
    protected void DriveObjectives(HudSnapshot s)
    {
        MagmaNode? objectif = Area("Objectif");
        SetShown(objectif, true, restart: false);
        MagmaNode? story = objectif?.Find("Story");
        MagmaNode? dm = objectif?.Find("DeathMatch");
        bool deathMatch = s.CounterMode == HudCounterMode.DeathMatch;
        MagmaNode? shown = deathMatch ? dm : story;
        if (deathMatch)
        {
            Hide(story);
        }
        else
        {
            Hide(dm);
        }

        string text = s.CounterText.Length > 0 ? s.CounterText : s.ObjectivesLeft.ToString(CultureInfo.InvariantCulture);
        SetText(shown, "Objectif", text);
        // Kills have no objective, and "12/100" needs the icon's room.
        if (story is not null) story.Widget("Ico").Hidden = s.CounterMode == HudCounterMode.Kills ? true : null;
        if (shown is not null && Changed(deathMatch ? "objectives-dm" : "objectives", text))
        {
            shown.Restart();
        }
    }

    /// <summary>The remaining time. Hidden without a time limit or past it.</summary>
    protected void DriveChrono(HudSnapshot s)
    {
        MagmaNode? chrono = Area("Chrono");
        string? text = s.TimeOff ? null : HudK.ChronoText(s.TimeLimit, s.ElapsedTime);
        SetShown(chrono, text is not null, restart: false);
        if (text is not null && chrono is not null)
        {
            SetText(chrono, "Chrono", text);
            chrono.Widget("Chrono").KeepInside = true;
        }
    }

    /// <summary>The Hacking, Objective and Alarm countdowns. True while an objective one is in use.</summary>
    protected bool DriveCountdowns(HudSnapshot s)
    {
        Countdown(Area("ChronoHack"), "Chrono_Hack", s.HackCountdown);
        Countdown(Area("ChronoObjectif"), "Chrono_Objectif", s.ObjectiveCountdowns.Count > 0 ? s.ObjectiveCountdowns[0] : null);
        Countdown(Area("ChronoObjectif2"), "Chrono_Objectif2", s.ObjectiveCountdowns.Count > 1 ? s.ObjectiveCountdowns[1] : null);
        Countdown(Area("ChronoAlarm"), "Chrono_Alarm", s.AlarmSeconds is { } a ? new HudCountdown(a) : null);
        return s.ObjectiveCountdowns.Count > 0;
    }

    private static void Countdown(MagmaNode? box, string widget, HudCountdown? value)
    {
        if (box is null)
        {
            return;
        }

        if (value is not { } v)
        {
            Hide(box);
            return;
        }

        SetText(box, widget, HudK.CountdownText(v.Seconds));
        if (!box.Visible)
        {
            Show(box);
        }
        else if (box.Frame == 0)
        {
            box.Playing = true;
        }
    }

    /// <summary>Shows the gadget box while a gadget is selected and the display is on.</summary>
    protected void DriveGadget(HudSnapshot s)
    {
        MagmaNode? box = Area("Gadget");
        bool shown = s.TeamGadgetSlots > 0 && s.Gadget is not null && !s.GadgetOff;
        SetShown(box, shown, restart: false);
        if (!shown || box is null || s.Gadget is not { } g)
        {
            return;
        }

        SetText(box, "NbGadget", g.RechargeRemaining > 0f ? MathF.Ceiling(g.RechargeRemaining).ToString(CultureInfo.InvariantCulture) + "s" :
            g.Charge < 0 ? HudK.NoCharge : g.Charge.ToString(CultureInfo.InvariantCulture));
        SetText(box, "NomGadget", g.Name);
        // The gadget's MagmaIconName picks a HUDConfig region from Options.mgm (else C_Default_2).
        MagmaPackage? options = Assets.Package("Options");
        int icon = options?.FindMaterial(g.MagmaIconName) ?? -1;
        if (icon < 0)
        {
            icon = options?.FindMaterial("C_Default_2") ?? -1;
        }

        MagmaOverride image = box.Widget("Gadget");
        if (icon >= 0)
        {
            image.Region = options!.Materials[icon].Region;
        }

        image.Tint = g.Unavailable ? UnavailableIconColour : g.RechargeRemaining > 0f ? new Color(.45f, .45f, .45f, .7f) : null;
    }

    /// <summary>An unavailable gadget's icon: grey and half transparent.</summary>
    private static readonly Color UnavailableIconColour = new(0.5f, 0.5f, 0.5f, 0.6f);

    /// <summary>The cross over an unavailable gadget.</summary>
    private static readonly Color GadgetCrossColour = new(0.9f, 0.12f, 0.1f, 0.95f);

    private WhiteRegion? _white;

    /// <summary>The modem's picture. The original has none and shows the words "Icon Missing".</summary>
    internal const string ModemIcon = "OpenSCCT_Modem";

    /// <summary>Draws the modem's own picture (an OpenSCCT addition).</summary>
    private void DrawModemIcon(HudSnapshot s)
    {
        if (s.Gadget is not { MagmaIconName: ModemIcon } || HudActivityIcons.Load("modem") is not { } picture) return;
        foreach (MagmaDrawItem item in DrawList.Items)
        {
            if (item.Path != "Gadget/Gadget" || item.Points.Length != 4) continue;
            item.NativeTexture = picture;
            item.SetGeometry(item.Points, [new(0f, 0f), new(1f, 0f), new(1f, 1f), new(0f, 1f)], item.Colors);
        }
    }

    /// <summary>A red cross over a gadget that cannot work here (<see cref="HudGadget.Unavailable"/>).</summary>
    private void DrawGadgetCross(HudSnapshot s)
    {
        if (s.Gadget is not { Unavailable: true } || DrawList.Find("Gadget/Gadget") is not { Points.Length: >= 4 } icon)
        {
            return;
        }

        float opacity = 0f;
        foreach (Color colour in icon.Colors) opacity = Math.Max(opacity, colour.A);
        opacity = Math.Min(1f, opacity / UnavailableIconColour.A);
        if (opacity <= 0f) return;

        _white ??= WhiteRegion.Find(Assets);
        if (_white is not { } white)
        {
            return;
        }

        float l = float.MaxValue, t = float.MaxValue, r = float.MinValue, b = float.MinValue;
        foreach (Vector2 p in icon.Points)
        {
            l = Mathf.Min(l, p.X);
            t = Mathf.Min(t, p.Y);
            r = Mathf.Max(r, p.X);
            b = Mathf.Max(b, p.Y);
        }

        float inset = (r - l) * 0.12f;
        var tl = new Vector2(l + inset, t + inset);
        var br = new Vector2(r - inset, b - inset);
        float thickness = Mathf.Max(2f, (r - l) * 0.1f);
        Bar("Extras/GadgetCrossA", tl, br, thickness, white, GadgetCrossColour with { A = GadgetCrossColour.A * opacity });
        Bar("Extras/GadgetCrossB", new Vector2(br.X, tl.Y), new Vector2(tl.X, br.Y), thickness, white,
            GadgetCrossColour with { A = GadgetCrossColour.A * opacity });
    }

    private void DrawGadgetRecharge(HudSnapshot s)
    {
        if (s.Gadget is not { RechargeRemaining: > 0f } gadget) return;
        _white ??= WhiteRegion.Find(Assets);
        if (_white is not { } white) return;
        float l = float.MaxValue, t = float.MaxValue, r = float.MinValue, b = float.MinValue;
        // A masked rectangle can be in several pieces. Take them together so the fill grows from the bottom.
        foreach (var piece in DrawList.Items)
            if (piece.Path == "Gadget/fond01")
                foreach (Vector2 p in piece.Points)
                {
                    l = Math.Min(l, p.X); t = Math.Min(t, p.Y);
                    r = Math.Max(r, p.X); b = Math.Max(b, p.Y);
                }
        if (l == float.MaxValue) return;
        float progress = Math.Clamp(1f - gadget.RechargeRemaining / OpenScct.Game.Svm.CloneGadget.RechargeSeconds, 0f, 1f);
        float height = (b - t) * progress;
        if (height > 0f) Bar("Gadget/RechargeFill", new Vector2(l, b - height * .5f),
            new Vector2(r, b - height * .5f), height, white, HudK.SpyColour with { A = .18f });
    }

    protected void ProgressBar(string path, Vector2 start, float width, float progress, MagmaAnchor anchor, Color color)
    {
        _white ??= WhiteRegion.Find(Assets);
        if (_white is not { } white) return;

        Vector2 from = Renderer.ToScreen(start, anchor);
        Vector2 end = Renderer.ToScreen(start + new Vector2(width, 0f), anchor);
        Bar(path + "/Track", from, end, 5f * Renderer.S, white, new Color(0f, 0f, 0f, 0.8f));
        Bar(path + "/Fill", from, from.Lerp(end, progress), 3f * Renderer.S, white, color);
    }

    /// <summary>A solid bar, <paramref name="thickness"/> pixels wide.</summary>
    private void Bar(string path, Vector2 from, Vector2 to, float thickness, WhiteRegion white, Color c)
    {
        Vector2 dir = (to - from).Normalized();
        Vector2 side = new Vector2(-dir.Y, dir.X) * (thickness / 2f);
        MagmaDrawItem item = DrawList.Add(MagmaWidgetKind.Image);
        item.Path = path;
        item.Package = white.Package;
        item.Texture = white.Texture;
        item.SetGeometry([from + side, to + side, to - side, from - side],
            [white.Uv, white.Uv, white.Uv, white.Uv], [c, c, c, c]);
    }

    /// <summary>
    /// The four message areas (spec/hud/messages.md rules 8 and 9). An area starts at frame 0 when it appears, not when
    /// its text changes. No zone area in a deathmatch. The game area waits during a tutorial message.
    /// </summary>
    protected void DriveMessages(HudSnapshot s)
    {
        Message("SystemMessage", "messageSystem", HudMessages.StackText(s.SystemMessages));
        Message("StateMessage", "messageState", HudMessages.StackText(s.StateMessages));
        if (s.CounterMode != HudCounterMode.DeathMatch)
        {
            Message("ZoneMessage", "_ZoneMessage", HudMessages.StackText(s.InfoMessages));
        }

        if (s.Tutorial.Length == 0)
        {
            Message("GameMessage", "messageGame", s.GameMessages.Count > 0 ? s.GameMessages[0] : "");
        }
        else
        {
            Hide(Area("GameMessage"));
        }
    }

    private void Message(string area, string widget, string text)
    {
        MagmaNode? node = Area(area);
        if (node is null)
        {
            return;
        }

        if (text.Length == 0)
        {
            Hide(node);
            return;
        }

        SetText(node, widget, text);
        Show(node);
    }

    /// <summary>Keeps the tutorial panel open while a zone hint is active.</summary>
    protected void DriveTutorial(HudSnapshot s)
    {
        MagmaNode? tuto = Area("TutoMessage");
        SetShown(tuto, s.Tutorial.Length > 0);
        if (s.Tutorial.Length > 0)
        {
            MagmaNode? panel = tuto?.Find("Tuto");
            SetText(panel, "messageTuto", s.Tutorial);
            // The zone ends the hint. Hold the open frame, because the animation closes the panel at frame 8.
            if (panel is not null)
            {
                panel.SetFrame(1);
                panel.Playing = false;
            }
        }
    }

    private float _ballisticLatch;

    /// <summary>The throw charge (Bridge spy page notes 3.1): frame trunc(10 v) and the full-bar blink at 1.</summary>
    protected void DriveBallistic(MagmaNode? area, float v)
    {
        if (area is null)
        {
            return;
        }

        if (v <= 0f)
        {
            Hide(area);
            _ballisticLatch = 0f;
            return;
        }

        if (!area.Visible)
        {
            area.SetVisible(true);
        }

        if (v < 1f)
        {
            area.SetFrame((int)(10f * v));
            area.Playing = false;
        }
        else if (_ballisticLatch != v)
        {
            _ballisticLatch = v;
            area.SetFrame(10);
            area.Playing = true;
        }
    }

    /// <summary>Hides the connected players list: the full scoreboard replaces it.</summary>
    protected void DrivePlayers(HudSnapshot s) => SetShown(Area("PCConnectedPlayers"), false, restart: false);

    /// <summary>A top-level node's page position (its first key).</summary>
    protected Vector2 InstanceOrigin(MagmaNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        MagmaWidget w = Root.Area.Widgets[node.WidgetIndex];
        return w.Keys.Count > 0 ? w.Keys[0].Pos : Vector2.Zero;
    }

    /// <summary>Hides areas unless one of <see cref="Drivers"/> owns them.</summary>
    protected void HideAll(params string[] names)
    {
        foreach (string name in names)
        {
            if (!OwnedByDriver(name))
            {
                Hide(Area(name));
            }
        }
    }

    protected bool OwnedByDriver(string name)
    {
        foreach (IHudAreaDriver d in Drivers)
        {
            if (d.Side is not null && d.Side != Side)
            {
                continue;
            }

            foreach (string area in d.Areas)
            {
                if (string.Equals(area, name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Adds a text line in the HUD font, in page units.</summary>
    protected void ExtraText(string path, string text, Rect4 pageRect, MagmaAnchor anchor, MagmaAlign align, Color color,
        float pageHeight = HudK.ExtraTextHeight)
    {
        if (text.Length == 0)
        {
            return;
        }

        Vector2 p0 = Renderer.ToScreen(new Vector2(pageRect.L, pageRect.T), anchor);
        Vector2 p1 = Renderer.ToScreen(new Vector2(pageRect.R, pageRect.B), anchor);
        float height = Mathf.Round(pageHeight * Renderer.S);
        MagmaDrawItem item = DrawList.Add(MagmaWidgetKind.Text);
        item.Path = path;
        item.Anchor = anchor;
        item.PageRect = pageRect;
        item.Text = text;
        item.Font = HudAssets.DefaultFont;
        item.Rect = new Rect2(p0, p1 - p0);
        item.HeightPx = height;
        item.Align = align;
        item.Color = color;
        item.Shadow = new Color(0f, 0f, 0f, color.A);
        item.ShadowOffsetPx = new Vector2(1f, 1f) * Renderer.S;
        item.TrackingPx = 0.045f * height;
    }
}
