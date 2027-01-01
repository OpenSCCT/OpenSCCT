#!/usr/bin/env python3
"""Makes the launcher's background film from the game (docs/LAUNCHER-DESIGN.md "Film").

    python tools/launcher-film/make_film.py WORK record --godot GODOT_CONSOLE_EXE --content STEAM_BUILD
    python tools/launcher-film/make_film.py WORK encode [--install]

record  flies through five maps with the moves of game/Scripts/UI/MenuFlights.cs and saves every frame as a 3840x2160
        PNG (6.4 GB). The map-pictures smoke draws them without a menu, a HUD or a player, one exact step of 1/30 s after
        the other, however long a frame takes. Build and import the game project first. Nothing makes a sound.
encode  scales down, cross-fades and encodes them, each map with a quality of its own (dark ones get more), and writes
        WORK/flight.ivf and WORK/flight.jpg. Needs ffmpeg with libsvtav1. --install copies both to where the launcher
        embeds them; tools/ci/asset-provenance.json then needs the film's new size and SHA-256.
"""

from __future__ import annotations

import argparse
import os
import re
import shutil
import struct
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
RATE, FRAMES, FADE, SIZE = 30, 180, 27, "1600:900"
SCENE = FRAMES - FADE
# Map, its flight, the part of it that is flown, and the encoder's quality (lower is better).
SCENES = [("FAC05", 0, 0.08, 0.745, 37), ("CLU04", 0, 0.0, 0.665, 34), ("MUS08", 1, 0.25, 0.915, 28),
          ("BNK11", 0, 0.14, 0.805, 32), ("AQU03", 0, 0.29, 0.955, 37)]
SCALE = f"scale={SIZE}:flags=lanczos+accurate_rnd+full_chroma_int"
# Every frame refers back only, so each takes the same time to decode. Two tiles let two threads share it.
ENCODER = "keyint=-1:pred-struct=1:enable-variance-boost=1:fast-decode=1:tile-columns=1:lp=4"
TAGS = ["-color_range", "tv", "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709"]


def flights() -> dict[str, list[list[float]]]:
    source = (ROOT / "game/Scripts/UI/MenuFlights.cs").read_text(encoding="utf-8")
    return {name: [[float(n) for n in re.findall(r"(-?[\d.]+)f", line)] for line in body.strip().splitlines()]
            for name, body in re.findall(r'\["(\w+)"\] =\s*\n\s*\[(.*?)\n        \],', source, re.S)}


def pose(flight: list[float], t: float) -> str:
    """X, Y, Z, yaw and pitch at t, as MenuFlight.At works them out."""
    yaw, turn, pitch = flight[6:9]
    eased = t * t * (3 - 2 * t) * 0.5 + t * 0.5
    values = [a + (b - a) * t for a, b in zip(flight[0:3], flight[3:6])] + [yaw + turn * eased, pitch]
    return "\t".join(f"{v:.5f}" for v in values)


def record(work: Path, godot: str, content: Path) -> None:
    table = flights()
    for name, which, start, end, _ in SCENES:
        # The smoke makes its shaders ready on the first eight views.
        steps = [(f"warm{i}", i / 7) for i in range(8)] + [(f"{i:04d}", i / (FRAMES - 1)) for i in range(FRAMES)]
        views = work / f"{name}.tsv"
        views.write_text("".join(f"{(content / 'svmap' / name).as_posix()}\t{step}\t{pose(table[name][which], start + (end - start) * t)}\n"
                                 for step, t in steps), encoding="utf-8")
        env = dict(os.environ, SVM_AUDIO_MUTE="1", SVM_CONTENT=str(content), SVM_PICTURES=str(views), SVM_PLAY_SHOTS=str(work / "raw"),
                   SVM_PICTURES_SIZE="3840x2160", SVM_PICTURES_FRAMES="1")
        subprocess.run([godot, "--path", str(ROOT / "game"), "--resolution", "320x180", "--position", "9000,6000", "--",
                        "--svm-smoke=map-pictures", "--svm-smoke-timeout=3000"], env=env, check=True)


