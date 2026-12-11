"""Crew world power lines (2026-12-10, owner): a main pole on the Coal Power Plant, a pole built into every building, and a
wire from the plant's pole to each building in range that draws power.

Run inside Blender (MCP execute_blender_code):
    g = {"__file__": PATH, "RUN": ["a"]}; exec(compile(open(PATH).read(), PATH, "exec"), g)
RUN picks the concepts (a, b); default both. Renders go to renders/ next to this file (gitignored).

Reuses mockup_crew_buildings.py (and through it mockup_metallurgy.py) so the buildings are the approved Forge glow ones.
    A "roof mast": a short steel mast with a crossarm stands on each building's roof; the plant carries a lattice
      tower with a transformer at its foot.
    B "service pole": a short iron pole with a meter box stands at each building's back corner, a conduit drops into
      the building; the plant has a tall H-frame with transformer drums.
Wires sag between the poles and carry small arc-blue beads (power flowing). A building out of range gets no wire and its
pole lamp stays dark.
"""
import math
import os

import bpy
from mathutils import Vector

_BASE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "mockup_crew_buildings.py")
_g = {"__file__": _BASE, "RUN": []}
exec(compile(open(_BASE, encoding="utf-8").read(), _BASE, "exec"), _g)
globals().update({k: v for k, v in _g.items() if not k.startswith("__") and k != "RUN"})

WIRE = (0.04, 0.04, 0.045)
LAMP_ON = (1.0, 0.75, 0.4)


def roof_z(x, y, top=30.0):
    """Height of whatever is built at (x, y): a ray straight down from above."""
    dg = bpy.context.evaluated_depsgraph_get()
    hit, loc, *_ = bpy.context.scene.ray_cast(dg, Vector((x, y, top)), Vector((0, 0, -1)))
    return loc.z if hit else 0.0


def catenary(a, b, sag, n=14):
    a, b = Vector(a), Vector(b)
    return [a.lerp(b, t) - Vector((0, 0, sag * 4 * t * (1 - t))) for t in (i / n for i in range(n + 1))]


def wire(a, b, M, live=True, sag=None, beads=4):
    d = (Vector(b) - Vector(a)).length
    pts = catenary(a, b, sag if sag is not None else 0.06 * d)
    tube("SM_Wire", pts, 0.035, P("MAT_Wire", WIRE, 0.6, 0.4), 4)
    if not live:
        return
    for k in range(beads):
        t = (k + 0.5) / beads
        i = t * (len(pts) - 1)
        p = pts[int(i)].lerp(pts[min(int(i) + 1, len(pts) - 1)], i - int(i))
        mesh("SM_Bead", sphere(0.09, 10, 5), glow("MAT_Bead", ARC, 5), p, sharp=None)


def insulators(points, M, name="MAT_LineIns"):
    ins = P(name, (0.2, 0.45, 0.35), 0, 0.1, coat=1.0, trans=0.3)
    for p in points:
        mesh("SM_Ins", lathe([(0.06, 0), (0.11, 0.05), (0.05, 0.1), (0.11, 0.15), (0.05, 0.2), (0.03, 0.28)], 16), ins, p, sharp=None)


# ================================================================ A: roof mast
def mast_a(x, y, live=True):
    """A short steel mast on the roof under (x, y): a crossarm with two insulators and a lamp. Returns the wire point."""
    M = mats()
    z0 = roof_z(x, y)
    h = 1.3
    bevel(mesh("SM_MastBase", box(0.4, 0.4, 0.12), M["iron"], (x, y, z0 + 0.06), sharp=30), 0.02, 1)
    mesh("SM_Mast", cyl(0.07, 0.06, h, 12), M["steel"], (x, y, z0 + h / 2))
    bevel(mesh("SM_MastArm", box(0.9, 0.1, 0.1), M["paint"], (x, y, z0 + h), sharp=30), 0.02, 1)
    insulators([(x - 0.35, y, z0 + h + 0.05), (x + 0.35, y, z0 + h + 0.05)], M)
    mesh("SM_MastLamp", sphere(0.08, 12, 6), glow("MAT_MastLamp" + ("" if live else "Off"), LAMP_ON if live else (0.05, 0.05, 0.05),
                                                  9 if live else 0), (x, y - 0.12, z0 + h - 0.25), sharp=None)
    return (x, y, z0 + h + 0.3)


