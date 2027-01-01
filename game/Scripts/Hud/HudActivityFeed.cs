using System;
using System.Collections.Generic;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;

namespace OpenScctGame.Hud;

public enum HudActivityKind
{
    Kill, Death, Suicide, Resign, Sleep, Knockout, Join, Leave, Match, LastLife,
}

public enum HudActivityCause
{
    None, Firearm, Headshot, Explosion, Charge, DropAttack, Elbow, Grab, NeckBreak, Choke,
    Fall, Crush, Poison, StickyShock, StickyBlast, Smoke, StickyCamera, Other,
    ProximityMine, LaserMine, PoisonMine, FragGrenade, BarrelExplosion, ExplosiveProp,
    MolotovExplosion, MolotovFire, Fire, Hazard, LedgePull,
    Rifle, Shotgun, Smg, Sniper, Pistol, Revolver,
    GasExplosion, ExplosiveExtinguisher, SodaExplosion,
    Taser, ShockCollision,
}

/// <summary>A player as they were when the event arrived, in case they leave or rename.</summary>
public sealed record HudActivityParticipant(int PlayerId, string Name, int Team);

/// <summary>One match event, copied from the replicated objects. No Godot types.</summary>
public sealed record HudActivityEntry(
    long Id,
    HudActivityKind Kind,
    HudActivityParticipant? Actor,
    HudActivityParticipant? Victim,
    HudActivityCause Cause,
    string Label,
    string Text,
    float ReceivedAt,
    bool InvolvesLocalPlayer,
    CombatDeathTrigger Trigger = CombatDeathTrigger.None,
    HudActivityParticipant? TriggeredBy = null,
    bool Headshot = false)
{
    public bool IsCombat => Kind is HudActivityKind.Kill or HudActivityKind.Death or HudActivityKind.Suicide or
        HudActivityKind.Resign or HudActivityKind.Sleep or HudActivityKind.Knockout;
}

/// <summary>The activity feed's entries, kept by the HUD across pawns and pages.</summary>
public sealed class HudActivityFeed
{
    public const int Capacity = 5;
    public const float Lifetime = 6f;
    public const float EnterTime = 0.15f;
    public const float FadeTime = 0.4f;

    private readonly List<HudActivityEntry> _entries = new(Capacity);
    private readonly IReadOnlyList<HudActivityEntry> _view;
    private PlayerController? _owner;
    private bool _bound;
    private float? _time;
    private long _nextId;

    public HudActivityFeed() => _view = _entries.AsReadOnly();

    /// <summary>Newest first.</summary>
    public IReadOnlyList<HudActivityEntry> Entries => _view;

    /// <summary>Call when an event arrives and on each HUD update so early events are kept.</summary>
    public void Bind(PlayerController? owner, float now)
    {
        if (_bound && !ReferenceEquals(_owner, owner)) Clear();
        _owner = owner;
        _bound = true;
        Tick(now);
    }

    /// <summary>Removes old entries by the simulation clock. Runs while the HUD is hidden too.</summary>
    public void Tick(float now)
    {
        if (!float.IsFinite(now)) return;
        if (_time is { } previous && now < previous) _entries.Clear();
        _time = now;
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            if (now - _entries[i].ReceivedAt >= Lifetime) _entries.RemoveAt(i);
        }
    }

    public void Add(HudActivityEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!float.IsFinite(entry.ReceivedAt)) return;
        Tick(entry.ReceivedAt);
        _entries.Insert(0, entry with { Id = ++_nextId });
        if (_entries.Count > Capacity) _entries.RemoveAt(Capacity);
    }

    public void Clear()
    {
        _entries.Clear();
        _time = null;
    }

    /// <summary>Forgets the controller, for a new connection.</summary>
    public void Reset()
    {
        Clear();
        _owner = null;
        _bound = false;
    }
}
