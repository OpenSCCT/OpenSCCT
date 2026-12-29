"""Finds places in a converted map: low passages a spy can crawl through, and spots for disks.

    python -m svmbuild.scda.places <folder of converted maps> [MAP ...]

writes recipes/<MAP>.json, which the converter reads on its next run. Double Agent marks neither: it lets a spy crawl into
every low opening, and it has no disks. The finder looks at the pack's own collision, cut into columns of 16 units. A
passage counts when a crawling spy fits (76 high, 70 wide) and a crouched one (100) does not, when it is straight, opens
to floor at both ends, and saves a walk of at least DETOUR. Disks go where a mercenary can walk from his spawn, as far
from each other as possible. ObjectiveReachTests has the last word on them.
"""

from __future__ import annotations

import argparse
import json
from pathlib import Path
from typing import List, Optional

import numpy as np
from scipy.sparse import coo_matrix
from scipy.sparse.csgraph import dijkstra
from scipy.spatial import cKDTree

from ..writers import collision as C

CELL = 16.0
STEP = 35.0
CRAWL, CROUCH, STAND = 80.0, 103.0, 176.0
DETOUR = 700.0
LONGEST = 1600.0
BODY_HALF_HEIGHT, BODY_ROOM = 87.5, 36.0      # a standing body: 35 to each side, and a little air
DISKS = 12
RECIPES = Path(__file__).parent / "recipes"


