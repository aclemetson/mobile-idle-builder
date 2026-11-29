"""Chemistry-world building concepts: each building as the real equipment it stands for. Runs INSIDE Blender.

    exec(open(r"<repo>/scripts/chem_buildings/mockup_chem_buildings.py").read())   # via the Blender MCP

Direction (2026-11-29, after the Calorimeter "furnace stack"): Chemistry is macroscopic, so its buildings read as
real lab / plant equipment (steel, brass, copper, glass, ceramic) and the energy of the process they run is drawn
in the field-skin language (soft additive ribbons, glow cards; scripts/field_concepts/mockup_fields.py).
Mockup only: shipped structures are code-built (revolve, box, torus, tube), so every part here is one of those.
"""
import math
import pathlib
import random

import bpy
from mathutils import Vector

try:
    HERE = pathlib.Path(__file__).resolve().parent
except NameError:
    HERE = pathlib.Path(r"E:\Programming\unity\mobile-idle-builder\scripts\chem_buildings")

_cal = {"__name__": "calorimeter_concepts", "CALORIMETER_NO_AUTORUN": True}
exec(open(HERE.parent / "calorimeter_concepts" / "mockup_calorimeter.py").read(), _cal)
_cal["SCENE"] = "ChemBuildingConcepts"
_cal["OUT"] = HERE / "renders"
g = _cal  # helpers: solid, emissive, glass, revolve, box, cyl, torus, sphere, tube, rivets, lin, heat, Batch,...
lin, heat, Batch = g["lin"], g["heat"], g["Batch"]
solid, emissive, glass = g["solid"], g["emissive"], g["glass"]
revolve, box, cyl, torus, sphere, tube = g["revolve"], g["box"], g["cyl"], g["torus"], g["sphere"], g["tube"]

OUT = HERE / "renders"
TAU = 2 * math.pi
PITCH = 2.3
RESOLUTION = (2600, 1500)
R90 = math.radians(90)

BUILDINGS = [
    ("molecular", "Molecular Synthesizer"),
    ("compound", "Compound Synthesizer"),
    ("catalytic", "Catalytic Reactor"),
    ("organic", "Organic Synthesizer"),
    ("extractor", "Extractor"),
    ("combustor", "Combustor"),
    ("electrolyzer", "Electrolyzer"),
    ("sabatier", "Sabatier Reactor"),
    ("photo", "Photobioreactor"),
    ("storage", "Storage"),
]


def ecol(hexc, h=0.0, a=1.0):
    return heat(lin(hexc), h) + [a]


def M():
    return {
        "steel": solid("steel", "#9AA4AE", 0.9, 0.3),
        "dark": solid("iron", "#2B2F35", 0.6, 0.5),
        "brass": solid("brass", "#C8A24A", 1.0, 0.3),
        "copper": solid("copper", "#B87333", 1.0, 0.3),
        "white": solid("ceramic", "#E6E8EA", 0.0, 0.35),
        "glass": glass("glass", "#CFE8FF"),
        "base": solid("plinth", "#3A424D", 0.2, 0.7),
    }


def pad(root, m, w=0.9, d=0.9):
    box(f"{root.name}_pad", (w, d, 0.06), (0, 0, 0.03), m["base"], root, 0.03)


def swirl(b, c, r0, r1, z0, z1, hexc, arms=3, turns=1.3, width=0.05):
    for a in range(arms):
        pts, ws, cs = [], [], []
        for k in range(30):
            s = k / 29
            ang = a * TAU / arms + s * TAU * turns
            r = r0 + (r1 - r0) * s
            pts.append((c[0] + r * math.cos(ang), c[1] + r * math.sin(ang), z0 + (z1 - z0) * s))
            ws.append(0.01 + width * math.sin(math.pi * s))
            cs.append(ecol(hexc, 0.7 * (1 - s) + 0.2, 0.95 * math.sin(math.pi * s) + 0.05))
        b.ribbon(pts, ws, cs, side=(0, 0, 1))


def streaks(b, rng, c, rad, z0, length, hexc, n=10, width=0.03):
    for i in range(n):
        a = rng.random() * TAU
        rr = rng.random() * rad
        x, y = c[0] + rr * math.cos(a), c[1] + rr * math.sin(a)
        L = length * (0.5 + rng.random() * 0.6)
        zs = z0 + rng.random() * 0.1
        s9 = [k / 8 for k in range(9)]
        b.ribbon([(x, y, zs + L * s) for s in s9], [width * (1 - s) + 0.006 for s in s9],
                 [ecol(hexc, 0.7 * (1 - s), 0.95 * (1 - s)) for s in s9], side=(1, 0, 0))


