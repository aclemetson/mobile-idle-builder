"""Maxwell's Demon replacement concepts (2026-12-06). Runs INSIDE Blender.

    exec(open(r"<repo>/scripts/demon_concepts/mockup_demon.py").read())   # via the Blender MCP

The whirlpool Demon (cool water, foam) is the one Physics building that is not drawn as light. Three
directions in the Physics energy look (scripts/physics_energy/mockup_physics_energy.py helpers), each on the
3x3 footprint with belts feeding it. The belt's field lattice does not stop at the footprint edge: it carries
on inside and becomes part of the Demon, so items never jump from belt to building.

  A  Sorting gate    the thought experiment: inlets converge on a gate in a light membrane; fast (warm)
                     particles go one side, slow (cool) the other
  B  Accretion well  each belt's lattice bends into a spiral arm of a disk around a black-hole core
  C  Entropy engine  belts lift off as ribbons, wind onto rings of an orrery and cool from amber to blue

Mockup only; renders to scripts/demon_concepts/renders/ (gitignored).
"""
import math
import pathlib
import random

import bpy
from mathutils import Vector

try:
    HERE = pathlib.Path(__file__).resolve().parent
except NameError:
    HERE = pathlib.Path(r"E:\Programming\unity\mobile-idle-builder\scripts\demon_concepts")

_p = {"__name__": "physics_energy", "PHYSICS_ENERGY_NO_AUTORUN": True}
exec(open(HERE.parent / "physics_energy" / "mockup_physics_energy.py").read(), _p)
g = _p
f = _p["_f"]
f["SCENE"] = "DemonConcepts"
OUT = HERE / "renders"
f["OUT"] = OUT
Batch, glow_mat, lin, heat = g["Batch"], g["glow_mat"], g["lin"], g["heat"]
C, orb, path, ring, bezier = g["C"], g["orb"], g["path"], g["ring"], g["bezier"]
CUP, TAU = g["CUP"], g["TAU"]

BELT = "#FFE9C7"          # warm-white field lattice (ConveyorField)
WARM = "#FFB347"
HOT = "#FF6B35"
COOL = "#4DD8FF"
ICE = "#9FE8E1"
GOLD = "#F2E86D"
ITEMS = [g["UP_Q"], g["DOWN_Q"], g["ELECTRON"], g["PROTON"], g["NEUTRON"]]

PITCH = 10.0
CONCEPTS = [("A_gate", "A  Sorting gate"), ("B_well", "B  Accretion well"), ("C_engine", "C  Entropy engine")]
# inlets: (outside start, footprint edge point); belts come from the left, the front and the right
INLETS = [((-3.5, 0.0), (-1.5, 0.0)), ((0.0, -3.5), (0.0, -1.5)), ((3.5, 0.0), (1.5, 0.0))]
PHASE = 0.37              # frozen belt phase (wave packet positions)


# ---------------------------------------------------------------- the belt lattice, along any centreline
def resample(pts, step):
    pts = [Vector(p) for p in pts]
    out, acc = [pts[0]], 0.0
    for a, b in zip(pts, pts[1:]):
        seg = (b - a).length
        t = step - acc
        while t <= seg:
            out.append(a.lerp(b, t / seg))
            t += step
        acc = (acc + seg) % step
    return out


