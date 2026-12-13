"""Belt-item concepts for Plasma (pl) and the Tungsten Wall (W|) (2026-12-06). Runs INSIDE Blender.

    exec(open(r"<repo>/scripts/physics_energy/mockup_plasma_wall.py").read())   # via the Blender MCP

Both are Components with no 3D belt look yet (they show icon tiles). Same energy-construct language as
mockup_particles.py: glows, sparks, rims and threads in the belt palette (BeltItemVisuals.cs).

Plasma: hydrogen with its electrons stripped off. Not a single particle: bare protons and free electrons mixed but
unbound. Hydrogen plasma glows pink (the H-alpha line, 656 nm: why emission nebulae are pink), so that is its hue.
  A  pink soup     a soft H-alpha haze; violet proton motes drift, teal electron sparks dart with short streaks
  B  filaments     a plasma-globe ball: magenta filaments from a hot core out to a rim, protons caught in it
  C  pinch torus   a tiny confinement ring: protons one way, electrons the other, a pink glow band between

Tungsten Wall: a plasma-facing tile of Tungsten on a Molybdenum backing, as in real reactor walls.
  A  hot tile      a 3x3 tiled face of silver light, white-hot at the centre, a cooler steel-blue backing offset behind
  B  struck tile   tile face with pink plasma sparks striking it and an orange heat bloom where they land
  C  bcc crystal   Tungsten's real lattice (body-centred cubic): 8 corner atoms + 1 centre, one face glowing hot
Renders go to scripts/physics_energy/renders/ (gitignored).
"""
import math
import pathlib
import random
import zlib

import bpy
from mathutils import Vector

try:
    HERE = pathlib.Path(__file__).resolve().parent
except NameError:
    HERE = pathlib.Path(r"E:\Programming\unity\mobile-idle-builder\scripts\physics_energy")

_p = {"__name__": "particles", "PARTICLES_NO_AUTORUN": True}
exec(open(HERE / "mockup_particles.py").read(), _p)
_f = _p["_f"]
_f["SCENE"] = "PlasmaWallConcepts"
C, orb, path, ring, basis, Batch, glow_mat, CUP = (_p[k] for k in
                                                     ("C", "orb", "path", "ring", "basis", "Batch", "glow_mat", "CUP"))
VIEW, TAU = _p["VIEW"], _p["TAU"]
PROTON, ELECTRON, ELECTRON_CORE = _p["PROTON"], _p["ELECTRON"], _p["ELECTRON_CORE"]

H_ALPHA = "#FF4FA3"        # hydrogen's red-pink emission
H_ALPHA_SOFT = "#FF9BCB"
TUNGSTEN = "#D9E2EC"       # silver-white
MOLY = "#7F9CC4"           # steel blue backing
HOT = "#FF8A3D"
WHITE_HOT = "#FFE6B8"

U, V = basis(VIEW)         # in-view axes (right, up as the camera sees them)


def in_view(x, y, depth=0.0):
    """A point x right / y up in the view plane, depth towards the camera."""
    return U * x + V * y + VIEW.normalized() * depth


# ---------------------------------------------------------------- plasma
def plasma_a(b, rng):
    b.card((0, 0, 0), 0.40, C(H_ALPHA, 0.05, 0.30), side=(1, 0, 0), up=CUP)
    b.card((0, 0, 0), 0.22, C(H_ALPHA_SOFT, 0.15, 0.30), side=(1, 0, 0), up=CUP)
    for k in range(4):                                   # protons: slow, round
        a, r = k * TAU / 4 + rng.uniform(-0.4, 0.4), rng.uniform(0.04, 0.11)
        orb(b, in_view(r * math.cos(a), r * math.sin(a)), 0.026, PROTON, h=0.5, halo=2.2)
    for k in range(6):                                   # electrons: fast, streaked
        a, r = rng.uniform(0, TAU), rng.uniform(0.05, 0.14)
        p = in_view(r * math.cos(a), r * math.sin(a))
        d = in_view(-math.sin(a), math.cos(a)) * rng.choice((-1, 1))
        path(b, [p - d * 0.06, p], 0.012, ELECTRON, 0.1, 0.6, 0.05, 0.9, taper=False)
        orb(b, p, 0.012, ELECTRON_CORE, h=0.6, halo=2.4)


