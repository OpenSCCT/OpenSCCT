"""Godot writes a .uid file beside each script. One that is not committed marks every export as built from a changed tree."""
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]


def test_every_game_script_has_its_uid():
    files = set(subprocess.check_output(
        ["git", "ls-files", "--cached", "--others", "--exclude-standard", "game/Scripts"], cwd=ROOT, text=True).splitlines())
    scripts = {f for f in files if f.endswith(".cs")}
    assert scripts
    assert sorted(f for f in scripts if f + ".uid" not in files) == []


def test_uids_are_unique():
    seen = {}
    for path in (ROOT / "game" / "Scripts").rglob("*.cs.uid"):
        uid = path.read_text().strip()
        assert uid.startswith("uid://")
        assert uid not in seen, f"{path} and {seen[uid]} share {uid}"
        seen[uid] = path
