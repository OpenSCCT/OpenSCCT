"""The installed game as the converter sees it: packages, resolved references and one map's actors."""

from __future__ import annotations

import math
import re
from dataclasses import dataclass, field
from functools import cached_property
from pathlib import Path
from typing import Any, Dict, FrozenSet, List, Optional, Tuple

import numpy as np

from ..sources.env import import_formats
from ..sources.typedprops import Ref
from . import formats as F
from .scripts import scda_classes

# Our map name: (folder, file stem, title). The retail names are the files'; ours are those of the earlier ports.
MAPS = {
    "SCDA_BLKG1": ("01", "ind01", "Blackwing"),
    "SCDA_MOTG4": ("02", "ind02", "Motorway 90"),
    "SCDA_TERG5": ("03", "ind03", "Terminus"),
    "SCDA_REDG6": ("04", "frq01", "Red Diamond"),
    "SCDA_BOSG2": ("05", "frq02", "Boss House"),
    "SCDA_DWG": ("06", "shp", "Dawn Waves"),
    "SCDA_USSG8": ("07", "shp02", "USS Wisdom"),
    "SCDA_SLHG7": ("08", "ind04", "Slaughterhouse"),
    "SCDA_KIN01": ("_Common", "KIN01", "Kinshasa"),
    "SCDA_NSA01": ("_Common", "NSA01", "Secret Base"),
}
DRAW_STATIC_MESH = 8


def vec(v: Any, default=(0.0, 0.0, 0.0)) -> Tuple[float, float, float]:
    return (float(v["X"]), float(v["Y"]), float(v["Z"])) if isinstance(v, dict) and "X" in v else default


def rot(v: Any) -> Tuple[int, int, int]:
    return (int(v["Pitch"]), int(v["Yaw"]), int(v["Roll"])) if isinstance(v, dict) and "Pitch" in v else (0, 0, 0)


def rotation_matrix(r) -> np.ndarray:
    """UE2 rotation, rows are the local axes (spec/svmap/1.0/conventions.md)."""
    p, y, o = (float(v) * math.pi / 32768.0 for v in r)
    sp, cp, sy, cy, sr, cr = math.sin(p), math.cos(p), math.sin(y), math.cos(y), math.sin(o), math.cos(o)
    return np.array([[cp * cy, cp * sy, sp],
                     [sr * sp * cy - cr * sy, sr * sp * sy + cr * cy, -sr * cp],
                     [-(cr * sp * cy + sr * sy), cy * sr - cr * sp * sy, cr * cp]])


@dataclass
class Actor:
    export: int
    cls: str                        # class name without its package
    name: str                       # original object name
    id: str                         # name used in the pack: class and number
    props: Dict[str, Any]           # what the map stores
    source: "MapSource" = field(repr=False, default=None)

    def get(self, name: str, default: Any = None) -> Any:
        """A property, falling back to the class default."""
        if name in self.props:
            return self.props[name]
        return self.source.classes.default(self.source.class_path[self.cls], name, default)

    def sub(self, struct: str, name: str, default: Any = None) -> Any:
        v = (self.get(struct) or {}).get(name)
        return default if v is None else v

    @property
    def location(self) -> Tuple[float, float, float]:
        return vec(self.sub("msPosition", "Location"))

    @property
    def rotation(self) -> Tuple[int, int, int]:
        return rot(self.sub("msPosition", "Rotation"))

    @property
    def scale(self) -> Tuple[float, float, float]:
        s = float(self.sub("msDisplay", "DrawScale", 1.0))
        return tuple(s * v for v in vec(self.sub("msDisplay", "DrawScale3D"), (1.0, 1.0, 1.0)))

    @property
    def pre_pivot(self) -> Tuple[float, float, float]:
        return vec(self.sub("msDisplay", "PrePivot"))

    @property
    def zone(self) -> int:
        return int((self.sub("msPosition", "Region") or {}).get("ZoneNumber", 0))

    @property
    def mesh(self) -> Optional[str]:
        """The static mesh the actor shows when the round starts."""
        state = str(self.get("InitialState") or "")
        if self.cls.startswith("VisualLight"):
            r = self.get("StaticMeshOn" if state.upper().endswith("_ON") else "StaticMeshOff")
        elif int(self.sub("msVisual", "DrawType", 0)) == DRAW_STATIC_MESH:
            r = self.sub("msVisual", "StaticMesh")
        else:
            r = None
        return r.path if isinstance(r, Ref) and r.path else None

    @property
    def skins(self) -> List[Optional[str]]:
        return [s.path if isinstance(s, Ref) and s.path else None for s in (self.get("Skins") or [])]

    def apply(self, pts: np.ndarray) -> np.ndarray:
        p = (np.asarray(pts, np.float64) - np.array(self.pre_pivot)) * np.array(self.scale)
        return p @ rotation_matrix(self.rotation) + np.array(self.location)

    def is_a(self, base: str) -> bool:
        return self.source.classes.is_a(self.source.class_path[self.cls], base)