def lattice(b, pts, width, col=BELT, z=0.012, cross=8, lanes=1, fade_end=None, heat_fn=None, alpha=0.5):
    """Field lattice on a centreline. width(s) and heat_fn(s) take s = 0..1 along the path; cross lines every
    1/cross cell, lengthwise lane lines, and wave packets (brighter cross lines) at the belt phase."""
    pts = [Vector((p[0], p[1], p[2] if len(p) > 2 else z)) for p in pts]
    fine = resample(pts, 1.0 / (cross * 4))
    n = len(fine)
    total = (n - 1) / (cross * 4)
    side = []
    for i, p in enumerate(fine):
        t = (fine[min(i + 1, n - 1)] - fine[max(i - 1, 0)]).normalized()
        side.append(t.cross(Vector((0, 0, 1))).normalized())

    def S(i):
        return i / max(1, n - 1)

    def colour(i, boost=0.0):
        s = S(i)
        h = (heat_fn(s) if heat_fn else 0.0) + boost
        a = alpha
        if fade_end:
            a *= max(0.0, min(1.0, (1 - s) / fade_end))
        return C(col, h, a) if not isinstance(col, (list, tuple)) else C(col_at(col, s), h, a)

    # lengthwise lane lines (edges + lanes)
    for k in range(-lanes, lanes + 1):
        o = k / lanes * 0.5
        lp = [fine[i] + side[i] * (o * width(S(i))) for i in range(n)]
        g["Batch"].ribbon(b, lp, [0.018] * n, [colour(i, 0.0) for i in range(n)])
    # cross lines with wave packets
    for i in range(0, n, 4):
        dist = i / (cross * 4)
        packet = math.exp(-(((dist - PHASE) % 1.0) - 0.5) ** 2 / 0.006) * 0.9
        w = width(S(i)) * 0.5
        c = colour(i, packet)
        lift = Vector((0, 0, 0.02 * packet))
        g["Batch"].ribbon(b, [fine[i] - side[i] * w + lift, fine[i] + lift, fine[i] + side[i] * w + lift],
                          [0.02 + 0.012 * packet] * 3, [c[:3] + [c[3] * 0.6], c, c[:3] + [c[3] * 0.6]])
    return fine, total


def col_at(cols, s):
    """Blend a list of hex colours along s."""
    k = min(len(cols) - 2, int(s * (len(cols) - 1)))
    t = s * (len(cols) - 1) - k
    a, b = lin(cols[k]), lin(cols[k + 1])
    return "#%02X%02X%02X" % tuple(int(255 * ((x + (y - x) * t) ** (1 / 2.2))) for x, y in zip(a, b))


def riders(b, fine, rng, count, z=0.06, size=0.075, cols=ITEMS, heat_fn=None, stop=1.0):
    """Particles riding a lattice path (evenly spaced, like items on a belt)."""
    n = len(fine)
    for k in range(count):
        s = min(stop, (k + 0.5 + rng.uniform(-0.15, 0.15)) / count)
        p = fine[int(s * (n - 1))]
        hexc = cols[k % len(cols)]
        orb(b, (p.x, p.y, p.z + z), size * (1 - 0.4 * s), hexc, h=0.35 + (heat_fn(s) if heat_fn else 0))


def cubic(p0, p1, p2, p3, n=40):
    p0, p1, p2, p3 = (Vector(p) for p in (p0, p1, p2, p3))
    return [p0 * (1 - t) ** 3 + p1 * 3 * (1 - t) ** 2 * t + p2 * 3 * (1 - t) * t * t + p3 * t ** 3
            for t in (k / (n - 1) for k in range(n))]


def belt_dir(start, edge):
    return (Vector((*edge, 0)) - Vector((*start, 0))).normalized()


def straight_inlet(b, start, end, rng):
    pts = [(*start, 0.012), (*end, 0.012)]
    fine, _ = lattice(b, pts, lambda s: 0.8)
    riders(b, fine, rng, 3)


