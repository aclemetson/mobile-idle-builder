"""Belt particles and atoms in the energy-construct look (2026-11-29). Runs INSIDE Blender.

    exec(open(r"<repo>/scripts/physics_energy/mockup_particles.py").read())   # via the Blender MCP

Follows the Physics buildings (mockup_physics_energy.py): no glossy solid beads, everything is light.

Particles keep their palette colours (BeltItemVisuals.cs) but become glows, sparks, rims and threads.

Atoms: 118 elements cannot be told apart by hue alone, so the look encodes the periodic table:
  * nucleus glow     = the element tile's regime hue (same as the menus), size grows with mass
  * rings of light   = one per period (1-7)
  * bright sparks    = valence electrons on the outer ring (1-8)
  * lit inner arc    = how full the d (transition metals) or f (lanthanides/actinides) subshell is
  * noble gas        = outer ring closed into a solid halo
  * radioactive      = lime decay sparks thrown off the nucleus
  * isotope          = grey neutron motes beside the nucleus (extra neutrons) or hollow ones (fewer), up to 3
So H..Ne differ by ring count + spark count, Na..Ar the same one ring out, and transition metals by arc length.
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

_g = {"__name__": "physics_energy", "PHYSICS_ENERGY_NO_AUTORUN": True}
exec(open(HERE / "mockup_physics_energy.py").read(), _g)
_f = _g["_f"]
_f["SCENE"] = "ParticleEnergyConcepts"
C, orb, path, ring, basis, bezier = _g["C"], _g["orb"], _g["path"], _g["ring"], _g["basis"], _g["bezier"]
Batch, glow_mat, lin = _g["Batch"], _g["glow_mat"], _g["lin"]
CUP = _g["CUP"]
TAU = math.tau
VIEW = Vector((0, -0.6, 0.8))      # towards the camera: atoms face it (Facing.Camera in game)

UP_Q, DOWN_Q = "#FF6B35", "#6E7BFF"
ELECTRON, ELECTRON_CORE = "#4ECDC4", "#E8FFFD"
PROTON = "#D2A8FF"
NEUTRON = "#C9D6E3"        # proposal: the old grey #8B949E reads as dead in a glow look; pale silver-blue
GLUON = "#F2E86D"
NOBLE = "#C9F7FF"
DECAY = "#E6FF7A"
GAMMA, GAMMA_GLOW = "#FFF3B0", "#FFE27A"
NEUTRINO = "#DDE6FF"
REGIMES = [(1, "#d2a8ff"), (26, "#3fb950"), (80, "#f0883e"), (92, "#58a6ff"), (100, "#db61a2"), (118, "#e3b341")]

SYMBOLS = ("H He Li Be B C N O F Ne Na Mg Al Si P S Cl Ar K Ca Sc Ti V Cr Mn Fe Co Ni Cu Zn Ga Ge As Se Br Kr "
           "Rb Sr Y Zr Nb Mo Tc Ru Rh Pd Ag Cd In Sn Sb Te I Xe Cs Ba La Ce Pr Nd Pm Sm Eu Gd Tb Dy Ho Er Tm "
           "Yb Lu Hf Ta W Re Os Ir Pt Au Hg Tl Pb Bi Po At Rn Fr Ra Ac Th Pa U Np Pu Am Cm Bk Cf Es Fm Md No "
           "Lr Rf Db Sg Bh Hs Mt Ds Rg Cn Nh Fl Mc Lv Ts Og").split()
NOBLE_Z = {2, 10, 18, 36, 54, 86, 118}
RADIOACTIVE_FROM = 84          # plus Tc 43, Pm 61
MADELUNG = ["1s", "2s", "2p", "3s", "3p", "4s", "3d", "4p", "5s", "4d", "5p", "6s", "4f", "5d", "6p", "7s",
            "5f", "6d", "7p"]
CAP = {"s": 2, "p": 6, "d": 10, "f": 14}


def regime(z):
    for top, hexc in REGIMES:
        if z <= top:
            return hexc
    return REGIMES[-1][1]


def config(z):
    """Plain aufbau: (period, valence electrons, block, electrons in the block's subshell)."""
    left, filled = z, {}
    last = "1s"
    for sub in MADELUNG:
        if left <= 0:
            break
        k = min(left, CAP[sub[1]])
        filled[sub] = k
        left -= k
        last = sub
    period = max(int(s[0]) for s in filled if s[1] in "sp")
    valence = sum(v for s, v in filled.items() if int(s[0]) == period and s[1] in "sp")
    return period, valence, last[1], filled[last]


# ---------------------------------------------------------------- particles
def flame(b, c, size, hexc, rng, tendrils=3, curl=1.0):
    """An unstable quark: hot core with short whipping tendrils of its colour."""
    c = Vector(c)
    for k in range(tendrils):
        a0 = k * TAU / tendrils + rng.uniform(-0.4, 0.4)
        pts = []
        for j in range(12):
            s = j / 11
            a = a0 + curl * 1.6 * s
            r = size * (0.3 + 1.5 * s)
            pts.append(c + Vector((r * math.cos(a), 0.0, r * math.sin(a))) + Vector((0, -0.01 * s, 0)))
        path(b, pts, size * 0.55, hexc, 0.5, 0.1, 0.95, 0.05)
    orb(b, c, size, hexc, h=0.55, halo=2.8)


def bubble(b, c, R, hexc, a=0.9):
    """A nucleon's skin of light: a bright rim (fresnel) and a faint fill."""
    b.card(c, R * 2.0, C(hexc, 0.1, 0.18 * a), side=(1, 0, 0), up=CUP)
    ring(b, c, R, VIEW, hexc, R * 0.22, 0.35, 0.85 * a, seg=48)


def nucleon(b, c, R, shell, quarks):
    c = Vector(c)
    bubble(b, c, R, shell)
    pos = [c + Vector((0.45 * R * math.cos(a), 0, 0.45 * R * math.sin(a)))
           for a in (math.pi / 2, math.pi / 2 + TAU / 3, math.pi / 2 + 2 * TAU / 3)]
    for i in range(3):
        path(b, [pos[i], pos[(i + 1) % 3]], R * 0.12, GLUON, 0.3, 0.3, 0.8, 0.8, taper=False)
    for p, q in zip(pos, quarks):
        orb(b, p, R * 0.32, q, h=0.5, halo=2.0)


def p_up_quark(b, rng):
    flame(b, (0, 0, 0), 0.05, UP_Q, rng, tendrils=3, curl=1.0)


def p_down_quark(b, rng):
    flame(b, (0, 0, 0), 0.042, DOWN_Q, rng, tendrils=3, curl=-1.0)


def p_electron(b, rng):
    for k, (tilt, R) in enumerate(((0.0, 0.09), (1.1, 0.1), (-1.1, 0.1))):
        n = Vector((math.sin(tilt) * 0.8, -0.6, math.cos(tilt) * 0.8))
        ring(b, (0, 0, 0), R, n, ELECTRON, 0.018, 0.2, 0.45, arc=(0.05 + 0.3 * k, 0.75 + 0.3 * k))
    b.card((0, 0, 0), 0.32, C(ELECTRON, 0.1, 0.35), side=(1, 0, 0), up=CUP)
    orb(b, (0, 0, 0), 0.05, ELECTRON_CORE, h=0.6, halo=2.6)


def p_proton(b, rng):
    nucleon(b, (0, 0, 0), 0.13, PROTON, (UP_Q, UP_Q, DOWN_Q))


def p_neutron(b, rng):
    nucleon(b, (0, 0, 0), 0.13, NEUTRON, (UP_Q, DOWN_Q, DOWN_Q))


def p_alpha_particle(b, rng):
    b.card((0, 0, 0), 0.4, C(PROTON, 0.1, 0.25), side=(1, 0, 0), up=CUP)
    for (x, z), hexc in zip(((-0.045, 0.045), (0.045, -0.045), (0.045, 0.045), (-0.045, -0.045)),
                            (PROTON, PROTON, NEUTRON, NEUTRON)):
        bubble(b, (x, 0, z), 0.05, hexc)
        orb(b, (x, -0.005, z), 0.022, hexc, h=0.5, halo=1.6)


def p_beta_particle(b, rng):
    pts = [(-0.2 + 0.2 * s, 0, 0.012 * math.sin(s * 9)) for s in (j / 20 for j in range(21))]
    path(b, pts, 0.05, ELECTRON, 0.0, 0.7, 0.05, 0.95, taper=False)
    orb(b, (0, 0, 0), 0.05, ELECTRON_CORE, h=0.7, halo=2.6)


def p_neutrino(b, rng):
    for R, a in ((0.06, 0.5), (0.1, 0.25), (0.14, 0.1)):
        ring(b, (0, 0, 0), R, VIEW, NEUTRINO, 0.008, 0.4, a)
    orb(b, (0, 0, 0), 0.018, "#FFFFFF", h=0.0, halo=3.0, a=0.9)


def p_gamma_photon(b, rng):
    pts = []
    for j in range(60):
        s = j / 59
        x = -0.17 + 0.34 * s
        env = math.exp(-((s - 0.5) / 0.22) ** 2)
        pts.append((x, 0.04 * env * math.sin(s * TAU * 4), 0.04 * env * math.cos(s * TAU * 4)))
    path(b, pts, 0.022, GAMMA, 0.6, 0.6, 0.95, 0.95)
    b.card((0, 0, 0), 0.34, C(GAMMA_GLOW, 0.2, 0.3), side=(1, 0, 0), up=CUP)


PARTICLES = [("up_quark", "up quark"), ("down_quark", "down quark"), ("electron", "electron"),
             ("proton", "proton"), ("neutron", "neutron"), ("alpha_particle", "alpha"),
             ("beta_particle", "beta"), ("neutrino", "neutrino"), ("gamma_photon", "gamma")]


# ---------------------------------------------------------------- atoms
def atom(b, rng, z, mass_shift=0, radioactive=None):
    period, valence, block, fill = config(z)
    hue = regime(z)
    noble = z in NOBLE_Z
    if radioactive is None:
        radioactive = z >= RADIOACTIVE_FROM or z in (43, 61)
    c = Vector((0, 0, 0))
    u, v = basis(VIEW)

    # nucleus
    core = 0.026 + 0.02 * (z / 118) ** 0.5
    b.card(c, core * 4.5, C(hue, 0.1, 0.35), side=(1, 0, 0), up=CUP)
    orb(b, c, core, hue, h=0.55, halo=2.2)

    # shells: one ring per period
    r_in, r_out = 0.085, 0.165
    radii = [r_in + (r_out - r_in) * (k / max(1, period - 1)) for k in range(period)] if period > 1 else [0.11]
    for k, R in enumerate(radii):
        tilt = (k - (period - 1) / 2) * 0.12
        n = (VIEW + u * tilt).normalized()
        outer = k == len(radii) - 1
        if outer and noble:
            ring(b, c, R, n, NOBLE, 0.03, 0.45, 0.95)
            b.card(c, R * 2.6, C(NOBLE, 0.2, 0.18), side=(1, 0, 0), up=CUP)
        else:
            ring(b, c, R, n, ELECTRON, 0.012 if not outer else 0.016, 0.15, 0.35 if not outer else 0.55)
        nu, nv = basis(n)
        # d / f fill gauge: a lit arc on the ring that subshell belongs to
        gauge_ring = {"d": len(radii) - 2, "f": len(radii) - 3}.get(block)
        if gauge_ring is not None and k == gauge_ring:
            frac = fill / CAP[block]
            ring(b, c, R, n, "#FFE9C2" if block == "d" else GLUON, 0.018, 0.4, 0.85, arc=(0.25, 0.25 + frac))
        if outer and not noble:
            for e in range(valence):
                a = e * TAU / valence + 0.35
                orb(b, c + (nu * math.cos(a) + nv * math.sin(a)) * R, 0.022, ELECTRON_CORE, h=0.6, halo=2.4)

    # isotope marks: extra (filled) or missing (hollow) neutrons
    if mass_shift:
        k = min(3, abs(mass_shift))
        for i in range(k):
            p = c + u * (core * 1.9) + v * ((i - (k - 1) / 2) * core * 1.4)
            if mass_shift > 0:
                orb(b, p, core * 0.55, NEUTRON, h=0.5, halo=1.8)
            else:
                ring(b, p, core * 0.45, VIEW, NEUTRON, core * 0.2, 0.4, 0.95)

    if radioactive:
        for k in range(3):
            a = rng.uniform(0, TAU)
            d = u * math.cos(a) + v * math.sin(a)
            p0, p1 = c + d * core * 1.5, c + d * (core * 1.5 + 0.06)
            path(b, [p0, p1], 0.012, DECAY, 0.6, 0.2, 0.95, 0.1, taper=False)
            orb(b, p1, 0.01, DECAY, h=0.6, halo=2.0, a=0.8)


ROWS = [
    [("p", k, lbl) for k, lbl in PARTICLES],
    [("a", z, SYMBOLS[z - 1]) for z in range(1, 11)],
    [("a", z, SYMBOLS[z - 1]) for z in range(11, 19)] + [("a", 20, "Ca"), ("a", 26, "Fe")],
    [("a", 29, "Cu"), ("a", 79, "Au"), ("a", 80, "Hg"), ("a", 92, "U"), ("a", 94, "Pu"), ("a", 118, "Og"),
     ("i", (1, 1, False), "D"), ("i", (92, -3, True), "U-235"), ("i", (86, -11, True), "Rn-211"),
     ("i", (82, 1, True), "Pb-209")],
]
SPACING = 0.62
ROW_GAP = 0.85


def build():
    sc = _f["fresh_scene"]()
    _f["RESOLUTION"] = (2600, 1500)
    _f["setup_render"](sc)
    cols = max(len(r) for r in ROWS)
    xs = (-0.8, (cols - 1) * SPACING + 0.8)
    ys = (-(len(ROWS) - 1) * ROW_GAP - 0.8, 0.8)
    _f["ground"](sc, xs, ys)
    glow = glow_mat("pp_glow", 2.6)
    lane = Batch()
    for r in range(len(ROWS)):
        y = -r * ROW_GAP
        lane.ribbon([(xs[0] + 0.3, y, 0.003), (xs[1] - 0.3, y, 0.003)], [0.34, 0.34],
                    [C("#2A3442", 0, 0.9), C("#2A3442", 0, 0.9)])
    lane.build("pp_lanes", glow_mat("pp_lane", 1.0), None)
    labels = []
    for r, row in enumerate(ROWS):
        for i, (kind, val, lbl) in enumerate(row):
            loc = Vector((i * SPACING, -r * ROW_GAP, 0.17))
            root = bpy.data.objects.new(f"pp_{lbl}", None)
            sc.collection.objects.link(root)
            root.location = loc
            b = Batch()
            rng = random.Random(zlib.crc32(lbl.encode()))
            if kind == "p":
                globals()[f"p_{val}"](b, rng)
            elif kind == "a":
                atom(b, rng, val)
            else:
                z, shift, rad = val
                atom(b, rng, z, shift, rad)
            b.build(f"pp_{lbl}_glow", glow, root)
            lab = _f["label"](lbl, (loc.x, loc.y - 0.33, 0.01))
    cx = (cols - 1) * SPACING / 2
    cy = -(len(ROWS) - 1) * ROW_GAP / 2
    cam = _f["camera"]("cam_particles", (cx, cy + 0.1, 0.1), Vector((0, -6, 8)).normalized() * 7.4, 50)
    for ob in sc.objects:
        if ob.name.startswith("lbl_"):
            ob.scale = (0.45, 0.45, 0.45)
    return sc, cam


if globals().get("PARTICLES_NO_AUTORUN") is not True:
    SC, CAM = build()
