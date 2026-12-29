"""Readers for the Double Agent versus records that differ from Chaos Theory's (package versions 206 to 275).

A map (.sds) is an ordinary Unreal package. Only four records changed. The readers stop where the data the converter
needs ends, and refuse a record whose counts or indices do not fit.

Level       name None, i32 n, i32 max, n object references, URL (4 strings, options), fields nobody needs here, then the
            traversal partition, version 5. A record is: i32 kind (Chaos Theory's codes), 3 flag bytes, string author,
            i32 flags, i32 platform, u8 mask, i32 index, reference (the rope of a zip line), 3 points (always 3).
            A compact 0 follows the records, then the index list and the search tree as in version 4.
Model       zone masks are 128 bits wide and a surface keeps one light map scale instead of two.
StaticMesh  a vertex is 40 bytes: position, normal, tangent, handedness. The rest is Chaos Theory's.
Texture     Chaos Theory's record. Format 15 holds normal maps, which the client does not use.
"""

from __future__ import annotations

import struct
from dataclasses import dataclass, field
from typing import Any, Dict, List, Optional, Tuple

import numpy as np

from ..sources.env import import_formats

GE_KINDS = {1: "POLE", 2: "FENCE", 4: "HOH", 8: "LG", 16: "LADDER", 32: "PIPE", 64: "ZL"}
GE_POINTS = {"POLE": 2, "FENCE": 2, "HOH": 2, "LG": 2, "LADDER": 3, "PIPE": 3, "ZL": 2}
PF_PORTAL_OR_MIRROR = 0x0C000000


class ScdaFormatError(ValueError):
    pass


@dataclass
class GE:
    index: int
    kind: str
    flags: int
    platform: int
    mask: int
    rope: int
    points: List[Tuple[float, float, float]]


@dataclass
class Level:
    actors: List[int]
    ges: List[GE]
    bounds: Tuple[float, ...]
    left: int = 0


def _read_ges(r, start: int) -> Tuple[List[GE], Tuple[float, ...]]:
    r.p = start
    if r.i32() != 5:
        raise ScdaFormatError("not a version 5 partition")
    bounds = struct.unpack("<6f", r.raw(24))
    count = r.compact()
    if not 0 <= count < 20000:
        raise ScdaFormatError(f"bad traversal count {count}")
    ges = []
    for i in range(count):
        kind = GE_KINDS.get(r.i32())
        if kind is None:
            raise ScdaFormatError(f"traversal record {i}: unknown kind")
        r.raw(3)
        r.fstring()
        flags, platform = r.i32(), r.i32()
        mask, index, rope = r.u8(), r.i32(), r.compact()
        if index != i:
            raise ScdaFormatError(f"traversal record {i} says it is {index}")
        pts = [tuple(r.vec3()) for _ in range(3)]
        ges.append(GE(i, kind, flags, platform, mask, rope, pts[:GE_POINTS[kind]]))
    return ges, bounds


def read_level(pkg, export) -> Level:
    ge = import_formats().ge
    r = pkg.export_reader(export)
    if r.name() != "None":
        raise ScdaFormatError("the level has properties")
    n = r.i32()
    r.i32()                                         # room reserved for actors
    actors = [r.compact() for _ in range(n)]
    for _ in range(4):
        r.fstring()
    for _ in range(r.compact()):
        r.fstring()
    # The fields between the URL and the partition are not needed. The partition is found by its version number and
    # accepted only when every record, the index list and the tree fit it.
    at = r.d.find(b"\x05\0\0\0", r.p)
    while at >= 0:
        try:
            ges, bounds = _read_ges(r, at)
            if ges:
                r.compact()
                m = r.compact()
                index = struct.unpack(f"<{m}i", r.raw(4 * m))
                if index and max(index) >= len(ges):
                    raise ScdaFormatError("index list outside the records")
                ge.read_tree(r, m)
                return Level(actors, ges, bounds, r.remaining())
        except (ValueError, IndexError, struct.error, UnicodeError):
            pass
        at = r.d.find(b"\x05\0\0\0", at + 1)
    raise ScdaFormatError("no traversal partition")


@dataclass
class Node:
    plane: Tuple[float, float, float, float]
    flags: int
    vert_pool: int
    surf: int
    back: int
    front: int
    coplanar: int
    collision_bound: int
    zone_back: int
    zone_front: int
    num_verts: int


@dataclass
class Surf:
    material: int
    poly_flags: int
    base: int
    normal: int
    texture_u: int
    texture_v: int