def embers(b, rng, c, rad, z0, z1, hexc, n=8, size=0.04):
    for i in range(n):
        a = rng.random() * TAU
        r = rng.random() * rad
        b.card((c[0] + r * math.cos(a), c[1] + r * math.sin(a), z0 + rng.random() * (z1 - z0)), size,
               ecol(hexc, 0.6, 0.9))


# ---------------------------------------------------------------- buildings (1x1 unless noted)
def b_molecular(root, m, glow, rng):
    """Gas-phase reaction flask: a big round-bottom glass flask in a clamp on a ring stand, two gas lines with brass
    valves feeding the neck; a slow teal-white Vortex mixing inside the bulb (atoms becoming molecules)."""
    pad(root, m)
    box(f"{root.name}_foot", (0.6, 0.4, 0.05), (0.05, 0.12, 0.085), m["dark"], root, 0.02)
    cyl(f"{root.name}_rod", 0.025, 1.15, (0.28, 0.25, 0.68), m["steel"], root)
    torus(f"{root.name}_ring", 0.2, 0.02, (0.0, 0.0, 0.36), m["steel"], root)
    tube(f"{root.name}_arm", [(0.28, 0.25, 0.36), (0.18, 0.13, 0.36)], 0.015, m["steel"], root)
    tube(f"{root.name}_arm2", [(0.28, 0.25, 0.92), (0.06, 0.06, 0.92)], 0.015, m["steel"], root)
    sphere(f"{root.name}_bulb", 0.3, (0, 0, 0.6), m["glass"], root)
    revolve(f"{root.name}_neck", [(0.08, 0.84), (0.07, 0.9), (0.07, 1.08), (0.09, 1.1)], m["glass"], root)
    # gas inlets
    for k, x in enumerate((-0.32, -0.18)):
        tube(f"{root.name}_gas{k}", [(x, 0.38, 0.06), (x, 0.38, 1.18), (x * 0.15, 0.0, 1.18), (x * 0.15, 0.0, 1.08)],
             0.018, m["copper"], root)
        cyl(f"{root.name}_valve{k}", 0.04, 0.06, (x, 0.38, 0.5), m["brass"], root, rot=(R90, 0, 0))
    b = Batch()
    swirl(b, (0, 0), 0.04, 0.22, 0.45, 0.78, "#7FE3DA", arms=3, turns=1.8, width=0.05)
    embers(b, rng, (0, 0), 0.2, 0.45, 0.8, "#7FE3DA", n=8, size=0.035)
    b.card((0, 0, 0.6), 0.3, ecol("#7FE3DA", 0.8, 0.8))
    b.build(f"{root.name}_e", glow, root)


def b_compound(root, m, glow, rng):
    """Glass-lined acid reactor: a squat white enamelled kettle with a bolted dome lid, agitator motor on top, an
    amber sight-glass showing the acid level; the acid bubbles up as a yellow-green Fountain from the vent."""
    pad(root, m)
    for k in range(3):
        a = k / 3 * TAU + 0.5
        cyl(f"{root.name}_leg{k}", 0.03, 0.18, (0.28 * math.cos(a), 0.28 * math.sin(a), 0.15), m["dark"], root)
    revolve(f"{root.name}_kettle", [(0.0, 0.22), (0.22, 0.22), (0.34, 0.3), (0.38, 0.42), (0.38, 0.66), (0.4, 0.68),
                                    (0.4, 0.72), (0.0, 0.72)], m["white"], root)
    revolve(f"{root.name}_lid", [(0.4, 0.72), (0.37, 0.8), (0.25, 0.86), (0.0, 0.88)], m["white"], root)
    g["rivets"](f"{root.name}_bolt", 0.39, 0.72, 14, m["dark"], root, 0.02)
    box(f"{root.name}_motor", (0.16, 0.16, 0.2), (0.0, 0.08, 0.97), solid("motor_blue", "#2D5B9A", 0.2, 0.4), root)
    cyl(f"{root.name}_vent", 0.05, 0.12, (-0.2, -0.05, 0.9), m["dark"], root)
    # sight glass (acid level)
    box(f"{root.name}_sight", (0.08, 0.02, 0.3), (0.12, -0.38, 0.5), m["brass"], root, 0.01)
    box(f"{root.name}_acid", (0.05, 0.02, 0.18), (0.12, -0.392, 0.45), emissive("acid", "#C8E64A", 4), root, 0.005)
    b = Batch()
    for i in range(12):
        a = rng.random() * TAU
        sp = 0.1 + rng.random() * 0.2
        h = 0.25 + rng.random() * 0.25
        s14 = [k / 13 for k in range(14)]
        b.ribbon([(-0.2 + math.cos(a) * sp * s, -0.05 + math.sin(a) * sp * s, 0.96 + h * 4 * s * (1 - s)) for s in s14],
                 [0.025 * (1 - 0.6 * s) for s in s14], [ecol("#C8E64A", 0.7 * (1 - s), 1 - 0.7 * s) for s in s14],
                 side=(1, 0, 0))
    embers(b, rng, (-0.2, -0.05), 0.25, 0.95, 1.35, "#C8E64A", n=8)
    b.build(f"{root.name}_e", glow, root)