def main_tower_a(x, y):
    """The plant's main pole: a lattice tower with two crossarms and a transformer box at its foot. Returns the wire point."""
    M = mats()
    top = 6.0
    legs = [(x + 0.55 * math.cos(a), y + 0.55 * math.sin(a)) for a in (math.radians(45 + 90 * k) for k in range(4))]
    head = [(x + 0.16 * math.cos(a), y + 0.16 * math.sin(a)) for a in (math.radians(45 + 90 * k) for k in range(4))]
    for (lx, ly), (hx, hy) in zip(legs, head):
        strut((lx, ly, 0), (hx, hy, top), 0.05, M["steel"], 8)
    for z in (1.2, 2.4, 3.6, 4.8):
        t = z / top
        ring = [(lx + (hx - lx) * t, ly + (hy - ly) * t, z) for (lx, ly), (hx, hy) in zip(legs, head)]
        for i in range(4):
            strut(ring[i], ring[(i + 1) % 4], 0.025, M["steel"], 6)
            strut(ring[i], ring[(i + 2) % 4], 0.018, M["steel"], 6)
    for z, w in ((top, 2.6), (top - 1.0, 1.8)):
        bevel(mesh("SM_TowerArm", box(w, 0.16, 0.16), M["paint"], (x, y, z), sharp=30), 0.02, 2)
    insulators([(x + s, y, top + 0.08) for s in (-1.1, 0, 1.1)] + [(x + s, y, top - 0.92) for s in (-0.75, 0.75)], M)
    bevel(mesh("SM_Xfmr", box(1.1, 0.8, 1.1), P("MAT_Xfmr", (0.25, 0.3, 0.27), 0.6, 0.45), (x + 1.2, y - 0.6, 0.55), sharp=30), 0.05, 2)
    for k in range(4):
        mesh("SM_XfmrFin", box(0.05, 0.75, 0.9), M["steel"], (x + 0.68 + k * 0.08, y - 0.6, 0.55))
    mesh("SM_XfmrArc", sphere(0.06, 10, 5), glow("MAT_XfmrArc", ARC, 12), (x + 1.2, y - 0.6, 1.2), sharp=None)
    tube("SM_Riser", [(x + 1.2, y - 0.6, 1.15), (x + 0.3, y - 0.2, 3.0), (x, y, top - 0.9)], 0.04, P("MAT_Wire", WIRE, 0.6, 0.4), 4)
    bevel(mesh("SM_TowerFooting", box(1.5, 1.5, 0.15), M["concrete"], (x, y, 0.075), sharp=30), 0.03, 2)
    return (x, y, top + 0.38)


# ================================================================ B: service pole
def pole_b(x, y, live=True):
    """A short iron service pole at the tile's corner: a meter box with a lamp, a conduit dropping into the building."""
    M = mats()
    h = 3.4
    mesh("SM_SvcPole", cyl(0.1, 0.08, h, 12), M["iron"], (x, y, h / 2))
    bevel(mesh("SM_SvcArm", box(0.7, 0.1, 0.1), M["paint"], (x, y, h - 0.1), sharp=30), 0.02, 1)
    insulators([(x - 0.25, y, h - 0.05), (x + 0.25, y, h - 0.05)], M)
    bevel(mesh("SM_Meter", box(0.4, 0.22, 0.55), P("MAT_Meter", (0.3, 0.32, 0.3), 0.7, 0.4), (x, y - 0.18, 1.3), sharp=30), 0.03, 2)
    mesh("SM_MeterLamp", box(0.22, 0.03, 0.12), glow("MAT_MeterLamp" + ("" if live else "Off"), LAMP_ON if live else (0.05, 0.05, 0.05),
                                                     6 if live else 0), (x, y - 0.3, 1.42), sharp=None)
    tube("SM_Conduit", [(x, y - 0.18, 1.0), (x, y - 0.18, 0.15), (x - 0.6, y - 0.6, 0.12)], 0.035, M["steel"], 3)
    return (x, y, h + 0.25)