# ---------------------------------------------------------------- A: sorting gate
def concept_gate(b, rng):
    gate = Vector((0, -0.75, 0))
    # every inlet carries on as a lattice that narrows into the gate mouth
    for start, edge in INLETS:
        straight_inlet(b, start, edge, rng)
        e = Vector((*edge, 0.012))
        d = belt_dir(start, edge)
        end = Vector((gate.x, gate.y - 0.05, 0.012))
        pts = cubic(e, e + d * 0.6, end + Vector((0, -0.45, 0)) if d.y > 0.5 else end + Vector((0, 0.35, 0)) - d * 0.2, end)
        fine, _ = lattice(b, pts, lambda s: 0.8 - 0.55 * s, heat_fn=lambda s: 0.35 * s)
        riders(b, fine, rng, 2, stop=0.85)
    # the membrane: a standing sheet of light lines along x = 0, behind the gate
    for k in range(9):
        z = 0.06 + k * 0.1
        a = 0.55 - 0.035 * k
        path(b, [(0, -0.6, z), (0, 0.4, z + 0.03), (0, 1.25, z)], 0.025, ICE, 0.15, 0.15, a, a, taper=True)
    for y in (-0.6, -0.1, 0.4, 0.9):
        path(b, [(0, y, 0.0), (0, y, 0.95)], 0.02, ICE, 0.1, 0.1, 0.3, 0.05, taper=False)
    # the gate: a bright ring standing in the membrane, half open, a particle passing through
    ring(b, (gate.x, gate.y, 0.32), 0.26, (0, 1, 0), GOLD, width=0.05, h=0.5, a=1.0)
    ring(b, (gate.x, gate.y, 0.32), 0.34, (0, 1, 0), GOLD, width=0.02, h=0.2, a=0.45, arc=(0.1, 0.9))
    orb(b, (gate.x - 0.05, gate.y + 0.05, 0.32), 0.12, "#FFFFFF", h=0.8)
    # the two chambers (outlines of light) with what they hold
    for sx, hexc in ((-1, WARM), (1, COOL)):
        pts = []
        for k in range(41):
            ang = math.pi * k / 40
            pts.append((sx * (0.12 + 0.95 * math.sin(ang)), 0.25 + 0.95 * math.cos(ang) * -1 * -1, 0.01))
        path(b, pts, 0.03, hexc, 0.2, 0.2, 0.7, 0.7, taper=False)
        b.card((sx * 0.6, 0.3, 0.01), 2.0, C(hexc, 0.0, 0.10), side=(1, 0, 0), up=(0, 1, 0))
    # warm side: fast particles with zigzag trails; cool side: slow ones settled in a calm grid
    for k in range(9):
        p = Vector((-rng.uniform(0.3, 0.95), rng.uniform(-0.3, 0.95), rng.uniform(0.15, 0.6)))
        d = Vector((rng.uniform(-1, 1), rng.uniform(-1, 1), rng.uniform(-0.4, 0.4))).normalized() * 0.28
        path(b, [p - d, p - d * 0.5 + Vector((0, 0, 0.05)), p], 0.03, HOT, 0.1, 0.5, 0.1, 0.9)
        orb(b, p, 0.06, WARM, h=0.6)
    for ix in range(3):
        for iy in range(3):
            orb(b, (0.38 + 0.25 * ix, -0.05 + 0.33 * iy, 0.18 + 0.04 * ((ix + iy) % 2)), 0.05, COOL, h=0.15, halo=2.0)
    g["sigil"](b, 3, 3, ICE, a=0.18)


# ---------------------------------------------------------------- B: accretion well
def spiral_pts(a0, r0, r1, turns, n=90):
    """Log spiral from (r0, a0) inward to r1, counter-clockwise, flat."""
    k = math.log(r1 / r0) / (turns * TAU)
    out = []
    for i in range(n):
        th = turns * TAU * i / (n - 1)
        r = r0 * math.exp(k * th)
        out.append((r * math.cos(a0 + th), r * math.sin(a0 + th), 0.012 + 0.03 * (1 - r / r0)))
    return out