def b_catalytic(root, m, glow, rng):
    """Packed-bed catalytic column: a tall stainless tower in flanged sections on a skirt, with a feed pipe in low and
    a product line out the top; the catalyst bed glows through three band windows, and heat runs up the column as a
    Flow-lattice helix (orange)."""
    pad(root, m)
    revolve(f"{root.name}_skirt", [(0.24, 0.06), (0.22, 0.2)], m["dark"], root)
    revolve(f"{root.name}_tower", [(0.0, 0.2), (0.2, 0.2), (0.2, 1.25), (0.16, 1.33), (0.0, 1.36)], m["steel"], root)
    for z in (0.45, 0.75, 1.05):
        torus(f"{root.name}_flange{z}", 0.205, 0.022, (0, 0, z), m["dark"], root)
        revolve(f"{root.name}_band{z}", [(0.203, z - 0.1), (0.203, z - 0.04)], emissive("catalyst", "#FF8A3D", 3.5), root)
    tube(f"{root.name}_feed", [(-0.45, -0.2, 0.3), (-0.2, -0.05, 0.3)], 0.035, m["copper"], root)
    tube(f"{root.name}_prod", [(0.0, 0.0, 1.36), (0.0, 0.0, 1.45), (0.3, 0.25, 1.45), (0.3, 0.25, 0.06)], 0.03, m["copper"], root)
    b = Batch()
    for strand in range(2):
        pts, ws, cs = [], [], []
        for k in range(90):
            s = k / 89
            ang = strand * math.pi + s * TAU * 3.5
            pts.append((0.24 * math.cos(ang), 0.24 * math.sin(ang), 0.25 + s * 1.05))
            ws.append(0.025)
            cs.append(ecol("#FF8A3D", 0.2 + 0.6 * s, 0.4 + 0.5 * s))
        b.ribbon(pts, ws, cs, side=(0, 0, 1))
    embers(b, rng, (0, 0), 0.3, 0.3, 1.4, "#FF8A3D", n=8)
    b.build(f"{root.name}_e", glow, root)


def b_organic(root, m, glow, rng):
    """Distillation rig: a round flask on a heating mantle, a glass fractionating column above it with a copper
    condenser coil, and a receiver flask; vapour rises through the column as green-gold Updraft streaks."""
    pad(root, m)
    revolve(f"{root.name}_mantle", [(0.0, 0.06), (0.24, 0.06), (0.26, 0.2), (0.22, 0.3), (0.0, 0.3)],
            solid("mantle", "#5A4E44", 0.1, 0.7), root, loc=(-0.12, -0.08, 0))
    sphere(f"{root.name}_flask", 0.2, (-0.12, -0.08, 0.42), m["glass"], root)
    sphere(f"{root.name}_liquid", 0.16, (-0.12, -0.08, 0.38), emissive("organic", "#9BE36D", 1.2), root, scale=(1, 1, 0.6))
    cyl(f"{root.name}_column", 0.05, 0.75, (-0.12, -0.08, 0.95), m["glass"], root)
    for k in range(5):
        torus(f"{root.name}_coil{k}", 0.08, 0.018, (-0.12, -0.08, 0.75 + k * 0.1), m["copper"], root)
    tube(f"{root.name}_takeoff", [(-0.12, -0.08, 1.3), (0.2, 0.15, 1.15), (0.28, 0.22, 0.42)], 0.025, m["glass"], root)
    sphere(f"{root.name}_receiver", 0.12, (0.28, 0.22, 0.3), m["glass"], root)
    sphere(f"{root.name}_product", 0.09, (0.28, 0.22, 0.27), emissive("product", "#F2C14E", 2), root, scale=(1, 1, 0.6))
    b = Batch()
    streaks(b, rng, (-0.12, -0.08), 0.05, 0.55, 0.75, "#B8E86B", n=9, width=0.035)
    embers(b, rng, (-0.12, -0.08), 0.12, 0.6, 1.35, "#B8E86B", n=8)
    b.card((-0.12, -0.08, 0.42), 0.35, ecol("#9BE36D", 0.5, 0.6))
    b.build(f"{root.name}_e", glow, root)


