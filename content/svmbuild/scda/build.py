"""One Double Agent versus map as an svmap pack."""

from __future__ import annotations

import io
import json
import math
import re
import shutil
import time
from collections import Counter
from dataclasses import dataclass, field
from pathlib import Path
from typing import Dict, List, Optional, Tuple

import numpy as np
from PIL import Image

from .. import svmap
from ..hashing import sha256_file
from ..writers import collision as C
from ..writers.glb import pack_glb, ue_dirs_to_gltf, ue_points_to_gltf, ue_tris_to_gltf
from . import lighting as L
from .formats import body_shape
from .materials import Look, Materials
from .source import Actor, Install, MapSource, rotation_matrix

GENERATOR = "svmbuild.scda"
GENERATOR_VERSION = 2
SOLID = ("collideActors", "blockActors", "blockPlayers", "blockZeroExtent", "blockNonZeroExtent", "blockCamera")
PF_INVISIBLE, PF_NOT_SOLID, PF_SEMISOLID, PF_BACKDROP, PF_PORTAL, PF_TWO_SIDED = 0x1, 0x8, 0x20, 0x80, 0x4000000, 0x100
PLANT = re.compile(r"plant|(?<![sn])tree|arbre|bush|buis|palm|ivy|lierre|liane|feuil|leaves|grass|herbe|flowers|hedge"
                   r"|ban+an|bnan|pleureur|branch", re.I)
LEAVES = re.compile(r"plante?\d", re.I)
CREEPER = re.compile(r"_Bivy", re.I)               # ivy on a wall whose stems are modelled, in a wood material
SURFACE_FLAGS = (("bClimbable", "climbable"), ("bNoSplitJump", "noSplitJump"), ("bNoStickyCam", "noStickyCam"))
EVERYTHING = frozenset(("pawns", "bullets", "camera", "traces"))
SKIP_DRAW = ("Ghost",)                          # hints for the original's training mode
GLASS_HALF = (62.0, 53.33)                      # the client's SVitre pane, half width and half height at scale 1
LONGEST_EDGE, SHORTEST_EDGE, STEP_SEEN, PASSES = 256.0, 36.0, 0.035, 3
PANEL_DEPTH, PANEL_STAND = 8.0, 55.0            # a panel's thickness, and how far from its wall a spy stands to hack it
FILL = 0.05                                     # light where no lamp reaches, as a share of a lit surface's. Chosen by eye


def xyz(v) -> dict:
    return {"X": float(v[0]), "Y": float(v[1]), "Z": float(v[2])}


def pyr(r) -> dict:
    return {"Pitch": int(r[0]), "Yaw": int(r[1]), "Roll": int(r[2])}


def ref(ident: str) -> dict:
    return {"$actor": ident}


@dataclass
class Piece:
    """One section of one placed mesh (or a patch of the level's own geometry), in the world."""
    owner: int                                  # instance number
    look: Look
    pos: np.ndarray
    nrm: np.ndarray
    uv: np.ndarray
    tris: np.ndarray
    zone: np.ndarray
    lit: bool = True


@dataclass
class Instance:
    name: str
    cls: str
    origin: np.ndarray
    sky: bool = False
    mover: Optional[dict] = None
    export: int = 0
    pieces: List[int] = field(default_factory=list)


def _faces_out(pos: np.ndarray, nrm: np.ndarray, tris: np.ndarray) -> np.ndarray:
    """Corner order whose (b - a) x (c - a) agrees with the normals, decided for the whole mesh."""
    a, b, c = pos[tris[:, 0]], pos[tris[:, 1]], pos[tris[:, 2]]
    g = np.cross(b - a, c - a)
    return tris if np.einsum("ij,ij->", g, nrm[tris].sum(1)) >= 0 else tris[:, [0, 2, 1]]


def polygon_normal(poly: np.ndarray) -> np.ndarray:
    """Of the whole outline: its first three corners often lie on one line, where a neighbour's corner was added."""
    r = np.asarray(poly, np.float64) - poly[0]
    return np.cross(r[1:-1], r[2:]).sum(0)