def concept_well(b, rng):
    for start, edge in INLETS:
        straight_inlet(b, start, edge, rng)
        d = belt_dir(start, edge)
        e = Vector((*edge, 0.012))
        a0 = math.atan2(edge[1], edge[0]) + 0.9
        arm = spiral_pts(a0, 1.0, 0.32, 0.55)
        s0, s1 = Vector(arm[0]), Vector(arm[1])
        tan = (s1 - s0).normalized()
        # the belt keeps its heading over the edge, then bends onto the spiral arm (tangents match)
        pts = cubic(e, e + d * 0.45, s0 - tan * 0.45, s0, 24)[:-1] + [Vector(p) for p in arm]
        heat_fn = lambda s: 0.9 * s ** 1.5
        fine, _ = lattice(b, pts, lambda s: 0.8 * (1 - 0.85 * s ** 0.7), col=[BELT, WARM, HOT], heat_fn=heat_fn, fade_end=0.12)
        riders(b, fine, rng, 4, heat_fn=heat_fn, stop=0.9)
    # faint disk rings between the arms
    for r, a in ((1.25, 0.18), (0.95, 0.25), (0.68, 0.35), (0.45, 0.5)):
        ring(b, (0, 0, 0.02), r, (0, 0, 1), col_at([WARM, HOT], 1 - r / 1.3), width=0.02, h=0.3, a=a)
    # the core: dark eye, photon ring facing the camera, lensed arc over the top
    b.card((0, 0, 0.3), 0.55, [0, 0, 0, 1.0], side=(1, 0, 0), up=CUP)
    ring(b, (0, 0, 0.3), 0.27, (0, -0.8, 0.6), "#FFF3B0", width=0.06, h=0.8, a=1.0)
    ring(b, (0, 0, 0.3), 0.36, (0, -0.8, 0.6), WARM, width=0.03, h=0.3, a=0.5)
    path(b, [(-0.55, 0.05, 0.3), (0, 0.15, 0.75), (0.55, 0.05, 0.3)], 0.05, WARM, 0.5, 0.5, 0.2, 0.2)
    g["sigil"](b, 3, 3, WARM, a=0.15)


# ---------------------------------------------------------------- C: entropy engine
def concept_engine(b, rng):
    core = Vector((0, 0.1, 0.62))
    rings = [(1.05, (0.25, -0.35, 1), WARM), (0.78, (-0.45, 0.2, 1), "#FFE08A"), (0.52, (0.3, 0.55, 1), ICE)]
    for R, nrm, hexc in rings:
        ring(b, core, R, nrm, hexc, width=0.035, h=0.3, a=0.9)
    # each belt runs onto the footprint, its lattice gathers into a ribbon that lifts off and winds onto
    # the outer ring
    u, v = g["basis"](rings[0][1])
    for i, (start, edge) in enumerate(INLETS):
        straight_inlet(b, start, edge, rng)
        e = Vector((*edge, 0.012))
        inward = (Vector((0, 0, 0.012)) - e).normalized()
        land = e + inward * 0.55
        fine, _ = lattice(b, [e, land], lambda s: 0.8 - 0.6 * s, heat_fn=lambda s: 0.2 * s)
        # the take-off: from the gathered lattice up to a point on the outer ring, then along the ring
        ang = math.atan2(land.y - core.y, land.x - core.x)
        target = core + u * (rings[0][0] * math.cos(ang)) + v * (rings[0][0] * math.sin(ang))
        d = belt_dir(start, edge)
        up = cubic(land, land + d * 0.35 + Vector((0, 0, 0.05)), target - Vector((0, 0, 0.25)), target, 30)
        side = belt_dir(start, edge).cross(Vector((0, 0, 1)))
        path(b, up, 0.045, BELT, 0.2, 0.4, 0.9, 0.9, taper=False, side=side)
        riders(b, [Vector(p) for p in up], rng, 2, z=0.0, cols=[WARM])
    # particles orbiting inward, cooling ring by ring
    for R, nrm, hexc in rings:
        uu, vv = g["basis"](nrm)
        for k in range(4):
            a = rng.uniform(0, TAU)
            orb(b, core + uu * (R * math.cos(a)) + vv * (R * math.sin(a)), 0.065, hexc, h=0.4)
    orb(b, core, 0.22, COOL, h=0.3, halo=3.4)
    orb(b, core, 0.1, "#E8FFFD", h=0.7)
    path(b, [(0, 0.1, 0.0), (0, 0.1, 0.4)], 0.03, COOL, 0.1, 0.3, 0.1, 0.7, taper=False)
    g["sigil"](b, 3, 3, COOL, a=0.18)


BUILDERS = {"A_gate": concept_gate, "B_well": concept_well, "C_engine": concept_engine}