def b_extractor(root, m, glow, rng):
    """Extractor (sits on an element deposit): a compact drilling derrick, a steel lattice tower over a turning drill
    string, a gearbox and an ore hopper; where the bit meets the deposit the ground glows as a Crackle sea and sparks
    fountain up (the field colour; teal here)."""
    box(f"{root.name}_deck", (0.9, 0.9, 0.08), (0, 0, 0.04), m["dark"], root, 0.02)
    cr = g["_fc"]["crackle_mat"]("cc_crackle_ex", lin("#4ECDC4"))
    me = bpy.data.meshes.new(f"{root.name}_web")
    me.from_pydata([(-0.45, -0.45, 0.085), (0.45, -0.45, 0.085), (0.45, 0.45, 0.085), (-0.45, 0.45, 0.085)], [], [(0, 1, 2, 3)])
    ca = me.color_attributes.new("Col", "FLOAT_COLOR", "POINT")
    for i in range(4):
        ca.data[i].color = ecol("#4ECDC4", 0.3, 0.55)
    web = bpy.data.objects.new(f"{root.name}_web", me)
    bpy.context.collection.objects.link(web)
    web.data.materials.append(cr)
    web.parent = root
    yellow = solid("rig_yellow", "#E0A526", 0.3, 0.45)
    top = (0, 0.05, 1.35)
    for k in range(4):
        a = (k + 0.5) / 4 * TAU
        tube(f"{root.name}_leg{k}", [(0.36 * math.cos(a), 0.05 + 0.36 * math.sin(a), 0.08), top], 0.025, yellow, root)
    for z in (0.45, 0.85):
        f = 1 - (z - 0.08) / (1.35 - 0.08)
        pts = [(0.36 * f * math.cos((k + 0.5) / 4 * TAU), 0.05 + 0.36 * f * math.sin((k + 0.5) / 4 * TAU), z) for k in range(5)]
        tube(f"{root.name}_brace{z}", pts, 0.015, yellow, root)
    cyl(f"{root.name}_pipe", 0.04, 1.2, (0, 0.05, 0.68), m["steel"], root)
    box(f"{root.name}_gearbox", (0.2, 0.2, 0.14), (0, 0.05, 1.05), m["dark"], root, 0.02)
    cyl(f"{root.name}_crown", 0.07, 0.06, top, m["dark"], root)
    revolve(f"{root.name}_hopper", [(0.06, 0.08), (0.16, 0.32), (0.17, 0.34)], m["steel"], root, loc=(0.28, -0.25, 0))
    b = Batch()
    for i in range(10):
        a = rng.random() * TAU
        sp = 0.1 + rng.random() * 0.15
        s10 = [k / 9 for k in range(10)]
        b.ribbon([(math.cos(a) * sp * s, 0.05 + math.sin(a) * sp * s, 0.09 + 0.3 * 4 * s * (1 - s)) for s in s10],
                 [0.02 * (1 - 0.6 * s) for s in s10], [ecol("#4ECDC4", 0.8 * (1 - s), 1 - 0.7 * s) for s in s10],
                 side=(1, 0, 0))
    b.card((0, 0.05, 0.1), 0.3, ecol("#4ECDC4", 0.8, 0.9), up=(0, 1, 0))
    b.build(f"{root.name}_e", glow, root)


