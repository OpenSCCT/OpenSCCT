using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScctGame.Hud;

/// <summary>
/// The HUD's effect state (spec/hud/screen-effects.md), fed by the simulation's <see cref="CombatFx"/> notifications
/// for the local player: screen effects (<see cref="HudSfx"/>), damage feedback, the merc's flash, foam and shutdown,
/// the throw charge and the goggle messages.
/// </summary>
public sealed class HudEffects
{
    // ClientDamageHudEffect (spec/hud/screen-effects.md rule 7).
    [Provenance(ProvenanceKind.Decoded, "ClientDamageHudEffect 0x10ab0990: AddSfx(TextureColorRed, 120, 0, 0.5, Linear) for SPawnAttaque")]
    public const float DamageRedStart = 120f;

    [Provenance(ProvenanceKind.Decoded, "ClientDamageHudEffect 0x10ab0990: red wash 0.5 s")]
    public const float DamageRedTime = 0.5f;

    [Provenance(ProvenanceKind.Decoded, "ClientDamageHudEffect type 8: AddSfx(FlashEffect, 1, 0, 8, Linear)")]
    public const float FlashTime = 8f;

    [Provenance(ProvenanceKind.Decoded, "ClientDamageHudEffect type 7: SetHudProjection(1, 5, 10)")]
    public static readonly (int Splash, int Stay, int Clean) FoamProjection = (1, 5, 10);

    private const int DamageExtinguisher = (int)SDamageType.SDTExtincteurProjection;
    private const int DamageFlash = (int)SDamageType.SDTFlash;
    private const int DamageStickyShocker = (int)SDamageType.SDTStickyShocker;

    private static readonly Name NAME_s_Dead = new("s_Dead");

    private readonly List<SimEvent> _pending = new();
    private readonly object _gate = new();

    public HudSfx Sfx { get; } = new();

    /// <summary>Raised for each notification that <see cref="Update"/> applies. The rumble listens to it.</summary>
    public event Action<SPlayerController, SimEvent, float>? Applied;

    /// <summary>The last throw charge (SHud.SetBallisticValue).</summary>
    public float Ballistic { get; private set; }

    /// <summary>When the merc page's own damage perturbation ends, or 0.</summary>
    public float PerturbedUntil { get; private set; }

    /// <summary>The time of the merc page's last flashbang, or -1.</summary>
    public float FlashTime0 { get; private set; } = -1f;

    /// <summary>The time of the last merc HUD shutdown, or -1.</summary>
    public float ShutDownTime { get; private set; } = -1f;

    /// <summary>Counts shutdowns. The page starts one on each change.</summary>
    public int ShutDowns { get; private set; }

    /// <summary>Counts flashes. The page restarts the white-out on each change.</summary>
    public int Flashes { get; private set; }

    /// <summary>Counts after-image requests (bCaptureRemanence). The view captures a frame on each change.</summary>
    public int RemanenceCaptures { get; private set; }

    // The foam (SHud.DrawProjection, rule 15). The simulation does not run it.
    public bool Projection { get; private set; }

    public bool NeigeDisp { get; private set; }

    public int TimeStopProj { get; private set; }

    public int TimeSnowToStay { get; private set; }

    private int _timeToSplash;
    private int _timeToClean;
    private int _apparition;
    private int _disparition;
    private int _timeBeginClean;
    private float _shutDownEndsAt = -1f;

    /// <summary>Queues a simulation event from any thread for <see cref="Update"/>.</summary>
    public void Post(in SimEvent e)
    {
        if (e.Kind != SimEventKind.Notify)
        {
            return;
        }

        lock (_gate)
        {
            if (_pending.Count < 256)
            {
                _pending.Add(e);
            }
        }
    }

    /// <summary>Applies the queued notifications of <paramref name="pc"/> and runs the per-draw counters.</summary>
    public void Update(SPlayerController? pc, float now)
    {
        SimEvent[] events;
        lock (_gate)
        {
            events = _pending.ToArray();
            _pending.Clear();
        }

        if (pc is not null)
        {
            int pawnId = pc.Pawn?.ActorId ?? -1;
            int goggleId = (pc.Goggle as Actor)?.ActorId ?? -1;
            foreach (SimEvent e in events)
            {
                if (e.ActorId != 0 && (e.ActorId == pc.ActorId || e.ActorId == pawnId || e.ActorId == goggleId))
                {
                    Apply(pc, e, now);
                }
            }

            if (pc.SPawnType == PawnType.SPAWNDEFENSE && !pc.IsInState(NAME_s_Dead))
            {
                DrawProjection(pc.RendMap, now);
            }

            StopHudShutDown(pc, now);

            if (pc.Pawn is not { Health: > 0 } || pc.bEndGame)
            {
                Sfx.EndSleep();
            }
        }

        Sfx.Process(now);
    }