class Builder:
    def __init__(self, install: Install, name: str, jobs: int = 10, log=print):
        self.src = MapSource(install, name)
        self.name, self.install, self.jobs, self.log = name, install, jobs, log
        self.tone = L.Tone()
        self.materials = Materials(install, self.tone)
        self.instances: List[Instance] = []
        self.pieces: List[Piece] = []
        self.report: Dict[str, object] = {}
        self.exact: set = set()
        self.headroom: list = []
        self.openings: list = []
        self.doors = {a.id: a for a in self.src.of("Door", "DoorSlave")}

    # -- geometry ------------------------------------------------------------------------------

    def _zones(self, pos: np.ndarray, nrm: np.ndarray, fallback: int) -> np.ndarray:
        z = self.src.world.zone_of(pos + nrm * 4.0)
        return np.where(z == 0, fallback, z)

    def gather(self) -> None:
        count: Counter = Counter()
        self._level_pieces()
        for a in self.src.actors:
            if a.cls in SKIP_DRAW or a.cls == "BreakableWindow" or a.mesh is None or a.sub("msDisplay", "bHideInNormalVision"):
                continue
            if a.get("bHidden") and a.cls not in ("SpecialDecalActor",):
                count["hidden"] += 1
                continue
            if ".col_mother_drone." in a.mesh.lower():  # collision for a robot the pack does not have
                continue
            mesh = self.install.mesh(a.mesh)
            if mesh is None or not len(mesh.positions):
                count["unreadable"] += 1
                continue
            inst = Instance(a.id, a.cls, np.array(a.location), a.zone == self.src.sky_zone, export=a.export)
            if a.id in self.doors:
                inst.mover = {"open": self._door_travel(a)}
            decal = None
            if a.cls == "SpecialDecalActor":
                decal = self.materials.decal(a)
                if not decal:
                    count["decal without picture"] += 1
                    continue
            pos = a.apply(mesh.positions)
            m = rotation_matrix(a.rotation)
            nrm = (mesh.normals / np.where(np.array(a.scale) == 0, 1, np.array(a.scale))) @ m
            nrm /= np.maximum(np.linalg.norm(nrm, axis=1, keepdims=True), 1e-9)
            zone = self._zones(pos, nrm, a.zone)
            skins = a.skins
            number = len(self.instances)
            for i, s in enumerate(mesh.sections):
                path = skins[i] if i < len(skins) and skins[i] else mesh.materials[i] if i < len(mesh.materials) else None
                look = decal or self.materials.look(path)
                if look.hidden or not s.num_faces:
                    continue
                tri = mesh.indices[s.first_index:s.first_index + 3 * s.num_faces].reshape(-1, 3)
                used, inv = np.unique(tri, return_inverse=True)
                tri = inv.reshape(-1, 3)
                p, n = pos[used], nrm[used]
                uv = mesh.uvs[min(look.uv_set, len(mesh.uvs) - 1)][used] * np.array(look.uv) + look.shift if mesh.uvs else \
                    np.zeros((len(used), 2))
                if decal:
                    p = p + n * 0.6
                inst.pieces.append(len(self.pieces))
                self.pieces.append(Piece(number, look, p, n, uv, _faces_out(p, n, tri), zone[used],
                                         # Decals say bUnlit, but paint the surface below, which is lit.
                                         not look.unlit and bool(decal or not a.sub("msDisplay", "bUnlit"))))
            if inst.pieces:
                self.instances.append(inst)
                count[a.cls] += 1
        self.report["drawn"] = dict(count)

    def _door_travel(self, a: Actor) -> np.ndarray:
        return rotation_matrix(a.rotation)[0] * float(a.get("moveExtend", 0.0) or 0.0) * 100.0

    def _level_pieces(self) -> None:
        w = self.src.world
        groups: Dict[Tuple[int, int], list] = {}
        for n in w.nodes:
            poly = w.polygon(n)
            if len(poly) < 3:
                continue
            s = w.surfs[n.surf]
            if s.poly_flags & (PF_INVISIBLE | PF_BACKDROP | PF_PORTAL):
                continue
            groups.setdefault((s.material, n.zone_front), []).append((n, s, poly))
        for (material, zone), polys in sorted(groups.items()):
            path = self.install._ref(self.src.package, material)
            if (path or "").startswith("PC_Menus."):    # the editor's own brush, left far outside behind the sky
                continue
            look = self.materials.look(path)
            if look.hidden:
                continue
            pos, nrm, uv, tris, k = [], [], [], [], 0
            for n, s, poly in polys:
                normal = np.array(n.plane[:3])
                g = polygon_normal(poly)
                d = poly - w.points[s.base]
                u = d @ w.vectors[s.texture_u] / look.size[0] * look.uv[0]
                v = d @ w.vectors[s.texture_v] / look.size[1] * look.uv[1]
                fan = [(0, i, i + 1) for i in range(1, len(poly) - 1)]
                if g @ normal < 0:
                    fan = [(a, c, b) for a, b, c in fan]
                pos.append(poly)
                nrm.append(np.repeat(normal[None], len(poly), 0))
                uv.append(np.stack([u, v], 1))
                tris.append(np.array(fan) + k)
                k += len(poly)
            pos = np.concatenate(pos).astype(np.float64)
            inst = Instance(f"World{len(self.instances)}", "StaticMeshActor", np.round(pos.mean(0)),
                            zone == self.src.sky_zone)
            inst.pieces.append(len(self.pieces))
            self.pieces.append(Piece(len(self.instances), look, pos, np.concatenate(nrm), np.concatenate(uv),
                                     np.concatenate(tris), np.full(len(pos), zone, np.int32), not look.unlit))
            self.instances.append(inst)

    # -- light ---------------------------------------------------------------------------------

    def light(self, real: bool = True) -> None:
        """Vertex colours for everything, with extra corners where the light changes inside a triangle."""
        lights = L.read_lights(self.src, self.materials)
        self.lights = lights
        offs = np.cumsum([0] + [len(p.pos) for p in self.pieces])
        pos = np.concatenate([p.pos for p in self.pieces])
        nrm = np.concatenate([p.nrm for p in self.pieces])
        uv = np.concatenate([p.uv for p in self.pieces])
        zone = np.concatenate([p.zone for p in self.pieces])
        part = np.concatenate([np.full(len(p.pos), i) for i, p in enumerate(self.pieces)])
        tris = np.concatenate([p.tris + o for p, o in zip(self.pieces, offs)])
        lit = np.array([real and p.lit and not self.instances[p.owner].sky for p in self.pieces])
        owner = np.array([p.owner for p in self.pieces])
        albedo = np.array([p.look.albedo for p in self.pieces], np.float32)
        both = np.array([p.look.two_sided or p.look.light_through for p in self.pieces])
        opacity = np.array([p.look.opacity if not p.look.unlit else min(p.look.opacity, 1.0) for p in self.pieces])
        solid = np.array([p.look.opacity > 0.02 and self._casts(self.instances[p.owner]) for p in self.pieces])
        pt = part[tris[:, 0]]
        keep = solid[pt]
        occ = L.Occluders(pos[tris[keep]], opacity[pt[keep]], owner[pt[keep]])
        ignored: Dict[int, list] = {}
        index = {x.export: i for i, x in enumerate(self.instances) if x.export}
        for a in self.src.actors:
            if a.export in index:
                for r in a.get("IgnoredEchelonLights") or []:
                    t = self.src.actor(r)
                    if t is not None:
                        ignored.setdefault(t.export, []).append(index[a.export])
        baker = L.Baker(lights, occ, {k: np.array(v) for k, v in ignored.items()}, self.jobs)

        def split(marked, keys, pairs, pos, nrm, uv, zone, part, tris):
            """Put a corner in the middle of every marked edge. pairs: corner pairs of the 3 edges of each triangle."""
            flat = pairs.reshape(-1, 2)
            want = marked[keys]
            sel = np.nonzero(want)[0]
            lo, hi = flat[sel].min(1), flat[sel].max(1)
            code = lo * len(pos) + hi
            uniq, inv = np.unique(code, return_inverse=True)
            a, b = uniq // len(pos), uniq % len(pos)
            mid = np.full(len(flat), -1)
            mid[sel] = len(pos) + inv
            n = nrm[a] + nrm[b]
            n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-9)
            np_ = np.concatenate([pos, (pos[a] + pos[b]) / 2])
            nn = np.concatenate([nrm, n])
            nu = np.concatenate([uv, (uv[a] + uv[b]) / 2])
            nz = np.concatenate([zone, zone[a]])
            npart = np.concatenate([part, part[a]])
            m = mid.reshape(-1, 3)
            k = (m >= 0).sum(1)
            out = [tris[k == 0]]
            t, q = tris[k == 3], m[k == 3]
            out += [np.stack(x, 1) for x in ((t[:, 0], q[:, 0], q[:, 2]), (q[:, 0], t[:, 1], q[:, 1]),
                                             (q[:, 2], q[:, 1], t[:, 2]), (q[:, 0], q[:, 1], q[:, 2]))]
            for r in range(3):                          # turn the triangle until its marked edges come first
                o = [(r + i) % 3 for i in range(3)]
                s = (k == 1) & (m[:, r] >= 0)
                t, q = tris[s][:, o], m[s][:, o]
                out += [np.stack(x, 1) for x in ((t[:, 0], q[:, 0], t[:, 2]), (q[:, 0], t[:, 1], t[:, 2]))]
                s = (k == 2) & (m[:, o[2]] < 0)
                t, q = tris[s][:, o], m[s][:, o]
                out += [np.stack(x, 1) for x in ((q[:, 0], t[:, 1], q[:, 1]), (t[:, 0], q[:, 0], q[:, 1]),
                                                 (t[:, 0], q[:, 1], t[:, 2]))]
            return np_, nn, nu, nz, npart, np.concatenate(out), len(uniq)

        def edges(pos, part, tris):
            """Edges as places in space, so that both sides of a seam are treated alike."""
            grid = np.round(pos * 8).astype(np.int64)
            _, weld = np.unique(np.concatenate([grid, owner[part][:, None]], 1), axis=0, return_inverse=True)
            weld = weld.reshape(-1)
            pairs = np.stack([tris[:, [0, 1]], tris[:, [1, 2]], tris[:, [2, 0]]], 1)
            w = np.sort(weld[pairs.reshape(-1, 2)], 1)
            _, first, key = np.unique(w[:, 0] * (weld.max() + 1) + w[:, 1], return_index=True, return_inverse=True)
            return pairs, key.reshape(-1), pairs.reshape(-1, 2)[first]

        for _ in range(6 if real else 0):               # long edges first: a pool of light can lie inside a big wall
            pairs, key, ends = edges(pos, part, tris)
            far = np.linalg.norm(pos[ends[:, 0]] - pos[ends[:, 1]], axis=1) > LONGEST_EDGE
            far &= lit[part[ends[:, 0]]]
            if not far.any():
                break
            pos, nrm, uv, zone, part, tris, _n = split(far, key, pairs, pos, nrm, uv, zone, part, tris)
        light = np.zeros((len(pos), 3))
        on = lit[part]
        run = lambda s: baker(pos[s], nrm[s], zone[s], both[part[s]], owner[part[s]])  # noqa: E731
        light[on] = run(np.nonzero(on)[0])
        self._adapt(pos, tris, light, albedo[part], on, zone)
        start = len(pos)
        for _ in range(PASSES if real else 0):
            pairs, key, ends = edges(pos, part, tris)
            long = np.linalg.norm(pos[ends[:, 0]] - pos[ends[:, 1]], axis=1) > SHORTEST_EDGE * 2
            cand = np.nonzero(long & on[ends[:, 0]] & self._near_new(ends, start if _ else 0, len(pos)))[0]
            a, b = ends[cand, 0], ends[cand, 1]
            n = nrm[a] + nrm[b]
            n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-9)
            got = baker((pos[a] + pos[b]) / 2, n, zone[a], both[part[a]], owner[part[a]])
            al = albedo[part[a]]
            shown = lambda x: self.tone.factor(x, al, zone[a])  # noqa: E731
            step = np.abs(shown(got) - (shown(light[a]) + shown(light[b])) / 2).max(1) * al
            marked = np.zeros(len(ends), bool)
            marked[cand[step > STEP_SEEN]] = True
            if not marked.any():
                break
            start = len(pos)
            pos, nrm, uv, zone, part, tris, _n = split(marked, key, pairs, pos, nrm, uv, zone, part, tris)
            on = lit[part]
            light = np.concatenate([light, np.zeros((len(pos) - start, 3))])
            new = np.arange(start, len(pos))
            new = new[on[new]]
            light[new] = run(new)
        baker.close()
        colour = np.where(on[:, None], self.tone.factor(light, albedo[part], zone) * 0.5, 0.5)
        dark = float((colour[on].max(1) < 0.02).mean()) if on.any() else 0
        # A little light where none falls: nobody can play a room that is drawn as nothing. It fades out as light comes in.
        colour[on] += FILL * np.clip(0.5 - colour[on].max(1, keepdims=True), 0, None) if real else 0
        self.baked = (pos, nrm, uv, part, tris, colour)
        self.report["light"] = {"lights": len(lights), "corners": int(len(pos)), "added": int(len(pos) - offs[-1]),
                                "adapted": round(self.tone.adapted, 3), "exposure": round(self.tone.exposure, 3),
                                "highest exposure": round(L.DIM * 0.72 / float(self.tone.zones.min()), 3),
                                "unlit share": round(dark, 3)}

    @staticmethod
    def _near_new(ends, start, _n):
        return (ends >= start).any(1) if start else np.ones(len(ends), bool)

    def _casts(self, inst: Instance) -> bool:
        a = self.src.by_export.get(inst.export)
        return not inst.sky and (a is None or bool(a.sub("msDisplay", "bShadowCast", True))) \
            and inst.cls not in ("SpecialDecalActor", "Door", "DoorSlave")

    def _adapt(self, pos, tris, light, albedo, on, zone) -> None:
        t = tris[on[tris[:, 0]]]
        area = np.linalg.norm(np.cross(pos[t[:, 1]] - pos[t[:, 0]], pos[t[:, 2]] - pos[t[:, 0]]), axis=1)
        lum = (light[t].mean(1) @ np.array([0.3, 0.59, 0.11])) * albedo[t[:, 0]]
        seen = lum > 0.1                                # what no light reaches is mostly backs and insides
        if seen.any():
            room, area = zone[t[:, 0]][seen], area[seen]
            lum = np.minimum(lum[seen], 100.0) * area
            of = lambda k: float(lum[k].sum() / max(area[k].sum(), 1e-9))  # noqa: E731
            self.tone.set(of(slice(None)), {int(z): of(room == z) for z in np.unique(room)})

    # -- render files --------------------------------------------------------------------------

    def render(self) -> Dict[str, bytes]:
        self.materials.finish()
        pos, nrm, uv, part, tris, colour = self.baked
        used = sorted({p.look.key.lower() for p in self.pieces})
        looks = {p.look.key.lower(): p.look for p in self.pieces}
        number = {k: i for i, k in enumerate(used)}
        images, tex_index = [], {}
        mats = []
        for k in used:
            x = looks[k]
            if x.texture not in tex_index:
                tex_index[x.texture] = len(images)
                images.append({"uri": x.texture})
            m = {"name": x.key, "doubleSided": x.two_sided, "pbrMetallicRoughness": {
                "baseColorTexture": {"index": tex_index[x.texture]}, "metallicFactor": 0, "roughnessFactor": 0.85}}
            if x.masked:
                m.update(alphaMode="MASK", alphaCutoff=0.5)
            elif x.translucent:
                m["alphaMode"] = "BLEND"
            mats.append(m)
        chunks: List[bytes] = []
        views, accs, size = [], [], 0

        def add(arr: np.ndarray, kind: str, comp: int, target: int, bounds=False, norm=False) -> int:
            nonlocal size
            b = arr.tobytes()
            b += b"\0" * (-len(b) % 4)
            views.append({"buffer": 0, "byteOffset": size, "byteLength": len(b), "target": target})
            size += len(b)
            chunks.append(b)
            x = {"bufferView": len(views) - 1, "componentType": comp, "count": len(arr) if kind != "SCALAR" else arr.size,
                 "type": kind}
            if norm:
                x["normalized"] = True
            if bounds:
                x["min"], x["max"] = [float(v) for v in arr.min(0)], [float(v) for v in arr.max(0)]
            accs.append(x)
            return len(accs) - 1

        order = np.argsort(part[tris[:, 0]], kind="stable")
        tris = tris[order]
        cut = np.searchsorted(part[tris[:, 0]], np.arange(len(self.pieces) + 1))
        nodes, meshes, instances = [], [], []
        rgba = np.concatenate([np.clip(colour * 255 + 0.5, 0, 255), np.full((len(colour), 1), 255)], 1).astype(np.uint8)
        for inst in self.instances:
            prims, lo, hi = [], [], []
            for i in inst.pieces:
                t = tris[cut[i]:cut[i + 1]]
                ids, inv = np.unique(t, return_inverse=True)
                p = pos[ids] - inst.origin
                lo.append(p.min(0)), hi.append(p.max(0))
                idx = ue_tris_to_gltf(inv.reshape(-1, 3)).astype(np.uint32 if len(ids) > 65535 else np.uint16)
                prims.append({"attributes": {
                    "POSITION": add(ue_points_to_gltf(p).astype(np.float32), "VEC3", 5126, 34962, bounds=True),
                    "NORMAL": add(ue_dirs_to_gltf(nrm[ids]).astype(np.float32), "VEC3", 5126, 34962),
                    "TEXCOORD_0": add(uv[ids].astype(np.float32), "VEC2", 5126, 34962),
                    "COLOR_0": add(rgba[ids], "VEC4", 5121, 34962, norm=True)},
                    "indices": add(idx, "SCALAR", 5125 if idx.dtype == np.uint32 else 5123, 34963),
                    "material": number[self.pieces[i].look.key.lower()], "extras": {"scctSection": len(prims)}})
            a, b = np.min(lo, 0), np.max(hi, 0)
            c = (a + b) / 2
            name = f"SCDA_{self.name}.Meshes.{inst.name}"
            meshes.append({"name": name, "primitives": prims,
                           "extras": {"scctSphere": [float(v) for v in c] + [float(np.linalg.norm(b - c))]}})
            nodes.append({"name": name, "mesh": len(meshes) - 1,
                          "extras": {"svmap": {"role": "libraryMesh", "asset": name}}})
            e = {"actor": inst.name, "class": "Mover" if inst.mover else "StaticMeshActor",
                 "kind": "mover" if inst.mover else "staticmesh", "mesh": name, "location": [float(v) for v in inst.origin],
                 "rotation": {"Pitch": 0, "Roll": 0, "Yaw": 0}, "scale": [1.0, 1.0, 1.0], "hidden": False,
                 "gameplay": bool(inst.mover), "vertexLit": True, "bakedColorMax": 255, "echelonIgnore": 3}
            if inst.mover:
                e["basePos"] = e["location"]
                e["keyPos"] = [None, [float(v) for v in inst.mover["open"]]]
            if inst.sky:
                e["skyZone"] = True
            instances.append(e)
        n = len(nodes)
        nodes.append({"name": "World", "extras": {"svmap": {"role": "world"}}})
        nodes.append({"name": "Library", "children": list(range(n)), "extras": {"svmap": {"role": "library"}}})
        gltf = {"asset": {"version": "2.0", "generator": f"{GENERATOR} {GENERATOR_VERSION}"}, "scene": 0,
                "scenes": [{"name": self.name, "nodes": [n, n + 1]}], "nodes": nodes, "meshes": meshes, "materials": mats,
                "textures": [{"sampler": 0, "source": i} for i in range(len(images))], "images": images,
                "samplers": [{"magFilter": 9729, "minFilter": 9987, "wrapS": 10497, "wrapT": 10497}],
                "accessors": accs, "bufferViews": views, "buffers": [{"byteLength": size}],
                "extras": {"svmap": {"map": self.name, "instances": instances}}}
        files = {"world.glb": pack_glb(gltf, b"".join(chunks)),
                 "materials.json": _json(self.materials.document([looks[k] for k in used])),
                 "lighting.json": _json(self._lighting()), "projectors.json": _json({"projectors": []}),
                 "fx.json": _json({"emitters": {}, "patches": [], "projectors": [], "rain": [], "spawnParticles": {}})}
        keep = {x for k in looks.values() for x in (k.texture, k.glow, k.glow_mask) if x}
        files.update({"textures/" + k: v for k, v in self.materials.files.items() if "textures/" + k in keep})
        return files

    def _lighting(self) -> dict:
        """Zones with their fog, and the lights again for characters and things that move. The world has them baked."""
        lights = []
        for x in self.lights:
            a = self.src.by_export[x.actor]
            c = x.colour.max()
            if c <= 0:
                continue
            reach = x.reach if x.effect == L.PROJECTED else x.radius
            shown = float(self.tone.factor(np.array([[c * 0.5] * 3]), np.array([0.4]), np.array([max(a.zone, 0)]))[0, 0])
            hue, sat = _hue(x.colour / c)
            spot = x.effect in (L.SPOT, L.PROJECTED)
            half = math.atan2(max(x.width, x.height), x.reach + x.shift) if x.effect == L.PROJECTED else \
                math.acos(max(-1, min(1, x.cos_out)))
            lights.append({
                "actor_shadows": True, "apply_ingame": True, "apply_static": True, "brightness": min(255.0, shown * 128),
                "class": "Light", "color": [float(v) for v in x.colour / c], "cone": int(min(255, half / (math.pi / 2) * 255)),
                "dynamic": False, "echelon_attenuation": 1, "echelon_range": float(reach), "effect": 12 if spot else 0,
                "gameplay": False, "hidden": False, "hue": hue, "initially_on": True, "kind": "light", "light_period": 32,
                "light_phase": 0, "light_type": "spot" if spot else "point", "location": [float(v) for v in x.location],
                "ltype": 1, "name": x.name, "near_plane_ratio": 1.0, "own_zone_only": bool(x.zones is not None),
                "props": {}, "radius": float(reach / 25), "rotation": [int(v) for v in a.rotation], "saturation": sat,
                "scale": [1.0, 1.0, 1.0], "special_lit": False, "spot_height": 250.0, "spot_width": 250.0, "static": True,
                "tag": "Light", "triggered": False, "zone": a.zone})
        zones = []
        for i, a in enumerate(self.src.zones):
            if a is None:
                continue
            c = a.get("DistanceFogColor") or {"R": 0, "G": 0, "B": 0}
            m = float(a.get("DistanceFogColorMultiplier", 10.0))
            rgb = self.tone(np.array([c["R"], c["G"], c["B"]], np.float64) / 255 * m)
            zones.append({
                "ambient": [int(FILL * 128)] * 3 + [255], "class": a.cls, "clear_to_fog": False, "fog": bool(a.get("bDistanceFog")),
                "fog_blend_time": float(a.get("DistanceFogBlendTime", 1.0)),
                "fog_color": [int(v * 255 + 0.5) for v in rgb] + [0], "fog_end": float(a.get("DistanceFogEnd", 8000.0)),
                "fog_start": float(a.get("DistanceFogStart", 3000.0)), "hidden": True, "kind": "zone",
                "location": list(a.location), "location_name": "", "name": a.id, "props": {}, "rotation": [0, 0, 0],
                "scale": [1.0, 1.0, 1.0], "sky": i == self.src.sky_zone, "tag": a.cls, "zoneIndex": i})
        s = self.src.zones[self.src.sky_zone] if self.src.sky_zone >= 0 else None
        doc = {"lights": lights, "zones": zones, "lightmaps": [], "fogPortals": [], "fogVolumes": [],
               "look": {"glow_enabled": True, "glow_threshold": 240, "glow_threshold_stored": False}}
        if s is not None:
            doc["sky"] = {"actor": s.id, "location": list(s.location), "rotation": list(s.rotation),
                          "zone": self.src.sky_zone}
        return doc

    # -- collision -----------------------------------------------------------------------------

    def collision(self, gameplay: dict) -> bytes:
        d = C.CollisionData(sources=[])
        mats: Dict[tuple, int] = {}
        count: Counter = Counter()
        known = {a["id"] for a in gameplay["actors"]}

        def material(look: Look, flags=()) -> int:
            flags = tuple(flags) + self._holds(look.source)
            k = (look.surface, flags, look.source)
            if k not in mats:
                mats[k] = len(d.materials)
                d.materials.append(C.Material(look.surface, C.flag_bits(flags, C.MATERIAL_FLAGS), d.string(look.source)))
            return mats[k]

        def add(kind: str, pts: np.ndarray, tris: np.ndarray, mat, ident: Optional[str], use=3, which="perPoly",
                location=(0.0, 0.0, 0.0), flags=SOLID) -> None:
            v0, t0, c = len(d.verts), len(d.tris), len(d.colliders)
            ids, inv = np.unique(tris, return_inverse=True)
            p = pts[ids].astype(np.float32)
            d.verts.extend(tuple(float(x) for x in q) for q in p)
            for t, m in zip(inv.reshape(-1, 3), mat):
                d.tris.append((int(t[0]) + v0, int(t[1]) + v0, int(t[2]) + v0, c, int(m)))
            o = np.array(location)
            named = ident if ident in known else None           # scenery is not in the pack's list of actors
            d.colliders.append(C.Collider(
                kind=C.KINDS.index(kind), flags=C.flag_bits(flags, C.COLLIDER_FLAGS),
                actor=d.string(named) if named else C.NONE, vert_start=v0, vert_count=len(p), tri_start=t0,
                tri_count=len(tris), location=tuple(float(x) for x in o), aabb_min=tuple(float(x) for x in p.min(0) + o),
                aabb_max=tuple(float(x) for x in p.max(0) + o)))
            d.sources.append(C.ColliderSource(source=d.string(ident) if ident else C.NONE,
                                              set=C.SOURCE_SETS.index(which), trace_use=use))
            count[kind] += 1

        w = self.src.world
        pts, tris, mat = [], [], []
        k = 0
        for n in w.nodes:
            poly = w.polygon(n)
            s = w.surfs[n.surf]
            if len(poly) < 3 or s.poly_flags & (PF_NOT_SOLID | PF_PORTAL):
                continue
            g = polygon_normal(poly)
            flip = g @ np.array(n.plane[:3]) < 0
            look = self.materials.look(self.install._ref(self.src.package, s.material))
            m = material(look, tuple(x for x, f in (("semisolid", PF_SEMISOLID), ("invisible", PF_INVISIBLE | PF_BACKDROP))
                                     if s.poly_flags & f))
            for i in range(1, len(poly) - 1):
                tris.append((k, k + i + 1, k + i) if flip else (k, k + i, k + i + 1))
                mat.append(m)
            pts.append(lift_rims(poly, self.headroom))
            k += len(poly)
        lo, hi = np.concatenate(pts).min(0), np.concatenate(pts).max(0)
        add("worldBsp", np.concatenate(pts), np.array(tris), mat, None, which="worldBsp")

        for a in self.src.actors:
            if a.mesh is None or a.cls in SKIP_DRAW or a.cls in ("SpecialDecalActor", "GadgetStock"):
                continue
            mesh = self.install.mesh(a.mesh)
            if mesh is None or a.zone == self.src.sky_zone or ".col_mother_drone." in a.mesh.lower():
                continue
            if a.id in self.doors:                      # a door's mesh has no collision of its own: use its box
                p = a.apply(np.array([[x, y, z] for x in (0, 1) for y in (0, 1) for z in (0, 1)])
                            * np.ptp(mesh.positions, 0) + mesh.positions.min(0)) - np.array(a.location)
                box = np.array([(0, 1, 3), (0, 3, 2), (4, 7, 5), (4, 6, 7), (0, 5, 1), (0, 4, 5), (2, 3, 7), (2, 7, 6),
                                (0, 2, 6), (0, 6, 4), (1, 5, 7), (1, 7, 3)])
                look = self.materials.look((a.skins or [None])[0] or mesh.materials[0])
                add("mover", p, _outward(p, box), [material(look)] * 12, a.id, location=a.location)
                continue
            if a.cls == "BreakableWindow":
                self._pane(a, mesh, add, material)
                continue
            if not self._blocks(a):
                count["passable"] += 1
                continue
            skins = a.skins
            names = [skins[i] if i < len(skins) and skins[i] else p for i, p in enumerate(mesh.materials)] or [None]
            names += [b.material for b in mesh.bodies]      # the bodies' own materials, behind the mesh's
            for which, v, t, out in _shapes(mesh, a.id in self.exact):
                hull = v is mesh.hull_verts
                tri = t[:, :3]
                g = np.cross(v[tri[:, 1]] - v[tri[:, 0]], v[tri[:, 2]] - v[tri[:, 0]])
                turned = np.einsum("ij,ij->", g, out) < 0
                if turned != (np.prod(a.scale) < 0):
                    tri = tri[:, [0, 2, 1]]
                m = [material(self.materials.look(names[min(int(i), len(names) - 1)])) for i in t[:, 3]]
                through = [self._through(a.mesh, x) for x in names]
                groups = [through[min(int(i), len(names) - 1)] for i in t[:, 3]]
                v = a.apply(v)
                if not hull:                            # only the wall's own hull counts in an opening
                    groups = [g | {"pawns"} if o else g for g, o in zip(groups, in_openings(v, tri, self.openings))]
                v = lift_rims(v, self.headroom)
                for g in sorted(set(groups), key=sorted):
                    here = [i for i, x in enumerate(groups) if x == g]
                    flags = _flags(g)
                    if not flags:
                        count["passable parts"] += 1
                        continue
                    add("meshHull" if which == "simple" else "meshPoly", v, tri[here], [m[i] for i in here], a.id,
                        which=which, flags=flags)

        for a in gameplay["actors"]:
            p = a["props"]
            if "CollisionRadius" in p and p.get("bCollideActors"):
                o = p["Location"]
                d.cylinders.append(C.Cylinder(d.string(a["id"]), C.flag_bits(("collideActors", "blockNonZeroExtent"),
                                                                             C.COLLIDER_FLAGS),
                                              (o["X"], o["Y"], o["Z"]), p["CollisionRadius"], p["CollisionHeight"]))
        for i, z in enumerate(self.src.zones):
            b = [self.src.world.polygon(n) for n in w.nodes if i in (n.zone_front, n.zone_back) and n.num_verts >= 3]
            q = np.concatenate(b) if b and i else np.array([lo, hi])
            d.zones.append(C.Zone(d.string(z.id if z is not None else "LevelInfo0") if z is not None or i == 0 else C.NONE,
                                  int(i == self.src.sky_zone), tuple(float(x) for x in q.min(0)),
                                  tuple(float(x) for x in q.max(0))))
        self.report["colliders"] = dict(count, triangles=len(d.tris))
        d.material_ext = [C.MaterialExt() for _ in d.materials]
        d.cylinder_ext = [C.CylinderExt() for _ in d.cylinders]
        return C.write_collision(d)

    def _holds(self, material: Optional[str]) -> tuple:
        """What the original says of a surface: spies climb it, or it takes no split jump or wall camera."""
        try:
            props = self.install.props(material)[1] if material else {}
        except (KeyError, ValueError):
            props = {}
        return tuple(flag for name, flag in SURFACE_FLAGS if props.get(name))

    def _through(self, mesh: str, material: Optional[str]) -> frozenset:
        """What passes a part of a mesh: what its material says, and everything where the part is foliage."""
        if material and "climbable" not in self._holds(material) and is_foliage(mesh, material, bool(self.install.props(material)[1].get("AlphaTest"))):
            return EVERYTHING
        return self.install.lets_through(material)

    @staticmethod
    def _blocks(a: Actor) -> bool:
        g = a.sub("msPhysics", "CollGroup_IsWhat") or {}
        return bool(a.sub("msCollision", "bBlockNonZeroExtentTraces")) and bool(
            a.sub("msCollision", "bBlockActors") or a.sub("msCollision", "bBlockPlayers") or g.get("bBlockSpyAvatar")
            or g.get("bBlockMercAvatar"))

    def _pane_box(self, a: Actor, mesh) -> Tuple[np.ndarray, int, float, float]:
        """(centre, yaw, half width, half height) of a window as one upright pane."""
        lo, hi = mesh.positions.min(0), mesh.positions.max(0)
        size = (hi - lo) * np.abs(np.array(a.scale))
        side = 0 if size[0] >= size[1] else 1
        axis = rotation_matrix(a.rotation)[side]
        yaw = int(round(math.atan2(axis[1], axis[0]) * 32768 / math.pi)) - 16384
        return a.apply(((lo + hi) / 2)[None])[0], yaw, size[side] / 2, size[2] / 2

    def _pane(self, a: Actor, mesh, add, material) -> None:
        c, yaw, w, h = self._pane_box(a, mesh)
        side = rotation_matrix((0, yaw, 0))[1]
        up = np.array([0.0, 0.0, 1.0])
        p = np.array([-side * w - up * h, side * w - up * h, side * w + up * h, -side * w + up * h])
        look = self.materials.look((a.skins or [None])[0] or (mesh.materials or [None])[0])
        add("glass", p, np.array([(0, 1, 2), (0, 2, 3)]), [material(look)] * 2, a.id, location=c)

    # -- gameplay ------------------------------------------------------------------------------

    def gameplay(self, recipe: dict) -> dict:
        from .objectives import add_objectives  # noqa: PLC0415
        out: List[dict] = []

        def add(ident: str, cls: str, export: int = 0, **props) -> dict:
            x = {"id": ident, "class": cls, "props": props}
            if export:
                x["src"] = {"export": export}
            out.append(x)
            return x

        for i, a in enumerate(self.src.zones):
            if a is not None:
                add(a.id, "Engine." + a.cls, a.export, Location=xyz(a.location), Tag=a.cls)
        for a in self.src.of("PlayerStart"):
            if recipe.get("mercenaries") and int(a.get("TeamNumber") or 0) == 1:
                continue
            add(a.id, "Engine.PlayerStart", a.export, Location=xyz(a.location), Rotation=pyr(a.rotation),
                TeamNumber=int(a.get("TeamNumber") or 0), Tag="PlayerStart")
        for i, (x, y, z, yaw) in enumerate(recipe.get("mercenaries", [])):
            add(f"PlayerStart_Merc{i}", "Engine.PlayerStart", Location=xyz((x, y, z)), Rotation=pyr((0, yaw, 0)),
                TeamNumber=1, Tag="PlayerStart")
        for i, (x, y, z, yaw) in enumerate(recipe.get("ammunition", [])):
            add(f"SAmmoStock{i}", "SBase.SAmmoStock", Location=xyz((x, y, z)), Rotation=pyr((0, yaw, 0)),
                fInteractionRadius=90.0, fInteractionHeight=60.0, Tag="SAmmoStock")
        self._doors(add)
        for a in self.src.of("BreakableWindow"):
            mesh = self.install.mesh(a.mesh)
            c, yaw, w, h = self._pane_box(a, mesh)
            add(a.id, "SBase.SVitre", a.export, Location=xyz(c), Rotation=pyr((0, yaw, 0)),
                DrawScale3D=xyz((1.0, w / GLASS_HALF[0], h / GLASS_HALF[1])), bUnlit=True, Tag="SVitre")
        for a in self.src.of("GadgetStock"):
            if int(a.get("idTeam") or 0) == 1 and not recipe.get("ammunition"):
                add(a.id, "SBase.SAmmoStock", a.export, Location=xyz(a.location), Rotation=pyr(a.rotation),
                    fInteractionRadius=90.0, fInteractionHeight=60.0, Tag="SAmmoStock")
        self.report["objectives"] = add_objectives(self.src, recipe, add)
        add("CrawlAnywhere", "Svm.CrawlSpace", bAnywhere=True)      # its spies crawl into every low opening
        for i, s in enumerate(recipe.get("crawl", [])):
            add(f"CrawlSpace{i}", "Svm.CrawlSpace", Location=xyz(s["at"]), Rotation=pyr((0, s["yaw"], 0)),
                Length=float(s["length"]), Width=float(s["width"]), Height=float(s["height"]))
        settings = dict(DEFAULT_SETTINGS)
        if not recipe.get("disks"):
            settings.pop("DiskHunt")
        doc = {"formatVersion": self.version, "map": self.name,
               "levelInfo": {"id": "LevelInfo0", "class": "Engine.LevelInfo", "props": {
                   "Title": self.src.title, "GEActivationMask": 0, "Tag": "LevelInfo"}},
               "mapSettings": settings, "actors": out}
        self.report["actors"] = dict(Counter(x["class"].rsplit(".", 1)[-1] for x in out))
        return svmap.with_derived(doc)

    def _doors(self, add) -> None:
        """Doors and what opens them. As in Double Agent a door opens by itself for mercenaries only. A spy opens it from
        a zone the map has for spies, or hacks one of its panels: it then stays open until a mercenary repairs it."""
        doors, panels, zones = self.src.of("Door"), self.src.of("HackingPanel"), self.src.of("PawnZDD")
        heard = lambda a: set(messages(a.get("inHack")))  # noqa: E731
        said = {p.id: set(messages(p.get("outHacked"))) for p in panels}
        # Panels and doors that hear each other are one circuit, with one state.
        circuit = {a.id: "Door_" + a.id for a in (*doors, *panels)}
        for a in (*doors, *panels):
            for p in panels:
                if said[p.id] & heard(a) and circuit[a.id] != circuit[p.id]:
                    keep, gone = sorted((circuit[a.id], circuit[p.id]))
                    circuit = {k: keep if v == gone else v for k, v in circuit.items()}
        slaves: Dict[str, List[Actor]] = {a.id: [] for a in doors}
        partner = {a.id: self.src.actor(a.get("doubleDoor")) for a in doors}
        masters = {x.id: ident for ident, x in partner.items() if x is not None}
        for a in self.src.of("DoorSlave"):                  # one no door names joins the nearest door
            master = masters.get(a.id) or min(doors, key=lambda x: math.dist(x.location, a.location)).id
            slaves[master].append(a)
        spies = 0
        for a in doors:
            tag, leaves = circuit[a.id], [a, *slaves[a.id]]
            for x in leaves:
                self._mover(add, x, tag)
            c = np.mean([self._door_centre(x) for x in (a, partner[a.id]) if x is not None], 0)
            self._sensor(add, "SPresenceTrigger_" + a.id, "SBase.SPAWNDEFENSE", c, 130.0, 90.0, tag)
            for z in zones:
                if int(z.get("TeamIndex") or 0) == 0 and set(messages(z.get("outEntered"))) & heard(a):
                    x, y, h = ((z.get("DistancesXYZ") or {}).get(k, 0.0) for k in "XYZ")
                    r, along = min(x, y), max(x, y) - min(x, y)
                    for i, d in enumerate((-along, along) if along else (0.0,)):
                        at = np.asarray(z.location, float) + (d if x >= y else 0.0, 0.0 if x >= y else d, 0.0)
                        self._sensor(add, f"SPresenceTrigger_{a.id}_{z.id}_{i}", "SBase.SPawnAttaque", at, r, h, tag)
                    spies += 1
        live = {circuit[a.id] for a in doors}
        for p in panels:
            if circuit[p.id] not in live:
                continue                                    # it works no door of this map
            front = p.apply(np.array([[PANEL_DEPTH, 0.0, 0.0]]))[0]
            d = front - np.asarray(p.location, float)
            add(p.id, "Svm.HackPanel", p.export, Location=xyz(front), Event=circuit[p.id], Tag="HackPanel",
                Rotation=pyr((0, int(round(math.atan2(d[1], d[0]) * 32768 / math.pi)), 0)),
                iHackingTime=int(p.get("hackingDuration") or 10), fInteractionRadius=60.0, fInteractionHeight=90.0,
                UseRelativeLocation=xyz((PANEL_STAND - PANEL_DEPTH, 0.0, 0.0)))
        self.report["doors"] = {
            "doors": len(doors), "panels": len(panels), "zones for spies": spies,
            "mercenaries only": sorted(a.id for a in doors if circuit[a.id] not in {circuit[p.id] for p in panels}
                                       and not any(set(messages(z.get("outEntered"))) & heard(a) for z in zones))}

    @staticmethod
    def _sensor(add, ident: str, who: str, at, radius: float, height: float, tag: str) -> None:
        add(ident, "SBase.SPresenceTrigger", Location=xyz(at), CollisionRadius=float(radius), CollisionHeight=float(height),
            DetectedClass={"$class": who}, bCollideActors=True, Event=tag, Tag="SPresenceTrigger")

    def _door_centre(self, a: Actor) -> np.ndarray:
        p = self.install.mesh(a.mesh).positions
        return a.apply(((p.min(0) + p.max(0)) / 2)[None])[0]

    def _mover(self, add, a: Actor, tag: str) -> None:
        o = xyz(a.location)
        add(a.id, "Engine.Mover", a.export, Location=o, BasePos=o, Rotation=pyr((0, 0, 0)), InitialState="TriggerOpenTimed",
            NumKeys=2, KeyPos={"$elements": {"0": xyz((0, 0, 0)), "1": xyz(self._door_travel(a))}},
            MoveTime=float(a.get("openingDuration") or 0.7), StayOpenTime=2.0,
            StaticMesh={"$asset": f"SCDA_{self.name}.Meshes.{a.id}"}, DrawType=8, bCollideActors=True, bBlockActors=True,
            bBlockPlayers=True, MoverEncroachType=4, Tag=tag)

    def traversal(self) -> dict:
        ges = [{"id": f"GE{g.index}", "kind": g.kind, "points": [[float(v) for v in p] for p in g.points], "mask": 0,
                "platform": 0, "flags": 0, "activeAtStart": True, "src": {"kind": "level", "index": g.index}}
               for g in self.src.level.ges]
        self.report["traversal"] = dict(Counter(g["kind"] for g in ges))
        return {"formatVersion": self.version, "map": self.name, "activationMask": 0,
                "climber": "round", "ges": ges}

    def _floors(self, gameplay: dict, collision: bytes, traversal: dict, levels: list) -> Dict[str, bytes]:
        """The strategic map: a picture of each storey and the camera the client places its markers with."""
        from .places import Columns, draw_floors  # noqa: PLC0415
        c, half, pictures = draw_floors(Columns(gameplay["actors"], collision, traversal["ges"]), levels)
        high = max(levels) + 100000.0                   # far away, so that height hardly moves a marker
        gameplay["levelInfo"]["props"].update({
            "MapFloors": [{"FloorZ": z - 48.0, "FloorMapTexture": {"$asset": f"{self.name}.Minimap.Floor{i}"}}
                          for i, z in enumerate(levels)],
            "SnapshotCamera": {"FOV": 2 * math.degrees(math.atan(half / (high - levels[0]))), "Position":
                               xyz((c[0], c[1], high)), "TargetDistance": high, "RotationRow0": xyz((0, 1, 0)),
                               "RotationRow1": xyz((0, 0, -1)), "RotationRow2": xyz((-1, 0, 0))}})
        out = {}
        for i, img in enumerate(pictures):
            buf = io.BytesIO()
            Image.fromarray(img).save(buf, "PNG")
            out[f"ui/strategicmap/floor{i}.png"] = buf.getvalue()
        return out

    # -- everything ----------------------------------------------------------------------------

    def build(self, out: Path, recipe: dict, light: bool = True, lit: Optional[Path] = None) -> dict:
        """With `lit`, the light and drawn files come unchanged from that earlier pack of the same map."""
        from .texts import map_files  # noqa: PLC0415
        t = time.time()
        said = lambda what: self.log(f"{self.name}: {what} ({time.time() - t:.0f} s)")  # noqa: E731
        self.exact = set(recipe.get("exact", []))       # meshes whose simple shape is not good enough here
        self.headroom = recipe.get("headroom", [])      # ceiling rims a head catches on
        self.openings = recipe.get("openings", [])      # windows with drawn bars or glass across the way through
        self.version = "1.2.0"
        self.gather()
        said(f"{len(self.instances)} pieces placed")
        if lit is None:
            self.light(light)
            said(f"light {self.report['light']}")
            render = self.render()
            said("render files made")
        else:
            drawn = Path(lit, "render")
            render = {f.relative_to(drawn).as_posix(): f.read_bytes() for f in sorted(drawn.rglob("*")) if f.is_file()}
            said(f"{len(render)} drawn files kept from {lit}")
        from .fittings import furnish  # noqa: PLC0415
        self.report["fittings"] = furnish(self.name, self.src, self.install, self.materials, render,
                                          lambda w, mesh: self._pane_box(w, mesh)[0])
        gameplay = self.gameplay(recipe)
        collision = self.collision(gameplay)
        said("collision made")
        traversal = self.traversal()
        files = map_files(self.src)
        from .places import Columns, panel_spots, stands  # noqa: PLC0415
        floors = Columns(gameplay["actors"], collision, traversal["ges"])
        self.report["terminals without a place to stand"] = stands(floors)
        self.report["panels without a place to stand"] = panel_spots(floors, collision)
        if recipe.get("floors"):
            files.update(self._floors(gameplay, collision, traversal, recipe["floors"]))
        catalog = {k: files.pop(k) for k in list(files) if k.startswith("catalog/")}    # outside the manifest
        shutil.rmtree(Path(out) / "catalog", ignore_errors=True)
        svmap.write_svmap(Path(out), map_id=self.name, title=self.src.title, format_version=self.version,
                          source={"kind": "converted", "generator": GENERATOR, "generatorVersion": GENERATOR_VERSION,
                                  "original": {"file": self.src.path.name, "sha256": sha256_file(self.src.path)}},
                          gameplay=gameplay, traversal=traversal, collision=collision, render=render, files=files)
        for k, v in catalog.items():
            (Path(out) / k).parent.mkdir(parents=True, exist_ok=True)
            (Path(out) / k).write_bytes(v)
        said("written")
        self.report["missing textures"] = sorted(set(self.materials.missing))
        return self.report