# ---------------------------------------------------------------- scene
def build():
    sc = f["fresh_scene"]()
    f["RESOLUTION"] = (2700, 1100)
    f["setup_render"](sc)
    f["ground"](sc, (-5, (len(CONCEPTS) - 1) * PITCH + 5), (-5, 3))
    mat = glow_mat("dc_glow", 2.6)
    dark = None
    roots = []
    for i, (key, text) in enumerate(CONCEPTS):
        root = bpy.data.objects.new(key, None)
        sc.collection.objects.link(root)
        root.location = (i * PITCH, 0, 0)
        b = Batch()
        BUILDERS[key](b, random.Random(i + 7))
        b.build(key + "_glow", mat, root)
        f["label"](text, (i * PITCH, -4.2, 0.01))
        roots.append(root)
    cx = (len(CONCEPTS) - 1) * PITCH / 2
    sheet = f["camera"]("cam_sheet", (cx, -0.6, 0), Vector((0, -6, 8)).normalized() * 19, 50)
    return sc, sheet, roots


def render(sc, cam, name, res=None):
    if res:
        sc.render.resolution_x, sc.render.resolution_y = res
    sc.camera = cam
    OUT.mkdir(parents=True, exist_ok=True)
    sc.render.filepath = str(OUT / name)
    bpy.ops.render.render(write_still=True)
    return sc.render.filepath


def closeups(sc):
    files = []
    for i, (key, _) in enumerate(CONCEPTS):
        cam = f["camera"]("cam_" + key, (i * PITCH, -0.5, 0.2), Vector((0, -6, 8)).normalized() * 8.5, 50)
        files.append(render(sc, cam, f"close_{key}.png", (1400, 1100)))
    return files


if globals().get("DEMON_CONCEPTS_NO_AUTORUN") is not True:
    SC, SHEET, ROOTS = build()


# ---------------------------------------------------------------- A2: sorting gate, every edge cell an inlet
# Owner pick 2026-12-06: the sorting gate, with all three cells on every side able to take a belt (12 inlets,
# corners included). The gate moves to the centre of the floor so every inlet reaches it the same way: the belt
# keeps its heading over the edge, then curves into a radial approach to the gate ring. The two chambers float
# above the floor, split by the membrane, so lattices from the back pass beneath them.
GATE_R = 0.3
EDGE_CELLS = (-1.0, 0.0, 1.0)


def all_inlets():
    """(outside start, edge point) for each of the 12 edge cells: left, right, front, back."""
    out = []
    for c in EDGE_CELLS:
        out += [((-3.5, c), (-1.5, c)), ((3.5, c), (1.5, c)), ((c, -3.5), (c, -1.5)), ((c, 3.5), (c, 1.5))]
    return out


def gate_path(start, edge):
    e = Vector((*edge, 0.012))
    d = belt_dir(start, edge)
    radial = Vector((e.x, e.y, 0)).normalized()
    end = Vector((radial.x * GATE_R, radial.y * GATE_R, 0.012))
    return cubic(e, e + d * 0.55, end + radial * 0.45, end, 36)


def gate_feed(b, rng, start, edge, outside=True, alpha=0.5):
    if outside:
        straight_inlet(b, start, edge, rng)
    fine, _ = lattice(b, gate_path(start, edge), lambda s: 0.8 - 0.55 * s, heat_fn=lambda s: 0.35 * s,
                      fade_end=0.15, alpha=alpha)
    riders(b, fine, rng, 2, stop=0.8)