def plasma_b(b, rng):
    b.card((0, 0, 0), 0.36, C(H_ALPHA, 0.05, 0.22), side=(1, 0, 0), up=CUP)
    ring(b, (0, 0, 0), 0.14, VIEW, H_ALPHA_SOFT, 0.012, 0.2, 0.45)
    for k in range(7):                                   # filaments, core to rim, jagged
        a0 = k * TAU / 7 + rng.uniform(-0.3, 0.3)
        pts = []
        for j in range(10):
            s = j / 9
            a = a0 + 0.5 * math.sin(s * 5 + k)
            r = 0.02 + 0.12 * s
            pts.append(in_view(r * math.cos(a), r * math.sin(a), 0.01))
        path(b, pts, 0.014, H_ALPHA, 0.6, 0.2, 0.95, 0.4)
    orb(b, (0, 0, 0), 0.04, "#FFFFFF", h=0.2, halo=3.0)
    for k in range(3):
        a = rng.uniform(0, TAU)
        orb(b, in_view(0.09 * math.cos(a), 0.09 * math.sin(a), 0.01), 0.02, PROTON, h=0.5, halo=2.0)


def plasma_c(b, rng):
    R = 0.115
    ring(b, (0, 0, 0), R, VIEW, H_ALPHA, 0.06, 0.1, 0.35)          # the pink band
    ring(b, (0, 0, 0), R, VIEW, H_ALPHA_SOFT, 0.018, 0.4, 0.8)
    for k in range(3):                                              # protons clockwise
        a = k * TAU / 3
        orb(b, in_view((R - 0.018) * math.cos(a), (R - 0.018) * math.sin(a), 0.01), 0.022, PROTON, h=0.5, halo=2.0)
    for k in range(4):                                              # electrons the other way, with streaks
        a = k * TAU / 4 + 0.5
        p = in_view((R + 0.02) * math.cos(a), (R + 0.02) * math.sin(a), 0.01)
        ring(b, (0, 0, 0), R + 0.02, VIEW, ELECTRON, 0.01, 0.4, 0.8, seg=12,
             arc=(a / TAU - 0.07, a / TAU))
        orb(b, p, 0.011, ELECTRON_CORE, h=0.6, halo=2.4)
    b.card((0, 0, 0), 0.12, C(H_ALPHA, 0.0, 0.12), side=(1, 0, 0), up=CUP)


# ---------------------------------------------------------------- tungsten wall
def tile_face(b, half, hexc, a, depth=0.0, seams=3, width=0.008):
    corners = [in_view(sx * half, sy * half, depth) for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1), (-1, -1))]
    path(b, corners, width * 1.6, hexc, 0.3, 0.3, a, a, taper=False)
    for k in range(1, seams):
        t = -half + 2 * half * k / seams
        path(b, [in_view(t, -half, depth), in_view(t, half, depth)], width, hexc, 0.2, 0.2, a * 0.6, a * 0.6, taper=False)
        path(b, [in_view(-half, t, depth), in_view(half, t, depth)], width, hexc, 0.2, 0.2, a * 0.6, a * 0.6, taper=False)


def tile_face_at(b, off, half, hexc, a, depth, seams):
    corners = [off + in_view(sx * half, sy * half, depth) for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1), (-1, -1))]
    path(b, corners, 0.012, hexc, 0.2, 0.2, a, a, taper=False)
    b.card(off + in_view(0, 0, depth), half * 2.2, C(hexc, 0.0, a * 0.25), side=(1, 0, 0), up=CUP)


def wall_a(b, rng):
    tile_face_at(b, in_view(0.03, -0.03), 0.11, MOLY, 0.6, -0.03, 1)  # Molybdenum backing, offset down-right
    tile_face(b, 0.12, TUNGSTEN, 0.95, depth=0.0, seams=3)
    b.card(in_view(0, 0, 0.005), 0.20, C(HOT, 0.3, 0.35), side=(1, 0, 0), up=CUP)
    b.card(in_view(0, 0, 0.006), 0.09, C(WHITE_HOT, 0.5, 0.6), side=(1, 0, 0), up=CUP)


def wall_b(b, rng):
    tile_face(b, 0.12, TUNGSTEN, 0.9, depth=0.0, seams=3)
    hit = in_view(0.02, 0.03, 0.01)
    b.card(hit, 0.16, C(HOT, 0.4, 0.45), side=(1, 0, 0), up=CUP)
    orb(b, hit, 0.03, WHITE_HOT, h=0.6, halo=2.6)
    for k in range(4):                                               # plasma sparks coming in from above-left
        a = math.radians(120 + rng.uniform(-25, 25))
        d = in_view(math.cos(a), math.sin(a), 0.4).normalized()
        start = hit + d * rng.uniform(0.12, 0.17)
        path(b, [start, hit + d * 0.02], 0.012, H_ALPHA, 0.2, 0.6, 0.1, 0.95, taper=False)
    for k in range(5):                                               # splash
        a = rng.uniform(-0.6, 1.2)
        orb(b, hit + in_view(0.06 * math.cos(a), 0.06 * math.sin(a), 0.01), 0.008, HOT, h=0.6, halo=2.0)