def b_combustor(root, m, glow, rng):
    """Industrial gas burner: a cast-iron burner box with a round porthole showing a blue burner ring, a fuel line
    with a brass regulator, and a short flue; the combustion heat rises off the flue as Updraft streaks."""
    pad(root, m)
    box(f"{root.name}_box", (0.62, 0.56, 0.46), (0, 0.04, 0.29), solid("burner_red", "#7A2E24", 0.4, 0.45), root, 0.05)
    revolve(f"{root.name}_port", [(0.0, 0.0), (0.13, 0.0), (0.15, 0.02), (0.15, 0.04), (0.11, 0.04)],
            m["brass"], root, loc=(0, -0.24, 0.3)).rotation_euler = (R90, 0, 0)
    revolve(f"{root.name}_flame", [(0.0, 0.0), (0.1, 0.0), (0.0, 0.001)], emissive("blue_flame", "#5AA8FF", 6), root,
            loc=(0, -0.245, 0.3)).rotation_euler = (R90, 0, 0)
    cyl(f"{root.name}_flue", 0.09, 0.5, (0.12, 0.12, 0.75), m["dark"], root)
    torus(f"{root.name}_flue_lip", 0.095, 0.02, (0.12, 0.12, 1.0), m["dark"], root)
    tube(f"{root.name}_fuel", [(-0.45, -0.3, 0.1), (-0.45, -0.1, 0.1), (-0.31, -0.1, 0.25)], 0.025, m["copper"], root)
    cyl(f"{root.name}_reg", 0.05, 0.08, (-0.45, -0.2, 0.1), m["brass"], root, rot=(R90, 0, 0))
    b = Batch()
    streaks(b, rng, (0.12, 0.12), 0.09, 1.0, 0.55, "#FF8A3D", n=11, width=0.03)
    embers(b, rng, (0.12, 0.12), 0.18, 1.05, 1.6, "#FF8A3D", n=7)
    b.card((0.12, 0.12, 1.0), 0.25, ecol("#FF8A3D", 0.9, 1), up=(0, 1, 0))
    b.build(f"{root.name}_e", glow, root)


def b_electrolyzer(root, m, glow, rng):
    """Hofmann voltameter: three glass columns over a reservoir bulb, the two outer ones collecting gas above a red
    and a black electrode, cables to a DC power box; bubbles stream up and teal arcs crackle at the electrodes."""
    pad(root, m)
    box(f"{root.name}_psu", (0.3, 0.2, 0.2), (0.25, 0.25, 0.16), solid("psu", "#3B4654", 0.3, 0.5), root, 0.02)
    sphere(f"{root.name}_led", 0.02, (0.2, 0.149, 0.2), emissive("led", "#5CFF8A", 6), root)
    box(f"{root.name}_base", (0.6, 0.22, 0.08), (-0.05, -0.12, 0.1), m["dark"], root, 0.02)
    for k, x in enumerate((-0.25, -0.05, 0.15)):
        cyl(f"{root.name}_col{k}", 0.055 if k != 1 else 0.035, 0.85 if k != 1 else 0.6, (x, -0.12, 0.57 if k != 1 else 0.45),
            m["glass"], root)
    sphere(f"{root.name}_res", 0.09, (-0.05, -0.12, 1.0), m["glass"], root)
    tube(f"{root.name}_bridge", [(-0.25, -0.12, 0.22), (0.15, -0.12, 0.22)], 0.03, m["glass"], root)
    # water + gas headspace (H2 twice the O2)
    cyl(f"{root.name}_h2", 0.045, 0.34, (-0.25, -0.12, 0.8), emissive("h2", "#DDE7FF", 1.2), root)
    cyl(f"{root.name}_o2", 0.045, 0.17, (0.15, -0.12, 0.885), emissive("o2", "#FFB0B0", 1.2), root)
    cyl(f"{root.name}_cath", 0.018, 0.14, (-0.25, -0.12, 0.25), m["dark"], root)
    cyl(f"{root.name}_anod", 0.018, 0.14, (0.15, -0.12, 0.25), solid("anode_red", "#C0392B", 0.3, 0.4), root)
    tube(f"{root.name}_wireA", [(0.15, -0.12, 0.17), (0.25, 0.1, 0.12), (0.22, 0.15, 0.16)], 0.01,
         solid("wire_red", "#D63A2F", 0, 0.5), root)
    tube(f"{root.name}_wireC", [(-0.25, -0.12, 0.17), (0.0, 0.2, 0.1), (0.3, 0.15, 0.16)], 0.01,
         solid("wire_blk", "#16181B", 0, 0.5), root)
    b = Batch()
    for x in (-0.25, 0.15):
        for i in range(6):
            b.card((x + rng.uniform(-0.025, 0.025), -0.17, 0.3 + rng.random() * 0.45), 0.03, ecol("#DDF3FF", 0.6, 0.9))
        for j in range(3):
            pts = [(x + rng.uniform(-0.05, 0.05), -0.18, 0.2 + 0.03 * k) for k in range(5)]
            b.ribbon(pts, [0.012] * 5, [ecol("#4ECDC4", 0.8, 1.0)] * 5, side=(1, 0, 0))
    b.build(f"{root.name}_e", glow, root)


