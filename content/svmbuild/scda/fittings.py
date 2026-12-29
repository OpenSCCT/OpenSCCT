"""Window panes and the ropes of zip lines: what the original draws by itself, added to a map's drawn files.

A breakable window is an actor the client can break, so its pane is a mesh of that actor and not a piece of the world. A
rope has no mesh at all in the map: the original stretches one between the two ends of its zip line. Both are added to
finished files, so that a map whose light is kept from an earlier build gets them too. The client lights ropes itself.
"""
from __future__ import annotations

import json
from pathlib import PurePosixPath
from typing import Dict, List, Optional, Tuple

import numpy as np

from ..writers.glb import pack_glb, read_glb, ue_dirs_to_gltf, ue_points_to_gltf, ue_tris_to_gltf
from .materials import ENVIRONMENT, Look, Materials

ROPE_RADIUS, ROPE_SIDES, ROPE_PICTURE = 2.2, 6, 32.0    # uu, corners, uu of rope to a picture. The radius is chosen by eye
GLASS_ALPHA = (0.14, 0.32)                              # a pane's strength: the original's, kept between these
GLASS_SHINE = 0.45                                      # of the reflection picture, chosen by eye in the darkest maps


def glass(materials: Materials, path: Optional[str]) -> Tuple[Look, dict]:
    """A window's material and its flags. Clear glass shows its room in a small picture, laid over what is behind it."""
    cls, p = materials.install.props(path or "None")
    plain = materials.look(path)
    if not plain.translucent:
        return plain, {}
    tex, index = materials._slot(p, "Texture")
    source, scale = materials._coordinates(p, index)
    c = p.get("Coloring") or {}
    tint = np.array([c.get(k, 255) for k in "RGB"], np.float32) / 255
    room = materials.image(tex) if source in ENVIRONMENT else None
    look = Look((path or "None") + "__pane", path or "None", translucent=True, two_sided=True, unlit=True,
                surface=plain.surface, uv=scale)
    img = None if source in ENVIRONMENT else materials.image(tex)
    if img is None:
        img = np.zeros((4, 4, 4), np.float32)
        img[..., 3] = 1
        look.uv = (1.0, 1.0)
    else:
        img = img.copy()
        img[..., :3] *= tint
    img[..., 3] *= float(np.clip(p.get("_Alpha") or 1.0, *GLASS_ALPHA)) / max(float(img[..., 3].max()), 1e-3)
    look.texture = materials._save(look.key, img)
    if room is None:
        return look, {}
    shine = np.dstack([np.clip(room[..., :3] * tint * GLASS_SHINE, 0, 1), np.ones(room.shape[:2], np.float32)])
    return look, {"env_map": True, "env_texture": materials._save(look.key + "_room", shine),
                  "env_color": [float(v) for v in shine[..., :3].mean((0, 1))]}


def rope(a: np.ndarray, b: np.ndarray) -> Tuple[np.ndarray, np.ndarray, np.ndarray, np.ndarray]:
    """Points, normals, texture coordinates and corners of a round rope from a to b."""
    along = b - a
    length = float(np.linalg.norm(along))
    along = along / length
    side = np.cross(along, [0.0, 0.0, 1.0] if abs(along[2]) < 0.9 else [1.0, 0.0, 0.0])
    side /= np.linalg.norm(side)
    up = np.cross(side, along)
    t = np.arange(ROPE_SIDES + 1) * 2 * np.pi / ROPE_SIDES
    n = np.cos(t)[:, None] * side + np.sin(t)[:, None] * up
    pos = np.concatenate([a + n * ROPE_RADIUS, b + n * ROPE_RADIUS])
    u = np.linspace(0.0, 1.0, ROPE_SIDES + 1)
    uv = np.concatenate([np.stack([u, np.zeros_like(u)], 1), np.stack([u, np.full_like(u, length / ROPE_PICTURE)], 1)])
    k, m = np.arange(ROPE_SIDES), ROPE_SIDES + 1
    tris = np.concatenate([np.stack([k, k + 1, k + m], 1), np.stack([k + 1, k + m + 1, k + m], 1)])
    out = np.cross(pos[tris[:, 1]] - pos[tris[:, 0]], pos[tris[:, 2]] - pos[tris[:, 0]])
    nrm = np.concatenate([n, n])
    if (out * nrm[tris[:, 0]]).sum() < 0:
        tris = tris[:, [0, 2, 1]]
    return pos, nrm, uv, tris