    private void Apply(SPlayerController pc, in SimEvent e, float now)
    {
        Applied?.Invoke(pc, e, now);
        string what = e.What.ToString();
        bool merc = pc.SPawnType == PawnType.SPAWNDEFENSE;
        switch (what)
        {
            case "ClientDamageHudEffect":
                ClientDamageHudEffect(pc, e.Slot, now, e.Location.X != 0f);
                break;
            case "SetBallisticValue":
                Ballistic = e.Location.X;
                break;
            case "HudShutDown" when merc:
                ShutDownTime = now;
                ShutDowns++;
                _shutDownEndsAt = MathF.Truncate(now) + MercHudPage.ShutDownSeconds;
                if (pc.myHUD is SHud hud)
                {
                    // SHud.HudShutDown: number message 7 for 3 s, "System malfunction".
                    HudMessages.AddHudNumberMessageToStack(hud, 7, 3, 0);
                }

                break;
            case "OverlayFade":
            {
                // AddVisualSfx(type, start, end, time, Linear). Without a type, a fade to black is the knock-out
                // screen.
                float start = e.Location.X, end = e.Location.Y, time = e.Location.Z;
                SFXType type = e.Slot is > 0 and <= (int)SFXType.SFXT_TextureColorSleep
                    ? (SFXType)e.Slot
                    : end > start ? SFXType.SFXT_TextureColorSleep : SFXType.SFXT_TextureColor;
                SFXAttenuation evolution = time > 0f ? SFXAttenuation.SFXA_Linear : SFXAttenuation.SFXA_Constant;
                // Waking up replaces the knock-out slot. A second slot would leave the first one opaque forever.
                if ((type == SFXType.SFXT_TextureColorSleep || e.Slot == 0 && end <= start) &&
                    Sfx.Find(SFXType.SFXT_TextureColorSleep) is >= 0 and var sleepSlot)
                    Sfx.SfxForceSlot(sleepSlot);
                Sfx.AddVisualSfx(type, start, end, time, evolution, now, dontKill: type == SFXType.SFXT_TextureColorSleep || end > start);
                break;
            }

            case "CrossEyeBlur":
                Sfx.AddVisualSfx(SFXType.SFXT_CrossEye, e.Location.X, e.Location.Y, e.Location.Z, SFXAttenuation.SFXA_Linear, now);
                break;
            case "SmokeBlur":
                // GoInSmoke: SfxForceSlot(0), then AddVisualSfx(SFXT_Smoke, blur, 0, time, Linear).
                Sfx.SfxForceSlot(0);
                Sfx.AddVisualSfx(SFXType.SFXT_Smoke, e.Location.X, 0f, e.Location.Y, SFXAttenuation.SFXA_Linear, now);
                break;
            case "SetHudPerturbationLength" when merc:
                // 0x10a92880: the end is always now + L. A shorter call shortens it.
                PerturbedUntil = now + e.Location.X;
                break;
            case "GoggleMessage":
                GoggleMessage(pc, e.Slot, e.Location.X);
                break;
        }
    }

    /// <summary>
    /// Ends a merc HUD shutdown after 12 whole seconds (rule 12): clears bShutDown and shows "Rebooting ..." (number
    /// message 8) for 3 s.
    /// </summary>
    [Uc("SBase.SHud.StopHudShutDown", Sha1 = "31bedf577adc87bf49a88b511abed2a61338b765")]
    [PortOf("uc:SBase.SHud:StopHudShutDown", Spec = "spec/hud/screen-effects.md#rules")]
    private void StopHudShutDown(SPlayerController pc, float now)
    {
        if (_shutDownEndsAt < 0f || _shutDownEndsAt >= now)
        {
            return;
        }

        _shutDownEndsAt = -1f;
        if (pc.SPawnType == PawnType.SPAWNDEFENSE && pc.myHUD is SHud hud)
        {
            hud.bShutDown = false;
            HudMessages.AddHudNumberMessageToStack(hud, 8, 3, 0);
        }
    }

    /// <summary>The HUD's part of ClientDamageHudEffect (spec/hud/screen-effects.md rule 7).</summary>
    [UcNative("ASPlayerController::execClientDamageHudEffect", Exe = 0x10ab0ae0)]
    [PortOf("nat:SBase.SPlayerController.ClientDamageHudEffect", Spec = "spec/hud/screen-effects.md#rules")]
    public void ClientDamageHudEffect(SPlayerController pc, int damageType, float now, bool cloneFlash = false)
    {
        ArgumentNullException.ThrowIfNull(pc);
        bool merc = pc.SPawnType == PawnType.SPAWNDEFENSE;
        switch (damageType)
        {
            case DamageFlash:
                // 0x10ab0990 reads the goggle's CurrentMode. RendMap differs while the goggle clip plays.
                if (!cloneFlash && (pc.Goggle?.CurrentMode ?? pc.RendMap) is 36 or 37 or 38)
                {
                    return;
                }

                // The simulation plays the whistle (Snd_FlashBangSiffle).
                RemanenceCaptures++;
                Sfx.AddVisualSfx(SFXType.SFXT_FlashEffect, 1f, 0f, FlashTime, SFXAttenuation.SFXA_Linear, now);
                if (merc)
                {
                    FlashTime0 = now;
                    Flashes++;
                }

                return;
            case DamageExtinguisher:
                // 0x10ab0a9a: the simulation turns the goggles off. The HUD only adds SetHudProjection(1, 5, 10), for
                // mercs.
                if (merc)
                {
                    SetHudProjection(FoamProjection.Splash, FoamProjection.Stay, FoamProjection.Clean, now);
                }

                return;
            case DamageStickyShocker:
                return;
        }

        if (pc.Pawn is null)
        {
            return;
        }

        // Only the spy's red wash. The merc's 1.5 s perturbation arrives through SetHudPerturbationLength.
        if (pc.Pawn is SPawnAttaque)
        {
            Sfx.AddVisualSfx(SFXType.SFXT_TextureColorRed, DamageRedStart, 0f, DamageRedTime, SFXAttenuation.SFXA_Linear, now);
        }
    }

