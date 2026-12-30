"""Double Agent converter: the parts that work without the game's files."""

from types import SimpleNamespace

import numpy as np
import pytest

from svmbuild.scda import lighting as L
from svmbuild.scda import objectives
from svmbuild.scda.fittings import rope, ROPE_RADIUS
from svmbuild.scda.formats import Body, body_shape
from svmbuild.scda.build import Builder, _flags, _outward, _shapes, EVERYTHING, in_openings, is_foliage, lift_rims, polygon_normal
from svmbuild.scda.materials import Materials
from svmbuild.scda.places import Columns, crawl_spaces, CROUCH, panel_spots, stands, USE_HEIGHT
from svmbuild.scda.source import Install
from svmbuild.sources.typedprops import Ref as TypedRef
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


def test_strong_light_leaves_a_surface_below_white():
    t, zone = L.Tone(6.0), np.zeros(1, int)
    for albedo in (0.15, 0.5, 0.85):
        assert t.factor(np.full((1, 3), 1e4), np.array([albedo]), zone)[0, 0] * albedo <= L.PEAK


def test_a_polygon_that_starts_with_three_corners_on_a_line_still_has_a_side():
    wall = np.array([[0.0, 0, 0], [50, 0, 0], [100, 0, 0], [100, 80, 0], [0, 80, 0]])
    assert np.allclose(np.cross(wall[1] - wall[0], wall[2] - wall[0]), 0)
    assert polygon_normal(wall)[2] > 0 > polygon_normal(wall[::-1])[2]


def test_a_decal_paints_in_its_own_colour_strength_and_scale(monkeypatch):
    m = Materials.__new__(Materials)
    asked = []
    monkeypatch.setattr(m, "look", lambda path, decal: asked.append((path, decal)))
    m.install = SimpleNamespace(props=lambda path: ("UVTransformScale2D", {"UScale": 2.0, "UOffset": 0.5}))
    m.decal({"DiffuseAndMask": SimpleNamespace(path="A.B"), "DiffuseColor": {"R": 1, "G": 2, "B": 3}, "AlphaMultiplier": 180,
             "TexCoordsTransformations": [TypedRef(1, "A.C", False, "A")]})
    m.decal({"DiffuseAndMask": SimpleNamespace(path="A.B")})
    assert asked == [("A.B", (1, 2, 3, 180, 0.5, 1.0, 0.5, 0.0)), ("A.B", (255, 255, 255, 255, 1.0, 1.0, 0.0, 0.0))]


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


def _panel(x, y, z, yaw=0):
    return {"class": "Svm.HackPanel", "id": "Panel", "props": {
        "Location": {"X": x, "Y": y, "Z": z}, "Rotation": {"Pitch": 0, "Yaw": yaw, "Roll": 0},
        "UseRelativeLocation": {"X": 47.0, "Y": 0.0, "Z": 0.0}}}


def test_a_panel_in_a_corner_is_used_from_beside_the_wall():
    """The game walks a spy to the very spot and waits for him, so none of it may lie in a wall."""
    d = C.CollisionData(materials=[C.Material(0, 0, C.NONE)])
    _box(d, (-1000, -1000, -32), (1000, 1000, 0))
    _box(d, (-32, -1000, 0), (0, 1000, 400))            # the panel's wall
    _box(d, (0, 26, 0), (300, 60, 400))                 # another, 26 beside the panel
    start = {"class": "Engine.PlayerStart", "props": {"Location": {"X": 600.0, "Y": 0.0, "Z": 80.0}, "TeamNumber": 0}}
    p = _panel(8.0, 0.0, 120.0)
    raw = C.write_collision(d)
    assert panel_spots(Columns([start, p], raw, []), raw) == []
    use = p["props"]["UseRelativeLocation"]
    assert use["X"] == 47.0 and use["Y"] == -10.0
    free = _panel(8.0, -400.0, 120.0)
    assert panel_spots(Columns([start, free], raw, []), raw) == []
    assert free["props"]["UseRelativeLocation"] == {"X": 47.0, "Y": 0.0, "Z": 0.0}
    high = _panel(8.0, 0.0, 900.0)
    assert panel_spots(Columns([start, high], raw, []), raw) == ["Panel"]


