"""Double Agent's own lighting, worked out for every corner of the world.

The maps hold no baked light and every zone's ambient colour is black, so the placed lights are all the light there is.
Their formulas come from the program (light set-up 0x10a55520, evaluation 0x10a55750 and 0x10a55a20, projected spots
0x10a8f660 to 0x10a8f85d, tone mapping 0x10913e30) and its shaders:

- colour = LightColor / 255 * LightMultiplier; distances in the light's settings count 25 units, plus one step;
- point and cone lights are full from LightNearEnd to LightFarStart, then fall in a straight line to LightRadius. Cones
  fade between LightHotspot and LightFalloff (1020 to a turn). They cast no shadow and shine through walls: the zone
  lists keep them in their rooms;
- projected spots (effect 3) shine a picture through a frustum, fall off along their axis and cast shadows;
- LightIncidencePercentage p softens the angle: p * (N.L - 1) + 1;
- a sum of light c is shown as (1 - 1 / (k c + 1)) / (1 - 1 / (k w + 1)) with k = 0.72 / e and k w = 4.32, where e is
  clamp(5.545 log2(L + 5) - 12.4, 0.6, 20) and L the brightness the eye has adapted to.

The eye adapts to what is on screen. Baked light has to settle on something, so L is the mean over the lit surfaces of
the corner's zone, and at least the mean over the whole map, which keeps dim rooms dim. That is an estimate. It showed
the maps two to four times as bright as Chaos Theory's, so DIM lowers the exposure and PEAK keeps lit surfaces below white.
"""

from __future__ import annotations

import math
import os
from concurrent.futures import ProcessPoolExecutor
from dataclasses import dataclass
from typing import Dict, List, Optional, Tuple

import numpy as np

from .source import MapSource, rotation_matrix

OMNI, SPOT, DIRECTIONAL, PROJECTED, OMNI_SHADOW, HEMI, HEMI_SHADOW = range(7)
STEP = 25.0
CONE = 2 * math.pi / 1020
WHITE = 4.32
BIAS = 3.0
BRIGHT = 1.8                                # a texture's bright texels, against its mean
DIM = 0.4                                   # exposure against the original's, so that shadows are as deep as in Chaos Theory
PEAK = 0.8                                  # the brightest a lit surface is shown: the game's glow adds the rest
GRIDS = (4, 16, 64, 256)                    # cells across a light's picture, for large to small triangles
PAIRS = 1_000_000


class Tone:
    """Light in original units to shown brightness, for eyes adapted to `adapted`."""

    def __init__(self, adapted: float = 6.0):
        self.set(adapted)

    def set(self, adapted: float, zones: Optional[Dict[int, float]] = None) -> None:
        """zones: what the eye adapts to in each zone that is brighter than the map as a whole."""
        self.adapted = float(max(adapted, 0.01))
        self.exposure = float(self._exposure(self.adapted))
        self.k = DIM * 0.72 / self.exposure
        self.zones = np.full(256, self.k)
        for z, v in (zones or {}).items():
            self.zones[z] = DIM * 0.72 / self._exposure(max(v, self.adapted))

    @staticmethod
    def _exposure(adapted: float) -> float:
        return min(20.0, max(0.6, 5.54517746 * math.log2(adapted + 5) - 12.4))

    def __call__(self, light: np.ndarray, k=None) -> np.ndarray:
        k = self.k if k is None else k
        return np.clip((1 - 1 / (np.maximum(light, 0) * k + 1)) / (1 - 1 / (WHITE + 1)), 0, 1).astype(np.float32)

    def factor(self, light: np.ndarray, albedo: np.ndarray, zone: np.ndarray) -> np.ndarray:
        """What to multiply a texture of mean brightness `albedo` with, at most 2 (the client's limit).

        The original tone maps every texel, which spares the bright ones. One factor has to serve them all, so it is
        the one for a texel brighter than the mean: strong light then bleaches a texture no more than it did."""
        a = np.minimum(np.asarray(albedo, np.float32)[..., None] * BRIGHT, 1.0)
        return np.minimum(PEAK * self(light * a, self.zones[zone][..., None]) / a, 2.0)


