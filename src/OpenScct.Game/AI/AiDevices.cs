using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>How the bots judge the map's switches (choices of the bots, not game values; docs/AI.md, "Map devices").</summary>
public static class AiDeviceK
{
    /// <summary>What one hazard, camera, beam or volume sensor is worth to the mercs while it is on.</summary>
    public const float Hazard = 3f, Camera = 2f, Beam = 2f, Sensor = 1.5f;

    /// <summary>A light of full brightness and radius 32 (it reaches 825 uu) is worth this much; no light is worth more than <see cref="LightMost"/>.</summary>
    public const float Light = 1f, LightMost = 1f;

    public const float FullLightBrightness = 255f, FullLightRadius = 32f;

    /// <summary>A switch is worth a walk from this value on: a lone indicator lamp is not.</summary>
    public const float WorthPressing = 0.75f;

    /// <summary>One side must gain this many times what it loses by the same press.</summary>
    public const float Outweighs = 2f;

    /// <summary>What a merc gains by putting back a mover a spy moved with the paired switch (a curtain, a waterfall).</summary>
    public const float Restore = 1.2f;

    /// <summary>An effect undone by the same press within this long (s) is a passing one: worth it only with an enemy there.</summary>
    public const float PassingAfter = 2f;

    /// <summary>After a team used a switch it leaves the switch and its counterpart alone this long (s).</summary>
    public const float TeamRestSeconds = 60f;

    /// <summary>A hazard's reach round its volume's centre when somebody is looked for in it (uu).</summary>
    public const float HazardReach = 500f;

    /// <summary>Relays followed one after another at most.</summary>
    public const int RelayDepth = 6;
}

/// <summary>What a press of a switch would do, for the mercs (a positive value) or the spies (negative).</summary>
public readonly record struct AiDeviceEffect(float MercValue, bool Passing, IReadOnlyList<SDamageVolume> Hazards);

/// <summary>
/// The map's switches and computers as the bots understand them. Nothing here knows a map: a press is followed along
/// the level's own events (switch, relays, tagged actors) to the hazards, cameras, beams, sensors and lights it
/// reaches, and the change it would make to each from its present state says whom it helps. A switch whose effect
/// cannot be told that way (doors, scenery, objectives) is left alone.
/// </summary>
public sealed class AiDevices
{
    private readonly AiWorld _world;
    private readonly List<SInterrupteur> _switches = new();
    private readonly List<SMagicEvent> _relays = new();
    private readonly Dictionary<Name, List<Actor>> _tagged = new();
    private readonly List<SAmmoStock> _ammo = new();
    private readonly List<SInfirmary> _health = new();
    private readonly Dictionary<SInteractObject, (AiController Bot, float Until)> _claims = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Name, float>[] _rest = [new(), new()];
    private readonly List<Delivery> _deliveries = new();
    private readonly HashSet<Actor> _judged = new(ReferenceEqualityComparer.Instance);

    private readonly record struct Delivery(Actor Actor, bool Trigger, float Delay, int Order);