def b_sabatier(root, m, glow, rng):
    """Sabatier reactor: a horizontal copper shell-and-tube reactor with flanged steel heads on saddles, a pressure
    gauge and a cooling-water jacket line; the catalyst heat runs through it as a glowing Flow-lattice coil and a
    pale methane plume vents from the outlet."""
    pad(root, m)
    body = revolve(f"{root.name}_shell", [(0.0, -0.38), (0.12, -0.38), (0.18, -0.34), (0.2, -0.3), (0.2, 0.3), (0.18, 0.34),
                                          (0.12, 0.38), (0.0, 0.38)], m["copper"], root, loc=(0, 0, 0.36))
    body.rotation_euler = (0, R90, 0)
    for x in (-0.3, 0.3):
        torus(f"{root.name}_flange{x}", 0.205, 0.025, (x, 0, 0.36), m["steel"], root, rot=(0, R90, 0))
        box(f"{root.name}_saddle{x}", (0.08, 0.36, 0.18), (x * 0.8, 0, 0.12), m["dark"], root, 0.02)
    cyl(f"{root.name}_gstem", 0.015, 0.12, (0.05, 0, 0.6), m["brass"], root)
    cyl(f"{root.name}_gauge", 0.07, 0.03, (0.05, -0.02, 0.69), m["brass"], root, rot=(math.radians(70), 0, 0))
    tube(f"{root.name}_cool", [(-0.38, 0.0, 0.36), (-0.44, 0.0, 0.36), (-0.44, 0.3, 0.06)], 0.03, m["steel"], root)
    tube(f"{root.name}_out", [(0.38, 0.0, 0.36), (0.44, 0.0, 0.36), (0.44, 0.0, 0.75)], 0.03, m["steel"], root)
    b = Batch()
    pts, ws, cs = [], [], []
    for k in range(100):
        s = k / 99
        ang = s * TAU * 5
        pts.append((-0.3 + 0.6 * s, 0.215 * math.cos(ang), 0.36 + 0.215 * math.sin(ang)))
        ws.append(0.022)
        cs.append(ecol("#FF8A3D", 0.3 + 0.5 * s, 0.45 + 0.45 * s))
    b.ribbon(pts, ws, cs, side=(1, 0, 0))
    streaks(b, rng, (0.44, 0.0), 0.04, 0.75, 0.35, "#CFE3FF", n=7, width=0.03)
    b.build(f"{root.name}_e", glow, root)


def b_photo(root, m, glow, rng):
    """Tubular photobioreactor: a serpentine of clear tubes full of green algae stacked on a steel frame, a pump and
    a degassing column at one end; light soaks in and the algae glow, with oxygen bubbles drifting along the tubes."""
    pad(root, m)
    for x in (-0.38, 0.38):
        for y in (-0.3, 0.3):
            cyl(f"{root.name}_post{x}{y}", 0.02, 0.62, (x, y, 0.37), m["steel"], root)
    algae = emissive("algae", "#3FBF5A", 1.4)
    for row in range(4):
        z = 0.18 + row * 0.13
        y = -0.15 + (row % 2) * 0.3
        cyl(f"{root.name}_tube{row}", 0.05, 0.78, (0, y - 0.075, z), m["glass"], root, rot=(0, R90, 0))
        cyl(f"{root.name}_alg{row}", 0.038, 0.76, (0, y - 0.075, z), algae, root, rot=(0, R90, 0))
        cyl(f"{root.name}_tubeB{row}", 0.05, 0.78, (0, y + 0.075, z), m["glass"], root, rot=(0, R90, 0))
        cyl(f"{root.name}_algB{row}", 0.038, 0.76, (0, y + 0.075, z), algae, root, rot=(0, R90, 0))
    cyl(f"{root.name}_degas", 0.07, 0.75, (-0.42, 0.38, 0.43), m["glass"], root)
    cyl(f"{root.name}_degasA", 0.055, 0.5, (-0.42, 0.38, 0.32), algae, root)
    box(f"{root.name}_pump", (0.16, 0.14, 0.12), (0.4, 0.38, 0.12), solid("pump_blue", "#2D5B9A", 0.2, 0.4), root, 0.02)
    b = Batch()
    for i in range(14):
        row = rng.randrange(4)
        z = 0.18 + row * 0.13 + 0.03
        y = -0.15 + (row % 2) * 0.3 + rng.choice((-0.075, 0.075))
        b.card((rng.uniform(-0.35, 0.35), y - 0.05, z), 0.03, ecol("#DFFFE4", 0.7, 1))
    streaks(b, rng, (-0.42, 0.38), 0.03, 0.8, 0.35, "#8CF0A0", n=6, width=0.025)
    b.build(f"{root.name}_e", glow, root)