@dataclass
class Light:
    name: str
    effect: int
    location: np.ndarray
    axes: np.ndarray
    colour: np.ndarray
    near: float
    full: float
    radius: float
    cos_in: float
    cos_out: float
    incidence: float
    zones: Optional[np.ndarray]                 # zone numbers it lights, None for all
    shadow: float                               # share of the light a shadow takes away
    cookie: Optional[np.ndarray] = None
    ratio: float = 0.0                          # projected spots only, from here on
    reach: float = 0.0
    attenuation: float = 0.0
    width: float = 0.0
    height: float = 0.0
    actor: Optional[int] = None

    @property
    def flat(self) -> bool:
        return self.ratio >= 0.99

    @property
    def shift(self) -> float:
        return 0.0 if self.flat else self.ratio * self.reach / (1 - self.ratio)

    def project(self, p: np.ndarray) -> Tuple[np.ndarray, np.ndarray, np.ndarray]:
        """(depth from the apex, u, v), u and v in -1..1 inside the frustum."""
        d = (p - self.location) @ self.axes.T
        z = d[:, 0] + self.shift
        k = 1.0 if self.flat else (self.reach + self.shift) / np.where(np.abs(z) < 1e-6, 1e-6, z)
        return z, d[:, 1] * k / max(self.width, 1e-3), d[:, 2] * k / max(self.height, 1e-3)


def read_lights(src: MapSource, materials) -> List[Light]:
    out = []
    for a in src.actors:
        if a.cls != "Light" or not str(a.get("InitialState") or "sLIGHT_ON").upper().endswith("_ON"):
            continue
        m = a.get("msLight")
        if not int(m.get("LightType", 0)) or m.get("bSpecularOnly") or float(m.get("LightMultiplier", 0)) <= 0:
            continue
        zones = None
        if m.get("bAffectOwnZoneOnly"):
            zones = {a.zone}
        listed = {src.zone_number.get(x.name) for x in map(src.actor, m.get("LightedZones") or []) if x is not None}
        if listed - {None}:
            zones = (zones or {a.zone}) | (listed - {None})
        c, near, far = m["LightColor"], float(m["LightNearEnd"]), float(m["LightFarStart"])
        e = a.get("msEchelonLighting")
        effect = int(m["LightEffect"])
        x = Light(a.id, effect, np.array(a.location), rotation_matrix(a.rotation),
                  np.array([c["R"], c["G"], c["B"]], np.float64) / 255 * float(m["LightMultiplier"]),
                  (near + 1) * STEP if near else 0.0, (far + 1) * STEP if far else 0.0,
                  (float(m["LightRadius"]) + 1) * STEP, math.cos(float(m["LightHotspot"]) * CONE),
                  math.cos(float(m["LightFalloff"]) * CONE), float(m["LightIncidencePercentage"]) / 255,
                  np.array(sorted(zones)) if zones else None, 0.0, actor=a.export)
        if effect == PROJECTED:
            x.ratio, x.reach = max(0.0, float(e["NearPlaneRatio"])), max(1.0, float(e["EchelonRange"]))
            x.attenuation = min(0.99, max(0.0, float(e["EchelonRangeAttenuationAtFullRange"])))
            x.width, x.height = float(e["SpotWidth"]), float(e["SpotHeight"])
            x.shadow = 1.0 if m.get("bActorShadows", True) else 0.0
            x.shadow *= float(e["MaxShadowOpacity"]) / 255
            x.cookie = _cookie(materials, e.get("EchelonLightMaterial"))
        out.append(x)
    return out


def _cookie(materials, ref) -> Optional[np.ndarray]:
    """The picture a projected spot shines: a texture, or the lighting material that names one."""
    path = getattr(ref, "path", None)
    if not path:
        return None
    cls, p = materials.install.props(path)
    if cls == "EchelonLightingMaterial":
        path = getattr(p.get("ProjectedLightingTexture"), "path", None)
    img = materials.image(path)
    return None if img is None else img[..., :3]