    /// <summary>SHud.SetHudProjection (rule 15): the foam splash, its stay and its clean time.</summary>
    [UcNative("ASHud::execSetHudProjection", Exe = 0x10a92b30, Editor = 0x111bec60)]
    [PortOf("nat:SBase.SHud.SetHudProjection", Spec = "spec/hud/screen-effects.md#rules")]
    public void SetHudProjection(int splash, int stay, int clean, float now)
    {
        _timeToSplash = splash;
        TimeSnowToStay = stay;
        _timeToClean = clean;
        if (NeigeDisp)
        {
            _timeBeginClean = 0;
            _disparition = 0;
            TimeStopProj = (int)now;
        }
        else
        {
            Projection = true;
        }
    }

    /// <summary>SHud.DrawProjection's counters (rule 15), once per draw on a living merc.</summary>
    [UcNative("ASHud::execDrawProjection", Exe = 0x10a92bd0, Editor = 0x111bf480)]
    [PortOf("nat:SBase.SHud.DrawProjection", Spec = "spec/hud/screen-effects.md#rules")]
    private void DrawProjection(int rendMap, float now)
    {
        if (Projection)
        {
            if (rendMap is 37 or 38)
            {
                return;
            }

            // TimeBeginProj stays 0. Every draw adds a step.
            _apparition++;
            if (_apparition >= _timeToSplash * 10)
            {
                TimeStopProj = (int)now;
                Projection = false;
                NeigeDisp = true;
            }
        }
        else if (NeigeDisp)
        {
            if (TimeStopProj + TimeSnowToStay < now)
            {
                if (_timeBeginClean == 0)
                {
                    _timeBeginClean = (int)now;
                }

                if (_timeBeginClean + _disparition * 0.1f < now)
                {
                    _disparition++;
                }
            }

            if (_disparition >= _timeToClean * 10)
            {
                _timeBeginClean = _apparition = _disparition = 0;
                Projection = NeigeDisp = false;
            }
        }
    }

    /// <summary>SGoggle's mode messages: 1 MTOn, 2 MTOff, 3 EMFOn, 4 EMFOff.</summary>
    private static void GoggleMessage(SPlayerController pc, int which, float time)
    {
        if (pc.myHUD is not SHud hud || pc.Goggle is not SGoggle goggle)
        {
            return;
        }

        string text = which switch
        {
            1 => goggle.MTOn,
            2 => goggle.MTOff,
            3 => goggle.EMFOn,
            4 => goggle.EMFOff,
            _ => "",
        };
        HudMessages.AddMessageToAuxiliaryStack(hud, text, Math.Max(1, (int)time), 0);
    }

    /// <summary>Clears every effect, for a new local player.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _pending.Clear();
        }

        Sfx.Reset();
        Ballistic = 0f;
        PerturbedUntil = 0f;
        FlashTime0 = ShutDownTime = _shutDownEndsAt = -1f;
        Projection = NeigeDisp = false;
        _apparition = _disparition = _timeBeginClean = 0;
    }
}

/// <summary>Passes simulation events to the HUD and on to the sink that was installed before.</summary>
public sealed class HudEventTap : ISimEventSink
{
    private readonly HudEffects _effects;

    private HudEventTap(HudEffects effects, ISimEventSink? next)
    {
        _effects = effects;
        Next = next;
    }

    public ISimEventSink? Next { get; }

    public void OnSimEvents(long tick, ReadOnlySpan<SimEvent> events)
    {
        foreach (ref readonly SimEvent e in events)
        {
            _effects.Post(e);
        }

        Next?.OnSimEvents(tick, events);
    }

    /// <summary>
    /// Passes on the events that arrived between ticks, such as a ClientDamage from the server. The next step drops
    /// them before the sink sees them. Call it before each step of a client world.
    /// </summary>
    public static void TakeLate(World world, HudEffects effects)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(effects);
        foreach (ref readonly SimEvent e in world.Events.Late)
        {
            effects.Post(e);
        }
    }

    /// <summary>Installs the tap on <paramref name="world"/>, again if the sink was replaced.</summary>
    public static void Ensure(World world, HudEffects effects)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(effects);
        for (ISimEventSink? s = world.EventSink; s is HudEventTap tap; s = tap.Next)
        {
            if (ReferenceEquals(tap._effects, effects))
            {
                return;
            }
        }

        world.EventSink = new HudEventTap(effects, world.EventSink);
    }
}