def b_storage(root, m, glow, rng):
    """Storage: a pressurised spherical tank (Horton sphere) on legs with an equator ring and a caged ladder, a level
    gauge and a beacon on top that glows green while its loop runs a full cycle (amber otherwise)."""
    pad(root, m)
    for k in range(6):
        a = k / 6 * TAU
        cyl(f"{root.name}_leg{k}", 0.025, 0.4, (0.26 * math.cos(a), 0.26 * math.sin(a), 0.26), m["dark"], root)
    sphere(f"{root.name}_tank", 0.3, (0, 0, 0.66), solid("tank_white", "#D9DEE3", 0.1, 0.45), root)
    torus(f"{root.name}_equator", 0.3, 0.018, (0, 0, 0.66), m["dark"], root)
    tube(f"{root.name}_ladderA", [(0.33, -0.05, 0.06), (0.33, -0.05, 0.62)], 0.01, m["steel"], root)
    tube(f"{root.name}_ladderB", [(0.33, 0.05, 0.06), (0.33, 0.05, 0.62)], 0.01, m["steel"], root)
    box(f"{root.name}_level", (0.03, 0.02, 0.26), (-0.12, -0.27, 0.62), m["brass"], root, 0.005)
    cyl(f"{root.name}_beaconbase", 0.05, 0.05, (0, 0, 0.98), m["dark"], root)
    sphere(f"{root.name}_beacon", 0.05, (0, 0, 1.04), emissive("beacon", "#5CFF8A", 6), root)
    b = Batch()
    b.card((0, 0, 1.04), 0.3, ecol("#5CFF8A", 0.6, 0.9))
    b.build(f"{root.name}_e", glow, root)


BUILDERS = {
    "molecular": b_molecular, "compound": b_compound, "catalytic": b_catalytic, "organic": b_organic,
    "extractor": b_extractor, "combustor": b_combustor, "electrolyzer": b_electrolyzer, "sabatier": b_sabatier,
    "photo": b_photo, "storage": b_storage,
}


def build():
    g["MATS"].clear()
    sc = g["fresh_scene"]()
    g["setup_render"](sc)
    sc.render.resolution_x, sc.render.resolution_y = RESOLUTION
    cols = 5
    rows = 2
    g["ground"](sc, (-2.0, (cols - 1) * PITCH + 2.0), (-2.5, rows * PITCH + 2.0))
    glow = g["glow_mat"]("cb_glow", 2.6)
    m = M()
    for i, (key, name) in enumerate(BUILDINGS):
        c, r = i % cols, 1 - i // cols
        root = bpy.data.objects.new(key, None)
        sc.collection.objects.link(root)
        root.location = (c * PITCH, r * PITCH * 1.05, 0)
        BUILDERS[key](root, m, glow, random.Random(i + 3))
        g["label"](name, (c * PITCH, r * PITCH * 1.05 - 0.85, 0.01))
    for ob in sc.objects:
        if ob.type == "FONT":
            ob.data.size = 0.17
    cx = (cols - 1) * PITCH / 2
    cam = g["camera"]("cam_sheet", (cx, PITCH * 0.55, 0.4), Vector((0, -6, 8)).normalized() * 11.0, 55)
    return sc, cam


if globals().get("CHEM_BUILDINGS_NO_AUTORUN") is not True:
    SC, CAM = build()
    print("rendered:", g["render"](SC, CAM, "chem_buildings_sheet.png"))