def _sample(img: np.ndarray, u: np.ndarray, v: np.ndarray) -> np.ndarray:
    h, w = img.shape[:2]
    x = np.clip((u * 0.5 + 0.5) * w - 0.5, 0, w - 1)
    y = np.clip((0.5 - v * 0.5) * h - 0.5, 0, h - 1)
    x0, y0 = x.astype(np.int64), y.astype(np.int64)
    x1, y1 = np.minimum(x0 + 1, w - 1), np.minimum(y0 + 1, h - 1)
    fx, fy = (x - x0)[:, None], (y - y0)[:, None]
    return ((img[y0, x0] * (1 - fx) + img[y0, x1] * fx) * (1 - fy)
            + (img[y1, x0] * (1 - fx) + img[y1, x1] * fx) * fy)


class Occluders:
    """Triangles that stop light: corners, how much each stops, and the instance each belongs to."""

    def __init__(self, tris: np.ndarray, opacity: np.ndarray, owner: np.ndarray):
        self.tris, self.opacity, self.owner = tris, opacity, owner


def _bin(light: Light, occ: Occluders):
    """The occluders in the light's frustum: for each grid (its size, start of each cell, triangles), and the outlines of
    all triangles as three edge functions in the light's picture, negative outside."""
    t = occ.tris
    z, u, v = light.project(t.reshape(-1, 3))
    z, u, v = z.reshape(-1, 3), u.reshape(-1, 3), v.reshape(-1, 3)
    floor = 1.0 if not light.flat else -1e9
    ahead = z > floor
    end = light.reach + light.shift
    lo_u, hi_u, lo_v, hi_v = u.min(1), u.max(1), v.min(1), v.max(1)
    cut = ahead.any(1) & ~ahead.all(1) & (not light.flat)      # crosses the apex plane: its outline is unbounded
    lo_u, hi_u = np.where(cut, -1, lo_u), np.where(cut, 1, hi_u)
    lo_v, hi_v = np.where(cut, -1, lo_v), np.where(cut, 1, hi_v)
    use = np.nonzero(ahead.any(1) & (z.min(1) < end) & (z.max(1) > light.shift + light.near) & (hi_u >= -1)
                     & (lo_u <= 1) & (hi_v >= -1) & (lo_v <= 1))[0]
    box = [np.maximum(lo_u[use], -1), np.minimum(hi_u[use], 1), np.maximum(lo_v[use], -1), np.minimum(hi_v[use], 1)]
    span = np.maximum(box[1] - box[0], box[3] - box[2]) / 2
    level = np.zeros(len(use), int)
    for i, n in enumerate(GRIDS[1:], 1):
        level[span * n < 3] = i
    grids = []
    for i, size in enumerate(GRIDS):
        at = np.nonzero(level == i)[0]
        if not len(at):
            continue
        x0, x1, y0, y1 = (np.clip(((b[at] + 1) * 0.5 * size).astype(np.int64), 0, size - 1) for b in box)
        w, h = x1 - x0 + 1, y1 - y0 + 1
        n = w * h
        rep = np.repeat(np.arange(len(at)), n)
        k = np.arange(n.sum()) - np.repeat(np.cumsum(n) - n, n)
        cells = (y0[rep] + k // w[rep]) * size + x0[rep] + k % w[rep]
        order = np.argsort(cells, kind="stable")
        grids.append((size, np.searchsorted(cells[order], np.arange(size * size + 1)),
                      use[at[rep[order]]].astype(np.int32)))
    s = np.where((u[:, 1] - u[:, 0]) * (v[:, 2] - v[:, 0]) < (u[:, 2] - u[:, 0]) * (v[:, 1] - v[:, 0]), -1.0, 1.0)
    edges = np.zeros((len(t), 3, 3), np.float32)
    for i in range(3):
        j = (i + 1) % 3
        a, b = (v[:, i] - v[:, j]) * s, (u[:, j] - u[:, i]) * s
        n = np.maximum(np.hypot(a, b), 1e-9)
        edges[:, i, 0], edges[:, i, 1], edges[:, i, 2] = a / n, b / n, -(a * u[:, i] + b * v[:, i]) / n
    edges[cut] = 0                                      # no usable outline: always look closer
    return grids, edges


def _shadow(light: Light, occ: Occluders, p: np.ndarray, u: np.ndarray, v: np.ndarray, skip: np.ndarray) -> np.ndarray:
    """Share of the light that reaches each point."""
    through = np.ones(len(p))
    grids, edges = _bin(light, occ)
    u32, v32 = u.astype(np.float32), v.astype(np.float32)
    forward = light.axes[0]
    apex = light.location - forward * light.shift
    for size, start, ids in grids:
        cell = np.clip(((v + 1) * 0.5 * size).astype(np.int64), 0, size - 1) * size \
            + np.clip(((u + 1) * 0.5 * size).astype(np.int64), 0, size - 1)
        count = start[cell + 1] - start[cell]
        total = np.cumsum(count)
        a = 0
        while a < len(p):
            b = max(a + 1, int(np.searchsorted(total, (total[a - 1] if a else 0) + PAIRS, "right")))
            n = count[a:b]
            pi = np.repeat(np.arange(a, b), n)
            k = np.arange(n.sum()) - np.repeat(np.cumsum(n) - n, n)
            ti = ids[start[cell[pi]] + k]
            for i in range(3):
                e = edges[ti, i]
                keep = e[:, 0] * u32[pi] + e[:, 1] * v32[pi] + e[:, 2] >= -1e-4
                pi, ti = pi[keep], ti[keep]
            keep = ~skip[occ.owner[ti]] & (through[pi] > 0.01)
            pi, ti = pi[keep], ti[keep]
            o = p[pi]
            d = np.broadcast_to(-forward * light.reach * 2, o.shape) if light.flat else apex - o
            v0 = occ.tris[ti, 0]
            e1, e2 = occ.tris[ti, 1] - v0, occ.tris[ti, 2] - v0
            q = np.cross(d, e2)
            det = np.einsum("ij,ij->i", e1, q)
            ok = np.abs(det) > 1e-9
            inv = 1 / np.where(ok, det, 1)
            s = o - v0
            bu = np.einsum("ij,ij->i", s, q) * inv
            r = np.cross(s, e1)
            bv = np.einsum("ij,ij->i", d, r) * inv
            t = np.einsum("ij,ij->i", e2, r) * inv
            depth = np.einsum("ij,j->i", o + d * t[:, None] - light.location, forward)
            ok &= (bu >= 0) & (bv >= 0) & (bu + bv <= 1) & (t > 1e-6) & (t < 1) & (depth > light.near)
            np.multiply.at(through, pi[ok], 1 - occ.opacity[ti[ok]])
            a = b
    return through


def evaluate(light: Light, occ: Occluders, p: np.ndarray, n: np.ndarray, zone: np.ndarray, both: np.ndarray,
             ignored: Dict[int, np.ndarray], owner: np.ndarray) -> Tuple[np.ndarray, np.ndarray]:
    """(point indices, light) this light gives to points p with normals n."""
    reach = light.reach * 1.01 + math.hypot(light.width, light.height) if light.effect == PROJECTED else light.radius
    ok = np.ones(len(p), bool) if light.zones is None else np.isin(zone, light.zones)
    for i in range(3):
        ok &= np.abs(p[:, i] - light.location[i]) < reach
    skip = np.zeros(max(int(owner.max(initial=0)), int(occ.owner.max(initial=0))) + 1, bool)
    if light.actor in ignored:
        skip[ignored[light.actor]] = True
        ok &= ~skip[owner]
    ids = np.nonzero(ok)[0]
    if not len(ids):
        return ids, np.zeros((0, 3))
    q, nn = p[ids].astype(np.float64), n[ids]
    forward = light.axes[0]
    colour = light.colour
    if light.effect == PROJECTED:
        z, u, v = light.project(q)
        end = light.reach + light.shift
        near, full = light.near + light.shift, light.full + light.shift
        stop = (end - light.attenuation * full) / (1 - light.attenuation)
        s = np.where(z <= near, 0, np.where(z <= full, 1, np.clip((stop - z) / max(stop - full, 1e-3), 0, 1)))
        s = np.where((np.abs(u) <= 1) & (np.abs(v) <= 1) & (z <= end), s, 0.0)
        to = np.broadcast_to(-forward, q.shape) if light.flat else light.location - forward * light.shift - q
    else:
        to = light.location - q
        d = np.sqrt((to ** 2).sum(1))
        s = np.where(d <= light.near, 0, np.where(d <= light.full, 1, np.clip(
            (light.radius - d) / max(light.radius - light.full, 1e-3), 0, 1)))
        if light.effect == SPOT:
            c = -(to @ forward) / np.maximum(d, 1e-6)
            s = s * np.clip((c - light.cos_out) / max(light.cos_in - light.cos_out, 1e-4), 0, 1)
        elif light.effect in (HEMI, HEMI_SHADOW):
            s = s * (-(to @ forward) > 0)
        elif light.effect == DIRECTIONAL:
            to = np.broadcast_to(-forward, q.shape)
    length = np.maximum(np.sqrt((to ** 2).sum(1)), 1e-6)
    cos = np.einsum("ij,ij->i", nn, to) / length
    cos = np.where(both[ids], np.abs(cos), cos)
    s = s * np.maximum(light.incidence * (cos - 1) + 1, 0)
    hit = s > 1e-4
    ids, q, nn, s, cos = ids[hit], q[hit], nn[hit], s[hit], cos[hit]
    if not len(ids):
        return ids, np.zeros((0, 3))
    rgb = s[:, None] * colour
    if light.effect == PROJECTED:
        u, v = u[hit], v[hit]
        if light.cookie is not None:
            rgb = rgb * _sample(light.cookie, u, v)
        if light.shadow > 0:
            side = np.where(cos >= 0, 1.0, -1.0)[:, None]
            rgb = rgb * (1 - light.shadow * (1 - _shadow(light, occ, q + nn * side * BIAS, u, v, skip)))[:, None]
    return ids, rgb


_JOB: dict = {}


def full_speed() -> None:
    """Windows gives a process without a window only the slow cores. This one asks for all of them."""
    if os.name != "nt":
        return
    import ctypes  # noqa: PLC0415

    class State(ctypes.Structure):
        _fields_ = [("version", ctypes.c_ulong), ("control", ctypes.c_ulong), ("state", ctypes.c_ulong)]

    kernel = ctypes.WinDLL("kernel32")
    kernel.GetCurrentProcess.restype = ctypes.c_void_p
    kernel.SetProcessInformation.argtypes = (ctypes.c_void_p, ctypes.c_int, ctypes.c_void_p, ctypes.c_ulong)
    x = State(1, 1, 0)                                  # execution speed throttling: controlled by us, off
    kernel.SetProcessInformation(kernel.GetCurrentProcess(), 4, ctypes.byref(x), ctypes.sizeof(x))


def _start(occ, ignored, lights):
    full_speed()
    _JOB.update(occ=occ, ignored=ignored, lights=lights)


def _one(args):
    i, p, n, zone, both, owner = args
    return evaluate(_JOB["lights"][i], _JOB["occ"], p, n, zone, both, _JOB["ignored"], owner)


class Baker:
    """All lights of a map at any number of points, spread over a few processes."""

    def __init__(self, lights: List[Light], occ: Occluders, ignored: Dict[int, np.ndarray], jobs: int):
        full_speed()
        self.lights = lights
        self.pool = ProcessPoolExecutor(max(1, min(jobs, os.cpu_count() or 1)), initializer=_start,
                                        initargs=(occ, ignored, lights))

    def __call__(self, p, n, zone, both, owner) -> np.ndarray:
        out = np.zeros((len(p), 3), np.float64)
        if not len(p):
            return out
        jobs, picks = [], []
        for i, x in enumerate(self.lights):             # send each light only the points near it
            r = x.reach * 1.01 + math.hypot(x.width, x.height) if x.effect == PROJECTED else x.radius
            ok = (np.abs(p - x.location) < r).all(1)
            if x.zones is not None:
                ok &= np.isin(zone, x.zones)
            k = np.nonzero(ok)[0]
            if len(k):
                picks.append(k)
                jobs.append(self.pool.submit(_one, (i, p[k], n[k], zone[k], both[k], owner[k])))
        for k, j in zip(picks, jobs):
            ids, rgb = j.result()
            np.add.at(out, k[ids], rgb)
        return out

    def close(self) -> None:
        self.pool.shutdown()