DEFAULT_SETTINGS = {
    "DiskHunt": {"GameModeId": 4, "TimeLimit": 10, "SpiesLives": 4, "SentriesLives": 3, "RespawnTime": 10,
                 "Handicap": 10, "NumDisksMax": 10, "ScoreLimit": 6},
    "Story": {"GameModeId": 5, "TimeLimit": 10, "SpiesLives": 4, "SentriesLives": 3, "RespawnTime": 10},
    "Deathmatch": {"GameModeId": 6, "TimeLimit": 10, "SpiesLives": 10, "SentriesLives": 10, "RespawnTime": 5,
                   "ScoreLimit": 10},
}


def messages(links) -> List[str]:
    """The names of the messages an actor sends (outX) or hears (inX)."""
    return [str(x.get("MsgName") if isinstance(x, dict) else x) for x in links or ()]


def is_foliage(mesh: str, material: str, cut_out: bool) -> bool:
    """Leaves, fronds, ivy, grass and hedges: nothing stops at them, while trunks, pots and soil stay solid.

    The Red District marks its plants so in their physics materials. The other maps use the same palms, ivy and banana
    plants with the default material, which stops everything. Leaves are cut-out materials (``cut_out``) on a plant; a
    few plants have theirs modelled, in materials with the number of the plant in their names. The Red District's ivy has
    thin stems of wood on the wall, in front of windows people climb through. They are no trunks and stop nothing.
    """
    material = material.rsplit(".", 1)[-1]
    if CREEPER.search(mesh.rsplit(".", 1)[-1]):
        return True
    return bool(cut_out and PLANT.search(mesh.rsplit(".", 1)[-1] + " " + material) or LEAVES.search(material))