def main_hframe_b(x, y):
    """The plant's main pole: a tall H-frame of two iron poles, a double crossarm and three transformer drums."""
    M = mats()
    top = 6.0
    for s in (-0.8, 0.8):
        mesh("SM_HPole", cyl(0.14, 0.11, top, 16), M["iron"], (x + s, y, top / 2))
    for z in (top - 0.1, top - 0.8):
        bevel(mesh("SM_HArm", box(2.8, 0.16, 0.16), M["paint"], (x, y, z), sharp=30), 0.02, 2)
    strut((x - 0.8, y, 2.5), (x + 0.8, y, top - 0.9), 0.04, M["steel"], 6)
    strut((x + 0.8, y, 2.5), (x - 0.8, y, top - 0.9), 0.04, M["steel"], 6)
    insulators([(x + s, y, top - 0.02) for s in (-1.2, 0, 1.2)], M)
    bevel(mesh("SM_HPlatform", box(2.0, 0.7, 0.1), M["steel"], (x, y - 0.1, 3.0), sharp=30), 0.02, 1)
    for k in range(3):
        px = x - 0.6 + k * 0.6
        mesh("SM_Drum", cyl(0.22, 0.22, 0.8, 20), P("MAT_Drum", (0.25, 0.3, 0.27), 0.6, 0.45), (px, y - 0.1, 3.45))
        mesh("SM_DrumArc", sphere(0.05, 10, 5), glow("MAT_DrumArc", ARC, 12), (px, y - 0.1, 3.92), sharp=None)
    return (x, y, top + 0.3)


# ================================================================ sheets
BUILDINGS = (
    ("Roaster", lambda p: roaster_hearth(p), (-10.0, -4.0)),
    ("Metal Harvester", lambda p: harvester_drill(p, SEAMS[0][1]), (-3.6, -7.0)),
    ("Rolling Mill", lambda p: mill_rod(p), (3.6, -7.0)),
    ("Electrolysis Cell", lambda p: cell_hooded(p), (10.0, -4.0)),
)
FAR = ("Out of range: no wire", lambda p: roaster_hearth(p), (17.5, 4.0))


def sheet(concept):
    reset()
    engine(64)
    coal_plant((0, 6.0, 0))
    for _, fn, (bx, by) in BUILDINGS + (FAR,):
        fn((bx, by, 0))
    bpy.context.view_layer.update()
    main = main_tower_a(4.6, 3.0) if concept == "a" else main_hframe_b(4.6, 2.6)
    for i, (t, _, (bx, by)) in enumerate(BUILDINGS + (FAR,)):
        live = i < len(BUILDINGS)
        end = mast_a(bx + 0.9, by + 0.9, live) if concept == "a" else pole_b(bx + 1.55, by + 1.55, live)
        if live:
            wire(main, end, None)
        label(t, (bx, by - 2.55, 0.3), 0.36)
    label("Coal Power Plant (main pole)", (0, 1.4, 0.3), 0.4)
    floor(200, -0.4)
    lights((2, -1, 0), 26)
    camera((3.5, -0.8, 1.5), 32, (2000, 1300))
    render(f"crew_power_{concept}.png")


SHEETS = {"a": lambda: sheet("a"), "b": lambda: sheet("b")}
for _s in globals().get("RUN", list(SHEETS)):
    SHEETS[_s]()