def encode(work: Path, install: bool) -> None:
    ffmpeg = ["ffmpeg", "-v", "error", "-y"]
    inputs, graph = [], ""
    for i, scene in enumerate(SCENES):
        inputs += ["-framerate", str(RATE), "-i", str(work / "raw" / f"{scene[0]}-%04d.png")]
        # Half the size first, in 16 bits, so that the average of four pixels keeps the shades between two.
        graph += f"[{i}:v]format=gbrp16le,scale=1920:1080:flags=area+accurate_rnd+full_chroma_int,setpts=PTS-STARTPTS,split=3[a{i}][b{i}][c{i}];"
        graph += f"[a{i}]trim=end_frame={FADE},setpts=PTS-STARTPTS[in{i}];[b{i}]trim=start_frame={FADE}:end_frame={SCENE},setpts=PTS-STARTPTS[mid{i}];"
        graph += f"[c{i}]trim=start_frame={SCENE},setpts=PTS-STARTPTS[out{i}];"
    for i in range(len(SCENES)):
        # The last map fades into the first, so the film has no visible end.
        graph += f"[out{i}][in{(i + 1) % len(SCENES)}]blend=all_expr='A+(B-A)*(N+1)/{FADE + 1}'[fade{i}];"
    graph += "".join(f"[mid{i}][fade{i}]" for i in range(len(SCENES))) + f"concat=n={2 * len(SCENES)}:v=1,split[x][y];"
    graph += f"[x]{SCALE}:out_color_matrix=bt709:out_range=tv,format=yuv420p10le[film];[y]trim=end_frame=1,{SCALE},format=yuvj444p[still]"
    master = work / "master.mkv"
    subprocess.run([*ffmpeg, *inputs, "-filter_complex", graph, "-map", "[film]", *TAGS, "-c:v", "ffv1", "-level", "3", "-slices", "16", str(master),
                    "-map", "[still]", "-frames:v", "1", "-update", "1", "-q:v", "2", str(work / "flight.jpg")], check=True)
    running = []
    for i, scene in enumerate(SCENES):
        part = work / f"part{i}.ivf"
        running.append((part, subprocess.Popen([*ffmpeg, "-i", str(master), "-vf", f"trim=start_frame={i * SCENE}:end_frame={(i + 1) * SCENE},setpts=PTS-STARTPTS",
                                                *TAGS, "-c:v", "libsvtav1", "-preset", "2", "-crf", str(scene[4]), "-svtav1-params", ENCODER, str(part)])))
    frames, header = [], b""
    for part, process in running:
        if process.wait():
            raise SystemExit(f"{part.name} could not be encoded")
        data = part.read_bytes()
        header, at = header or data[:16], 32
        while at < len(data):
            size = struct.unpack_from("<I", data, at)[0]
            frames.append(data[at + 12:at + 12 + size])
            at += 12 + size
    with open(work / "flight.ivf", "wb") as film:
        film.write(header + struct.pack("<IIII", RATE, 1, len(frames), 0))
        for i, frame in enumerate(frames):
            film.write(struct.pack("<IQ", len(frame), i) + frame)
    print(f"{len(frames)} frames, {(work / 'flight.ivf').stat().st_size / 1e6:.1f} MB")
    if install:
        shutil.copy(work / "flight.ivf", ROOT / "src/OpenScct.Launcher.UI/Film/flight.ivf")
        shutil.copy(work / "flight.jpg", ROOT / "docs/images/launcher/flight.jpg")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("work", type=Path)
    parser.add_argument("step", choices=["record", "encode"])
    parser.add_argument("--godot")
    parser.add_argument("--content", type=Path)
    parser.add_argument("--install", action="store_true")
    args = parser.parse_args()
    args.work.mkdir(parents=True, exist_ok=True)
    if args.step == "encode":
        encode(args.work.resolve(), args.install)
    elif args.godot and args.content:
        record(args.work.resolve(), args.godot, args.content.resolve())
    else:
        parser.error("record needs --godot and --content")


if __name__ == "__main__":
    main()