def _shapes(mesh, drawn_only: bool = False):
    """What bodies and shots meet of a mesh: (set, corners, triangles, outward directions) for each shape it has.

    The simple shape adds to the drawn triangles, it does not stand in for them. The steps of a stair let bodies pass
    and an undrawn ramp in the simple shape carries them, while the landing beside the steps exists as a drawn floor
    only. The simple shape of a walkway can be nothing but its railings. m_eCollisionType does not say which of the two
    a mesh needs: stairs with a ramp are stored with 0, with 2 and without a value. Most meshes have boxes, capsules
    and balls as well. The ramps of the Red District's stairs are boxes and nothing else.
    """
    if len(mesh.pp_tris):
        yield "perPoly", mesh.positions, mesh.pp_tris, mesh.normals[mesh.pp_tris[:, :3]].sum(1)
    if len(mesh.hull_tris) and not (drawn_only and len(mesh.pp_tris)):
        yield "simple", mesh.hull_verts, mesh.hull_tris, mesh.hull_planes[:, :3]
    if mesh.bodies and not (drawn_only and len(mesh.pp_tris)):
        corners, tris, at = [], [], 0
        for i, b in enumerate(mesh.bodies):
            p, t = body_shape(b)
            t = _outward(p, t)
            corners.append(p)
            tris.append(np.column_stack([t + at, np.full(len(t), max(1, len(mesh.materials)) + i)]))
            at += len(p)
        p, t = np.concatenate(corners), np.concatenate(tris)
        yield "simple", p, t, np.cross(p[t[:, 1]] - p[t[:, 0]], p[t[:, 2]] - p[t[:, 0]])