def wall_c(b, rng):
    s = 0.085
    corners = [Vector((x, y, z)) * s for x in (-1, 1) for y in (-1, 1) for z in (-1, 1)]
    edges = [(i, j) for i in range(8) for j in range(i + 1, 8) if (corners[i] - corners[j]).length < 2.1 * s]
    for i, j in edges:
        path(b, [corners[i], corners[j]], 0.007, MOLY, 0.2, 0.2, 0.55, 0.55, taper=False)
    for c in corners:
        hot = c.y < 0                                                # the face towards the camera glows
        orb(b, c, 0.026, HOT if hot else TUNGSTEN, h=0.5 if hot else 0.35, halo=2.0)
    for c in corners:                                                # body-centre bonds
        path(b, [Vector((0, 0, 0)), c], 0.005, TUNGSTEN, 0.2, 0.2, 0.35, 0.35, taper=False)
    orb(b, (0, 0, 0), 0.032, TUNGSTEN, h=0.45, halo=2.2)
    b.card(in_view(0, 0, 0.12), 0.24, C(HOT, 0.3, 0.18), side=(1, 0, 0), up=CUP)


ROWS = [
    [("plasma_a", "Plasma A: pink soup"), ("plasma_b", "Plasma B: filaments"), ("plasma_c", "Plasma C: pinch torus")],
    [("wall_a", "Wall A: hot tile"), ("wall_b", "Wall B: struck tile"), ("wall_c", "Wall C: bcc crystal")],
    [("ref_proton", "proton"), ("ref_electron", "electron"), ("ref_gamma", "gamma"), ("ref_w", "W atom")],
]
REFS = {"ref_proton": lambda b, r: _p["p_proton"](b, r), "ref_electron": lambda b, r: _p["p_electron"](b, r),
        "ref_gamma": lambda b, r: _p["p_gamma_photon"](b, r), "ref_w": lambda b, r: _p["atom"](b, r, 74)}
SPACING, ROW_GAP = 0.9, 0.9


def build():
    sc = _f["fresh_scene"]()
    _f["RESOLUTION"] = (2200, 1700)
    _f["setup_render"](sc)
    cols = max(len(r) for r in ROWS)
    xs = (-0.8, (cols - 1) * SPACING + 0.8)
    ys = (-(len(ROWS) - 1) * ROW_GAP - 0.8, 0.8)
    _f["ground"](sc, xs, ys)
    glow = glow_mat("pw_glow", 2.6)
    lane = Batch()
    for r in range(len(ROWS)):
        y = -r * ROW_GAP
        lane.ribbon([(xs[0] + 0.3, y, 0.003), (xs[1] - 0.3, y, 0.003)], [0.34, 0.34],
                    [C("#2A3442", 0, 0.9), C("#2A3442", 0, 0.9)])
    lane.build("pw_lanes", glow_mat("pw_lane", 1.0), None)
    for r, row in enumerate(ROWS):
        for i, (key, lbl) in enumerate(row):
            loc = Vector((i * SPACING, -r * ROW_GAP, 0.17))
            root = bpy.data.objects.new(f"pw_{key}", None)
            sc.collection.objects.link(root)
            root.location = loc
            b = Batch()
            rng = random.Random(zlib.crc32(key.encode()))
            (REFS.get(key) or globals()[key])(b, rng)
            b.build(f"pw_{key}_glow", glow, root)
            _f["label"](lbl, (loc.x, loc.y - 0.33, 0.01))
    for ob in sc.objects:
        if ob.name.startswith("lbl_"):
            ob.scale = (0.4, 0.4, 0.4)
    cx = (cols - 1) * SPACING / 2
    cy = -(len(ROWS) - 1) * ROW_GAP / 2
    cam = _f["camera"]("cam_plasma_wall", (cx, cy + 0.1, 0.1), Vector((0, -6, 8)).normalized() * 4.3, 50)
    return sc, cam


if globals().get("PLASMA_WALL_NO_AUTORUN") is not True:
    SC, CAM = build()
    _f["render"](SC, CAM, "plasma_wall_concepts.png")