@dataclass
class Model:
    vectors: np.ndarray
    points: np.ndarray
    nodes: List[Node]
    surfs: List[Surf]
    verts: np.ndarray
    zones: List[int] = field(default_factory=list)      # reference of each zone's actor
    bounds: Optional[np.ndarray] = None
    leaf_hulls: Optional[np.ndarray] = None

    def polygon(self, node: Node) -> np.ndarray:
        """The node's corner positions (empty when it draws nothing)."""
        if node.num_verts < 3:
            return np.zeros((0, 3), np.float32)
        return self.points[self.verts[node.vert_pool:node.vert_pool + node.num_verts, 0]]

    def zone_of(self, points: np.ndarray) -> np.ndarray:
        """Zone number of each point, 0 in solid space."""
        pts = np.asarray(points, np.float64)
        out = np.zeros(len(pts), np.int32)
        if not self.nodes:
            return out
        planes = np.array([n.plane for n in self.nodes], np.float64)
        front = np.array([n.front for n in self.nodes])
        back = np.array([n.back for n in self.nodes])
        zf = np.array([n.zone_front for n in self.nodes])
        zb = np.array([n.zone_back for n in self.nodes])
        cur = np.zeros(len(pts), np.int64)
        live = np.arange(len(pts))
        while len(live):
            c = cur[live]
            ahead = np.einsum("ij,ij->i", planes[c, :3], pts[live]) >= planes[c, 3]
            nxt = np.where(ahead, front[c], back[c])
            done = nxt < 0
            out[live[done]] = np.where(ahead, zf[c], zb[c])[done]
            cur[live] = nxt
            live = live[~done]
        return out


def _array(r, width: int, dtype) -> np.ndarray:
    n = r.compact()
    size = width * np.dtype(dtype).itemsize
    if n < 0 or n * size > r.remaining():
        raise ScdaFormatError(f"bad array count {n}")
    return np.frombuffer(r.raw(n * size), dtype).reshape(n, width).copy()


def _skip_fpoly(r) -> None:
    n = r.compact()
    if not 0 <= n <= 64:
        raise ScdaFormatError(f"bad polygon vertex count {n}")
    r.raw(48 + 12 * n + 4)
    r.compact(), r.compact(), r.name(), r.compact(), r.compact()
    r.f32()                                             # one light map scale, as in the surface


def read_model(pkg, export) -> Model:
    import_formats()
    from scctpkg.properties import read_properties, skip_state_frame  # noqa: PLC0415

    r = pkg.export_reader(export)
    skip_state_frame(r, export.flags)
    read_properties(r)
    r.raw(25 + 16)
    vectors, points = _array(r, 3, np.float32), _array(r, 3, np.float32)
    nodes = []
    for _ in range(r.compact()):
        plane = struct.unpack("<4f", r.raw(16))
        r.raw(16)                                       # zone mask, 128 bits
        flags = r.u8()
        pool, surf, back, front, coplanar, cbound, _render = (r.compact() for _ in range(7))
        r.raw(32)
        zb, zf, nv = r.u8(), r.u8(), r.u8()
        r.raw(20)                                       # leaves, section, first vertex, light map (always none)
        nodes.append(Node(plane, flags, pool, surf, back, front, coplanar, cbound, zb, zf, nv))
    surfs = []
    for _ in range(r.compact()):
        material, pf = r.compact(), r.u32()
        base, normal, tu, tv = (r.compact() for _ in range(4))
        r.raw(20)
        if pf & PF_PORTAL_OR_MIRROR:
            _skip_fpoly(r)
        surfs.append(Surf(material, pf, base, normal, tu, tv))
    verts = np.array([(r.compact(), r.compact()) for _ in range(r.compact())], np.int64).reshape(-1, 2)
    m = Model(vectors, points, nodes, surfs, verts)
    r.i32()
    for _ in range(r.i32()):
        m.zones.append(r.compact())
        r.raw(4)
    r.compact()                                         # Polys
    m.bounds = np.array([struct.unpack("<6fB", r.raw(25))[:6] for _ in range(r.compact())], np.float32).reshape(-1, 6)
    m.leaf_hulls = _array(r, 1, np.int32)[:, 0]
    # Leaves, light lists, the root flags and cooked physics data follow. The physics data repeats the polygons.
    return m


@dataclass
class Section:
    first_index: int
    num_faces: int


@dataclass
class Body:
    """A box, capsule or ball of a mesh's collision, in the mesh's space."""
    kind: str
    numbers: Tuple[float, ...]                          # capsule: centre, turn, length with its ends, radius; box: centre, half size, turn; ball: centre, radius
    material_ref: int
    material: Optional[str] = None                      # set by the caller


BODIES = (("capsule", 9), ("box", 10), ("ball", 4))     # in the order a mesh lists them, with their numbers


@dataclass
class Mesh:
    name: str
    props: Dict[str, Any]
    sections: List[Section]
    positions: np.ndarray
    normals: np.ndarray
    colors: Optional[np.ndarray]                        # (n, 4) B G R A as stored
    uvs: List[np.ndarray]
    indices: np.ndarray
    pp_tris: np.ndarray                                 # (n, 4) corner indices into positions, material
    hull_verts: np.ndarray
    hull_planes: np.ndarray
    hull_tris: np.ndarray                               # (n, 4) corner indices into hull_verts, material
    materials: List[Optional[str]] = field(default_factory=list)   # set by the caller: material path per section
    bodies: List["Body"] = field(default_factory=list)  # boxes, capsules and balls that collide with it


def _u16(r) -> np.ndarray:
    v = _array(r, 1, np.uint16)[:, 0]
    r.i32()
    return v