def lift_rims(poly: np.ndarray, rooms) -> np.ndarray:
    """The polygon with its corners in a recipe's `headroom` boxes moved by the box's `by`.

    The original's bodies are capsules. Their round heads slide past the rim of a ceiling over a stair. Ours are upright
    cylinders and catch on it.
    """
    out = np.array(poly, dtype=float)
    for r in rooms:
        lo, hi = np.array(r["from"], float), np.array(r["to"], float)
        inside = np.all((np.asarray(poly) >= np.minimum(lo, hi) - 1) & (np.asarray(poly) <= np.maximum(lo, hi) + 1), axis=1)
        out[inside] += np.array(r["by"], float)
    return out


def in_openings(corners: np.ndarray, tris: np.ndarray, openings) -> np.ndarray:
    """Which triangles reach into a recipe's `openings` boxes.

    The hull of a wall has a hole where people climb through a broken window. The drawn wall still has bars and pieces of
    glass there, and thin capsules lie along the bars. Their materials are those of the whole wall, so nothing in the
    data tells them apart.
    """
    out = np.zeros(len(tris), bool)
    p = np.asarray(corners)[np.asarray(tris)[:, :3]] if len(tris) else np.zeros((0, 3, 3))
    for r in openings:
        lo, hi = np.array(r["from"], float), np.array(r["to"], float)
        out |= np.all((p.min(1) < np.maximum(lo, hi)) & (p.max(1) > np.minimum(lo, hi)), axis=1)
    return out


