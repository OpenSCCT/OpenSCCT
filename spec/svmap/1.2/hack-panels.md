# `Svm.HackPanel`

OpenSCCT's own actor, used by the converted Double Agent maps: the panel beside a door that a spy hacks to get
through. It is an `SBase.SInterrupteur` with that class's properties and none of its own.

| property | meaning here |
|---|---|
| `Location`, `Rotation` | the middle of the panel's front, facing the person who uses it |
| `Event` | the `Tag` of the door. All panels and door leaves with one name share one state |
| `iHackingTime` | seconds a spy needs. Class default 5 |
| `UseRelativeLocation` | where the spy stands, from the panel |

The panel has no mesh and no collision of its own: the map's scenery draws it.

1. At the start the panel is whole. Only spies can use it, through the ordinary panel hack
   ([switch-hack.md](../../objectives/switch-hack.md)).
2. A finished hack triggers `Event`, and every panel with that `Event` counts as hacked. The door stays open as long as
   that lasts, as it does while someone stands in an `SPresenceTrigger`. The door has to be a `TriggerOpenTimed` or a
   `TriggerControl` mover.
3. A hacked panel is offered to mercenaries only. One use repairs all panels of the door, and the door closes after its
   `StayOpenTime` unless somebody else holds it open.
4. A panel somebody is hacking changes sides only when that hack has ended.

Double Agent's panel works the same way (its states Active, Hack, HackedNotByEcc and Repaired). OpenSCCT's own choice:
the repair takes no time. The original's central panel (ECC), which hacks all panels of a map at once, has no counterpart.

A reader without the class keeps the actor as unported, and the door then stays shut for spies.
