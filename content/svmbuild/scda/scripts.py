"""Class declarations and defaults of Double Agent's script packages (SCDA-Online/System/PC/*.u, version 275).

The records are Chaos Theory's (scctformats.classdefaults) with four differences, established from the files:

- a class stores a second name list after its hidden categories;
- a property stores a second name and a comment after its category, and a struct property ends with a list of names;
- token 0x23 in a class's own script (the replication conditions) takes one byte;
- references are the same paired compact indices.
"""

from __future__ import annotations

from functools import lru_cache
from pathlib import Path
from typing import Any, Dict, List, Optional

from ..sources.env import import_formats
from ..sources.typedprops import make_decoder

PACKAGES = ("Core", "Engine", "SC4Inventory", "SC4Ingredients", "SC4Specific", "SC4Menus", "SoftBody")


def _universe_class():
    cd = import_formats().classdefaults
    from scctpkg.properties import read_properties  # noqa: PLC0415

    class ScdaUniverse(cd.Universe):
        def field(self, pkg, e):
            key = (pkg.path.stem.lower(), e.index)
            f = self.fields.get(key)
            if f is not None:
                return f
            f = cd.Field(pkg, e, e.class_name)
            self.fields[key] = f
            r = pkg.export_reader(e)
            kind = e.class_name
            try:
                if kind != "Class":
                    read_properties(r)
                f.super_ref, f.next_ref = cd.read_field(r)
                if kind == "Class":
                    self._class(r, f.data)
                elif kind == "Struct":
                    self._struct(r, f.data)
                    f.data["defaults_offset"] = r.p
                elif kind in cd.PROPERTY_EXTRA:
                    self._property(r, kind, f.data)
                elif kind == "Enum":
                    f.data["names"] = [r.name() for _ in range(r.compact())]
                elif kind == "Const":
                    f.data["value"] = r.fstring()
                f.data["left"] = r.remaining() if kind not in ("Class", "Function", "State") else 0
            except Exception as ex:  # noqa: BLE001 - recorded, reported by the class database
                f.data["error"] = f"{type(ex).__name__}: {ex}"
                self.errors.append((e.full_name, f.data["error"]))
            return f

        @staticmethod
        def _struct(r, d: dict) -> None:
            d["script_text"] = r.compact()
            d["children"] = r.compact()
            d["friendly_name"] = r.name()
            d["cpp_text"] = r.compact()
            r.i32()
            r.i32()
            d["script_size"] = size = r.i32()
            walker = _Walker(r)
            walker.run(size)

        def _class(self, r, d: dict) -> None:
            self._struct(r, d)
            r.raw(8 + 8 + 2 + 4)            # probe mask, ignore mask, label table offset, state flags
            d["class_flags"] = r.u32()
            r.raw(16)
            d["dependencies"] = [(r.compact(), r.i32(), r.u32()) for _ in range(r.compact())]
            d["package_imports"] = [r.name() for _ in range(r.compact())]
            d["within"] = r.compact()
            d["config_name"] = r.name()
            d["hide_categories"] = [r.name() for _ in range(r.compact())]
            d["second_names"] = [r.name() for _ in range(r.compact())]
            d["defaults_offset"] = r.p

        @staticmethod
        def _property(r, kind: str, d: dict) -> None:
            d["array_dim"] = r.i32()
            d["flags"] = r.u32()
            d["category"] = r.name()
            r.name()                        # a second category name
            d["comment"] = r.fstring()
            for k in cd.PROPERTY_EXTRA[kind]:
                if k.startswith("#"):
                    d[k[1:]] = r.i32()
                else:
                    d[k] = r.compact()
            if kind == "StructProperty":
                d["member_names"] = [r.name() for _ in range(r.compact())]

    class _Walker(cd.ScriptWalker):
        def expr(self, depth: int = 0) -> int:
            if self.r.d[self.r.p] == 0x23:
                self.r.raw(2)
                self.mem += 2
                return 0x23
            return super().expr(depth)

    return cd, ScdaUniverse


class ScdaClasses:
    """Every class of the script packages, with effective defaults and a typed decoder for actors."""

    def __init__(self, online: Path):
        cd, universe = _universe_class()
        self.cd = cd
        self.universe = universe(Path(online) / "System" / "PC")
        self.decoder = make_decoder(self.universe)
        self.classes: Dict[str, dict] = {}
        for name in PACKAGES:
            pkg = self.universe.package(name)
            if pkg is None:
                raise FileNotFoundError(f"{name}.u not found under {self.universe.root}")
            for e in pkg.exports:
                if e.class_name == "Class":
                    f = self.universe.field(pkg, e)
                    rec = cd.class_record(self.universe, f, self.decoder)
                    rec["_field"] = f
                    self.classes[f.path] = rec
        memo: dict = {}
        self.effective = {p: cd.effective_defaults(self.universe, self.classes, p, memo) for p in self.classes}
        self._lower = {p.lower(): p for p in self.classes}
        self.errors = {p: r["error"] for p, r in self.classes.items() if "error" in r}

    def find(self, path: str) -> Optional[str]:
        return self._lower.get(path.lower())

    def chain(self, path: str) -> List[str]:
        out: List[str] = []
        p = self.find(path)
        while p and len(out) < 64:
            out.append(p)
            sup = self.classes[p].get("super")
            p = self.find(sup) if sup else None
        return out

    def is_a(self, path: str, base: str) -> bool:
        return base.lower() in (c.rsplit(".", 1)[-1].lower() for c in self.chain(path))

    def default(self, path: str, name: str, default: Any = None) -> Any:
        p = self.find(path)
        return self.effective.get(p, {}).get(name, default) if p else default

    def decode(self, pkg, e) -> dict:
        """The tagged properties of an export, typed by its class."""
        from scctpkg.package import PackageError  # noqa: PLC0415
        from scctpkg.properties import skip_state_frame  # noqa: PLC0415

        cls = self.find(f"{e.class_package}.{e.class_name}")
        if cls is None:
            raise PackageError(f"class {e.class_package}.{e.class_name} is not in the script packages")
        r = pkg.export_reader(e)
        skip_state_frame(r, e.flags)
        props = self.decoder.tagged(r, pkg, self.classes[cls]["_field"])
        return {"class": cls, "props": props, "left": r.remaining(), "reader": r}


@lru_cache(maxsize=2)
def scda_classes(online: str) -> ScdaClasses:
    return ScdaClasses(Path(online))