class Columns:
    """Floors of the map: for each, its cell, height and the free height above."""

    def __init__(self, actors: List[dict], collision: bytes, ges: List[dict]):
        self.actors, self.ges = actors, ges
        d = C.read_collision(collision)
        spots = [a["props"]["Location"] for a in self.actors
                 if a["class"].rsplit(".", 1)[-1] in ("PlayerStart", "SComputerObjectiveTrigger", "Mover", "SVitre")]
        p = np.array([[s["X"], s["Y"], s["Z"]] for s in spots])
        self.lo, self.hi = p.min(0) - 1200, p.max(0) + 1200
        v = np.array(d.verts, np.float64)
        t = np.array(d.tris, np.int64)
        pawns = 1 << C.COLLIDER_FLAGS.index("blockPlayers")
        skip = np.array([C.KINDS[c.kind] in ("mover", "glass") or not c.flags & pawns for c in d.colliders])
        t = t[~skip[t[:, 3]]]
        a, b, c = v[t[:, 0]], v[t[:, 1]], v[t[:, 2]]
        near = ((np.maximum(np.maximum(a, b), c) > self.lo) & (np.minimum(np.minimum(a, b), c) < self.hi)).all(1)
        a, b, c = a[near], b[near], c[near]
        n = np.cross(b - a, c - a)
        up = n[:, 2] / np.maximum(np.linalg.norm(n, axis=1), 1e-9)
        self.w = int((self.hi[0] - self.lo[0]) / CELL) + 1
        self.h = int((self.hi[1] - self.lo[1]) / CELL) + 1
        cells = []
        edge = np.maximum(np.linalg.norm(b - a, axis=1), np.maximum(np.linalg.norm(c - a, axis=1),
                                                                   np.linalg.norm(c - b, axis=1)))
        steps = np.maximum(1, np.ceil(edge / (CELL * 0.45))).astype(int)
        for k in np.unique(np.minimum(steps, 1200)):       # the same points for all triangles of one fineness
            s = np.nonzero(np.minimum(steps, 1200) == k)[0]
            i, j = np.meshgrid(np.arange(k), np.arange(k), indexing="ij")
            m = i + j < k
            u, w = (i[m] + 1 / 3) / k, (j[m] + 1 / 3) / k
            for q in range(0, len(s), max(1, 4_000_000 // len(u))):
                r = s[q:q + max(1, 4_000_000 // len(u))]
                pt = (a[r][:, None] + (b - a)[r][:, None] * u[None, :, None] + (c - a)[r][:, None] * w[None, :, None])
                pt = pt.reshape(-1, 3)
                ok = ((pt > self.lo) & (pt < self.hi)).all(1)
                x = ((pt[ok, 0] - self.lo[0]) / CELL).astype(np.int64)
                y = ((pt[ok, 1] - self.lo[1]) / CELL).astype(np.int64)
                key = np.round(pt[ok, 2] / 2).astype(np.int64)
                code = (x * self.h + y) * 65536 + key + 32768
                floor = np.repeat(up[r] > 0.7, len(u))[ok]
                code, first = np.unique(code * 2 + (~floor), return_index=True)
                cells.append(code)
        code = np.unique(np.concatenate(cells))
        floor = (code & 1) == 0
        code >>= 1
        cell, z = code // 65536, (code % 65536 - 32768) * 2.0
        order = np.lexsort((z, cell))
        cell, z, floor = cell[order], z[order], floor[order]
        # The next thing above each floor that a foot cannot simply stand on.
        nxt = np.searchsorted(cell * 1e6 + z, cell * 1e6 + z + 24.0, "left")
        free = np.where((nxt < len(cell)) & (cell[np.minimum(nxt, len(cell) - 1)] == cell),
                        z[np.minimum(nxt, len(cell) - 1)] - z, 1e4)
        # Of several floors within a step keep the top one.
        above = np.r_[(cell[1:] == cell[:-1]) & (z[1:] - z[:-1] <= 24) & floor[1:], False]
        use = floor & ~above & (free >= CRAWL - 4)
        self.cell, self.z, self.free = cell[use], z[use], free[use]
        self.x, self.y = self.cell // self.h, self.cell % self.h
        self.start = np.searchsorted(self.cell, np.arange(self.w * self.h + 1))

    def at(self, x, y, z, reach=STEP) -> np.ndarray:
        """The floor nearest in height within reach in each cell, -1 for none."""
        x, y = np.asarray(x), np.asarray(y)
        z = np.asarray(z, np.float64)
        inside = (x >= 0) & (x < self.w) & (y >= 0) & (y < self.h)
        c = np.where(inside, x * self.h + y, 0)
        best, gap = np.full(len(c), -1), np.full(len(c), reach + 1e-6)
        n = np.where(inside, self.start[c + 1] - self.start[c], 0)
        for k in range(int(n.max(initial=0))):
            i = np.where(k < n, self.start[c] + k, 0)
            g = np.where(k < n, np.abs(self.z[i] - z), np.inf)
            best, gap = np.where(g < gap, i, best), np.minimum(g, gap)
        return best

    @classmethod
    def of(cls, folder: Path) -> "Columns":
        read = lambda n: json.loads((folder / "sim" / n).read_text("utf-8"))  # noqa: E731
        return cls(read("gameplay.json")["actors"], (folder / "sim" / "collision.bin").read_bytes(),
                   read("traversal.json")["ges"])

    def lived(self, near: float = 450) -> np.ndarray:
        """Floors where people play. Designers put the original's climbing edges there, and none in the empty yards
        beyond the walls."""
        tree = cKDTree(np.array([np.mean(x["points"], 0) for x in self.ges]) * [1, 1, 1.5])
        pts = np.stack([self.lo[0] + (self.x + .5) * CELL, self.lo[1] + (self.y + .5) * CELL, self.z * 1.5], 1)
        return np.isfinite(tree.query(pts, distance_upper_bound=near)[0])

    def room(self, need: float, half: int) -> np.ndarray:
        """Floors with `need` free height in every cell up to `half` cells away."""
        ok = self.free >= need
        for dx in range(-half, half + 1):
            for dy in range(-half, half + 1):
                if dx or dy:
                    i = self.at(self.x + dx, self.y + dy, self.z)
                    ok &= (i >= 0) & (self.free[i] - (self.z[self._i()] - self.z[i]) >= need)
        return ok

    def _i(self):
        return np.arange(len(self.z))

    def graph(self, ok: np.ndarray, drop: float = 0.0):
        r, c = [], []
        for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            i = self.at(self.x + dx, self.y + dy, self.z)
            m = ok & (i >= 0) & ok[i]
            r.append(np.nonzero(m)[0]), c.append(i[m])
            if drop:
                j = self.at(self.x + dx, self.y + dy, self.z - drop / 2, drop / 2)
                m = ok & (j >= 0) & ok[j]
                r.append(np.nonzero(m)[0]), c.append(j[m])
        r, c = np.concatenate(r), np.concatenate(c)
        g = coo_matrix((np.full(len(r), CELL), (r, c)), shape=(len(self.z),) * 2).tocsr()
        g.data[:] = CELL
        return g

    def ladders(self, ok: np.ndarray):
        """Links between the floors at both ends of every ladder."""
        ids = np.nonzero(ok)[0]
        tree = cKDTree(np.array([self.point(i) for i in ids]))
        r, c = [], []
        for x in self.ges:
            if x["kind"] == "LADDER":
                p = np.array(x["points"])
                near = [tree.query(p[k], k=60, distance_upper_bound=170)[1] for k in (p[:, 2].argmin(), p[:, 2].argmax())]
                a, b = ([int(ids[i]) for i in n if i < len(ids)] for n in near)
                for i in a[:60:6]:
                    for j in b[:60:6]:
                        r += [i, j]
                        c += [j, i]
        return coo_matrix((np.full(len(r), 200.0), (r, c)), shape=(len(self.z),) * 2).tocsr()

    def climbs(self, ok: np.ndarray):
        """Links between all floors a climbing edge, a pipe or a zip line touches, from below or at its height."""
        ids = np.nonzero(ok)[0]
        pts = np.array([self.point(i) for i in ids]) * [1, 1, 0.35]     # reach far down, not far to the side
        tree = cKDTree(pts)
        r, c = [], []
        for x in self.ges:
            p = np.array(x["points"])
            q = np.concatenate([p, p.mean(0)[None]]) - [0, 0, 110]
            hit = np.unique(np.concatenate([np.array(h, int) for h in tree.query_ball_point(q * [1, 1, 0.35], 95)]))
            if len(hit) > 1:
                r += [int(ids[hit[0]])] * (len(hit) - 1) + [int(ids[i]) for i in hit[1:]]
                c += [int(ids[i]) for i in hit[1:]] + [int(ids[hit[0]])] * (len(hit) - 1)
        return coo_matrix((np.full(len(r), 100.0), (r, c)), shape=(len(self.z),) * 2).tocsr()

    def point(self, i: int) -> List[float]:
        return [float(self.lo[0] + (self.x[i] + 0.5) * CELL), float(self.lo[1] + (self.y[i] + 0.5) * CELL),
                float(self.z[i])]

    def starts(self, team: int, ok: np.ndarray) -> List[int]:
        out = []
        for a in self.actors:
            if a["class"].endswith(".PlayerStart") and int(a["props"].get("TeamNumber", 0)) == team:
                p = a["props"]["Location"]
                q = np.array([p["X"], p["Y"], p["Z"] - 80])
                pts = np.stack([self.lo[0] + (self.x + .5) * CELL, self.lo[1] + (self.y + .5) * CELL, self.z], 1)
                d = np.where(ok, np.abs(pts - q).max(1), np.inf)
                if d.min() < 200:
                    out.append(int(d.argmin()))
        return out


def crawl_spaces(m: Columns, play: np.ndarray) -> List[dict]:
    """Straight low passages between floors the players use (`play`)."""
    crouch = m.room(CROUCH, 2)
    g = m.graph(crouch)
    found = []
    for dx, dy in ((1, 0), (0, 1)):
        # A lane is five cells wide: 80 units.
        ok, low = m.free >= CRAWL - 1, m.free < CROUCH - 1
        for s in (-2, -1, 1, 2):
            i = m.at(m.x + dy * s, m.y + dx * s, m.z, 12)
            ok &= (i >= 0) & (m.free[i] >= CRAWL - 1)
            low |= (i >= 0) & (m.free[i] < CROUCH - 1)
        lane, wide = ok & low, ok                       # `wide`: the crawling body fits
        ahead = m.at(m.x + dx, m.y + dy, m.z, 12)
        back = m.at(m.x - dx, m.y - dy, m.z, 12)
        first = np.nonzero(lane & ~((back >= 0) & lane[back]))[0]
        for f in first:
            run = [int(f)]
            while ahead[run[-1]] >= 0 and lane[ahead[run[-1]]] and len(run) < LONGEST / CELL:
                run.append(int(ahead[run[-1]]))
            if len(run) < 3:
                continue
            ends = []
            for i, sign in ((run[0], -1), (run[-1], 1)):
                for k in range(1, 6):                   # the crouched body stands up to three cells outside
                    j = int(m.at([m.x[i] + dx * sign * k], [m.y[i] + dy * sign * k], [m.z[i]])[0])
                    if j >= 0 and crouch[j]:
                        ends.append(j)
                        break
                    if j < 0 or not wide[j]:            # a wall across the way out
                        break
            if len(ends) == 2 and play[ends[0]] and play[ends[1]]:
                found.append((run, ends, 0 if dx else 16384))
    groups: List[list] = []                             # lanes side by side are one passage
    for r in sorted(found, key=lambda r: -len(r[0])):
        a = np.array(m.point(r[0][len(r[0]) // 2]))
        for q in groups:
            b = np.array(m.point(q[0][0][len(q[0][0]) // 2]))
            if q[0][2] == r[2] and np.abs(a - b)[:2].max() < max(160, len(q[0][0]) * CELL / 2) and abs(a[2] - b[2]) < 24:
                q.append(r)
                break
        else:
            groups.append([r])
    out = []
    for q in groups:
        across = (lambda i: m.y[i]) if q[0][2] == 0 else (lambda i: m.x[i])
        q.sort(key=lambda r: across(r[0][0]))
        length = max(len(r[0]) for r in q)
        q = [r for r in q if len(r[0]) >= length - 1] or q
        run, ends, yaw = q[len(q) // 2]
        dist = dijkstra(g, indices=ends[0], limit=DETOUR + len(run) * CELL)[ends[1]]
        if dist < DETOUR + len(run) * CELL:
            continue
        a, b = np.array(m.point(run[0])), np.array(m.point(run[-1]))
        c = (a + b) / 2
        width = 80 + CELL * min(len(q) - 1, 6)
        heights = m.free[run]
        out.append({"at": [round(float(v), 1) for v in c], "yaw": yaw, "length": round(float(len(run) * CELL + 16)),
                    "width": round(float(width)), "height": round(float(min(100, max(80, heights.min()))))})
    return sorted(out, key=lambda s: s["at"])


def disks(m: Columns, reach: np.ndarray, away: np.ndarray, avoid: List[List[float]]) -> List[List[float]]:
    """`avoid`: places a reach test found somebody cannot get to, as x, y, z and how far around (400)."""
    pts = np.stack([m.lo[0] + (m.x + .5) * CELL, m.lo[1] + (m.y + .5) * CELL, m.z], 1)
    d = np.min([np.linalg.norm(pts - s, axis=1) for s in away], 0)
    for x, y, z, *r in avoid:
        reach = reach & (np.linalg.norm(pts - [x, y, z], axis=1) > (r[0] if r else 400))
    pool = np.nonzero(reach & (d > 900))[0]
    if not len(pool):
        return []
    p = pts[pool] * np.array([1, 1, 2.0])               # another floor counts as far away
    chosen = [int(np.argmin(np.abs(np.median(p, 0) - p).sum(1)))]
    gap = np.linalg.norm(p - p[chosen[0]], axis=1)
    while len(chosen) < DISKS:
        i = int(gap.argmax())
        chosen.append(i)
        gap = np.minimum(gap, np.linalg.norm(p - p[i], axis=1))
    return [[round(float(v), 1) for v in pts[pool[i]] + [0, 0, 8]] for i in chosen]


def floors(m: Columns, ok: np.ndarray) -> List[float]:
    """Heights of the storeys, lowest first: the most common floor heights at least a storey apart."""
    z = m.z[ok & m.lived()]
    count, edge = np.histogram(z, np.arange(z.min() - 16, z.max() + 33, 16))
    total, out = count.sum(), []
    for i in np.argsort(-count):
        if count[i] < 0.03 * total:
            break
        if all(abs(edge[i] - o) >= 180 for o in out):
            out.append(float(edge[i]))
    return sorted(round(v) for v in out[:5])


def draw_floors(m: Columns, levels: List[float], size: int = 512):
    """(camera centre, half width, one RGBA picture per storey) in the colours of the original maps."""
    crouch = m.room(CROUCH, 1)
    from_starts = m.starts(0, crouch) + m.starts(1, crouch)
    lived = m.lived(1500) & np.isfinite(dijkstra(m.graph(crouch, 300.0) + m.climbs(crouch) + m.ladders(crouch),
                                                 indices=from_starts, min_only=True))
    pts = np.stack([m.lo[0] + (m.x + .5) * CELL, m.lo[1] + (m.y + .5) * CELL], 1)
    a, b = pts[lived].min(0) - 100, pts[lived].max(0) + 100
    centre, half = (a + b) / 2, float((b - a).max() / 2)
    grid = np.floor(((pts - centre) / half * 0.5 + 0.5) * size).astype(int)
    r = int(np.ceil(CELL / (2 * half) * size))
    out = []
    for i, z in enumerate(levels):
        top = levels[i + 1] - 48 if i + 1 < len(levels) else 1e9
        img = np.zeros((size, size, 4), np.uint8)
        for need, colour in ((0, (26, 36, 20, 255)), (STAND - 30, (130, 164, 122, 255))):
            k = lived & (m.free >= need) & (m.z >= z - 48) & (m.z < top)
            for dx in range(r):
                for dy in range(r):
                    x, y = grid[k, 0] + dx, grid[k, 1] + dy
                    ok = (x >= 0) & (y >= 0) & (x < size) & (y < size)
                    img[y[ok], x[ok]] = colour
        out.append(img)
    return centre, half, out


# From Chaos Theory's own maps: how far before a terminal's trigger its user stands, and how high the trigger is over
# that floor.
USE_DISTANCE, USE_HEIGHT = 64.0, 76.0


def stands(m: Columns) -> List[str]:
    """Moves every terminal's trigger to where somebody can use it, and returns the names of those without a place.

    Double Agent hacks from afar, so its terminals may hang on a wall or stand on a machine. Here the user stands right
    before one, with room for his body. The nearest floor on the side the terminal faces wins. A terminal on top of a machine
    has none (Secret Base's Assembly room, 327 above the hall), so it is used from the foot of that machine."""
    ok = m.room(STAND - 30, 2)
    pts = np.stack([m.lo[0] + (m.x + .5) * CELL, m.lo[1] + (m.y + .5) * CELL, m.z], 1)
    walk = m.graph(ok, 300.0) + m.ladders(ok) + m.climbs(ok)
    starts = m.starts(0, ok) + m.starts(1, ok)
    ok &= np.isfinite(dijkstra(walk, indices=starts, min_only=True)) if starts else False
    missing = []
    for a in m.actors:
        if not a["class"].endswith(".SComputerObjectiveTrigger"):
            continue
        p = a["props"]
        at = np.array([p["Location"][k] for k in "XYZ"])
        yaw = p["Rotation"]["Yaw"] * np.pi / 32768
        away = pts - at
        far = np.hypot(away[:, 0], away[:, 1])
        side = (away[:, 0] * np.cos(yaw) + away[:, 1] * np.sin(yaw)) / np.maximum(far, 1e-6)
        same = ok & (away[:, 2] + m.free > 0)       # no ceiling between: not the sewer below Kinshasa's Showers
        near = np.nonzero(same & (far > 48) & (far < 176) & (away[:, 2] > -190) & (away[:, 2] < 40))[0]
        if not len(near):
            near = np.nonzero(same & (far > 48) & (far < 240) & (away[:, 2] > -400) & (away[:, 2] < 0))[0]
        if not len(near):
            missing.append(p["TriggerName"])
            continue
        i = near[np.argmin(far[near] + 90 * (1 - side[near]) + 0.1 * np.abs(away[near, 2]))]
        out = away[i, :2] / far[i]
        x, y = pts[i, :2] - out * USE_DISTANCE
        p["Location"] = {"X": round(float(x), 2), "Y": round(float(y), 2), "Z": float(m.z[i]) + USE_HEIGHT}
        p["Rotation"]["Yaw"] = int(round(np.arctan2(out[1], out[0]) * 32768 / np.pi)) & 0xFFFF
    return missing


def _overlap(tri: np.ndarray, centre: np.ndarray, half: np.ndarray) -> np.ndarray:
    """Which triangles reach into a box with sides along the axes."""
    t = tri - centre
    n = np.cross(t[:, 1] - t[:, 0], t[:, 2] - t[:, 0])
    out = ((t.min(1) < half) & (t.max(1) > -half)).all(1) & (np.abs((n * t[:, 0]).sum(1)) < np.abs(n) @ half)
    for i in range(3):
        for axis in np.eye(3):
            a = np.cross(t[:, (i + 1) % 3] - t[:, i], axis)
            d, r = np.einsum("ijk,ik->ij", t, a), np.abs(a) @ half
            out &= ~((d.min(1) >= r) & (r > 1e-6)) & ~((d.max(1) <= -r) & (r > 1e-6))
    return out


def _heights(tri: np.ndarray, at: np.ndarray) -> np.ndarray:
    """The heights of the walkable surfaces right above and below a place."""
    a, e, f = tri[:, 0], tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0]
    n = np.cross(e, f)
    flat = np.abs(n[:, 2]) > 0.7 * np.maximum(np.linalg.norm(n, axis=1), 1e-9)
    a, e, f, n = a[flat], e[flat], f[flat], n[flat]
    d = at[:2] - a[:, :2]
    u = (d[:, 0] * f[:, 1] - d[:, 1] * f[:, 0]) / n[:, 2]
    w = (e[:, 0] * d[:, 1] - e[:, 1] * d[:, 0]) / n[:, 2]
    on = (u >= -1e-6) & (w >= -1e-6) & (u + w <= 1 + 1e-6)
    return (a[:, 2] + u * e[:, 2] + w * f[:, 2])[on]


def panel_spots(m: Columns, collision: bytes) -> List[str]:
    """Gives every door panel a use spot with room for the user's body, and returns the names of those without one.

    The game walks him to that very spot and waits until he is there. In Double Agent's maps some panels hang so close to
    a corner that the spot straight before them lies partly in the wall."""
    d = C.read_collision(collision)
    v, t = np.array(d.verts, np.float64), np.array(d.tris, np.int64)
    pawns = 1 << C.COLLIDER_FLAGS.index("blockPlayers")
    solid = np.array([C.KINDS[c.kind] not in ("mover", "glass") and bool(c.flags & pawns) for c in d.colliders])
    tri = v[t[solid[t[:, 3]], :3]]
    lo, hi = tri.min(1), tri.max(1)
    without = []
    for a in m.actors:
        if a["class"] != "Svm.HackPanel":
            continue
        p = a["props"]
        at, yaw = np.array([p["Location"][k] for k in "XYZ"]), p["Rotation"]["Yaw"] * np.pi / 32768
        front, side = np.array([np.cos(yaw), np.sin(yaw), 0.0]), np.array([-np.sin(yaw), np.cos(yaw), 0.0])
        near = tri[((lo < at + 220) & (hi > at - 220)).all(1)]
        ahead = p["UseRelativeLocation"]["X"]
        for x, y in sorted(((ahead + i, j) for i in range(0, 13, 2) for j in range(-30, 31, 2)),
                           key=lambda s: (abs(s[1]) + s[0], s)):
            spot = at + front * x + side * y
            under = _heights(near, spot)
            under = under[(under < at[2]) & (under > at[2] - 190)]
            if not len(under):
                continue
            top, foot = under.max() + 2 * BODY_HALF_HEIGHT, under.max() + STEP      # he steps over what is lower
            if not _overlap(near, np.r_[spot[:2], (top + foot) / 2], np.array([BODY_ROOM, BODY_ROOM, (top - foot) / 2])).any():
                p["UseRelativeLocation"] = {"X": float(x), "Y": float(y), "Z": 0.0}
                break
        else:
            without.append(a["id"])
    return without


def find(folder: Path, avoid: List[List[float]] = ()) -> dict:
    m = Columns.of(folder)
    walk = m.room(STAND - 30, 2)
    g = m.graph(walk, 300.0) + m.ladders(walk)

    def reached(team: int) -> np.ndarray:
        s = m.starts(team, walk)
        return np.isfinite(dijkstra(g, indices=s, min_only=True)) if s else np.zeros(len(m.z), bool)

    merc = reached(1)
    play = merc | reached(0)
    crouch = m.room(CROUCH, 2)
    # Spies get wherever climbing edges lead as well.
    spies = m.graph(crouch, 500.0) + m.climbs(crouch)
    area = np.isfinite(dijkstra(spies, indices=np.nonzero(play & crouch)[0][:1], min_only=True))
    lived = m.lived()
    area &= lived
    merc &= lived
    away = np.array([[a["props"]["Location"][k] for k in "XYZ"] for a in m.actors if a["class"].endswith(".PlayerStart")])
    return {"crawl": crawl_spaces(m, area), "disks": disks(m, merc, away, avoid), "floors": floors(m, m.free >= STAND - 30),
            "_walked": int(merc.sum() * CELL * CELL)}


def main(argv: Optional[list] = None) -> int:
    ap = argparse.ArgumentParser(prog="svmbuild.scda.places")
    ap.add_argument("packs", type=Path)
    ap.add_argument("maps", nargs="+")
    a = ap.parse_args(argv)
    RECIPES.mkdir(exist_ok=True)
    for name in a.maps:
        f = RECIPES / f"{name}.json"
        old = json.loads(f.read_text("utf-8")) if f.is_file() else {}
        r = find(a.packs / name, old.get("avoid", []))
        walked = r.pop("_walked")
        r = {**old, **r}                                # what was written by hand stays
        f.write_text(
            "{\n" + ",\n".join(f' "{k}": [\n  ' + ",\n  ".join(json.dumps(x) for x in v) + "\n ]" for k, v in r.items())
            + "\n}\n", "utf-8", newline="\n")
        print(f"{name}: mercenaries walk {walked / 1e6:.1f} million square units, {len(r['crawl'])} crawlspaces, "
              f"{len(r['disks'])} disks")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