class Fittings:
    """Adds meshes to finished drawn files. A name that is there already is left alone."""

    def __init__(self, name: str, render: Dict[str, bytes]):
        self.name, self.files = name, render
        self.gltf, binary = read_glb(render["world.glb"])
        self.chunks, self.size = [binary], len(binary)
        self.doc = json.loads(render["materials.json"])
        self.number = {m["name"]: i for i, m in enumerate(self.gltf["materials"])}
        extras = self.gltf["extras"]["svmap"]
        self.instances = extras["instances"]
        self.there = {x["actor"] for x in self.instances}
        self.library = next(x for x in self.gltf["nodes"] if x["name"] == "Library")

    def _array(self, arr: np.ndarray, kind: str, comp: int, target: int, bounds: bool = False) -> int:
        b = arr.tobytes()
        b += b"\0" * (-len(b) % 4)
        g = self.gltf
        g["bufferViews"].append({"buffer": 0, "byteOffset": self.size, "byteLength": len(b), "target": target})
        self.size += len(b)
        self.chunks.append(b)
        x = {"bufferView": len(g["bufferViews"]) - 1, "componentType": comp, "type": kind,
             "count": arr.size if kind == "SCALAR" else len(arr)}
        if bounds:
            x["min"], x["max"] = [float(v) for v in arr.min(0)], [float(v) for v in arr.max(0)]
        g["accessors"].append(x)
        return len(g["accessors"]) - 1

    def material(self, look: Look, flags: dict, files: Dict[str, bytes]) -> int:
        if look.key not in self.number:
            g = self.gltf
            g["images"].append({"uri": look.texture})
            g["textures"].append({"sampler": 0, "source": len(g["images"]) - 1})
            m = {"name": look.key, "doubleSided": look.two_sided, "pbrMetallicRoughness": {
                "baseColorTexture": {"index": len(g["textures"]) - 1}, "metallicFactor": 0, "roughnessFactor": 0.85}}
            if look.masked:
                m.update(alphaMode="MASK", alphaCutoff=0.5)
            elif look.translucent:
                m["alphaMode"] = "BLEND"
            self.number[look.key] = len(g["materials"])
            g["materials"].append(m)
            self.doc["materials"][look.key] = {
                "index": self.number[look.key], "source": look.source,
                "flags": {"masked": look.masked, "texture": look.texture, "translucent": look.translucent,
                          "two_sided": look.two_sided, "unlit": look.unlit, **flags}}
            self.doc["gameplay"].setdefault(look.source, {"SurfaceType": look.surface})
            for x in (look.texture, flags.get("env_texture")):
                if x:
                    self.files[x] = files[PurePosixPath(x).name]
        return self.number[look.key]

    def add(self, actor: str, cls: str, origin: np.ndarray, parts: List[tuple], unlit: bool, gameplay: bool) -> None:
        """parts: (material number, points, normals, texture coordinates, corners), the points in the world."""
        if actor in self.there:
            return
        prims, every = [], []
        for number, pos, nrm, uv, tris in parts:
            p = np.asarray(pos) - origin
            every.append(p)
            prims.append({"attributes": {
                "POSITION": self._array(ue_points_to_gltf(p).astype(np.float32), "VEC3", 5126, 34962, bounds=True),
                "NORMAL": self._array(ue_dirs_to_gltf(np.asarray(nrm)).astype(np.float32), "VEC3", 5126, 34962),
                "TEXCOORD_0": self._array(np.asarray(uv).astype(np.float32), "VEC2", 5126, 34962)},
                "indices": self._array(ue_tris_to_gltf(np.asarray(tris)).astype(np.uint16), "SCALAR", 5123, 34963),
                "material": number, "extras": {"scctSection": len(prims)}})
        every = np.concatenate(every)
        c = (every.min(0) + every.max(0)) / 2
        name = f"{self.name if self.name.startswith('SCDA_') else 'SCDA_' + self.name}.Meshes.{actor}"
        g = self.gltf
        g["meshes"].append({"name": name, "primitives": prims, "extras": {
            "scctSphere": [float(v) for v in c] + [float(np.linalg.norm(every - c, axis=1).max())]}})
        g["nodes"].append({"name": name, "mesh": len(g["meshes"]) - 1,
                           "extras": {"svmap": {"role": "libraryMesh", "asset": name}}})
        self.library["children"].append(len(g["nodes"]) - 1)
        self.instances.append({
            "actor": actor, "class": cls, "kind": "staticmesh", "mesh": name, "location": [float(v) for v in origin],
            "rotation": {"Pitch": 0, "Roll": 0, "Yaw": 0}, "scale": [1.0, 1.0, 1.0], "hidden": False,
            "gameplay": gameplay, "unlit": unlit, "vertexLit": False, "echelonIgnore": 0})
        self.there.add(actor)

    def finish(self) -> Dict[str, bytes]:
        self.files["world.glb"] = pack_glb(self.gltf, b"".join(self.chunks))
        self.files["materials.json"] = json.dumps(self.doc, sort_keys=True, separators=(",", ":")).encode()
        return self.files