class Ref:
    def __init__(self, path):
        self.path = path


def _install(stops):
    x = Install.__new__(Install)
    x._through = {}
    table = {"Wall": ("Shader", {"MyPhysicsMaterial": Ref("Physics")}), "Physics": ("PhysicsMaterial", stops)}
    x.props = lambda path: table.get(path, ("", {}))
    return x


def test_physics_materials_say_what_passes():
    pawns = {"CollideGroups_BlockWhat": {"bBlockSpyAvatar": False, "bBlockMercAvatar": False}}
    assert _install(pawns).lets_through("Wall") == {"pawns"}
    one_side = {"CollideGroups_BlockWhat": {"bBlockSpyAvatar": False}}
    assert _install(one_side).lets_through("Wall") == frozenset()
    assert _install({}).lets_through("Wall") == frozenset()
    assert _install(pawns).lets_through(None) == frozenset()
    assert "blockPlayers" not in _flags({"pawns"}) and "blockZeroExtent" in _flags({"pawns"})
    assert "bulletGoesThrough" in _flags({"bullets"}) and "blockPlayers" in _flags({"bullets"})
    assert _flags({"pawns", "traces"}) == ()


class Thing:
    rotation = (0, 0, 0)

    def __init__(self, ident, at=(0.0, 0.0, 0.0), **props):
        self.id, self.export, self.mesh, self.location, self._p = ident, 0, None, at, props

    def get(self, name, default=None):
        return self._p.get(name, default)

    def apply(self, p):
        return np.asarray(p, float) + np.asarray(self.location)


def test_a_door_opens_for_mercenaries_and_for_who_hacks_its_panels():
    hears = [{"MsgName": "Hacked1"}]
    things = {"Door": [Thing("Door1", inHack=hears), Thing("Door2", (900.0, 0, 0))],
              "HackingPanel": [Thing("Panel1", outHacked=hears, hackingDuration=5), Thing("Panel2", outHacked=hears),
                               Thing("Panel3", outHacked=[{"MsgName": "Lights"}])],
              "PawnZDD": [Thing("Zone1", TeamIndex=0, outEntered=hears, DistancesXYZ={"X": 128.0, "Y": 64.0, "Z": 100.0})]}

    class Source:
        def of(self, kind):
            return things.get(kind, [])

        def actor(self, _):
            return None

    b = Builder.__new__(Builder)
    b.src, b.report, b.name = Source(), {}, "T"
    b._door_centre = lambda a: np.asarray(a.location, float)
    out = {}
    b._doors(lambda i, c, export=None, **p: out.__setitem__(i, (c, p)))
    assert {k for k, (c, _) in out.items() if c == "Svm.HackPanel"} == {"Panel1", "Panel2"}
    tag = out["Door1"][1]["Tag"]
    assert out["Panel1"][1]["Event"] == out["Panel2"][1]["Event"] == tag != out["Door2"][1]["Tag"]
    assert out["Panel1"][1]["iHackingTime"] == 5
    assert out["SPresenceTrigger_Door1"][1]["DetectedClass"] == {"$class": "SBase.SPAWNDEFENSE"}
    zone = [p for k, (_, p) in out.items() if "Zone1" in k]
    assert len(zone) == 2 and all(p["DetectedClass"] == {"$class": "SBase.SPawnAttaque"} and p["Event"] == tag for p in zone)
    assert b.report["doors"]["mercenaries only"] == ["Door2"]