class Install:
    """Double Agent's versus program folder (SCDA-Online), read only."""

    def __init__(self, online: Path):
        self.online = Path(online)
        if not (self.online / "System" / "PC" / "Engine.u").is_file():
            raise FileNotFoundError(f"{online} is not Double Agent's SCDA-Online folder")
        import_formats()
        self.classes = scda_classes(str(self.online))
        self._files: Dict[str, Path] = {}
        for f in sorted((self.online / "Packages").rglob("*")):
            if f.suffix.lower() in (".usx", ".utx", ".uvt", ".ukx", ".bpm"):
                self._files.setdefault(f.stem.lower(), f)
        self._packages: Dict[str, Any] = {}
        self._exports: Dict[str, Dict[str, Any]] = {}
        self._through: Dict[str, FrozenSet[str]] = {}
        self._meshes: Dict[str, Optional[F.Mesh]] = {}

    def load(self, path: Path):
        from scctpkg.package import Package  # noqa: PLC0415
        return Package.load(path)

    def package(self, name: str):
        name = name.lower()
        if name not in self._packages:
            f = self._files.get(name)
            self._packages[name] = p = self.load(f) if f else self.classes.universe.package(name)
            self._exports[name] = {e.full_name.lower(): e for e in p.exports} if p else {}
        return self._packages[name]

    def find(self, path: Optional[str]):
        """(package, export) of `Package.Group.Name`, or None."""
        if not path:
            return None
        name = path.split(".", 1)[0]
        pkg = self.package(name)
        exports = self._exports.get(name.lower(), {})
        e = exports.get(path.lower()) or exports.get(path.split(".", 1)[-1].lower())
        return (pkg, e) if e is not None else None

    def props(self, path: Optional[str]) -> Tuple[str, Dict[str, Any]]:
        """(class name, stored properties) of an object, ("", {}) when it is missing."""
        hit = self.find(path)
        if hit is None:
            return "", {}
        d = self.classes.decode(*hit)
        return d["class"].rsplit(".", 1)[-1], d["props"]

    def lets_through(self, path: Optional[str]) -> FrozenSet[str]:
        """What passes a surface with this material: of "pawns", "bullets", "camera" and "traces" (everything thinner).

        A material names a physics material, whose CollideGroups_BlockWhat lists what stops at it. Stairs are drawn
        steps that no pawn touches and an undrawn ramp that only pawns touch; lamps and cables stop bullets only.
        """
        key = (path or "").lower()
        if key not in self._through:
            _cls, p = self.props(path)
            named = next((v.path for k, v in p.items() if k.lower() == "myphysicsmaterial" and hasattr(v, "path")), None)
            stops = self.props(named)[1].get("CollideGroups_BlockWhat")
            on = lambda *names: any(stops.get("bBlock" + n, True) for n in names)  # noqa: E731
            out = set()
            if isinstance(stops, dict):
                if not on("SpyAvatar", "MercAvatar"):   # one side only: the pack cannot say that, it stops both
                    out.add("pawns")
                out |= {k for k, n in (("bullets", "Bullet"), ("camera", "Camera")) if not on(n)}
                if not on("Laser", "Camera", "Bullet", "Hack", "PhysObj", "SmallPhysObj", "EMP"):
                    out.add("traces")
            self._through[key] = frozenset(out)
        return self._through[key]

    def mesh(self, path: str) -> Optional[F.Mesh]:
        key = path.lower()
        if key not in self._meshes:
            hit = self.find(path)
            mesh = None
            if hit is not None and hit[1].class_name == "StaticMesh":
                try:
                    mesh = F.read_mesh(*hit)
                    pkg = hit[0]
                    mesh.materials = [self._ref(pkg, m.get("Material", 0)) for m in mesh.props.get("Materials", [])]
                    for b in mesh.bodies:
                        b.material = self._ref(pkg, b.material_ref)
                except (ValueError, IndexError, F.ScdaFormatError):
                    mesh = None
            self._meshes[key] = mesh
        return self._meshes[key]

    @staticmethod
    def _ref(pkg, ref: int) -> Optional[str]:
        if not ref:
            return None
        if ref > 0:
            full = pkg.exports[ref - 1].full_name
            stem = pkg.path.stem
            return full if full.lower().startswith(stem.lower() + ".") else f"{stem}.{full}"
        parts = []
        while ref < 0:
            i = pkg.imports[-ref - 1]
            parts.append(i.name)
            ref = i.outer
        return ".".join(reversed(parts))