def furnish(name: str, src, install, materials: Materials, render: Dict[str, bytes], centre) -> Dict[str, int]:
    """Panes for the breakable windows and ropes for the zip lines. centre: a window actor's place in gameplay.json."""
    f = Fittings(name, render)
    panes = ropes = 0
    for a in src.of("BreakableWindow"):
        mesh = install.mesh(a.mesh)
        pos = a.apply(mesh.positions)
        parts = []
        for i, s in enumerate(mesh.sections):
            path = a.skins[i] if i < len(a.skins) and a.skins[i] else mesh.materials[i] if i < len(mesh.materials) else None
            look, flags = glass(materials, path)
            if look.hidden or not s.num_faces:
                continue
            tri = mesh.indices[s.first_index:s.first_index + 3 * s.num_faces].reshape(-1, 3)
            used, inv = np.unique(tri, return_inverse=True)
            tri, p = inv.reshape(-1, 3), pos[used]
            n = np.cross(p[tri[:, 1]] - p[tri[:, 0]], p[tri[:, 2]] - p[tri[:, 0]]).sum(0)
            n = np.repeat((n / max(np.linalg.norm(n), 1e-9))[None], len(p), 0)
            uv = mesh.uvs[min(look.uv_set, len(mesh.uvs) - 1)][used] * np.array(look.uv) if mesh.uvs else np.zeros((len(p), 2))
            parts.append((f.material(look, flags, materials.files), p, n, uv, tri))
        if parts:
            f.add(a.id, "SVitre", np.asarray(centre(a, mesh)), parts, unlit=True, gameplay=True)
            panes += 1
    by_export = {a.export: a for a in src.of("SC4ZipLineRope")}
    for g in src.level.ges:
        a = by_export.get(g.rope) if g.kind == "ZL" else None
        if a is None:
            continue
        look = materials.look((a.skins or [None])[0])
        p, n, uv, tri = rope(np.array(g.points[0], float), np.array(g.points[1], float))
        # The client lights it with the lamps near its middle, as it does everything that is not part of the world.
        f.add(a.id, "StaticMeshActor", (np.array(g.points[0]) + g.points[1]) / 2,
              [(f.material(look, {}, materials.files), p, n, uv, tri)], unlit=False, gameplay=False)
        ropes += 1
    f.finish()
    return {"panes": panes, "ropes": ropes}
