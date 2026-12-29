"""Room names, briefings and pictures the installed game ships beside a map. All read at conversion time."""

from __future__ import annotations

import io
import json
import re
from pathlib import Path
from typing import Dict, List

from PIL import Image

from .source import Install, MapSource

SPAWNS = {"HUD_MSGSPY_ZONE_SPAWN": "Spy insertion point", "HUD_MSGMERC_ZONE_SPAWN": "Mercenary headquarters"}
BRIEFING = {"ind01": "IND01", "ind02": "IND02", "ind03": "IND03", "ind04": "IND04", "frq01": "FRQ01", "frq02": "FRQ02",
            "shp": "SHP01", "shp02": "SHP02"}
PICTURES = Path(__file__).parents[3] / "docs" / "images" / "scda-maps"

# Kinshasa's own room names. The copies of the game that carry the map do not all carry their text file (DLC_text).
DLC = {"DLC_HUD_INTERACTION_IN_GAME_04": "Showers", "DLC_HUD_INTERACTION_IN_GAME_05": "Morgue",
       "DLC_HUD_INTERACTION_IN_GAME_06": "Dormitory", "DLC_HUD_INTERACTION_IN_GAME_07": "Medicine warehouse"}


def read_texts(install: Install, name: str) -> Dict[str, str]:
    f = install.online / "Packages" / "_Common" / "Texts" / "ENG" / f"{name}_text.ENG"
    if not f.is_file():
        return {}
    b = f.read_bytes()
    s = b.decode("utf-16") if b[:2] in (b"\xff\xfe", b"\xfe\xff") else b.decode("cp1252", "replace")
    return dict(re.findall(r'\[(\w+)\]\s*Text="(.*?)"\s*(?=\[|$)', s, re.S))


def zone_names(src: MapSource) -> List[str]:
    """The map's own names for its areas. A zone's ZoneID is an index into them."""
    hud = read_texts(src.install, "HUD")
    level = next(a for a in src.actors if a.cls == "LevelInfo")
    keys = [r.path.rsplit(".", 1)[-1] for r in level.get("ZonesNames") or []]
    return [SPAWNS.get(k) or DLC.get(k) or hud.get(k, f"Area {i + 1}").capitalize() for i, k in enumerate(keys)]


def briefing(src: MapSource, spy: bool) -> str:
    """One side's description of the place, without its line breaks. The maps that came later have none."""
    t = read_texts(src.install, BRIEFING.get(src.path.stem[:-3].lower(), ""))
    lines = [v for k, v in sorted(t.items()) if ("_BRIEFING_DM_PARTA_" if spy else "_BRIEFING_PARTA_") in k]
    return " ".join(re.sub(r"\s*\|\s*", " ", x).strip() for x in lines)


def _json(doc) -> bytes:
    return (json.dumps(doc, indent=1, sort_keys=True, ensure_ascii=False) + "\n").encode("utf-8")


def map_files(src: MapSource) -> Dict[str, bytes]:
    """catalog/ and ui/ files."""
    spy, merc = briefing(src, True), briefing(src, False)
    names = zone_names(src)
    modes = {
        "Story": ("Neutralize the terminals.", "Defend the terminals."),
        "DiskHunt": ("Pick up and keep the data disks.", "Prevent the intruders from seizing the data disks."),
        "Deathmatch": ("Eliminate all of the mercenaries.", "Eliminate all of the intruders."),
    }
    info = {"MapName": src.title.upper(), "ExpliMapInBriefSpy": spy or src.title,
            "ExpliMapInBriefSentry": merc or src.title, "LegendMap": src.title,
            "LegendMapInBrief": "".join(f"|{i + 1}: {n.upper()}.|" for i, n in enumerate(names)).strip("|"),
            "modes": {m: {"ExplicationModeSpy": a, "ExplicationModeSentry": b, "ExpliModeInBriefSpy": a,
                          "ExpliModeInBriefSentry": b, "LegendModeInBriefSpy": a, "LegendModeInBriefSentry": b}
                      for m, (a, b) in modes.items()}}
    out = {"ui/mapinfo.json": _json(info)}
    # The original's loading pictures are dimmed under two text panels, so each map has one taken in the game instead.
    back = PICTURES / f"{src.name}.jpg"
    if back.is_file():
        buf = io.BytesIO()
        Image.open(back).convert("RGB").save(buf, "PNG")
        images = {k: f"images/{k}.png" for k in ("menu", "briefing", "loading-spy", "loading-merc")}
        out.update({"catalog/" + v: buf.getvalue() for v in images.values()})
        out["catalog/entry.json"] = _json({"code": src.name, "name": src.title, "images": images})
    return out