class MapSource:
    def __init__(self, install: Install, name: str):
        folder, stem, title = MAPS[name]
        self.install, self.classes, self.name, self.title = install, install.classes, name, title
        self.path = install.online / "Packages" / folder / "MapsPC" / f"{stem}_VS.sds"
        self.package = install.load(self.path)
        self.class_path: Dict[str, str] = {}
        self.actors: List[Actor] = []
        self.skipped: Dict[str, int] = {}
        level = next(e for e in self.package.exports if e.class_name == "Level")
        self.level = F.read_level(self.package, level)
        seen: Dict[str, int] = {}
        for ref in self.level.actors:
            if ref <= 0:
                continue
            e = self.package.exports[ref - 1]
            path = self.classes.find(f"{e.class_package}.{e.class_name}")
            if path is None:
                self.skipped[e.class_name] = self.skipped.get(e.class_name, 0) + 1
                continue
            self.class_path[e.class_name] = path
            m = re.match(r"[A-Za-z_]*?(\d+)", e.name[len(e.class_name):] if e.name.startswith(e.class_name) else e.name)
            ident = e.class_name + (m.group(1) if m else str(ref))
            if ident in seen:
                ident = f"{ident}_{ref}"
            seen[ident] = ref
            a = Actor(ref, e.class_name, e.name, ident, self.classes.decode(self.package, e)["props"], self)
            self.actors.append(a)
        self.by_export = {a.export: a for a in self.actors}
        self.by_name = {a.name.lower(): a for a in self.actors}

    def of(self, *names: str) -> List[Actor]:
        return [a for a in self.actors if a.cls in names]

    def actor(self, ref: Any) -> Optional[Actor]:
        return self.by_name.get(ref.path.rsplit(".", 1)[-1].lower()) if isinstance(ref, Ref) and ref.path else None

    @cached_property
    def world(self) -> F.Model:
        """The level's own geometry: by far the largest model of the file."""
        e = max((x for x in self.package.exports if x.class_name == "Model"), key=lambda x: x.size)
        return F.read_model(self.package, e)

    @cached_property
    def zones(self) -> List[Optional[Actor]]:
        """The actor of every zone number."""
        return [self.by_export.get(z) for z in self.world.zones]

    @cached_property
    def zone_number(self) -> Dict[str, int]:
        return {a.name: i for i, a in enumerate(self.zones) if a is not None}

    @cached_property
    def sky_zone(self) -> int:
        return next((i for i, a in enumerate(self.zones) if a is not None and a.cls == "SkyZoneInfo"), -1)