    public AiDevices(AiWorld world)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        foreach (Actor actor in world.Level.AllActors<Actor>())
        {
            switch (actor)
            {
                case SInterrupteur s: _switches.Add(s); break;
                case SMagicEvent relay: _relays.Add(relay); break;
                case SAmmoStock stock: _ammo.Add(stock); break;
                case SInfirmary station: _health.Add(station); break;
            }

            if (actor.Tag == Name.None || actor is SInterrupteur or SMagicEvent) continue;
            if (!_tagged.TryGetValue(actor.Tag, out List<Actor>? list)) _tagged[actor.Tag] = list = new List<Actor>();
            list.Add(actor);
        }
    }

    public IReadOnlyList<SInterrupteur> Switches => _switches;

    public IReadOnlyList<SAmmoStock> AmmoCrates => _ammo;

    public IReadOnlyList<SInfirmary> HealthStations => _health;

    // ---- who goes ------------------------------------------------------------------------------------------------

    public void Claim(SInteractObject entry, AiController bot, float until) => _claims[entry] = (bot, until);

    public void Release(AiController bot)
    {
        SInteractObject? held = null;
        foreach ((SInteractObject entry, (AiController Bot, float Until) claim) in _claims)
            if (ReferenceEquals(claim.Bot, bot)) held = entry;
        if (held is not null) _claims.Remove(held);
    }

    public bool ClaimedByMate(SInteractObject entry, AiController bot, float now) =>
        _claims.TryGetValue(entry, out (AiController Bot, float Until) claim) && now < claim.Until &&
        !ReferenceEquals(claim.Bot, bot) && claim.Bot.Team == bot.Team && !_world.FreeForAll;

    /// <summary>The team has pressed <paramref name="button"/>: it is not pressed again, nor undone, for a while.</summary>
    public void Used(SInterrupteur button, int team, float now) => _rest[team & 1][button.Event] = now + AiDeviceK.TeamRestSeconds;

    public bool Resting(SInterrupteur button, int team, float now) =>
        _rest[team & 1].TryGetValue(button.Event, out float until) && now < until;

    // ---- what a press does ---------------------------------------------------------------------------------------

    /// <summary>True while the switch's entry takes a press from the bot's side now (its place and facing aside).</summary>
    public static bool Pressable(SInterrupteur button, SPlayerController pc, float now) =>
        !button.bDeleteMe && button.Event != Name.None &&
        button.TriggerInteraction is { bDeleteMe: false, bUsable: true, bInUse: false, bMaintain: false } entry &&
        ObjectiveNatives.UsableByAllows(entry.UsableBy, ObjectiveNatives.PawnTypeOf(pc)) &&
        !(entry.iReusableTime > 0 && now - entry.iLastUsedTime < entry.iReusableTime) &&
        !entry.IsInState(NameWaiting);

    private static readonly Name NameWaiting = new("WaitingBeforeActivation");
    private static readonly Name NameActive = new("s_Active");
    private static readonly Name NamePatrol = new("s_Patrol");

    /// <summary>
    /// The effect of one press of <paramref name="button"/> from the present state of everything it is wired to, or
    /// null when it cannot be told or an earlier press is still running.
    /// </summary>
    public AiDeviceEffect? Predict(SInterrupteur button)
    {
        ArgumentNullException.ThrowIfNull(button);
        bool trigger = button.TriggerMethode switch
        {
            TriggerType.UnTriggerOnly => false,
            TriggerType.TriggerControl => button.TriggerInteraction is not { bIsActive: true },
            _ => true,
        };
        _deliveries.Clear();
        if (!Follow(button.Event, trigger, 0f, button, 0)) return null;
        _deliveries.Sort((a, b) => a.Delay != b.Delay ? a.Delay.CompareTo(b.Delay) : a.Order.CompareTo(b.Order));

        float merc = 0f, spy = 0f;
        bool movers = false, strong = false, passing = false, lasting = false;
        var hazards = new List<SDamageVolume>();
        _judged.Clear();
        for (int i = 0; i < _deliveries.Count; i++)
        {
            Delivery d = _deliveries[i];
            if (d.Actor.bDeleteMe || !_judged.Add(d.Actor)) continue;
            switch (d.Actor)
            {
                case SObjectiveTrigger or SObjective or SFlag:
                    return null;
                case Mover:
                    movers = true;
                    continue;
            }

            float value = Worth(d.Actor);
            if (value <= 0f) continue;
            bool on = IsOn(d.Actor), after = After(d.Actor, on, d.Trigger);
            if (on == after) continue;
            bool undone = false;
            bool state = after;
            for (int j = i + 1; j < _deliveries.Count; j++)
            {
                if (!ReferenceEquals(_deliveries[j].Actor, d.Actor)) continue;
                state = After(d.Actor, state, _deliveries[j].Trigger);
                if (state != on) continue;
                // Undone in the same breath: nothing happens. Undone later: a passing effect.
                if (_deliveries[j].Delay - d.Delay < AiDeviceK.PassingAfter) after = on;
                undone = true;
                break;
            }

            if (after == on) continue;
            passing |= undone;
            lasting |= !undone;
            strong |= d.Actor is not STriggerLight;
            if (after) merc += value; else spy += value;
            if (d.Actor is SDamageVolume volume) hazards.Add(volume);
        }

        if (movers && !strong)
        {
            // What a mover opens or closes cannot be told from its wiring. The mercs' switch that puts back what a
            // spy's switch moved can: it is shown to them only once the spies have used theirs.
            return Restores(button) ? new AiDeviceEffect(AiDeviceK.Restore, false, hazards) : null;
        }

        if (MathF.Min(merc, spy) * AiDeviceK.Outweighs > MathF.Max(merc, spy)) return null;
        float net = merc - spy;
        return MathF.Abs(net) < AiDeviceK.WorthPressing ? null : new AiDeviceEffect(net, passing && !lasting, hazards);
    }

    private readonly Dictionary<SInterrupteur, bool> _opensForSpies = new(ReferenceEqualityComparer.Instance);

    /// <summary>A switch the spies can press that moves something or turns off something that hurts: it opens a way for them.</summary>
    internal bool OpensForSpies(SInterrupteur button)
    {
        if (button.bDeleteMe || button.TriggerInteraction is not { bDeleteMe: false } entry || !ObjectiveNatives.UsableByAllows(entry.UsableBy, PawnType.SPAWNOFFENSE)) return false;
        if (_opensForSpies.TryGetValue(button, out bool opens)) return opens;
        _deliveries.Clear();
        if (!Follow(button.Event, true, 0f, button, 0)) return false;
        foreach (Delivery d in _deliveries) opens |= d.Actor is Mover or SDamageVolume;
        return _opensForSpies[button] = opens;
    }

    /// <summary>
    /// Collects what <paramref name="name"/> reaches, in the order it arrives. False when work of an earlier press is
    /// still queued on the way: its result is not known yet.
    /// </summary>
    private bool Follow(Name name, bool trigger, float delay, Actor sender, int depth)
    {
        if (name == Name.None || depth > AiDeviceK.RelayDepth) return true;
        if (_tagged.TryGetValue(name, out List<Actor>? reached))
            foreach (Actor actor in reached) _deliveries.Add(new Delivery(actor, trigger, delay, _deliveries.Count));

        foreach (SMagicEvent relay in _relays)
        {
            if (relay.bDeleteMe || relay.Tag != name || ReferenceEquals(sender, relay.StopActor)) continue;
            if (relay.EventQueue.Count > 0) return false;
            foreach (FEventGroup group in relay.Groups)
            {
                if (group.Repeat < 0) continue;
                for (int i = 0; i < group.EventGroup.Count; i++)
                {
                    if (group.Sequence && i != group.SequenceIndex) continue;
                    FSuperEvent entry = group.EventGroup[i];
                    if (entry.ValidOn == EEventType.EVT_Trigger && !trigger ||
                        entry.ValidOn == EEventType.EVT_Untrigger && trigger) continue;
                    bool sends = entry.Type is EEventType.EVT_Trigger or EEventType.EVT_TriggerUntrigger;
                    if (!Follow(entry.Event, sends, delay + entry.Delay, sender, depth + 1)) return false;
                }
            }
        }

        return true;
    }

    /// <summary>A merc-only switch that starts out of use and shares its event with a spies' switch.</summary>
    private bool Restores(SInterrupteur button)
    {
        if (button.bInitialyUsable || button.TriggerInteraction is not { UsableBy: Usable.U_SPAWNDEFENSE }) return false;
        foreach (SInterrupteur other in _switches)
            if (!ReferenceEquals(other, button) && other.Event == button.Event &&
                other.TriggerInteraction is { UsableBy: Usable.U_SPAWNOFFENSE }) return true;
        return false;
    }

    private static float Worth(Actor actor) => actor switch
    {
        SDamageVolume volume => volume.HitPoints > 0 && HurtsSpies(volume) ? AiDeviceK.Hazard : 0f,
        SCamera => AiDeviceK.Camera,
        SLaserTrigger { bIsBroken: false } => AiDeviceK.Beam,
        SVolumetricSensor => AiDeviceK.Sensor,
        STriggerLight light => MathF.Min(AiDeviceK.LightMost, AiDeviceK.Light *
            (light.LightBrightness / AiDeviceK.FullLightBrightness) * (light.LightRadius / AiDeviceK.FullLightRadius)),
        _ => 0f,
    };

    internal static bool HurtsSpies(SDamageVolume volume) => Hurts(volume, spy: true);

    internal static bool Hurts(SDamageVolume volume, bool spy)
    {
        if (volume.DamagedClass.IsNone) return true;
        for (UcClassInfo? type = spy ? SPawnAttaque_1Mesh.UcMeta.Class : SPAWNDEFENSE.UcMeta.Class; type is not null; type = type.Super)
            if (string.Equals(type.Path, volume.DamagedClass.Path, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool IsOn(Actor actor) => actor switch
    {
        SDamageVolume volume => volume.bActive,
        STriggerLight light => light.LightType != ELightType.LT_None,
        SCamera camera => camera.IsInState(NamePatrol),
        _ => actor.IsInState(NameActive),
    };

    /// <summary>The state after a trigger or an untrigger, by the actor's own rules (spec/devices).</summary>
    private static bool After(Actor actor, bool on, bool trigger) => actor switch
    {
        SDamageVolume volume => trigger && (!volume.bToggle || !on),
        STriggerLight light => !trigger ? false : light.TriggerMethode switch
        {
            TriggerType.TriggerControl => true,
            TriggerType.UnTriggerOnly => on,
            _ => !on,
        },
        SCamera camera => Watching(camera.TriggerMethode, on, trigger),
        SLaserTrigger laser => Watching(laser.TriggerMethode, on, trigger),
        SVolumetricSensor => trigger,
        _ => on,
    };

    // A camera or a beam: running, an untrigger stops it and a trigger stops it unless triggers mean "on"; stopped, a
    // trigger starts it and an untrigger does too unless triggers mean "on".
    private static bool Watching(TriggerType method, bool on, bool trigger) =>
        method == TriggerType.TriggerControl ? trigger : !on;

    /// <summary>True when a living pawn of <paramref name="side"/> (0 spies, 1 mercs) other than nobody stands in or right by a hazard.</summary>
    internal bool TeamInHazard(IReadOnlyList<SDamageVolume> hazards, int side)
    {
        if (_world.FreeForAll) return false;
        foreach (SBasePawn pawn in _world.Level.DynamicActors<SBasePawn>())
        {
            if (pawn.bDeleteMe || pawn.Health <= 0 || (pawn is SPAWNDEFENSE ? 1 : 0) != side) continue;
            foreach (SDamageVolume volume in hazards)
                if (volume.Touching.Contains(pawn)) return true;
        }

        return false;
    }

    /// <summary>True when the bot believes an enemy to be in or by one of the hazards.</summary>
    internal static bool EnemyBelievedIn(AiMemory memory, IReadOnlyList<SDamageVolume> hazards)
    {
        foreach (AiContact c in memory.Contacts)
        {
            if (c.Confidence < 0.4f) continue;
            foreach (SDamageVolume volume in hazards)
                if ((c.Position - volume.Location).SizeSquared() < AiDeviceK.HazardReach * AiDeviceK.HazardReach) return true;
        }

        return false;
    }
}

public sealed partial class AiWorld
{
    private AiDevices? _devices;

    /// <summary>The map's switches, ammo crates and health stations, read from the level the first time a bot asks.</summary>
    public AiDevices Devices => _devices ??= new AiDevices(this);
}