def gate_core(b, rng):
    # the gate: a bright aperture on the floor where every feed ends, a particle rising through it
    ring(b, (0, 0, 0.02), GATE_R, (0, 0, 1), GOLD, width=0.05, h=0.5, a=1.0)
    ring(b, (0, 0, 0.02), GATE_R + 0.09, (0, 0, 1), GOLD, width=0.02, h=0.2, a=0.45, arc=(0.05, 0.95))
    orb(b, (0, 0, 0.3), 0.12, "#FFFFFF", h=0.8)
    path(b, [(0, 0, 0.02), (0, 0, 0.3)], 0.03, GOLD, 0.2, 0.6, 0.2, 0.9, taper=False)
    # the membrane: a standing sheet of light along x = 0 above the gate
    for k in range(7):
        z = 0.45 + k * 0.09
        a = 0.5 - 0.04 * k
        path(b, [(0, -1.0, z), (0, 0.2, z + 0.03), (0, 1.25, z)], 0.022, ICE, 0.15, 0.15, a, a)
    # chambers float above the floor (bowls of light), warm left / cool right
    for sx, hexc in ((-1, WARM), (1, COOL)):
        cx = sx * 0.7
        ring(b, (cx, 0.15, 0.48), 0.62, (0, 0, 1), hexc, width=0.03, h=0.2, a=0.75)
        ring(b, (cx, 0.15, 0.62), 0.66, (0, 0, 1), hexc, width=0.015, h=0.1, a=0.35)
        b.card((cx, 0.15, 0.47), 1.4, C(hexc, 0.0, 0.10), side=(1, 0, 0), up=(0, 1, 0))
        path(b, [(0, 0, 0.3), (cx * 0.4, 0.05, 0.42), (cx * 0.8, 0.1, 0.55)], 0.025, hexc, 0.3, 0.3, 0.6, 0.2)
    for k in range(8):
        p = Vector((-rng.uniform(0.3, 1.1), rng.uniform(-0.3, 0.6), rng.uniform(0.55, 0.85)))
        d = Vector((rng.uniform(-1, 1), rng.uniform(-1, 1), rng.uniform(-0.3, 0.3))).normalized() * 0.25
        path(b, [p - d, p - d * 0.5 + Vector((0, 0, 0.04)), p], 0.028, HOT, 0.1, 0.5, 0.1, 0.9)
        orb(b, p, 0.055, WARM, h=0.6)
    for ix in range(3):
        for iy in range(3):
            orb(b, (0.42 + 0.27 * ix, -0.2 + 0.3 * iy, 0.6), 0.05, COOL, h=0.15, halo=2.0)
    g["sigil"](b, 3, 3, ICE, a=0.18)


def gate_corners(b, rng):
    """Four belts, every one on a corner cell (one per side): how corner feeds end."""
    for start, edge in [((-3.5, 1.0), (-1.5, 1.0)), ((1.0, 3.5), (1.0, 1.5)),
                        ((3.5, -1.0), (1.5, -1.0)), ((-1.0, -3.5), (-1.0, -1.5))]:
        gate_feed(b, rng, start, edge)
    gate_core(b, rng)


def gate_all(b, rng):
    """All 12 edge cells fed (a stress case: the lattices merge into one funnel at the gate)."""
    for start, edge in all_inlets():
        out = Vector(start) - Vector(edge)
        gate_feed(b, rng, tuple(Vector(edge) + out.normalized() * 0.9), edge, alpha=0.4)
    gate_core(b, rng)


def gate_mixed(b, rng):
    """A believable layout: middle of the left side, front-right corner, back-left corner."""
    for start, edge in [((-3.5, 0.0), (-1.5, 0.0)), ((1.0, -3.5), (1.0, -1.5)), ((-1.0, 3.5), (-1.0, 1.5))]:
        gate_feed(b, rng, start, edge)
    gate_core(b, rng)


GATE_LAYOUTS = [("A2_corners", gate_corners), ("A2_mixed", gate_mixed), ("A2_all12", gate_all)]


def build_gate():
    sc = f["fresh_scene"]()
    f["RESOLUTION"] = (1400, 1100)
    f["setup_render"](sc)
    f["ground"](sc, (-5, (len(GATE_LAYOUTS) - 1) * PITCH + 5), (-5, 5))
    mat = glow_mat("dc_glow", 2.6)
    files = []
    for i, (key, fn) in enumerate(GATE_LAYOUTS):
        root = bpy.data.objects.new(key, None)
        sc.collection.objects.link(root)
        root.location = (i * PITCH, 0, 0)
        b = Batch()
        fn(b, random.Random(i + 11))
        b.build(key + "_glow", mat, root)
    for i, (key, _) in enumerate(GATE_LAYOUTS):
        cam = f["camera"]("cam_" + key, (i * PITCH, -0.2, 0.3), Vector((0, -6, 8)).normalized() * 9.5, 50)
        files.append(render(sc, cam, f"close_{key}.png", (1400, 1100)))
    return files
