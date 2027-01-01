using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>What the level's switches, sensors, relays and alarms do to its doors. One instance per match.</summary>
public sealed class DoorEvents
{
    private static readonly Name NameWaitingBefore = new("WaitingBeforeActivation");

    private readonly List<SInterrupteur> _switches = new();
    private readonly List<Actor> _sensors = new();
    private readonly List<SMagicEvent> _relays = new();
    private readonly List<SAlarm> _alarms = new();
    private readonly List<SAnimatedMesh> _props = new();

    public DoorEvents(Level level)
    {
        foreach (Actor a in level.AllActors<Actor>())
        {
            if (a is SInterrupteur button) _switches.Add(button);
            else if (a is SPresenceTrigger or Trigger) _sensors.Add(a);
            else if (a is SMagicEvent relay) _relays.Add(relay);
            else if (a is SAlarm alarm) _alarms.Add(alarm);
            else if (a is SAnimatedMesh prop) _props.Add(prop);
        }
    }

    public IReadOnlyList<SInterrupteur> Switches => _switches;

    /// <summary>The touch sensors: <see cref="SPresenceTrigger"/> and <see cref="Trigger"/>.</summary>
    public IReadOnlyList<Actor> Sensors => _sensors;

    /// <summary>True when <paramref name="sensor"/> is on and fires for a <paramref name="walker"/>.</summary>
    public static bool Notices(Actor sensor, UcClassInfo walker)
    {
        if (sensor.bDeleteMe || !sensor.bCollideActors) return false;
        return sensor switch
        {
            SPresenceTrigger presence => !presence.bUntrigger && IsClass(walker, presence.DetectedClass),
            Trigger { bInitiallyActive: true } touch => touch.TriggerType switch
            {
                ETriggerType.TT_PlayerProximity or ETriggerType.TT_HumanPlayerProximity or ETriggerType.TT_PawnProximity or
                    ETriggerType.TT_AnyProximity => true,
                ETriggerType.TT_ClassProximity => IsClass(walker, touch.ClassProximityType),
                _ => false,
            },
            _ => false,
        };
    }

