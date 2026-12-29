"""python -m svmbuild.scda --install <SCDA-Online> --out <folder> [MAP ...]"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

from .. import validation
from .build import Builder
from .source import MAPS, Install

RECIPES = Path(__file__).parent / "recipes"


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(prog="svmbuild.scda", description="Convert Double Agent's versus maps to svmap packs.")
    ap.add_argument("maps", nargs="*", metavar="MAP", help=f"default: all of {', '.join(MAPS)}")
    ap.add_argument("--install", required=True, type=Path, help="Double Agent's SCDA-Online folder (only read)")
    ap.add_argument("--out", required=True, type=Path, help="folder that gets one folder per map")
    ap.add_argument("--jobs", type=int, default=10)
    ap.add_argument("--no-light", action="store_true", help="leave everything evenly lit: quick, for looking at places")
    ap.add_argument("--lit", type=Path, help="folder of earlier packs whose light and drawn files are kept. Only for changes "
                    "that leave what is drawn alone")
    a = ap.parse_args(argv)
    bad = [m for m in a.maps if m not in MAPS]
    if bad:
        ap.error(f"unknown map {', '.join(bad)}")
    install, failed = Install(a.install), 0
    for name in a.maps or MAPS:
        f = RECIPES / f"{name}.json"
        recipe = json.loads(f.read_text("utf-8")) if f.is_file() else {}
        report = Builder(install, name, a.jobs).build(a.out / name, recipe, not a.no_light, a.lit and a.lit / name)
        # The catalogue folder is not part of the manifest, here as in every other pack.
        problems = [p for p in validation.validate_svmap(a.out / name) if not str(p).startswith("catalog/")]
        report["problems"] = [str(p) for p in problems]
        failed += bool(problems)
        (a.out / f"{name}.report.json").write_text(json.dumps(report, indent=1, default=str) + "\n", "utf-8")
        print(f"{name}: {len(problems)} problems", *report["problems"][:10], sep="\n  ")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
