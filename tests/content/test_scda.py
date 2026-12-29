"""Double Agent converter: the parts that work without the game's files."""

import numpy as np
import pytest

from svmbuild.scda import lighting as L
from svmbuild.scda import objectives
from svmbuild.scda.build import Builder, _outward
from svmbuild.scda.places import Columns, crawl_spaces, CROUCH, stands, USE_HEIGHT
from svmbuild.svmap import derive_mission_tree
from svmbuild.writers import collision as C


def spot(**kw):
    x = dict(name="Light1", effect=L.PROJECTED, location=np.array([0.0, 0, 300]),
             axes=np.array([[0.0, 0, -1], [0, 1, 0], [1, 0, 0]]), colour=np.array([10.0, 10, 10]), near=0.0, full=0.0,
             radius=0.0, cos_in=1.0, cos_out=0.0, incidence=1.0, zones=None, shadow=1.0, ratio=0.0, reach=600.0,
             width=300.0, height=300.0)
    x.update(kw)
    return L.Light(**x)


def lit(light, points, occluders=None):
    p = np.array(points, float)
    k = len(p)
    occ = occluders or L.Occluders(np.zeros((0, 3, 3)), np.zeros(0), np.zeros(0, int))
    ids, rgb = L.evaluate(light, occ, p, np.tile([0.0, 0, 1], (k, 1)), np.zeros(k, int), np.zeros(k, bool), {},
                          np.full(k, 1))
    out = np.zeros(k)
    out[ids] = rgb[:, 0]
    return out


def test_a_projected_spot_lights_its_square_only():
    a = lit(spot(), [(0, 0, 0), (140, 140, 0), (200, 0, 0), (0, 0, 400)])
    assert a[0] > 4 and a[1] > 0 and a[2] == 0 and a[3] == 0


def test_a_triangle_between_light_and_floor_casts_a_shadow():
    tri = np.array([[[-50.0, -50, 100], [50, -50, 100], [-50, 50, 100]]])
    occ = L.Occluders(tri, np.array([1.0]), np.array([0]))
    a = lit(spot(), [(-20, -20, 0), (120, 120, 0)], occ)
    assert a[0] == 0 and a[1] > 0
    half = lit(spot(), [(-20, -20, 0)], L.Occluders(tri, np.array([0.5]), np.array([0])))
    assert half[0] == pytest.approx(lit(spot(), [(-20, -20, 0)])[0] / 2)


def test_point_lights_fade_in_a_straight_line():
    o = spot(effect=L.OMNI, full=100.0, radius=500.0, incidence=0.0)
    assert lit(o, [(0, 0, 250), (0, 0, 0)]) == pytest.approx([10.0, 5.0])


def test_tone_is_black_at_none_and_white_at_the_original_limit():
    t = L.Tone(6.0)
    assert t(np.array([0.0]))[0] == 0
    assert t(np.array([L.WHITE / t.k]))[0] == pytest.approx(1.0)


def _box(d, lo, hi):
    lo, hi = np.array(lo, float), np.array(hi, float)
    p = np.array([[x, y, z] for x in (lo[0], hi[0]) for y in (lo[1], hi[1]) for z in (lo[2], hi[2])])
    t = _outward(p, np.array([(0, 1, 3), (0, 3, 2), (4, 7, 5), (4, 6, 7), (0, 5, 1), (0, 4, 5), (2, 3, 7), (2, 7, 6),
                              (0, 2, 6), (0, 6, 4), (1, 5, 7), (1, 7, 3)]))
    v, c = len(d.verts), len(d.colliders)
    d.verts += [tuple(x) for x in p]
    d.tris += [(int(a) + v, int(b) + v, int(e) + v, c, 0) for a, b, e in t]
    d.colliders.append(C.Collider(kind=0, flags=63, vert_start=v, vert_count=8, tri_start=len(d.tris) - 12, tri_count=12,
                                  aabb_min=tuple(lo), aabb_max=tuple(hi)))


def test_a_low_hole_in_a_wall_is_found_as_a_crawlspace():
    d = C.CollisionData(materials=[C.Material(0, 0, C.NONE)])
    _box(d, (-1000, -1000, -32), (1000, 1000, 0))
    _box(d, (-32, -1000, 0), (32, -64, 400))            # a wall with one opening, 128 wide and 80 high
    _box(d, (-32, 64, 0), (32, 1000, 400))
    _box(d, (-32, -64, 80), (32, 64, 400))
    start = {"class": "Engine.PlayerStart", "id": "PlayerStart0", "props": {"Location": {"X": 300, "Y": 0, "Z": 80}}}
    m = Columns([start], C.write_collision(d), [])
    found = crawl_spaces(m, m.free >= CROUCH)
    assert len(found) == 1
    s = found[0]
    assert s["yaw"] == 0 and s["height"] == 80 and abs(s["at"][0]) <= 12 and abs(s["at"][1]) <= 20
    assert 64 <= s["length"] <= 96 and 80 <= s["width"] <= 128


def test_a_terminal_in_a_machine_moves_to_where_its_user_can_stand():
    """Its spot lies in a box 200 units wide, 64 units before the trigger there is no room."""
    d = C.CollisionData(materials=[C.Material(0, 0, C.NONE)])
    _box(d, (-1000, -1000, -32), (1000, 1000, 0))
    _box(d, (-100, -100, 0), (100, 100, 200))
    start = {"class": "Engine.PlayerStart", "props": {"Location": {"X": 600.0, "Y": 0.0, "Z": 80.0}, "TeamNumber": 0}}
    t = {"class": "SBase.SComputerObjectiveTrigger", "props": {
        "TriggerName": "Desk", "Location": {"X": 70.0, "Y": 0.0, "Z": 4.0}, "Rotation": {"Pitch": 0, "Yaw": 0, "Roll": 0}}}
    m = Columns([start, t], C.write_collision(d), [])
    assert stands(m) == []
    at = t["props"]["Location"]
    assert at["X"] + 64 > 135 and abs(at["Y"]) < 17 and at["Z"] == pytest.approx(USE_HEIGHT, abs=3)
    t["props"]["Location"]["Z"] = 900.0
    assert stands(m) == ["Desk"]


def test_disks_hang_on_the_mission_itself(monkeypatch):
    """The game counts and activates a Disk Hunt mission's own triggers, never those of an objective below it."""
    class World:
        def zone_of(self, _):
            return [0]

    class Source:
        world, zones, title = World(), [], "Test"

        def of(self, _):
            return []

    monkeypatch.setattr(objectives, "zone_names", lambda src: [])
    out = []
    objectives.add_objectives(Source(), {"disks": [[0, 0, 8], [500, 0, 8]]},
                              lambda i, c, export=None, **props: out.append({"id": i, "class": c, "props": props}))
    level = {"id": "LevelInfo0", "class": "Engine.LevelInfo"}
    mission, = derive_mission_tree({"formatVersion": "1.1.0", "levelInfo": level, "actors": out})
    assert mission["gameMode"] == 4 and mission["triggers"] == ["SDisk0", "SDisk1"] and not mission["objectives"]


def test_a_door_opens_by_its_own_measure():
    class Door:
        rotation = (0, 16384, 0)

        def get(self, name, default=None):
            return 1.28
    assert Builder._door_travel(None, Door()) == pytest.approx([0, 128, 0], abs=1e-6)