def _bodies(r, export) -> List[Body]:
    """The boxes, capsules and balls of a mesh, behind the tree of its simple shape."""
    for _ in range(r.compact()):                        # tree of the simple shape
        for _ in range(4):
            r.compact()
        r.raw(4)
    end = r.i32() - export.offset                       # a list with the place where it ends in front of it
    if not r.tell() <= end <= export.size:
        raise ScdaFormatError(f"{export.name}: the collision bodies are not where they should be")
    r.seek(end)
    _u16(r)
    out = []
    for kind, n in BODIES:
        for _ in range(r.compact()):
            out.append(Body(kind, struct.unpack(f"<{n}f", r.raw(4 * n)), r.compact()))
            r.i32()
    turns = [b.numbers[3:7] if b.kind == "capsule" else b.numbers[6:] for b in out if b.kind != "ball"]
    if any(abs(sum(x * x for x in q) - 1) > 0.02 for q in turns):
        raise ScdaFormatError(f"{export.name}: a collision body has no proper turn")
    return out


def body_shape(b: Body) -> Tuple[np.ndarray, np.ndarray]:
    """Corners and triangles of a collision body, wound outward or inward throughout."""
    n = b.numbers
    if b.kind == "box":
        p = np.array([[x, y, z] for x in (-1, 1) for y in (-1, 1) for z in (-1, 1)]) * np.array(n[3:6])
        q = np.array([(0, 1, 3), (0, 3, 2), (4, 7, 5), (4, 6, 7), (0, 5, 1), (0, 4, 5), (2, 3, 7), (2, 7, 6),
                      (0, 2, 6), (0, 6, 4), (1, 5, 7), (1, 7, 3)])
        return p @ _turn(n[6:]).T + np.array(n[:3]), q
    if b.kind == "capsule":                             # its length includes the round ends
        half, radius, turn = max(0.0, n[7] / 2 - n[8]), n[8], _turn(n[3:7])
    else:
        half, radius, turn = 0.0, n[3], np.eye(3)
    sides = 8 if radius < 12 else 12
    rings = [(-half - radius, 0.0), (-half - radius * 0.7071, radius * 0.7071), (-half, radius)]
    rings += ([(half, radius)] if half else []) + [(half + radius * 0.7071, radius * 0.7071), (half + radius, 0.0)]
    a = np.arange(sides) * 2 * np.pi / sides
    p = np.array([[rad * np.cos(t), y, rad * np.sin(t)] for y, rad in rings for t in a])    # a capsule lies along Y
    q = []
    for k in range(len(rings) - 1):
        for i in range(sides):
            j = (i + 1) % sides
            c = (k * sides + i, k * sides + j, k * sides + sides + i, k * sides + sides + j)
            if rings[k][1]:
                q.append((c[0], c[1], c[3] if rings[k + 1][1] else c[2]))
            if rings[k + 1][1]:
                q.append((c[0], c[3], c[2]))
    return p @ turn.T + np.array(n[:3]), np.array(q)


def _turn(q) -> np.ndarray:
    x, y, z, w = q
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


def read_mesh(pkg, export) -> Mesh:
    """A static mesh: render sections, vertices, colours, UV sets, indices and collision."""
    sc = import_formats().smcollision
    from scctpkg.properties import read_properties, skip_state_frame  # noqa: PLC0415

    r = pkg.export_reader(export)
    skip_state_frame(r, export.flags)
    props = read_properties(r)
    r.raw(41)
    sections = []
    for _ in range(r.compact()):
        _f, first, _v0, _v1, _fe, faces = struct.unpack("<i5H", r.raw(14))
        sections.append(Section(first, faces))
    old = pkg.version < 209
    v = _array(r, 6 if old else 10, np.float32)
    r.i32()
    colors = _array(r, 4, np.uint8)
    r.i32()
    _array(r, 4, np.uint8)
    r.i32()
    uvs = []
    for _ in range(r.compact()):
        uvs.append(_array(r, 2, np.float32))
        r.raw(8)
    indices = _u16(r).astype(np.int64)
    if len(indices) and indices.max() >= len(v):
        raise ScdaFormatError(f"{export.name}: index outside the vertices")
    _u16(r)                                             # wireframe
    _array(r, 4, np.float32)
    pp = _array(r, 4, np.uint16).astype(np.int64)
    sc.read_bsp(r, pkg.version)
    hv = _array(r, 6 if old else 10, np.float32)
    r.i32()
    hp = _array(r, 4, np.float32)
    ht = _array(r, 4, np.uint16).astype(np.int64)
    bodies = _bodies(r, export)                         # the editor's triangle lists follow; nothing here needs them
    if (len(pp) and pp[:, :3].max() >= len(v)) or (len(ht) and ht[:, :3].max() >= len(hv)) or len(hp) != len(ht):
        raise ScdaFormatError(f"{export.name}: collision triangles outside their vertices")
    return Mesh(export.name, props, sections, v[:, :3].copy(), v[:, 3:6].copy(),
                colors if len(colors) == len(v) else None, uvs, indices, pp, hv[:, :3].copy(), hp, ht,
                bodies=bodies)
