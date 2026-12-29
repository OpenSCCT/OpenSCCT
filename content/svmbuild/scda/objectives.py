"""Objectives: Double Agent's terminals as Chaos Theory's, and disks at places a recipe names."""

from __future__ import annotations

from collections import Counter
from typing import Callable, List

from .source import MapSource
from .texts import zone_names

CAPTURE_TIME = 10                       # Chaos Theory's. Double Agent hacks from afar at 4.5 % a second.
NEEDED = 3                              # terminals the spies need, of the four (our choice)


def _f(v) -> dict:
    return {"X": float(v[0]), "Y": float(v[1]), "Z": float(v[2])}


def area(src: MapSource, zone: int, names: List[str]) -> str:
    z = src.zones[zone] if 0 <= zone < len(src.zones) else None
    i = int(z.get("ZoneID") or 0) if z is not None else -1
    return names[i] if 0 <= i < len(names) else src.title


def add_objectives(src: MapSource, recipe: dict, add: Callable) -> list:
    names = zone_names(src)
    record = []
    terminals = sorted(src.of("Objective_Recovery"), key=lambda a: int(a.get("RA_Index") or 0))
    rooms = [area(src, a.zone, names) for a in terminals]
    several, count, goals = Counter(rooms), Counter(), []
    for i, (a, room) in enumerate(zip(terminals, rooms)):
        count[room] += 1
        name = room + (f" {count[room]}" if several[room] > 1 else "")
        yaw = a.rotation[1]
        add(f"SComputerObjectiveTrigger{i}", "SBase.SComputerObjectiveTrigger", a.export, Location=_f(a.location),
            Rotation={"Pitch": 0, "Yaw": yaw, "Roll": 0}, DominationCaptureTime=CAPTURE_TIME, TriggerName=name,
            CollisionRadius=60.0, CollisionHeight=60.0, bCollideActors=True, Tag="SComputerObjectiveTrigger")
        add(f"SObjective{i}", "SBase.SObjective", Location=_f(a.location),
            Triggers=[{"$actor": f"SComputerObjectiveTrigger{i}"}], ObjectiveName=name, Description=f"Terminal: {name}",
            DescriptionDEF=f"Terminal: {name}", Tag="SObjective")
        goals.append({"$actor": f"SObjective{i}"})
        record.append({"kind": "terminal", "name": name, "from": "original", "at": [round(v) for v in a.location]})
    if goals:
        need = min(NEEDED, len(goals))
        add("SMission0", "SBase.SMission", Location=_f(terminals[0].location), Objectives=goals, MinimumObjectives=need,
            GameMode=5, bChained=False, ObjectiveName="", Tag="SMission",
            Description=f"Neutralize {need} of the {len(goals)} terminals.",
            DescriptionDEF=f"Prevent the intruders from neutralizing {need} of the {len(goals)} terminals.")
    disks = recipe.get("disks", [])
    for i, p in enumerate(disks):
        add(f"SDisk{i}", "SBase.SDisk", Location=_f(p), Group=f"Disk{i}", TriggerName="Disk", Tag="SDisk")
        zone = int(src.world.zone_of([[p[0], p[1], p[2]]])[0])
        record.append({"kind": "disk", "name": area(src, zone, names), "from": "chosen", "at": list(p)})
    if disks:
        add("SObjectiveDisks", "SBase.SObjective", Location=_f(disks[0]), ObjectiveName="Data disks", Tag="SObjective",
            Triggers=[{"$actor": f"SDisk{i}"} for i in range(len(disks))], Description="Pick up the data disks.",
            DescriptionDEF="Protect the data disks.")
        add("SMissionDisks", "SBase.SMission", Location=_f(disks[0]), Objectives=[{"$actor": "SObjectiveDisks"}],
            MinimumObjectives=1, GameMode=4, bChained=False, ObjectiveName="", Description="Pick up the data disks.",
            DescriptionDEF="Protect the data disks.", Tag="SMission")
    return record