    public static bool IsClass(UcClassInfo? type, ClassRef wanted)
    {
        for (; type is not null; type = type.Super)
        {
            if (string.Equals(type.Path, wanted.Path, System.StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    /// <summary>
    /// Most presses of one switch in a row that may be needed. Schermerhorn's two buttons share an alarm: after the
    /// other button raised it, one press is ignored, the next resets it and the third moves the grates.
    /// </summary>
    public const int MostPresses = 3;

    private static readonly Name NameAlarmRaised = new("s_Active");
    private static readonly Name NameTriggerControl = new("TriggerControl");

    public bool SwitchReachesDoor(SInterrupteur button, Mover door) => PressesToOpen(button, door) > 0;

    /// <summary>Presses needed from now to move <paramref name="door"/>, or 0.</summary>
    public int PressesToOpen(SInterrupteur button, Mover door)
    {
        bool active = button.TriggerInteraction is { bIsActive: true };
        var raised = new Dictionary<SAlarm, bool>();
        int most = button.bTriggerOnceOnly ? 1 : MostPresses;
        for (int press = 1; press <= most; press++)
        {
            bool trigger = button.TriggerMethode switch
            {
                TriggerType.UnTriggerOnly => false,
                TriggerType.TriggerControl => !active,
                _ => true,
            };
            active = !active;
            if (EventReachesDoor(button.Event, trigger, button, door, new HashSet<(Name, bool)>(), raised))
            {
                return press;
            }
        }

        return 0;
    }

    /// <summary>True when touching the sensor moves the door, directly or through relays.</summary>
    public bool SensorReachesDoor(Actor sensor, Mover door) => door.Tag != Name.None && (sensor.Event == door.Tag ||
        EventReachesDoor(sensor.Event, true, sensor, door, new HashSet<(Name, bool)>(), new Dictionary<SAlarm, bool>()));

    /// <summary>A door held open by its trigger moves on a trigger at rest and on an untrigger when held.</summary>
    private static bool Answers(Mover door, bool trigger) =>
        door.InitialState == NameTriggerControl ? trigger == (door.CurrentKey == 0) : trigger;

    /// <summary>
    /// Follows only the events the relay would send now, or an unrelated button would look like a way out. Stops at
    /// cycles.
    /// </summary>
    private bool EventReachesDoor(Name name, bool trigger, Actor? sender, Mover door, HashSet<(Name, bool)> visited,
        Dictionary<SAlarm, bool> raised)
    {
        if (name == Name.None || !visited.Add((name, trigger)))
        {
            return false;
        }

        if (name == door.Tag && Answers(door, trigger))
        {
            return true;
        }

        // An alarm passes a trigger on only when that raises it, and always passes an untrigger
        // (SAlarm.SetAlarmListening).
        foreach (SAlarm alarm in _alarms)
        {
            if (alarm.bDeleteMe || alarm.Tag != name)
            {
                continue;
            }

            bool on = raised.TryGetValue(alarm, out bool known) ? known : alarm.GetStateName() == NameAlarmRaised;
            if (trigger && (on || alarm.IsDefenseInAlarmZone()))
            {
                continue;
            }

            raised[alarm] = trigger;
            foreach (Name sent in alarm.Events)
            {
                if (EventReachesDoor(sent, trigger, alarm, door, visited, raised))
                {
                    return true;
                }
            }
        }

        foreach (SMagicEvent relay in _relays)
        {
            if (relay.bDeleteMe || relay.Tag != name || ReferenceEquals(sender, relay.StopActor))
            {
                continue;
            }

            foreach (FEventGroup group in relay.Groups)
            {
                if (group.Repeat < 0)
                {
                    continue;
                }

                for (int i = 0; i < group.EventGroup.Count; i++)
                {
                    if (group.Sequence && i != group.SequenceIndex)
                    {
                        continue;
                    }

                    FSuperEvent entry = group.EventGroup[i];
                    if (entry.ValidOn == EEventType.EVT_Trigger && !trigger ||
                        entry.ValidOn == EEventType.EVT_Untrigger && trigger)
                    {
                        continue;
                    }

                    if (EventReachesDoor(entry.Event, SendsTrigger(entry), sender, door, visited, raised))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>True when event <paramref name="name"/> can reach <paramref name="tag"/> at all.</summary>
    public bool Reaches(Name name, Name tag)
    {
        if (tag == Name.None) return false;
        var seen = new HashSet<Name>();
        var open = new Stack<Name>();
        open.Push(name);
        while (open.Count > 0)
        {
            Name at = open.Pop();
            if (at == tag) return true;
            if (at == Name.None || !seen.Add(at)) continue;
            foreach (SAnimatedMesh prop in _props)
                if (!prop.bDeleteMe && prop.Tag == at) open.Push(prop.Event);
            foreach (SMagicEvent relay in _relays)
            {
                if (relay.bDeleteMe || relay.Tag != at) continue;
                foreach (FEventGroup group in relay.Groups)
                    foreach (FSuperEvent entry in group.EventGroup) open.Push(entry.Event);
            }
        }

        return false;
    }

    private static bool SendsTrigger(FSuperEvent entry) =>
        entry.Type is EEventType.EVT_Trigger or EEventType.EVT_TriggerUntrigger;

    /// <summary>True when a switch timer or a delayed relay will still move <paramref name="door"/>.</summary>
    public bool Pending(Mover door)
    {
        foreach (SInterrupteur button in _switches)
        {
            if (!button.bDeleteMe && button.TriggerInteraction is { } entry &&
                entry.IsInState(NameWaitingBefore) && SwitchReachesDoor(button, door))
            {
                return true;
            }
        }

        foreach (SMagicEvent relay in _relays)
        {
            if (relay.bDeleteMe)
            {
                continue;
            }

            foreach (FWaitingEvent waiting in relay.EventQueue)
            {
                if (EventReachesDoor(waiting.Event.Event, SendsTrigger(waiting.Event), waiting.Other, door,
                    new HashSet<(Name, bool)>(), new Dictionary<SAlarm, bool>()))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
