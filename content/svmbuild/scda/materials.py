"""Double Agent materials as the client's: one colour picture and a few flags for each.

The original adds `diffuse * light + diffuse * mask * Multiplier` in light units and tone maps the sum (lighting.py). A
glowing material therefore gets its glow tone mapped into a picture of its own. Colour (`Coloring`) and the second
texture of an Evolved material are blended into the picture with the modes their script names. Environment maps, normal
maps and animated texture coordinates are not carried over.
"""

from __future__ import annotations

import io
import re
import shutil
import subprocess
import tempfile
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Dict, List, Optional, Tuple

import numpy as np
from PIL import Image

from ..sources.typedprops import Ref

MAX_SIDE = 1024
# Double Agent's ESurfaceType, in order, as Chaos Theory's numbers. Where no kind matches, the nearest sound is used.
SURFACES = [5, 14, 17, 16, 20, 21, 1, 7, 8, 18, 15, 12, 19, 0, 4, 22, 4, 6, 0, 25, 14, 0, 9, 1, 5, 0, 1, 1, 12, 12, 26]
COPY, ALPHA, ADD, BRIGHTEN = range(4)
ENVIRONMENT = (8, 9, 10, 11)                 # texture coordinate sources that are not a UV set


@dataclass
class Look:
    key: str                                 # glTF material name
    source: str
    texture: Optional[str] = None            # file name under textures/
    masked: bool = False
    translucent: bool = False
    additive: bool = False
    two_sided: bool = False
    unlit: bool = False
    shift: Tuple[float, float] = (0.0, 0.0)     # of the picture, after its scale
    glow: Optional[str] = None
    glow_mask: Optional[str] = None
    surface: int = 0
    size: Tuple[int, int] = (256, 256)       # original texture size: BSP texture coordinates need it
    albedo: float = 0.4                      # mean brightness
    opacity: float = 1.0                     # mean share of light it stops
    uv: Tuple[float, float] = (1.0, 1.0)     # static scale
    uv_set: int = 0
    light_through: bool = False
    hidden: bool = False


def _lum(a: np.ndarray) -> np.ndarray:
    return a[..., 0] * 0.3 + a[..., 1] * 0.59 + a[..., 2] * 0.11


def _blend(mode: int, a: np.ndarray, b: np.ndarray, t: np.ndarray) -> np.ndarray:
    """EvolvedModernMaterial.EDiffuseTexBlend: MUL ADD SUB DIFF DARKEN LIGHTEN SCREEN NORMAL."""
    r = [lambda: a * b, lambda: a + b, lambda: a - b, lambda: abs(a - b), lambda: np.minimum(a, b),
         lambda: np.maximum(a, b), lambda: 1 - (1 - a) * (1 - b), lambda: b][mode if 0 <= mode < 8 else 7]()
    return np.clip(a + (r - a) * t, 0, 1)