def test_a_simple_shape_adds_to_the_drawn_floor():
    # A stair landing is drawn and nothing else; the undrawn ramp beside it is the simple shape and nothing else.
    drawn = dict(positions=np.zeros((3, 3)), normals=np.tile([0.0, 0, 1], (3, 1)), pp_tris=np.array([[0, 1, 2, 0]]))
    ramp = dict(hull_verts=np.zeros((3, 3)), hull_tris=np.array([[0, 1, 2, 0]]), hull_planes=np.array([[0.0, 0, 1, 0]]))
    nothing = dict(positions=np.zeros((0, 3)), normals=np.zeros((0, 3)), pp_tris=np.zeros((0, 4), int),
                   hull_verts=np.zeros((0, 3)), hull_tris=np.zeros((0, 4), int), hull_planes=np.zeros((0, 4)), bodies=[],
                   materials=["steps"])
    names = lambda exact=False, **parts: [x[0] for x in _shapes(SimpleNamespace(**(nothing | parts)), exact)]  # noqa: E731
    assert names(**drawn, **ramp) == ["perPoly", "simple"]
    assert names(**drawn) == ["perPoly"]
    assert names(**ramp) == ["simple"]
    assert names(exact=True, **drawn, **ramp) == ["perPoly"]
    assert names(exact=True, **ramp) == ["simple"]


def test_the_length_of_a_capsule_includes_its_round_ends():
    # A barrel of the ship, 127 high as drawn. None of the ten maps' capsules is shorter than its two ends together.
    barrel = Body("capsule", (-4.69, 40.48, 61.36, -0.5434, -0.4524, 0.4506, 0.545, 143.17, 41.25), -162)
    p, _ = body_shape(barrel)
    assert abs(p[:, 2].min() + 10.2) < 1 and abs(p[:, 2].max() - 132.9) < 1


def test_drawn_bars_leave_a_window_of_the_simple_shape_open():
    corners = np.array([[0, 0, 0], [0, 10, 0], [0, 0, 10], [0, 90, 0], [0, 99, 0], [0, 90, 10]], float)
    tris = np.array([[0, 1, 2], [3, 4, 5]])
    hole = [{"from": [-5, -5, -5], "to": [5, 20, 20]}]
    assert in_openings(corners, tris, hole).tolist() == [True, False]
    assert in_openings(corners, tris, []).tolist() == [False, False]


def test_a_mesh_can_carry_boxes_capsules_and_balls():
    # The ramp of the Red District's hall stairs: a flat box, turned to lie on the steps. It is drawn nowhere.
    ramp = Body("box", (-157.21, 479.89, 208.59, 22.32, 40.59, 164.35, -0.7071, 0.0, 0.7071, 0.0094), -55)
    pole = Body("capsule", (0, 0, 0, 0, 0, 0, 1, 100, 8), -1)
    ball = Body("ball", (1, 2, 3, 20), -2)
    for b, size in ((ramp, None), (pole, (16, 100, 16)), (ball, (40, 40, 40))):
        p, t = body_shape(b)
        t = _outward(p, t)
        used = np.unique(t)
        if size:
            assert np.allclose(np.ptp(p[used], 0), size, atol=0.5)
        volume = np.einsum("ij,ij->i", p[t[:, 0]], np.cross(p[t[:, 1]], p[t[:, 2]])).sum() / 6
        assert volume > 0
        edges = {(int(x[i]), int(x[(i + 1) % 3])) for x in t for i in range(3)}
        ends = {tuple(np.round(p[a], 3)) + tuple(np.round(p[b], 3)) for a, b in edges}
        assert all(e[3:] + e[:3] in ends for e in ends if e[3:] != e[:3])       # closed
    mesh = SimpleNamespace(positions=np.zeros((0, 3)), normals=np.zeros((0, 3)), pp_tris=np.zeros((0, 4), int),
                           hull_verts=np.zeros((0, 3)), hull_tris=np.zeros((0, 4), int), hull_planes=np.zeros((0, 4)),
                           bodies=[ramp, pole], materials=["wood"])
    (_, _, tris, _), = _shapes(mesh)
    assert set(tris[:, 3]) == {1, 2}        # their own materials stand behind the mesh's