def _flags(through) -> tuple:
    """Collider flags of a surface that lets these through (Install.lets_through); none when nothing touches it."""
    drop = {"pawns": {"blockPlayers"}, "camera": {"blockCamera"}, "bullets": set(),
            "traces": {"blockZeroExtent", "blockActors", "blockCamera"}}
    if {"pawns", "traces"} <= set(through):
        return ()
    gone = set().union(*(drop[x] for x in through))
    return tuple(x for x in SOLID if x not in gone) + (("bulletGoesThrough",) if "bullets" in through else ())


def _outward(p: np.ndarray, tris: np.ndarray) -> np.ndarray:
    c = p.mean(0)
    g = np.cross(p[tris[:, 1]] - p[tris[:, 0]], p[tris[:, 2]] - p[tris[:, 0]])
    bad = np.einsum("ij,ij->i", g, p[tris].mean(1) - c) < 0
    out = tris.copy()
    out[bad] = out[bad][:, [0, 2, 1]]
    return out


def _json(doc) -> bytes:
    return (json.dumps(doc, indent=1, sort_keys=True, ensure_ascii=False) + "\n").encode("utf-8")


def _hue(c: np.ndarray) -> Tuple[int, int]:
    """Hue and saturation bytes as Chaos Theory stores them (saturation 255 is white)."""
    import colorsys  # noqa: PLC0415
    h, s, _v = colorsys.rgb_to_hsv(*(float(v) for v in c))
    return int(h * 255), int(255 - s * 255)