class Materials:
    def __init__(self, install, tone):
        """tone: light in original units -> shown brightness (lighting.Tone)."""
        self.install, self.tone = install, tone
        self.looks: Dict[str, Look] = {}
        self.files: Dict[str, bytes] = {}
        self._images: Dict[str, Optional[np.ndarray]] = {}
        self._sizes: Dict[str, Tuple[int, int]] = {}
        self.missing: List[str] = []
        self.pending: List[tuple] = []
        self.copies: List[tuple] = []

    # -- textures ------------------------------------------------------------------------------

    def image(self, path: Optional[str]) -> Optional[np.ndarray]:
        """RGBA as float32 0..1, at most MAX_SIDE wide."""
        if not path:
            return None
        key = path.lower()
        if key not in self._images:
            from scctpkg.texture import read_texture  # noqa: PLC0415
            arr = None
            hit = self.install.find(path)
            if hit is not None and hit[1].class_name.endswith("Texture"):
                try:
                    t = read_texture(*hit)
                    if t.image is None and hit[1].class_name == "MovieTexture":
                        t.image = self._film(*hit)
                    if t.image is not None:
                        self._sizes[key] = (int(t.props.get("USize", t.width)), int(t.props.get("VSize", t.height)))
                        im = t.image
                        if max(im.size) > MAX_SIDE:
                            k = MAX_SIDE / max(im.size)
                            im = im.resize((max(1, round(im.width * k)), max(1, round(im.height * k))), Image.BOX)
                        arr = np.asarray(im, np.float32) / 255.0
                except (ValueError, OSError):
                    arr = None
            if arr is None:
                self.missing.append(path)
            self._images[key] = arr
        return self._images[key]

    @staticmethod
    def _film(pkg, export) -> Image.Image:
        """One picture of a Bink film, with ffmpeg if it is installed, else the dark blue of an idle screen."""
        data = pkg.data[export.offset:export.offset + export.size]
        i = data.find(b"BIK")
        exe = shutil.which("ffmpeg")
        if exe and i >= 0:
            with tempfile.TemporaryDirectory() as d:
                f = Path(d) / "film.bik"
                f.write_bytes(data[i:])
                subprocess.run([exe, "-v", "quiet", "-ss", "1", "-i", str(f), "-frames:v", "1", str(f) + ".png"],
                               stdin=subprocess.DEVNULL, check=False)
                if Path(str(f) + ".png").is_file():
                    with Image.open(str(f) + ".png") as im:
                        return im.convert("RGBA")
        return Image.new("RGBA", (4, 4), (10, 24, 48, 255))

    def _shine(self, light: np.ndarray) -> np.ndarray:
        """Tone mapped glow. Per channel, as the original does it, strong colours end up white, and only its coloured
        halo tells them apart. The client's halo is plainer, so half of the hue is kept here."""
        top = np.maximum(light.max(-1, keepdims=True), 1e-6)
        return (self.tone(light) + self.tone(top) * light / top) / 2

    def _save(self, name: str, arr: np.ndarray) -> str:
        name = re.sub(r"[^A-Za-z0-9_]+", "_", name) + ".png"
        if name not in self.files:
            a = (np.clip(arr, 0, 1) * 255 + 0.5).astype(np.uint8)
            opaque = a.shape[2] == 4 and bool((a[..., 3] == 255).all())
            buf = io.BytesIO()
            Image.fromarray(a[..., :3] if opaque else a).save(buf, "PNG", compress_level=6)
            self.files[name] = buf.getvalue()
        return "textures/" + name

    # -- materials -----------------------------------------------------------------------------

    @staticmethod
    def _slot(p: Dict[str, Any], name: str) -> Tuple[Optional[str], int]:
        s = p.get(name)
        if isinstance(s, dict):
            t = s.get("TwoDTexture")
            return (t.path or None) if isinstance(t, Ref) else None, int(s.get("CoordinatesIndex", 0))
        return ((s.path or None) if isinstance(s, Ref) else None), 0

    def _coordinates(self, p: Dict[str, Any], index: int) -> Tuple[int, Tuple[float, float]]:
        """(source, static scale) of a texture coordinate slot. A transform's scale is the size of the picture, so the
        coordinates are divided by it: USS Wisdom's level signs pick one quarter of their sheet with a scale of 2."""
        slots = p.get("Texture2DCoordinates") or []
        if index >= len(slots):
            return 0, (1.0, 1.0)
        s = slots[index]
        u = v = 1.0
        for t in s.get("Transformations") or []:
            cls, q = self.install.props(t.path if isinstance(t, Ref) else None)
            if "Scale2D" in cls:
                u /= float(q.get("UScale", 1.0) if not isinstance(q.get("UScale"), dict) else 1.0)
                v /= float(q.get("VScale", 1.0) if not isinstance(q.get("VScale"), dict) else 1.0)
        return int(s.get("Source", 0)), (u, v)

    def _fit(self, img: Optional[np.ndarray], shape) -> Optional[np.ndarray]:
        if img is None or img.shape[:2] == tuple(shape[:2]):
            return img
        im = Image.fromarray((img * 255 + 0.5).astype(np.uint8), "RGBA").resize((shape[1], shape[0]), Image.BILINEAR)
        return np.asarray(im, np.float32) / 255.0

    def decal(self, a) -> Optional[Look]:
        """What a SpecialDecalActor paints: its picture in its own colour, strength and scale."""
        path = getattr(a.get("DiffuseAndMask"), "path", None)
        if not path:
            return None
        c = a.get("DiffuseColor") or {}
        tint = tuple(int(c.get(k, 255)) for k in "RGB") + (int(a.get("AlphaMultiplier", 255)),)
        scale, shift = np.ones(2), np.zeros(2)
        for t in a.get("TexCoordsTransformations") or []:
            cls, q = self.install.props(t.path if isinstance(t, Ref) else None)
            if "Scale2D" in cls:
                still = lambda n, d: d if isinstance(q.get(n), dict) else float(q.get(n, d))  # noqa: E731,B023
                by = np.array([still("UScale", 1.0), still("VScale", 1.0)])
                scale, shift = scale / by, shift / by + [still("UOffset", 0.0), still("VOffset", 0.0)]
        return self.look(path, tint + tuple(scale.tolist()) + tuple(shift.tolist()))

    def look(self, path: Optional[str], decal: Optional[tuple] = None) -> Look:
        """decal: red, green, blue and strength of 255, then the picture's scale and shift."""
        key = (path or "None") + ("|decal" + repr(decal) if decal else "")
        hit = self.looks.get(key.lower())
        if hit is None:
            hit = self.looks[key.lower()] = self._build(path or "None", decal)
        return hit

    def _build(self, path: str, decal) -> Look:
        k = Look(path + ("__decal_" + "_".join(f"{x:g}" for x in decal) if decal else ""), path)
        cls, p = self.install.props(path)
        if decal:
            cls, p = "Texture", {}
        full = self.install.classes.find("Engine." + cls)
        get = lambda n, d=None: p.get(n, self.install.classes.default(full, n, d) if full else d)  # noqa: E731
        k.surface = self._surface(p.get("VisualSurfaceType"))
        k.two_sided = bool(p.get("TwoSided") or p.get("bTwoSided"))
        k.light_through = float(p.get("LightThroughCoeff") or 0) > 0
        glow = None                                     # original light units per texel, RGB
        img = None
        if cls.endswith("ModernMaterial"):
            if cls == "MultiBasicModernMaterial":
                b = self.look(p["Basic_1"].path if isinstance(p.get("Basic_1"), Ref) else None)
                return self._copy(k, b)
            tex, ci = self._slot(p, "Texture")
            src, k.uv = self._coordinates(p, ci)
            if src in ENVIRONMENT:
                tex, src = None, 0
            t2, c2 = self._slot(p, "Texture2")
            src2, uv2 = self._coordinates(p, c2) if t2 else (0, (1.0, 1.0))
            if tex is None and t2 and src2 not in ENVIRONMENT:
                tex, src, k.uv, t2 = t2, src2, uv2, None
            k.uv_set = src if src < 8 else 0
            img = self.image(tex)
            if img is None:
                img = np.ones((4, 4, 4), np.float32)
            else:
                k.size = self._sizes[tex.lower()]
            img = img.copy()
            if t2 and src2 not in ENVIRONMENT:
                over = self.image(t2)
                if over is not None:
                    t = np.full(img.shape[:2] + (1,), float(get("Texture2_BlendAmount", 0.5)), np.float32)
                    if uv2 == k.uv and src2 == src:
                        over = self._fit(over, img.shape)[..., :3]
                    else:                               # another scale: only its mean colour can go into the picture
                        over = np.broadcast_to(over[..., :3].mean((0, 1)), img.shape[:2] + (3,))
                    m = self._fit(self.image(self._slot(p, "Texture2_Mask")[0]), img.shape)
                    if m is not None:
                        t = t * m[..., 3:4] if m[..., 3].min() < 1 else t * m[..., :1]
                    img[..., :3] = _blend(int(get("Texture2_Blend", 0)), img[..., :3], over, t)
            c = get("Coloring") or {}
            img[..., :3] *= np.array([c.get("R", 255), c.get("G", 255), c.get("B", 255)], np.float32) / 255.0
            code = int(get("BlendingCode", COPY) or COPY)
            k.masked = bool(p.get("AlphaTest"))
            k.translucent = code != COPY and not k.masked
            k.additive = code in (ADD, BRIGHTEN) and not k.masked
            if k.translucent:
                img[..., 3] *= float(get("_Alpha", 1.0) or 1.0)
            if "Emissive" in cls:
                mul = float(get("Multiplier", 1000.0))
                m = self._fit(self.image(self._slot(p, "Multiplier_Mask")[0]), img.shape)
                # E_FROM_TEX_ALPHA, _RED, _GREEN, _BLUE
                g = np.ones(img.shape[:2], np.float32) if m is None else \
                    m[..., (3, 0, 1, 2)[int(get("Multiplier_Mask_Canal", 1))]]
                glow = (img[..., :3] * g[..., None] * mul, g if m is not None else None, mul)
        elif cls in ("Shader", "FinalBlend", "Combiner", "LitSpecularMaterial"):
            inner = {"Shader": "Diffuse", "LitSpecularMaterial": "Diffuse", "FinalBlend": "Material",
                     "Combiner": "Material1"}[cls]
            r = p.get(inner) or p.get("SelfIllumination")
            self._copy(k, self.look(r.path if isinstance(r, Ref) else None))
            mode = int(p.get("OutputBlending", 0) or 0) if cls == "Shader" else 0
            fb = int(p.get("FrameBufferBlending", 0) or 0) if cls == "FinalBlend" else 0
            k.masked = k.masked or mode == 1
            k.additive = mode in (3, 5) or fb in (4, 6)
            k.translucent = k.additive or fb in (2, 3) or bool(isinstance(p.get("Opacity"), Ref) and p["Opacity"].path)
            k.unlit = isinstance(p.get("SelfIllumination"), Ref) and bool(p["SelfIllumination"].path)
            k.hidden = mode == 4 or fb == 7
            return k
        else:                                           # a texture used directly, or nothing
            img = self.image(path if path != "None" else None)
            if img is None:
                img = np.full((4, 4, 4), 0.5, np.float32)
                img[..., 3] = 1
                k.hidden = path == "None"
            else:
                k.size = self._sizes[path.lower()]
            k.masked = bool(p.get("bMasked"))
            k.translucent = bool(decal) or (bool(p.get("bAlphaTexture")) and not k.masked)
            img = img.copy()
            if decal:
                img *= np.array(decal[:4], np.float32) / 255
                k.uv, k.shift = decal[4:6], decal[6:8]
        if not (k.masked or k.translucent):
            img[..., 3] = 1                             # the alpha of an opaque texture is its shine mask
        a = img[..., 3]
        weight = np.maximum(a, 1e-3)
        k.albedo = float(np.clip((_lum(img) * weight).sum() / weight.sum(), 0.04, 1.0))
        k.opacity = float((a >= 0.5).mean()) if k.masked else 0.0 if k.additive else float(a.mean()) if k.translucent \
            else 1.0
        if glow is not None:
            light, mask, mul = glow
            if mask is None:
                k.unlit = True                          # it shines everywhere: light on it does not matter
            self.pending.append((k, img, light, mask, mul))
        else:
            k.texture = self._save(k.key, img)
        return k

    def finish(self) -> None:
        """Write the glowing materials, once the map's exposure is known."""
        for k, img, light, mask, mul in self.pending:
            if mask is None:
                img[..., :3] = self._shine(light)
            else:
                share = np.clip(mask * mul / (mask * mul + self.tone.adapted), 0, 1)
                k.glow = self._save(k.key + "__glow", np.dstack([self._shine(light), np.ones(mask.shape, np.float32)]))
                k.glow_mask = self._save(k.key + "__glowmask", np.dstack([share] * 4))
            k.texture = self._save(k.key, img)
        self.pending = []
        for k, b in self.copies:                        # in the order they were made: a copy of a copy works
            k.texture, k.glow, k.glow_mask = b.texture, b.glow, b.glow_mask

    def _copy(self, k: Look, b: Look) -> Look:
        self.copies.append((k, b))
        for n in ("texture", "masked", "translucent", "additive", "unlit", "glow", "glow_mask", "size", "albedo",
                  "opacity", "uv", "uv_set", "light_through", "hidden"):
            setattr(k, n, getattr(b, n))
        k.two_sided = k.two_sided or b.two_sided
        k.surface = k.surface or b.surface
        return k

    @staticmethod
    def _surface(v: Any) -> int:
        return SURFACES[int(v)] if isinstance(v, (int, float)) and 0 <= int(v) < len(SURFACES) else 5

    # -- documents -----------------------------------------------------------------------------

    def document(self, used: List[Look]) -> dict:
        mats, extra = {}, []
        for i, k in enumerate(sorted(used, key=lambda x: x.key.lower())):
            f = {"masked": k.masked, "texture": k.texture, "translucent": k.translucent, "two_sided": k.two_sided,
                 "unlit": k.unlit}
            if k.glow:
                f["self_illum"], f["self_illum_mask"] = k.glow, k.glow_mask
            mats[k.key] = {"index": i, "flags": f, "source": k.source}
            if k.additive:
                extra.append({"key": k.key, "name": k.key, "texture": k.texture})
        return {"materials": mats, "graph": {}, "gameplay": {k.source: {"SurfaceType": k.surface} for k in used},
                "additive": extra, "modulate": [], "lightmapped": [], "vertexLitMeshes": [],
                "authoredColorMeshes": []}