@pytest.mark.parametrize("mesh, material, cut_out, foliage", [
    ("FRQ02_STM.Vegetation.FRQ02_Bnannie", "FRQ02_TXT.v.FRQ02_FeuilleBananie", True, True),
    ("FRQ02_STM.Vegetation.FRQ02_Bnannie", "FRQ02_TXT.v.FRQ02_TroncBananie", False, False),
    ("FRQ02_STM.Vegetation.FRQ02_Palm01", "FRQ02_TXT.v.FRQ02_Palm01_BM", True, True),
    ("FRQ02_STM.Vegetation.FRQ02_VerandaPlant04", "FRQ02_TXT.v.FRQ02_Plant06_BM", False, True),
    ("KIN01_STM.Trees.KIN01_Hedge01", "KIN01_TXT.v.Mat_KIN01_Bush", True, True),
    ("IND08_STM.Interior.plante01_IND04", "IND08_TXT.v.Mat_IND04_PotFleur", False, False),
    ("IND03_MixSTM.a.IND03_Plant_B", "IND03_TXT.v.Mat_IND03_Terre", False, False),
    ("FRQ02_STM.OutSide.FRQ02_FlowerBed01", "FRQ02_TXT.v.FRQ02_Grass01_BM", False, False),
    ("FRQ02_STM.Light.FRQ02_LampStreet01", "FRQ02_TXT.v.FRQ02_Gate01_BM", True, False),
    ("FRQ01_STM.Facade.frq01_EXT_desg_Bivy13", "FRQ_TXT.Vegetation.Mat_frq01_plywood00_D", False, True),
    ("FRQ01_STM.Bar.frq01_bar_claustra02", "FRQ_TXT.Vegetation.Mat_frq01_plywood00_D", False, False),
    ("BLW_Anne_STM.Detention_N.DET_Fac_grillageEntree", "BLW_TXT.v.Mat_BLW_barreaux_MM", True, False),
])
def test_leaves_stop_nothing_and_trunks_do(mesh, material, cut_out, foliage):
    assert is_foliage(mesh, material, cut_out) is foliage
    assert _flags(EVERYTHING) == ()


def test_climbing_surfaces_keep_their_mark_and_stay_solid():
    b = Builder.__new__(Builder)
    marks = {"T.Fence": {"bClimbable": True}, "T.Lierre_climb": {"bClimbable": 1, "AlphaTest": True},
             "T.Lierre": {"AlphaTest": True}, "T.Warp": {"bNoStickyCam": True}}
    b.install = SimpleNamespace(props=lambda p: ("", marks.get(p, {})), lets_through=lambda p: frozenset())
    assert b._holds("T.Fence") == ("climbable",)
    assert b._holds("T.Warp") == ("noStickyCam",)
    assert b._holds(None) == ()
    ivy = "FRQ02_STM.Vegetation.FRQ02_Lierre"
    assert b._through(ivy, "T.Lierre") == EVERYTHING
    assert b._through(ivy, "T.Lierre_climb") == frozenset()


def test_a_ceiling_rim_moves_and_the_rest_stays():
    poly = np.array([(0, 0, 100), (200, 0, 100), (200, 50, 100), (0, 50, 100)], float)
    out = lift_rims(poly, [{"from": [200, 0, 100], "to": [200, 50, 100], "by": [-20, 0, 15]}])
    assert out.tolist() == [[0, 0, 100], [180, 0, 115], [180, 50, 115], [0, 50, 100]]
    assert lift_rims(poly, []).tolist() == poly.tolist()


@pytest.mark.parametrize("end", [(300.0, 40.0, -80.0), (0.0, 0.0, 250.0)])
def test_a_rope_runs_between_its_ends_and_faces_outwards(end):
    a, b = np.array([10.0, 20.0, 30.0]), np.array([10.0, 20.0, 30.0]) + end
    pos, nrm, uv, tris = rope(a, b)
    along = (b - a) / np.linalg.norm(b - a)
    off = pos - a - ((pos - a) @ along)[:, None] * along
    assert np.allclose(np.linalg.norm(off, axis=1), ROPE_RADIUS)
    assert np.allclose(sorted({round(float(v), 3) for v in (pos - a) @ along}), [0, np.linalg.norm(b - a)], atol=1e-3)
    face = np.cross(pos[tris[:, 1]] - pos[tris[:, 0]], pos[tris[:, 2]] - pos[tris[:, 0]])
    assert (np.einsum("ij,ij->i", face, off[tris].mean(1)) > 0).all()
    assert len(uv) == len(nrm) == len(pos)
