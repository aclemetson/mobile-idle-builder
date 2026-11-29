"""Physics-world building concepts as energy constructs (2026-11-29). Runs INSIDE Blender.

    exec(open(r"<repo>/scripts/physics_energy/mockup_physics_energy.py").read())   # via the Blender MCP

Direction: Physics buildings stop being solid objects and become small collections of energy that show the
process they run ("physics made visible", taken all the way): light ribbons, glowing orbs, field lines, tracks.
Only a faint footprint sigil touches the ground. Colours are the belt-item palette (BeltItemVisuals.cs), so a
building glows in the colours of the particles it handles.

Mockup only. Everything here is ribbons and camera-facing glow cards (scripts/field_concepts/mockup_fields.py
`Batch`), i.e. what a URP Unlit additive shader + a few procedural meshes can reproduce on mobile.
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

_f = {"__name__": "field_concepts", "FIELD_CONCEPTS_NO_AUTORUN": True}
exec(open(HERE.parent / "field_concepts" / "mockup_fields.py").read(), _f)
_f["SCENE"] = "PhysicsEnergyConcepts"
lin, heat, Batch, glow_mat = _f["lin"], _f["heat"], _f["Batch"], _f["glow_mat"]
fresh_scene, setup_render, ground, label, camera = (_f["fresh_scene"], _f["setup_render"], _f["ground"],
                                                    _f["label"], _f["camera"])

OUT = HERE / "renders"
_f["OUT"] = OUT
TAU = 2 * math.pi
CUP = (0, 0.8, 0.6)          # camera up for glow cards (game camera looks along +Y, pitched 53 degrees down)

# belt-item palette (BeltItemVisuals.cs)
UP_Q = "#FF6B35"
DOWN_Q = "#6E7BFF"
ELECTRON = "#4ECDC4"
ELECTRON_CORE = "#E8FFFD"
PROTON = "#D2A8FF"
NEUTRON = "#8B949E"
GLUON = "#F2E86D"
SHELL = "#9FE8E1"
DECAY = "#E6FF7A"
GAMMA = "#FFF3B0"
GEN_CYAN = "#4DD8FF"
RELAY_AMBER = "#FFB347"
HEAVY = "#E3B341"
URANIUM = "#7CFF6B"
CHERENKOV = "#3D8BFF"
PLASMA = "#FF5FD2"
COLOUR_R, COLOUR_G, COLOUR_B = "#FF4D4D", "#4DFF88", "#4D8BFF"

BUILDINGS = [  # (key, label, footprint w x d)
    ("harvester", "Harvester", (1, 1)),
    ("nucleon_harvester", "Nucleon Harvester", (2, 1)),
    ("strong_force_combiner", "Strong Force Combiner", (2, 1)),
    ("basic_generator", "Basic Generator", (1, 1)),
    ("power_relay", "Power Relay", (1, 2)),
    ("atomic_assembler", "Atom Generator", (2, 1)),
    ("isotopic_manipulator", "Isotopic Manipulator", (1, 1)),
    ("fusion_reactor", "Fusion Reactor", (1, 1)),
    ("neutron_capture", "Spallation Chamber", (1, 1)),
    ("radioactive_containment", "Decay Chamber", (2, 2)),
    ("fission_reactor", "Fission Reactor", (1, 1)),
]
COLS = 4
PITCH_X, PITCH_Y = 3.4, 3.4
RESOLUTION = (2600, 2000)


# ---------------------------------------------------------------- energy primitives
def C(hexc, h=0.0, a=1.0):
    return heat(lin(hexc), h) + [a]


def orb(b, c, size, hexc, h=0.35, halo=2.6, a=1.0):
    """A glowing particle: wide faint halo + bright core, facing the camera."""
    b.card(c, size * halo, C(hexc, h * 0.5, 0.35 * a), side=(1, 0, 0), up=CUP)
    b.card(c, size, C(hexc, h, a), side=(1, 0, 0), up=CUP)


def path(b, pts, width, hexc, h0=0.2, h1=0.2, a0=0.9, a1=0.9, taper=True, side=None):
    n = len(pts)
    ws, cs = [], []
    for i in range(n):
        s = i / max(1, n - 1)
        ws.append(width * (math.sin(math.pi * s) if taper else 1.0) + width * 0.15)
        cs.append(C(hexc, h0 + (h1 - h0) * s, a0 + (a1 - a0) * s))
    b.ribbon(pts, ws, cs, side=side)


def basis(normal):
    n = Vector(normal).normalized()
    u = n.cross(Vector((0, 0, 1)) if abs(n.z) < 0.95 else Vector((1, 0, 0))).normalized()
    v = n.cross(u).normalized()
    return u, v


def ring(b, c, R, normal, hexc, width=0.03, h=0.25, a=0.85, seg=56, arc=(0.0, 1.0), wobble=0.0, side=None):
    u, v = basis(normal)
    c = Vector(c)
    pts = []
    for k in range(seg + 1):
        t = arc[0] + (arc[1] - arc[0]) * k / seg
        ang = t * TAU
        r = R * (1 + wobble * math.sin(ang * 5))
        pts.append(c + u * (r * math.cos(ang)) + v * (r * math.sin(ang)))
    path(b, pts, width, hexc, h, h, a, a, taper=arc != (0.0, 1.0), side=side)


def helix(c, r, z0, z1, turns, phase=0.0, n=60):
    return [(c[0] + r * math.cos(phase + TAU * turns * k / (n - 1)),
             c[1] + r * math.sin(phase + TAU * turns * k / (n - 1)),
             z0 + (z1 - z0) * k / (n - 1)) for k in range(n)]


def bezier(p0, p1, p2, n=30):
    p0, p1, p2 = Vector(p0), Vector(p1), Vector(p2)
    return [p0 * (1 - t) ** 2 + p1 * 2 * (1 - t) * t + p2 * t * t for t in (k / (n - 1) for k in range(n))]


def jagged(rng, a, b_, n=9, amp=0.05):
    a, b_ = Vector(a), Vector(b_)
    pts = []
    for k in range(n):
        t = k / (n - 1)
        p = a.lerp(b_, t)
        if 0 < k < n - 1:
            p += Vector((rng.uniform(-amp, amp), rng.uniform(-amp, amp), rng.uniform(-amp, amp) * 0.5))
        pts.append(p)
    return pts


def cluster(b, c, rng, count, radius, colours, size=0.07, h=0.3):
    """A nucleus: packed orbs (fibonacci sphere), coloured from the list in turn."""
    c = Vector(c)
    pts = []
    for i in range(count):
        y = 1 - 2 * (i + 0.5) / count
        r = math.sqrt(max(0.0, 1 - y * y))
        th = i * 2.39996
        pts.append(c + Vector((r * math.cos(th), r * math.sin(th), y)) * radius * (0.75 + 0.25 * rng.random()))
    # back to front so near orbs draw over far ones
    pts.sort(key=lambda p: p.y, reverse=True)
    for i, p in enumerate(pts):
        orb(b, p, size, colours[i % len(colours)], h=h, halo=1.8)
    b.card(c, radius * 4.2, C(colours[0], 0.2, 0.22), side=(1, 0, 0), up=CUP)


def sigil(b, w, d, hexc, a=0.22):
    """Faint footprint outline on the ground, rounded corners: where the building stands."""
    hw, hd, r = w * 0.5 - 0.06, d * 0.5 - 0.06, 0.12
    pts = []
    corners = [(hw - r, hd - r, 0), (-hw + r, hd - r, 0.25), (-hw + r, -hd + r, 0.5), (hw - r, -hd + r, 0.75)]
    for cx, cy, q in corners:
        for k in range(9):
            ang = (q + 0.25 * k / 8) * TAU
            pts.append((cx + r * math.cos(ang), cy + r * math.sin(ang), 0.006))
    pts.append(pts[0])
    path(b, pts, 0.025, hexc, 0.1, 0.1, a, a, taper=False)
    b.card((0, 0, 0.004), min(w, d) * 0.9, C(hexc, 0.0, 0.06), side=(1, 0, 0), up=(0, 1, 0))


# ---------------------------------------------------------------- buildings
def b_harvester(b, rng, w, d):
    """Field drawn to a point: the quantum field spirals up out of the ground into one particle."""
    sigil(b, w, d, UP_Q)
    apex = (0, 0, 0.78)
    for a in range(6):
        pts = []
        for k in range(40):
            s = k / 39
            ang = a * TAU / 6 + s * TAU * 0.9
            r = 0.42 * (1 - s) ** 1.4 + 0.02
            pts.append((r * math.cos(ang), r * math.sin(ang), 0.03 + (apex[2] - 0.03) * s ** 0.8))
        path(b, pts, 0.05, UP_Q, 0.05, 0.8, 0.25, 0.95)
    for k in range(7):
        ang, z = rng.uniform(0, TAU), rng.uniform(0.15, 0.6)
        r = 0.3 * (1 - z / 0.8)
        orb(b, (r * math.cos(ang), r * math.sin(ang), z), 0.03, UP_Q, h=0.5, halo=2.0, a=0.8)
    orb(b, apex, 0.14, UP_Q, h=0.55)


def b_nucleon_harvester(b, rng, w, d):
    """Two field wells (up quarks, down quarks) braid into a nucleon hanging between them."""
    sigil(b, w, d, PROTON)
    top = Vector((0, 0, 0.95))
    for x, hexc in ((-0.5, UP_Q), (0.5, DOWN_Q)):
        for a in range(4):
            pts = []
            for k in range(32):
                s = k / 31
                ang = a * TAU / 4 + s * TAU * 0.8 * (1 if x < 0 else -1)
                r = 0.36 * (1 - s) ** 1.3 + 0.02
                pts.append((x + r * math.cos(ang), r * math.sin(ang), 0.03 + 0.5 * s))
            path(b, pts, 0.045, hexc, 0.05, 0.6, 0.25, 0.9)
        well_top = Vector((x, 0, 0.53))
        orb(b, well_top, 0.07, hexc, h=0.5)
        # stream from the well to the nucleon
        for j in range(2):
            mid = (well_top + top) / 2 + Vector((0, 0.04 * (j * 2 - 1), 0.25))
            path(b, bezier(well_top, mid, top), 0.035, hexc, 0.4, 0.8, 0.9, 0.9)
    # the nucleon: three valence quarks in a lilac glow
    for k, hexc in enumerate((UP_Q, UP_Q, DOWN_Q)):
        ang = k * TAU / 3 + 0.4
        orb(b, top + Vector((0.07 * math.cos(ang), 0, 0.07 * math.sin(ang))), 0.05, hexc, h=0.5, halo=1.6)
    b.card(top, 0.42, C(PROTON, 0.3, 0.55), side=(1, 0, 0), up=CUP)


def b_strong_force_combiner(b, rng, w, d):
    """Quark confinement: three colour charges held by twisting gluon flux tubes, forging a nucleon."""
    sigil(b, w, d, GLUON)
    c = Vector((0, 0, 0.62))
    pos = []
    for k in range(3):
        ang = k * TAU / 3 + 0.3
        pos.append(c + Vector((0.34 * math.cos(ang), 0.12 * math.sin(ang), 0.3 * math.sin(ang))))
    for i in range(3):
        a, b_ = pos[i], pos[(i + 1) % 3]
        axis = (b_ - a)
        u, v = basis(axis)
        for strand in range(2):
            pts = []
            for k in range(36):
                s = k / 35
                tw = strand * math.pi + s * TAU * 2.5
                pinch = math.sin(math.pi * s)
                pts.append(a.lerp(b_, s) + (u * math.cos(tw) + v * math.sin(tw)) * 0.035 * pinch)
            path(b, pts, 0.03, GLUON, 0.3, 0.3, 0.85, 0.85, taper=False)
    for p, hexc in zip(pos, (COLOUR_R, COLOUR_G, COLOUR_B)):
        orb(b, p, 0.11, hexc, h=0.4)
    b.card(c, 0.5, C("#FFFFFF", 0.0, 0.25), side=(1, 0, 0), up=CUP)
    orb(b, c, 0.05, "#FFFFFF", h=0.0, halo=3.0, a=0.8)
    # quarks drawn up from both ends of the footprint
    for x, hexc in ((-0.9, UP_Q), (0.9, DOWN_Q)):
        p0 = Vector((x, 0, 0.05))
        path(b, bezier(p0, Vector((x * 0.7, 0, 0.55)), pos[0 if x < 0 else 1]), 0.03, hexc, 0.1, 0.6, 0.2, 0.8)
        for k in range(3):
            t = 0.2 + 0.25 * k
            q = bezier(p0, Vector((x * 0.7, 0, 0.55)), pos[0 if x < 0 else 1], 9)[int(t * 8)]
            orb(b, q, 0.035, hexc, h=0.5, halo=1.8, a=0.9)


def b_basic_generator(b, rng, w, d):
    """A coil of light winding up to a charged point that discharges arcs to the ground: power broadcast."""
    sigil(b, w, d, GEN_CYAN)
    for ph in (0, math.pi):
        path(b, helix((0, 0), 0.15, 0.05, 0.78, 3.2, ph), 0.03, GEN_CYAN, 0.1, 0.6, 0.6, 0.95, taper=False)
    top = (0, 0, 0.86)
    orb(b, top, 0.15, GEN_CYAN, h=0.6)
    for k in range(3):
        ang = k * TAU / 3 + 0.5
        end = (0.42 * math.cos(ang), 0.42 * math.sin(ang), 0.01)
        path(b, jagged(rng, top, end, 10, 0.06), 0.022, "#DDF6FF", 0.6, 0.4, 1.0, 0.7, taper=False)
        orb(b, end, 0.05, GEN_CYAN, h=0.5, halo=2.2, a=0.8)
    for r, a in ((0.36, 0.7), (0.47, 0.4)):
        ring(b, (0, 0, 0.01), r, (0, 0, 1), GEN_CYAN, 0.025, 0.2, a)


def b_power_relay(b, rng, w, d):
    """Two masts of light passing power across an arc, broadcasting it in wide slow rings."""
    sigil(b, w, d, RELAY_AMBER)
    tops = []
    for y in (-0.5, 0.5):
        path(b, [(0, y, 0.02), (0, y, 0.75)], 0.04, RELAY_AMBER, 0.1, 0.5, 0.5, 0.95, taper=False)
        top = Vector((0, y, 0.8))
        tops.append(top)
        ring(b, top, 0.13, (0, 0, 1), RELAY_AMBER, 0.03, 0.35, 0.95)
        orb(b, top, 0.08, RELAY_AMBER, h=0.6)
    mid = (tops[0] + tops[1]) / 2 + Vector((0, 0, 0.35))
    path(b, bezier(tops[0], mid, tops[1]), 0.04, "#FFE2A8", 0.4, 0.4, 0.95, 0.95)
    orb(b, bezier(tops[0], mid, tops[1], 11)[6], 0.06, "#FFE2A8", h=0.6)
    for r, a in ((0.42, 0.55), (0.6, 0.3), (0.78, 0.14)):
        ring(b, (0, 0, 0.45), r, (0, 0, 1), RELAY_AMBER, 0.03, 0.15, a)


def b_atomic_assembler(b, rng, w, d):
    """An atom being built: nucleons stream in one side, electrons the other, settling into shells."""
    sigil(b, w, d, SHELL)
    c = Vector((0, 0, 0.6))
    cluster(b, c, rng, 6, 0.08, (PROTON, NEUTRON), size=0.07)
    for k, (tilt, R) in enumerate(((0.0, 0.32), (1.0, 0.36), (-1.0, 0.36))):
        normal = Vector((math.sin(tilt) * 0.7, -0.35, math.cos(tilt)))
        ring(b, c, R, normal, SHELL, 0.022, 0.25, 0.8)
        u, v = basis(normal)
        ang = k * 2.1 + 0.6
        orb(b, c + (u * math.cos(ang) + v * math.sin(ang)) * R, 0.06, ELECTRON, h=0.6)
    # inflows
    for x, hexc, s in ((-0.9, PROTON, 1), (0.9, ELECTRON, -1)):
        p0 = Vector((x, 0, 0.05))
        mid = Vector((x * 0.55, 0.18 * s, 0.75))
        path(b, bezier(p0, mid, c), 0.035, hexc, 0.1, 0.5, 0.2, 0.8)
        for k in (2, 4, 6):
            orb(b, bezier(p0, mid, c, 9)[k], 0.04, hexc, h=0.4, halo=1.8, a=0.85)


def b_isotopic_manipulator(b, rng, w, d):
    """A nucleus breathing inside a green field cage, neutrons sliding in and out along its rails."""
    sigil(b, w, d, URANIUM)
    c = Vector((0, 0, 0.52))
    cluster(b, c, rng, 9, 0.1, ("#7EE787", NEUTRON, PROTON), size=0.065)
    for normal in ((0, 0, 1), (1, 0, 0.3), (-0.5, 0.86, 0.3)):
        ring(b, c, 0.34, normal, URANIUM, 0.02, 0.2, 0.55, wobble=0.04)
    for k in range(6):
        ang = k * TAU / 6 + 0.3
        el = 0.5 * math.sin(k * 1.7)
        dirv = Vector((math.cos(ang) * math.cos(el), math.sin(ang) * math.cos(el), math.sin(el)))
        p0, p1 = c + dirv * 0.16, c + dirv * 0.46
        path(b, [p0, p1], 0.012, URANIUM, 0.1, 0.1, 0.5, 0.05, taper=False)
        t = 0.25 + 0.6 * ((k * 0.37) % 1)
        orb(b, p0.lerp(p1, t), 0.05, NEUTRON, h=0.45, halo=2.0)


def b_fusion_reactor(b, rng, w, d):
    """A star in a magnetic bottle: plasma ring inside coils of field, two nuclei fusing at the heart."""
    sigil(b, w, d, PLASMA)
    c = Vector((0, 0, 0.42))
    for k in range(5):
        ring(b, c, 0.26 + 0.012 * k, (0, 0, 1), PLASMA, 0.05, 0.2 + 0.12 * k, 0.55, wobble=0.03 * (k % 2))
    for k in range(8):
        ang = k * TAU / 8
        tang = Vector((-math.sin(ang), math.cos(ang), 0))
        ring(b, c + Vector((math.cos(ang), math.sin(ang), 0)) * 0.27, 0.11, tang, "#7FB2FF", 0.02, 0.2, 0.75)
    orb(b, c + Vector((-0.03, 0, 0.02)), 0.07, GAMMA, h=0.7, halo=2.0)
    orb(b, c + Vector((0.03, 0, -0.01)), 0.07, PROTON, h=0.6, halo=2.0)
    b.card(c, 0.6, C(GAMMA, 0.4, 0.45), side=(1, 0, 0), up=CUP)


def b_neutron_capture(b, rng, w, d):
    """Spallation: a stream of neutrons hammers a heavy nucleus until a proton breaks off the far side."""
    sigil(b, w, d, HEAVY)
    c = Vector((0.05, 0, 0.5))
    cluster(b, c, rng, 16, 0.12, (HEAVY, NEUTRON, PROTON), size=0.06, h=0.2)
    ring(b, c, 0.27, (1, 0, 0), HEAVY, 0.02, 0.1, 0.5)
    ring(b, c, 0.32, (1, 0, 0), HEAVY, 0.015, 0.1, 0.3)
    src = Vector((-0.45, 0, 0.5))
    path(b, [src, c - Vector((0.12, 0, 0))], 0.025, "#DDE6FF", 0.3, 0.7, 0.4, 0.95, taper=False)
    for k in range(4):
        orb(b, src.lerp(c, 0.15 + 0.18 * k), 0.035, NEUTRON, h=0.6, halo=2.0)
    hit = c - Vector((0.12, 0, 0))
    for k in range(7):
        ang = rng.uniform(0, TAU)
        tip = hit + Vector((-abs(math.cos(ang)) * 0.12, math.sin(ang) * 0.1, math.sin(ang * 1.3) * 0.1))
        path(b, [hit, tip], 0.018, GAMMA, 0.8, 0.4, 1.0, 0.1, taper=False)
    away = c + Vector((0.42, 0.05, 0.18))
    path(b, bezier(c + Vector((0.12, 0, 0)), c + Vector((0.28, 0, 0.02)), away), 0.03, PROTON, 0.2, 0.6, 0.1, 0.9)
    orb(b, away, 0.07, PROTON, h=0.5)


def b_radioactive_containment(b, rng, w, d):
    """A field dome holding an unstable nucleus; its decays curl away like bubble-chamber tracks."""
    sigil(b, w, d, DECAY)
    c = Vector((0, 0, 0.45))
    # dome lattice
    for k in range(10):
        ang = k * TAU / 10
        pts = [(0.85 * math.cos(ang) * math.sin(t), 0.85 * math.sin(ang) * math.sin(t), 0.02 + 0.9 * math.cos(t))
               for t in (math.pi / 2 * (1 - j / 24) for j in range(25))]
        path(b, pts, 0.012, DECAY, 0.1, 0.1, 0.22, 0.06, taper=False)
    for z, r in ((0.02, 0.85), (0.33, 0.79), (0.6, 0.6), (0.8, 0.36)):
        ring(b, (0, 0, z), r, (0, 0, 1), DECAY, 0.012, 0.1, 0.18)
    cluster(b, c, rng, 12, 0.11, (URANIUM, NEUTRON, PROTON), size=0.06, h=0.3)
    # tracks: alpha (short, thick, straight-ish), beta (long tight spirals), gamma (wavy, up)
    for k in range(3):
        ang = k * TAU / 3 + 0.4
        pts = []
        for j in range(60):
            s = j / 59
            rad = 0.12 + 0.5 * s
            curl = ang + s * 1.4 + (s ** 3) * 9.0 * (1 if k % 2 else -1)
            rr = rad * (1 - 0.55 * s ** 2.5)
            pts.append(c + Vector((rr * math.cos(curl), rr * math.sin(curl), -0.25 * s)))
        path(b, pts, 0.022, ELECTRON, 0.6, 0.2, 0.95, 0.4, taper=False)
    for k in range(2):
        ang = k * math.pi + 1.2
        tip = c + Vector((0.32 * math.cos(ang), 0.32 * math.sin(ang), -0.1))
        path(b, [c, tip], 0.05, DECAY, 0.5, 0.3, 0.95, 0.5, taper=False)
        orb(b, tip, 0.06, DECAY, h=0.5)
    pts = [c + Vector((0.04 * math.sin(j * 0.9), 0, 0.12 + 0.6 * j / 40)) for j in range(41)]
    path(b, pts, 0.02, GAMMA, 0.7, 0.3, 0.95, 0.1, taper=False)


def b_fission_reactor(b, rng, w, d):
    """A breeder: neutrons branch outward from a uranium core in a chain, over a pool of Cherenkov blue."""
    sigil(b, w, d, CHERENKOV)
    b.card((0, 0, 0.01), 0.95, C(CHERENKOV, 0.25, 0.6), side=(1, 0, 0), up=(0, 1, 0))
    c = Vector((0, 0, 0.5))
    for z in (0.1, 0.45, 0.8):
        ring(b, (0, 0, z), 0.36, (0, 0, 1), CHERENKOV, 0.018, 0.2, 0.45)
    cluster(b, c, rng, 10, 0.1, (URANIUM, NEUTRON), size=0.065, h=0.35)

    def branch(p, dirv, depth):
        if depth == 0:
            return
        L = 0.17 * (0.85 ** (3 - depth))
        q = p + dirv.normalized() * L
        path(b, jagged(rng, p, q, 5, 0.015), 0.018, "#DDE6FF", 0.5, 0.2, 0.9, 0.6, taper=False)
        orb(b, q, 0.03, NEUTRON, h=0.6, halo=2.2, a=0.9)
        b.card(q, 0.1, C(GAMMA, 0.6, 0.6), side=(1, 0, 0), up=CUP)
        for sgn in (-1, 1):
            rot = dirv.copy()
            a = 0.55 * sgn
            rot = Vector((rot.x * math.cos(a) - rot.y * math.sin(a), rot.x * math.sin(a) + rot.y * math.cos(a),
                          rot.z + rng.uniform(-0.25, 0.25)))
            branch(q, rot, depth - 1)

    for k in range(3):
        ang = k * TAU / 3 + 0.2
        dirv = Vector((math.cos(ang), math.sin(ang), rng.uniform(-0.2, 0.3)))
        branch(c + dirv.normalized() * 0.12, dirv, 3)


BUILDERS = {k: globals()[f"b_{k}"] for k, _, _ in BUILDINGS}


# ---------------------------------------------------------------- scene
def build():
    sc = fresh_scene()
    _f["RESOLUTION"] = RESOLUTION
    setup_render(sc)
    rows = (len(BUILDINGS) + COLS - 1) // COLS
    xs = (-1.8, (COLS - 1) * PITCH_X + 1.8)
    ys = (-(rows - 1) * PITCH_Y - 2.0, 1.6)
    ground(sc, xs, ys)
    glow = glow_mat("pe_glow", 2.6)
    roots = []
    for i, (key, name, (w, d)) in enumerate(BUILDINGS):
        col, row = i % COLS, i // COLS
        # footprint centre on the cell grid (2-wide spans two cells, so it sits on a half-cell line)
        cx = col * PITCH_X + (0.5 if w % 2 == 0 else 0.0)
        cy = -row * PITCH_Y + (0.5 if d % 2 == 0 else 0.0)
        root = bpy.data.objects.new(f"pe_{key}", None)
        sc.collection.objects.link(root)
        root.location = (cx, cy, 0)
        batch = Batch()
        BUILDERS[key](batch, random.Random(zlib.crc32(key.encode())), w, d)
        batch.build(f"pe_{key}_energy", glow, root)
        label(name, (cx, cy - d * 0.5 - 0.45, 0.01))
        roots.append((key, root, w, d))
    cx = (COLS - 1) * PITCH_X / 2
    cy = -(rows - 1) * PITCH_Y / 2
    sheet = camera("cam_sheet", (cx, cy + 0.2, 0.3), Vector((0, -6, 8)).normalized() * 14.5, 50)
    return sc, sheet, roots


def closeup(root, w, d):
    t = root.location + Vector((0, -0.05, 0.4))
    dist = 2.1 + 0.55 * max(w, d)
    return camera(f"cam_{root.name}", t, Vector((0, -6, 8)).normalized() * dist, 38)


def render(sc, cam, filename, res=None):
    if res:
        sc.render.resolution_x, sc.render.resolution_y = res
    return _f["render"](sc, cam, filename)


if globals().get("PHYSICS_ENERGY_NO_AUTORUN") is not True:
    SC, SHEET, ROOTS = build()
