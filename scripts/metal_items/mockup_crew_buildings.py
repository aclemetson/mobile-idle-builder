"""Crew world (Engineering) building concepts in the "Forge glow" look (2026-12-09, owner: "keep the aesthetic").

Run inside Blender (MCP execute_blender_code):
    g = {"__file__": PATH, "RUN": ["prod1"]}; exec(compile(open(PATH).read(), PATH, "exec"), g)
RUN picks the sheets (prod1, prod2, base, site); default all. Renders go to renders/ next to this file (gitignored).

Reuses mockup_metallurgy.py (materials, tiles, lights, camera, bloom) so every concept matches the approved sheet:
dark cast iron, molten orange cracks for heat, safety-yellow machine paint, red firebrick, warm brown ground, each
building showing its process. A tile is 4 x 4 units; ground at z = 0; the camera looks from the front (-y), above.

Production buildings get two options each (A, B); the Blast Furnace is Forge B from the approved sheet (owner pick
2026-12-09). Base buildings get one option each at their real footprint (dock 3x2, plant/lab/quarters 2x2, site 4x4).
"""
import math
import os
import random

import bmesh
import bpy
from mathutils import Euler, Vector, noise

_BASE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "mockup_metallurgy.py")
_g = {"__file__": _BASE, "RUN": []}
exec(compile(open(_BASE, encoding="utf-8").read(), _BASE, "exec"), _g)
globals().update({k: v for k, v in _g.items() if not k.startswith("__") and k != "RUN"})

COPPER = (0.85, 0.45, 0.25)
VIOLET = (0.75, 0.35, 1.0)     # antimatter
ARC = (0.55, 0.75, 1.0)        # electric



def piece(name):
    """Objects made after this belong to `name` (bake_meshes.py splits a building into its moving pieces)."""
    _g["PIECE"] = name


# Where each moving piece turns or slides from, for a building built at the origin (bake_meshes.py reads it).
MOVING = {
    "roaster": {"spin": (-0.2, 0.3, 0.0)},        # the rabble shaft and its gear
    "dome": {"spin": (-0.1, 0.25, 0.0)},          # the roof fan
    "ring": {"spin": (0.0, 0.15, 0.0)},           # the violet bunch round the ring
    "gantry": {"slide": (-0.3, 0.2, 0.0)},        # trolley, hoist and the frame it carries
}

# ================================================================ shared pieces
def pad(loc, w=1, h=1, seam=None, concrete=False):
    """Ground for a w x h footprint (cells of 4 units), centred on loc. Also starts the building's body piece."""
    piece("body")
    if concrete:
        m = rock_mat("MAT_Concrete", (0.3, 0.28, 0.26), (0.38, 0.35, 0.32), (0.75, 0.95), scale=5)
    elif seam:
        m = seam_ground(f"MAT_PadSeam{loc[0]}", seam)
    else:
        m = rock_mat("MAT_Tile", TILE, (0.24, 0.165, 0.12), (0.8, 0.95), scale=1)
    bm = box(4 * w - 0.1, 4 * h - 0.1, 0.25)
    bmesh.ops.subdivide_edges(bm, edges=bm.edges[:], cuts=10 * max(w, h), use_grid_fill=True)
    for v in bm.verts:
        if v.co.z > 0 and not concrete:
            v.co.z += 0.05 * noise.noise(v.co * 1.4 + Vector(loc))
    bevel(mesh("SM_Pad", bm, m, (loc[0], loc[1], -0.125), sharp=50), 0.04, 2)["piece"] = "tile"


def wall_brick(name, scale=7.0, a=(0.3, 0.12, 0.07), b=(0.22, 0.08, 0.05)):
    """Brick for walls and stacks: the 2D brick texture turned upright (x, z), so vertical faces get courses, not stripes."""
    m = P(name, a, 0, 0.85)
    nt = m.node_tree
    tc = nt.nodes.new("ShaderNodeTexCoord")
    mp = nt.nodes.new("ShaderNodeMapping")
    mp.inputs["Rotation"].default_value = (math.pi / 2, 0, 0)
    t = nt.nodes.new("ShaderNodeTexBrick")
    t.inputs["Scale"].default_value = scale
    t.inputs["Color1"].default_value = (*a, 1)
    t.inputs["Color2"].default_value = (*b, 1)
    t.inputs["Mortar"].default_value = (0.05, 0.04, 0.035, 1)
    t.inputs["Mortar Size"].default_value = 0.025
    nt.links.new(tc.outputs["Object"], mp.inputs["Vector"])
    nt.links.new(mp.outputs["Vector"], t.inputs["Vector"])
    nt.links.new(t.outputs["Color"], _p(m).inputs["Base Color"])
    return m


def mats():
    return {
        "iron": rock_mat("MAT_CastIron", IRON, (0.18, 0.16, 0.15), (0.35, 0.65), metal=0.8, scale=3),
        "steel": P("MAT_CrewSteel", (0.22, 0.21, 0.2), 0.9, 0.35),
        "bright": P("MAT_Bright", (0.62, 0.62, 0.64), 1.0, 0.22),
        "bolt": P("MAT_Bolt", (0.35, 0.33, 0.3), 1.0, 0.35),
        "paint": P("MAT_Paint", PAINT, 0.3, 0.38, coat=0.4),
        "copper": P("MAT_CuBus", COPPER, 1.0, 0.28),
        "rubber": P("MAT_Rubber", (0.035, 0.035, 0.035), 0, 0.7),
        "glass": P("MAT_Glass", (0.85, 0.92, 1.0), 0, 0.04, trans=1.0),
        "brick": brick("MAT_Brick", scale=7),
        "wall": wall_brick("MAT_WallBrick", 2.2),
        "concrete": rock_mat("MAT_ConcretePart", (0.33, 0.31, 0.29), (0.42, 0.39, 0.36), (0.75, 0.95), scale=6),
    }


def sparks(at, n, seed, spread=0.4, up=0.8, es=12):
    rnd = random.Random(seed)
    sm = glow(f"MAT_Spark{seed}", heat_rgb(1.0), es)
    for _ in range(n):
        p = Vector(at) + Vector((rnd.uniform(-spread, spread), rnd.uniform(-spread, spread), rnd.random() * up))
        d = Vector((rnd.uniform(-1, 1), rnd.uniform(-1, 1), rnd.uniform(0.2, 1))).normalized()
        strut(p, p + d * rnd.uniform(0.05, 0.14), 0.007, sm, 4)


def bands(c, r, zs, m, seg=48):
    for z in zs:
        mesh("SM_Band", torus(r, 0.045, seg, 8), m, (c[0], c[1], z), sharp=None)


def drum(a, b, r, m, seg=40):
    """A cylinder lying between two points (kiln, rolls, tanks)."""
    return strut(a, b, r, m, seg)


def ring_on(a, b, t, R_, r, m):
    """A torus around the a-b axis at fraction t."""
    a, b = Vector(a), Vector(b)
    p = a + (b - a) * t
    return mesh("SM_Ring", torus(R_, r, 48, 10), m, p, (b - a).to_track_quat("Z", "Y").to_euler(), sharp=None)


def chimney(x, y, h, r, M, glow_top=0.45):
    mesh("SM_Chimney", lathe([(r * 1.15, 0), (r * 1.15, 0.3), (r, 0.4), (r * 0.82, h)], 32, True, False),
         wall_brick("MAT_StackBrick", 4.5), (x, y, 0), sharp=50)
    bands((x, y), r * 0.9, [h * 0.35, h * 0.7], M["iron"], 32)
    mesh("SM_ChimneyLip", torus(r * 0.84, 0.06, 32, 8), M["iron"], (x, y, h), sharp=None)
    mesh("SM_ChimneyGlow", cyl(r * 0.78, r * 0.78, 0.03, 32), glow("MAT_ChimGlow", heat_rgb(glow_top), 3), (x, y, h - 0.05))


def window(loc, w, h, color=(1.0, 0.7, 0.35), es=2.0, rot=(0, 0, 0)):
    mesh("SM_Window", box(w, 0.04, h), P("MAT_Win", (0.08, 0.1, 0.12), 0, 0.05, color, es), loc, rot)


# ================================================================ Roaster
def roaster_kiln(loc):
    """Roaster A: a rotary kiln on riding rings; ore falls in at the high end, glowing calcine drops out of the hood."""
    x, y, _ = loc
    pad(loc)
    M = mats()
    a = Vector((x + 1.55, y + 0.35, 1.25))      # feed end, high
    b = Vector((x - 1.2, y + 0.35, 0.95))       # firing end, low
    drum(a, b, 0.5, M["iron"])
    for t in (0.22, 0.72):
        ring_on(a, b, t, 0.56, 0.07, M["bright"])
        p = a + (b - a) * t
        bevel(mesh("SM_Pier", box(0.45, 1.0, p.z - 0.5), M["concrete"], (p.x, p.y, (p.z - 0.5) / 2), sharp=30), 0.03, 2)
        for s in (-0.32, 0.32):
            mesh("SM_Roller", cyl(0.13, 0.13, 0.22, 20), M["steel"], (p.x, p.y + s, p.z - 0.52), (0, math.pi / 2, 0))
    mesh("SM_Girth", torus(0.55, 0.05, 48, 8), M["paint"], a + (b - a) * 0.47, (b - a).to_track_quat("Z", "Y").to_euler(), sharp=None)
    bevel(mesh("SM_Motor", box(0.5, 0.4, 0.35), M["paint"], (x + 0.1, y - 0.55, 0.3), sharp=30), 0.04, 2)
    # firing hood with a glowing eye at the low end
    bevel(mesh("SM_Hood", box(0.6, 1.4, 1.6), M["iron"], (x - 1.55, y + 0.35, 0.8), sharp=30), 0.05, 3)
    mesh("SM_HoodEye", cyl(0.22, 0.22, 0.05, 24), glow("MAT_HoodEye", heat_rgb(0.8), 7), (x - 1.55, y - 0.37, 0.95), (math.pi / 2, 0, 0))
    mesh("SM_Burner", cyl(0.08, 0.08, 0.7, 16), M["copper"], (x - 1.55, y - 0.5, 1.45), (math.pi / 2, 0, 0))
    # feed hopper at the high end
    mesh("SM_Hopper", lathe([(0.12, 0), (0.45, 0.55), (0.48, 0.62)], 4, False, False), M["paint"], (x + 1.6, y + 0.35, 1.55),
         (0, 0, math.pi / 4), sharp=30)
    for k in range(4):
        mesh("SM_FeedOre", rock(0.1, 70 + k, 0.3, cuts=2, sub=2), P("MAT_FOre", (0.28, 0.08, 0.06), 0.5, 0.5),
             (x + 1.6 + (k % 2 - 0.5) * 0.2, y + 0.35 + (k // 2 - 0.5) * 0.2, 2.1), sharp=28)
    # calcine pile, still glowing
    for k in range(6):
        r = mesh("SM_Calcine", rock(0.16, 90 + k, 0.3, cuts=3, sub=3), hot(P(f"MAT_Calc{k}", (0.35, 0.1, 0.06), 0.2, 0.6), 0.55 - k * 0.07),
                 (x - 1.25 + (k % 3) * 0.28, y - 1.05 - (k // 3) * 0.3, 0.1), sharp=28)


def roaster_hearth(loc):
    """Roaster B: a multiple-hearth tower in brick and bands; glowing hearth doors, a turning rabble shaft on top."""
    x, y, _ = loc
    pad(loc)
    M = mats()
    c = Vector((x - 0.2, y + 0.3, 0))
    mesh("SM_Tower", lathe([(1.05, 0), (1.05, 2.5), (0.95, 2.6), (0.95, 2.7)], 48, True, True), M["brick"], c, sharp=50)
    bands(c, 1.07, [0.2, 0.8, 1.4, 2.0, 2.45], M["iron"])
    dg = glow("MAT_HearthDoor", heat_rgb(0.75), 6)
    for k, z in enumerate((0.5, 1.1, 1.7, 2.25)):
        for a in (-0.5, 0.35):
            ang = -math.pi / 2 + a + k * 0.15
            p = Vector((c.x + 1.04 * math.cos(ang), c.y + 1.04 * math.sin(ang), z))
            rot = Vector((math.cos(ang), math.sin(ang), 0)).to_track_quat("Z", "Y").to_euler()
            mesh("SM_DoorFrame", box(0.34, 0.26, 0.08), M["iron"], p, rot, sharp=30)
            mesh("SM_Door", box(0.24, 0.16, 0.04), dg, p + Vector((math.cos(ang), math.sin(ang), 0)) * 0.03, rot)
    # rabble shaft drive on top (the shaft, its gear and cap turn)
    bevel(mesh("SM_Drive", box(0.55, 0.4, 0.35), M["paint"], (c.x + 0.55, c.y, 2.9), sharp=30), 0.04, 2)
    piece("spin")
    mesh("SM_Shaft", cyl(0.12, 0.12, 0.7, 24), M["steel"], (c.x, c.y, 3.05))
    mesh("SM_Gear", torus(0.32, 0.07, 32, 8), M["paint"], (c.x, c.y, 2.95), sharp=None)
    for k in range(4):
        mesh("SM_Tooth", box(0.12, 0.08, 0.1), M["paint"], (c.x + 0.4 * math.cos(k * math.pi / 2), c.y + 0.4 * math.sin(k * math.pi / 2), 2.95),
             (0, 0, k * math.pi / 2), sharp=30)
    mesh("SM_ShaftTop", cyl(0.2, 0.2, 0.08, 24), M["bolt"], (c.x, c.y, 3.42))
    piece("body")
    # feed chute and gas offtake
    tube("SM_Offtake", [(c.x - 0.5, c.y + 0.3, 2.7), (c.x - 0.7, c.y + 0.4, 3.2), (c.x - 1.3, c.y + 0.6, 3.25),
                        (c.x - 1.6, c.y + 0.7, 2.6), (c.x - 1.6, c.y + 0.7, 0.4)], 0.14, M["iron"], 6)
    strut((x + 1.7, y + 1.6, 0.3), (c.x + 0.6, c.y + 0.2, 2.75), 0.1, M["paint"], 4)
    # discharge spout, glowing calcine into a bogie
    mesh("SM_Spout", cyl(0.14, 0.2, 0.4, 16), M["iron"], (c.x + 0.6, c.y - 0.95, 0.35), (0.7, 0, 0))
    tube("SM_Stream", [(c.x + 0.6, c.y - 1.12, 0.2), (c.x + 0.62, c.y - 1.3, 0.05)], 0.05, glow("MAT_Stream", heat_rgb(0.7), 6), 4)
    bevel(mesh("SM_Bogie", box(0.7, 0.55, 0.35, 1.15), M["steel"], (c.x + 0.6, c.y - 1.45, 0.25), sharp=30), 0.03, 2)
    mesh("SM_BogieLoad", box(0.62, 0.48, 0.05), molten("MAT_BogieLoad", 0.55, 3, 6), (c.x + 0.6, c.y - 1.45, 0.43), sharp=None)


# ================================================================ Rolling Mill
def mill_stand(cx, cy, M, w=1.5, roll_r=0.3, top=1.9):
    """Two yellow housings with a cap beam and a pair of rolls between them (rolling toward -y)."""
    for s in (-1, 1):
        bevel(mesh("SM_Housing", box(0.32, 0.7, top), M["paint"], (cx + s * (w / 2 + 0.16), cy, top / 2), sharp=30), 0.04, 3)
        mesh("SM_Window", box(0.34, 0.4, 0.9), M["iron"], (cx + s * (w / 2 + 0.16), cy, 0.95), sharp=30)
    bevel(mesh("SM_Cap", box(w + 0.75, 0.75, 0.28), M["paint"], (cx, cy, top + 0.14), sharp=30), 0.04, 3)
    for z in (0.38, 0.38 + 2 * roll_r + 0.12):
        drum((cx - w / 2 - 0.3, cy, z), (cx + w / 2 + 0.3, cy, z), roll_r, M["bright"])
    for k in range(2):                                       # screw-downs
        mesh("SM_Screw", cyl(0.07, 0.07, 0.5, 12), M["steel"], (cx + (k - 0.5) * (w + 0.32), cy, top + 0.5))


def mill_two_high(loc):
    """Rolling Mill A: a yellow two-high stand squeezing a glowing slab; it leaves thinner and cooling on the roller table."""
    x, y, _ = loc
    pad(loc)
    M = mats()
    mill_stand(x, y + 0.15, M)
    for k in range(12):                                      # roller table
        yy = y + 1.75 - k * 0.32
        if abs(yy - y - 0.15) < 0.4:
            continue
        mesh("SM_TableRoll", cyl(0.09, 0.09, 1.3, 16), M["steel"], (x, yy, 0.55), (0, math.pi / 2, 0))
    for s in (-0.72, 0.72):
        bevel(mesh("SM_TableRail", box(0.1, 3.6, 0.3), M["iron"], (x + s, y, 0.4), sharp=30), 0.02, 2)
    bevel(mesh("SM_SlabIn", box(1.0, 1.3, 0.22), molten("MAT_SlabIn", 0.85, 4.5, 4), (x, y + 1.15, 0.75), sharp=30), 0.04, 2)
    for k, h in enumerate((0.7, 0.45, 0.22)):
        bevel(mesh("SM_SlabOut", box(0.95, 0.42, 0.1), hot(P(f"MAT_SlabOut{k}", (0.5, 0.52, 0.56), 0.85, 0.3), h),
                   (x, y - 0.45 - k * 0.46, 0.69), sharp=30), 0.02, 2)
    # drive motor + spindles on the side
    mesh("SM_DriveMotor", cyl(0.35, 0.35, 0.8, 32), M["steel"], (x + 1.45, y + 0.15, 0.75), (0, math.pi / 2, 0), sharp=40)
    for z in (0.38, 1.0):
        drum((x + 1.05, y + 0.15, z), (x + 1.25, y + 0.15, 0.75), 0.06, M["bolt"], 12)
    # steam from the descaler
    sm = P("MAT_Steam", (0.9, 0.9, 0.9), 0, 0.5, (0.8, 0.75, 0.7), 0.4, alpha=0.35)
    for k in range(5):
        mesh("SM_Steam", sphere(0.12 + 0.05 * k, 16, 8), sm, (x - 0.3 + 0.15 * k, y + 0.7, 1.0 + 0.18 * k), sharp=None)


def mill_rod(loc):
    """Rolling Mill B: a compact rod stand feeding a laying head; glowing loops spiral onto a cooling conveyor."""
    x, y, _ = loc
    pad(loc)
    M = mats()
    mill_stand(x - 0.9, y + 0.9, M, w=0.9, roll_r=0.22, top=1.45)
    bevel(mesh("SM_Billet", box(0.35, 1.0, 0.35), molten("MAT_Billet", 0.9, 5, 5), (x - 0.9, y + 1.75, 0.62), sharp=30), 0.04, 2)
    tube("SM_Rod", [(x - 0.9, y + 0.6, 0.62), (x - 0.7, y + 0.1, 0.75), (x - 0.2, y - 0.2, 1.05)], 0.035,
         glow("MAT_Rod", heat_rgb(0.85), 8), 4)
    # laying head: a tilted cone that throws the rod into rings
    mesh("SM_LayingHead", cyl(0.42, 0.2, 0.55, 32, False), M["paint"], (x + 0.05, y - 0.3, 1.0),
         Euler((math.radians(-60), 0, math.radians(-30))), sharp=40)
    # loops lying on a conveyor, cooling from orange to copper
    bevel(mesh("SM_Conveyor", box(1.6, 2.2, 0.15), M["rubber"], (x + 0.8, y - 0.9, 0.4), (0, 0, math.radians(-30)), sharp=30), 0.03, 2)
    d = Vector((math.sin(math.radians(30)), -math.cos(math.radians(30)), 0))
    for k in range(9):
        h = max(0.0, 0.85 - k * 0.11)
        m = hot(P(f"MAT_Loop{k}", COPPER, 1.0, 0.3), h)
        p = Vector((x + 0.45, y - 0.3, 0.55)) + d * (k * 0.2)
        mesh("SM_Loop", torus(0.55, 0.03, 40, 6), m, p, Euler((0.22, 0, math.radians(-30))), sharp=None)
    mesh("SM_Coil", torus(0.38, 0.14, 40, 12), P("MAT_CoilDone", COPPER, 1.0, 0.3), (x + 1.35, y - 1.55, 0.55), sharp=None)
    for s in (-1, 1):
        mesh("SM_CoilHook", cyl(0.05, 0.05, 1.3, 12), M["steel"], (x + 1.35 + s * 0.05, y - 1.55, 1.0))


# ================================================================ Electrolysis Cell
def cell_potline(loc):
    """Electrolysis Cell A: three pots in a row; carbon anodes hang from copper bus bars into a crust with molten seams."""
    x, y, _ = loc
    pad(loc)
    M = mats()
    carbon = P("MAT_Carbon", (0.05, 0.05, 0.05), 0.2, 0.7)
    for k in range(3):
        px = x - 1.15 + k * 1.15
        bevel(mesh("SM_Pot", box(1.0, 2.6, 0.7), M["iron"], (px, y + 0.2, 0.35), sharp=30), 0.04, 2)
        for s in (-1, 1):
            for j in range(4):
                mesh("SM_Cradle", box(1.04, 0.06, 0.72), M["steel"], (px, y + 0.2 + s * (0.4 + j * 0.25), 0.36), sharp=30)
        mesh("SM_Crust", box(0.88, 2.45, 0.04), molten(f"MAT_Crust{k}", 0.7, 3.5, 7), (px, y + 0.2, 0.71), sharp=None)
        for j in range(4):
            ay = y - 0.6 + j * 0.53
            bevel(mesh("SM_Anode", box(0.6, 0.38, 0.35), carbon, (px, ay, 0.85), sharp=30), 0.03, 2)
            mesh("SM_Rod", cyl(0.04, 0.04, 0.9, 10), M["copper"], (px, ay, 1.45))
        drum((px, y - 0.95, 1.9), (px, y + 1.4, 1.9), 0.09, M["copper"], 16)
        # tap hole: silver aluminium
        mesh("SM_Tap", cyl(0.13, 0.13, 0.04, 24), P("MAT_AlMelt", (0.8, 0.82, 0.85), 1.0, 0.1, (1.0, 0.85, 0.7), 1.2),
             (px, y - 1.12, 0.72), sharp=None)
    for s in (-1, 1):                                         # the line's main bus
        drum((x - 1.75, y + s * 1.25, 1.9), (x + 1.75, y + s * 1.25, 1.9), 0.11, M["copper"], 16)
        for k in (-1.7, 1.7):
            strut((x + k, y + s * 1.25, 0), (x + k, y + s * 1.25, 1.9), 0.06, M["paint"], 8)
    ag = glow("MAT_Arc", ARC, 8)
    rnd = random.Random(4)
    for k in range(5):                                        # a little electric shimmer on the bus
        p = Vector((x - 1.5 + k * 0.75, y - 1.25, 1.9))
        q = p + Vector((rnd.uniform(-0.1, 0.1), rnd.uniform(-0.15, 0), rnd.uniform(0.12, 0.25)))
        strut(p, q, 0.01, ag, 4)


def cell_hooded(loc):
    """Electrolysis Cell B: one big ribbed cell under a hood; heavy copper bus enters, a crucible taps silver aluminium."""
    x, y, _ = loc
    pad(loc)
    M = mats()
    c = Vector((x - 0.15, y + 0.35, 0))
    bevel(mesh("SM_CellBody", box(2.6, 1.9, 0.9), M["iron"], (c.x, c.y, 0.45), sharp=30), 0.08, 3)
    for k in range(11):                                       # cooling ribs
        mesh("SM_Rib", box(0.05, 1.98, 0.82), M["steel"], (c.x - 1.2 + k * 0.24, c.y, 0.45), sharp=30)
    bevel(mesh("SM_HoodCell", box(2.4, 1.6, 0.7, 0.85), M["paint"], (c.x, c.y, 1.25), sharp=30), 0.06, 3)
    mesh("SM_HoodSlot", box(2.0, 0.04, 0.12), glow("MAT_HoodSlot", heat_rgb(0.65), 5), (c.x, c.y - 0.79, 1.02))
    tube("SM_Duct", [(c.x, c.y + 0.3, 1.6), (c.x, c.y + 0.3, 2.3), (c.x + 0.5, c.y + 0.9, 2.6), (c.x + 1.6, c.y + 1.3, 2.6)],
         0.2, M["iron"], 6)
    for s in (-1, 1):                                         # copper bus risers
        for j in range(3):
            pts = [(c.x + s * 1.75, c.y - 0.6 + j * 0.55, 0.1), (c.x + s * 1.75, c.y - 0.6 + j * 0.55, 1.0),
                   (c.x + s * 1.32, c.y - 0.6 + j * 0.55, 1.2)]
            tube("SM_Bus", pts, 0.08, M["copper"], 4)
    # transformer cabinet with insulators
    bevel(mesh("SM_Transformer", box(0.6, 0.8, 0.9), M["steel"], (x + 1.4, y - 1.2, 0.45), sharp=30), 0.04, 2)
    ins = P("MAT_Insulator", (0.45, 0.25, 0.15), 0.0, 0.15, coat=1.0)
    for k in range(3):
        mesh("SM_Insulator", lathe([(0.07, 0), (0.12, 0.05), (0.06, 0.1), (0.12, 0.15), (0.06, 0.2), (0.1, 0.25), (0.04, 0.32)], 16),
             ins, (x + 1.25 + k * 0.15, y - 1.2, 0.9), sharp=None)
    # tapping crucible of aluminium
    mesh("SM_Crucible", lathe([(0.001, 0), (0.3, 0.02), (0.38, 0.5), (0.35, 0.5), (0.27, 0.06), (0.001, 0.06)], 32, False, False),
         M["iron"], (x - 1.3, y - 1.2, 0), sharp=40)
    mesh("SM_AlPool", cyl(0.34, 0.34, 0.03, 32), P("MAT_AlPool", (0.8, 0.82, 0.85), 1.0, 0.08, (1.0, 0.88, 0.75), 1.5),
         (x - 1.3, y - 1.2, 0.42), sharp=None)
    tube("SM_Siphon", [(c.x - 0.9, c.y - 0.7, 1.0), (x - 1.25, y - 0.8, 1.3), (x - 1.3, y - 1.15, 0.6)], 0.05, M["steel"], 4)


# ================================================================ Fab
def fab_puller(loc):
    """Fab A: a crystal puller; a glowing silicon boule rises behind the viewport, finished wafers shimmer in a rack."""
    x, y, _ = loc
    pad(loc)
    M = mats()
    c = Vector((x - 0.45, y + 0.35, 0))
    bevel(mesh("SM_Cabinet", box(1.6, 1.5, 0.8), M["paint"], (c.x, c.y, 0.4), sharp=30), 0.05, 3)
    mesh("SM_Chamber", lathe([(0.6, 0.8), (0.65, 0.85), (0.65, 1.75), (0.45, 2.05), (0.2, 2.15), (0.2, 3.1), (0.25, 3.2), (0.25, 3.35)],
                             48, True, True), M["bright"], c, sharp=40)
    bands(c, 0.67, [1.0, 1.55], M["steel"])
    # viewport: glass into a glowing hot zone with the boule
    mesh("SM_Port", torus(0.24, 0.05, 32, 8), M["steel"], (c.x, c.y - 0.64, 1.3), (math.pi / 2, 0, 0), sharp=None)
    mesh("SM_PortGlow", cyl(0.22, 0.22, 0.03, 32), glow("MAT_PortGlow", heat_rgb(0.75), 6), (c.x, c.y - 0.62, 1.3), (math.pi / 2, 0, 0))
    mesh("SM_Boule", lathe([(0.001, 1.45), (0.12, 1.5), (0.17, 1.6), (0.17, 2.0), (0.05, 2.2), (0.02, 2.6)], 32, True, False),
         P("MAT_Boule", (0.3, 0.3, 0.34), 0.9, 0.15, heat_rgb(0.4), 0.6), (c.x, c.y, 0), sharp=None)
    mesh("SM_PullHead", cyl(0.32, 0.32, 0.35, 32), M["paint"], (c.x, c.y, 3.5))
    mesh("SM_Cable", cyl(0.015, 0.015, 0.4, 6), M["steel"], (c.x, c.y, 3.15))
    # wafer rack
    bevel(mesh("SM_Rack", box(0.9, 0.7, 0.9), M["iron"], (x + 1.2, y - 0.9, 0.45), sharp=30), 0.03, 2)
    wm = P("MAT_Wafer", (0.35, 0.36, 0.42), 1.0, 0.05, film=420)
    for k in range(7):
        mesh("SM_Wafer", cyl(0.3, 0.3, 0.015, 40), wm, (x + 0.95 + k * 0.08, y - 0.9, 1.2), (0, math.radians(75), 0), sharp=None)
    # gas bottles
    for k in range(2):
        mesh("SM_Bottle", lathe([(0.14, 0), (0.14, 0.75), (0.08, 0.88), (0.04, 0.95)], 24, True, True),
             P(f"MAT_Bottle{k}", ((0.2, 0.35, 0.6), (0.6, 0.6, 0.62))[k], 0.3, 0.35, coat=0.6), (x + 1.3 + k * 0.32, y + 1.2, 0))
    tube("SM_GasLine", [(x + 1.3, y + 1.2, 0.95), (x + 0.6, y + 1.0, 1.1), (c.x + 0.5, c.y + 0.3, 1.2)], 0.02, M["copper"], 3)


def fab_furnace(loc):
    """Fab B: a bank of diffusion tubes glowing inside an open steel cabinet; quartz wafer boats wait at the mouths."""
    x, y, _ = loc
    pad(loc)
    M = mats()
    cy = y + 0.6
    bevel(mesh("SM_Cab", box(3.3, 1.6, 2.4), M["iron"], (x, cy + 0.2, 1.2), sharp=30), 0.05, 3)
    mesh("SM_CabFace", box(3.0, 0.1, 2.0), P("MAT_Dark", (0.02, 0.02, 0.02), 0, 0.8), (x, cy - 0.58, 1.25), sharp=30)
    quartz = P("MAT_Quartz", (0.95, 0.97, 1.0), 0, 0.02, trans=1.0, ior=1.46)
    for k, z in enumerate((0.55, 1.15, 1.75)):
        h = 0.8 - 0.1 * k
        drum((x - 1.35, cy - 0.62, z), (x + 1.35, cy - 0.62, z), 0.22, quartz, 32)
        drum((x - 1.3, cy - 0.62, z), (x + 1.3, cy - 0.62, z), 0.16, glow(f"MAT_TubeCore{k}", heat_rgb(h), 4), 24)
        for j in range(5):
            mesh("SM_Heater", torus(0.25, 0.03, 32, 6), M["copper"], (x - 1.0 + j * 0.5, cy - 0.62, z), (0, math.pi / 2, 0), sharp=None)
    # control column + boats on a loading table
    bevel(mesh("SM_Control", box(0.5, 0.5, 1.6), M["paint"], (x + 1.55, y - 1.2, 0.8), sharp=30), 0.04, 2)
    for k in range(3):
        mesh("SM_Lamp", sphere(0.05, 12, 6), glow(f"MAT_Lamp{k}", ((0.3, 1, 0.4), (1, 0.6, 0.1), (1, 0.6, 0.1))[k], 6),
             (x + 1.55, y - 1.46, 1.3 - k * 0.15), sharp=None)
    bevel(mesh("SM_LoadTable", box(2.2, 0.7, 0.6), M["steel"], (x - 0.4, y - 1.3, 0.3), sharp=30), 0.03, 2)
    wm = P("MAT_Wafer2", (0.35, 0.36, 0.42), 1.0, 0.05, film=380)
    for b_ in range(2):
        bx = x - 1.0 + b_ * 1.1
        mesh("SM_Boat", box(0.8, 0.25, 0.06), quartz, (bx, y - 1.3, 0.63))
        for k in range(8):
            mesh("SM_BoatWafer", cyl(0.14, 0.14, 0.012, 32), wm, (bx - 0.3 + k * 0.085, y - 1.3, 0.78), (0, math.pi / 2, 0), sharp=None)


# ================================================================ Assembly Line
def robot_arm(base, M, reach=(0.9, 0.6), yaw=0.0, tip_glow=True, seed=1):
    """A yellow six-axis arm: base, shoulder, upper arm, forearm, wrist; returns the tool point."""
    bx, by, bz = base
    mesh("SM_ArmBase", cyl(0.32, 0.38, 0.25, 32), M["steel"], (bx, by, bz + 0.125))
    mesh("SM_ArmTurret", cyl(0.25, 0.25, 0.3, 32), M["paint"], (bx, by, bz + 0.4))
    d = Vector((math.cos(yaw), math.sin(yaw), 0))
    sh = Vector((bx, by, bz + 0.6))
    el = sh + d * reach[0] * 0.45 + Vector((0, 0, reach[0] * 0.85))
    wr = el + d * reach[1] * 1.1 + Vector((0, 0, -reach[1] * 0.55))
    for a, b, r in ((sh, el, 0.12), (el, wr, 0.09)):
        bevel(strut(a, b, r, M["paint"], 16), 0.0, 1)
    for p, r in ((sh, 0.17), (el, 0.14), (wr, 0.1)):
        mesh("SM_Joint", sphere(r, 24, 12), M["steel"], p, sharp=None)
    tip = wr + Vector((0, 0, -0.35))
    strut(wr, tip, 0.04, M["bright"], 10)
    if tip_glow:
        mesh("SM_Torch", sphere(0.05, 12, 6), glow(f"MAT_Torch{seed}", heat_rgb(1.0), 14), tip, sharp=None)
        sparks(tip, 18, seed, 0.25, 0.4)
    return tip


def board(loc, M, k=0):
    """A part on the jig: a dark board with copper traces and a glowing chip."""
    bevel(mesh("SM_Board", box(0.7, 0.5, 0.04), P(f"MAT_Board{k}", (0.06, 0.12, 0.08), 0.1, 0.4), loc, sharp=30), 0.01, 1)
    for j in range(4):
        mesh("SM_Trace", box(0.6, 0.02, 0.01), M["copper"], (loc[0], loc[1] - 0.18 + j * 0.12, loc[2] + 0.025))
    mesh("SM_Chip", box(0.16, 0.16, 0.04), glow(f"MAT_Chip{k}", heat_rgb(0.5), 3), (loc[0] + 0.12, loc[1], loc[2] + 0.04))


def assembly_arms(loc):
    """Assembly Line A: a short belt with jigs; two yellow arms weld and place parts in a shower of sparks."""
    x, y, _ = loc
    pad(loc)
    M = mats()
    bevel(mesh("SM_Belt", box(3.7, 0.9, 0.12), M["rubber"], (x, y - 0.2, 0.55), sharp=30), 0.03, 2)
    for s in (-0.5, 0.5):
        bevel(mesh("SM_BeltFrame", box(3.8, 0.1, 0.5), M["iron"], (x, y - 0.2 + s, 0.3), sharp=30), 0.02, 2)
    for k in range(3):
        bevel(mesh("SM_Jig", box(0.8, 0.6, 0.08), M["steel"], (x - 1.2 + k * 1.2, y - 0.2, 0.65), sharp=30), 0.02, 2)
        board((x - 1.2 + k * 1.2, y - 0.2, 0.71), M, k)
    robot_arm((x - 0.6, y + 1.2, 0), M, (1.0, 0.65), yaw=-math.pi / 2 - 0.35, seed=3)
    robot_arm((x + 0.9, y + 1.25, 0), M, (0.9, 0.6), yaw=-math.pi / 2 + 0.25, tip_glow=False)
    bevel(mesh("SM_Cabinet", box(0.6, 0.5, 1.2), M["iron"], (x + 1.6, y + 1.5, 0.6), sharp=30), 0.03, 2)
    for k in range(2):
        mesh("SM_Lamp", sphere(0.05, 12, 6), glow(f"MAT_ALamp{k}", ((1, 0.6, 0.1), (0.3, 1, 0.4))[k], 6),
             (x + 1.6, y + 1.24, 1.0 - k * 0.15), sharp=None)
    # safety posts with yellow rails at the front
    for k in range(5):
        mesh("SM_Post", cyl(0.04, 0.04, 0.6, 10), M["paint"], (x - 1.7 + k * 0.85, y - 1.6, 0.3))
    strut((x - 1.7, y - 1.6, 0.55), (x + 1.7, y - 1.6, 0.55), 0.03, M["paint"], 8)


def assembly_gantry(loc):
    """Assembly Line B: a yellow gantry over a work bed; the hoist lowers a hot-riveted frame onto the build."""
    x, y, _ = loc
    pad(loc)
    M = mats()
    for sx in (-1.6, 1.6):
        for sy in (-1.2, 1.2):
            bevel(mesh("SM_Leg", box(0.18, 0.18, 2.6), M["paint"], (x + sx, y + sy, 1.3), sharp=30), 0.02, 2)
        bevel(mesh("SM_Rail", box(0.22, 2.6, 0.22), M["paint"], (x + sx, y, 2.65), sharp=30), 0.02, 2)
    bevel(mesh("SM_Bridge", box(3.4, 0.3, 0.3), M["paint"], (x, y + 0.2, 2.9), sharp=30), 0.03, 2)
    piece("slide")
    bevel(mesh("SM_Trolley", box(0.5, 0.5, 0.3), M["steel"], (x - 0.3, y + 0.2, 2.65), sharp=30), 0.03, 2)
    for s in (-0.1, 0.1):
        mesh("SM_Cable", cyl(0.012, 0.012, 1.1, 6), M["steel"], (x - 0.3 + s, y + 0.2, 1.95))
    bevel(mesh("SM_Block", box(0.3, 0.2, 0.25), M["paint"], (x - 0.3, y + 0.2, 1.35), sharp=30), 0.02, 2)
    # the frame being lowered: a riveted girder truss
    fr = Vector((x - 0.3, y + 0.2, 1.0))
    for s in (-0.5, 0.5):
        strut(fr + Vector((-0.7, s * 0.4, 0)), fr + Vector((0.7, s * 0.4, 0)), 0.05, M["steel"], 8)
    for k in range(5):
        strut(fr + Vector((-0.7 + k * 0.35, -0.2, 0)), fr + Vector((-0.7 + k * 0.35, 0.2, 0)), 0.035, M["steel"], 8)
    rg = glow("MAT_Rivet", heat_rgb(0.85), 8)
    for k in range(5):
        mesh("SM_Rivet", sphere(0.035, 10, 5), rg, fr + Vector((-0.7 + k * 0.35, -0.2, 0.05)), sharp=None)
    piece("body")
    # work bed with the half-built assembly
    bevel(mesh("SM_Bed", box(2.4, 1.6, 0.4), M["iron"], (x, y - 0.1, 0.2), sharp=30), 0.04, 2)
    for k in range(4):
        bevel(mesh("SM_Part", box(0.5, 0.5, 0.3 + 0.1 * k), M["bright"], (x - 0.8 + k * 0.55, y - 0.4, 0.55 + 0.05 * k), sharp=30), 0.03, 2)
    board((x + 0.5, y + 0.3, 0.42), M, 9)
    # rivet forge on the side
    mesh("SM_RivetForge", cyl(0.25, 0.3, 0.6, 24), M["iron"], (x + 1.5, y - 1.4, 0.3))
    mesh("SM_ForgeCoals", cyl(0.22, 0.22, 0.03, 24), molten("MAT_Coals", 0.75, 4, 9), (x + 1.5, y - 1.4, 0.61), sharp=None)
    sparks((x + 1.5, y - 1.4, 0.65), 10, 21, 0.15, 0.5, 8)


# ================================================================ Clean Room
def panel_mat():
    return P("MAT_Panel", (0.5, 0.47, 0.42), 0.3, 0.4)


def clean_module(loc):
    """Clean Room A: a sealed module in pale panels; cool light through the long window, filter fans on the roof, an airlock."""
    x, y, _ = loc
    pad(loc, concrete=True)
    M = mats()
    pm = panel_mat()
    c = Vector((x - 0.15, y + 0.3, 0))
    bevel(mesh("SM_Module", box(3.0, 2.4, 1.7), pm, (c.x, c.y, 0.85 + 0.15), sharp=30), 0.15, 4)
    bevel(mesh("SM_Plinth", box(3.1, 2.5, 0.15), M["iron"], (c.x, c.y, 0.075), sharp=30), 0.03, 2)
    for k in range(6):                                        # panel seams
        mesh("SM_Seam", box(0.025, 2.45, 1.6), M["steel"], (c.x - 1.25 + k * 0.5, c.y, 1.0), sharp=30)
    mesh("SM_LongWin", box(2.3, 0.04, 0.55), P("MAT_CoolWin", (0.1, 0.12, 0.15), 0, 0.03, (0.75, 0.88, 1.0), 4), (c.x - 0.1, c.y - 1.21, 1.1))
    for k in range(3):
        fx = c.x - 1.0 + k * 1.0
        mesh("SM_FanBox", box(0.7, 0.7, 0.25), M["steel"], (fx, c.y + 0.2, 1.98), sharp=30)
        mesh("SM_Fan", cyl(0.27, 0.27, 0.04, 32), P("MAT_Grille", (0.08, 0.08, 0.08), 0.8, 0.4), (fx, c.y + 0.2, 2.12))
        mesh("SM_FanHub", cyl(0.06, 0.06, 0.06, 16), M["paint"], (fx, c.y + 0.2, 2.14))
    # airlock with hazard band
    bevel(mesh("SM_Airlock", box(0.9, 0.9, 1.45), pm, (x + 1.5, y - 0.95, 0.75), sharp=30), 0.1, 3)
    mesh("SM_AirDoor", box(0.5, 0.04, 1.0), M["steel"], (x + 1.5, y - 1.41, 0.65), sharp=30)
    mesh("SM_Hazard", box(0.92, 0.04, 0.12), M["paint"], (x + 1.5, y - 1.42, 1.3), sharp=30)
    mesh("SM_AirLamp", sphere(0.06, 12, 6), glow("MAT_AirLamp", (0.3, 1.0, 0.4), 6), (x + 1.5, y - 1.42, 1.42), sharp=None)
    tube("SM_Duct", [(c.x + 1.2, c.y + 1.0, 2.0), (c.x + 1.6, c.y + 1.3, 2.3), (c.x + 1.9, c.y + 1.5, 2.3), (c.x + 1.9, c.y + 1.5, 0.1)],
         0.12, M["steel"], 6)


def clean_dome(loc):
    """Clean Room B: a ribbed pressure dome on an iron ring; a band of cool light, filter stacks and a sealed door."""
    x, y, _ = loc
    pad(loc, concrete=True)
    M = mats()
    pm = panel_mat()
    c = Vector((x - 0.1, y + 0.25, 0))
    mesh("SM_Ring", lathe([(1.55, 0), (1.55, 0.45), (1.45, 0.5), (1.45, 0.45)], 48, True, False), M["iron"], c, sharp=40)
    prof = [(1.45 * math.cos(t), 0.5 + 1.45 * math.sin(t)) for t in (i / 12 * math.pi / 2 for i in range(13))]
    prof[-1] = (0.001, prof[-1][1])
    mesh("SM_Dome", lathe(prof, 48, False, False), pm, c, sharp=None)
    for k in range(12):                                       # ribs
        a = k / 12 * math.tau
        pts = [(c.x + (r + 0.03) * math.cos(a), c.y + (r + 0.03) * math.sin(a), z) for r, z in prof[:-1]]
        tube("SM_Rib", pts, 0.035, M["steel"], 3)
    mesh("SM_LightBand", torus(1.47, 0.06, 64, 8), glow("MAT_Band", (0.75, 0.88, 1.0), 6), (c.x, c.y, 0.95), sharp=None)
    mesh("SM_Cap", cyl(0.3, 0.3, 0.2, 32), M["steel"], (c.x, c.y, 2.0))
    piece("spin")
    mesh("SM_CapFan", cyl(0.24, 0.24, 0.03, 32), P("MAT_Grille", (0.08, 0.08, 0.08), 0.8, 0.4), (c.x, c.y, 2.11))
    for k in range(3):
        mesh("SM_Blade", box(0.42, 0.07, 0.02), M["paint"], (c.x, c.y, 2.13), (0, 0, k * math.pi / 3), sharp=30)
    piece("body")
    # sealed door, filter stacks
    bevel(mesh("SM_Vestibule", box(0.8, 0.8, 1.1), pm, (c.x, c.y - 1.55, 0.55), sharp=30), 0.1, 3)
    mesh("SM_VDoor", box(0.45, 0.04, 0.8), M["steel"], (c.x, c.y - 1.96, 0.45), sharp=30)
    mesh("SM_VHazard", box(0.82, 0.04, 0.1), M["paint"], (c.x, c.y - 1.97, 1.0), sharp=30)
    for k in range(2):
        fx = x + 1.35
        fy = y - 0.9 + k * 0.7
        mesh("SM_Filter", cyl(0.22, 0.22, 1.2, 24), pm, (fx, fy, 0.6))
        bands((fx, fy), 0.23, [0.25, 0.6, 0.95], M["steel"], 24)
        tube("SM_FPipe", [(fx, fy, 1.2), (fx, fy, 1.4), (c.x + 1.0, fy + 0.3, 1.3)], 0.05, M["steel"], 3)


# ================================================================ Antimatter Lab
def anti_trap(loc):
    """Antimatter Lab A: a Penning trap; stacked copper magnets around a glass column with a violet spark held at its heart."""
    x, y, _ = loc
    pad(loc, concrete=True)
    M = mats()
    c = Vector((x - 0.3, y + 0.2, 0))
    bevel(mesh("SM_Plinth", box(1.6, 1.6, 0.35), M["iron"], (c.x, c.y, 0.175), sharp=30), 0.04, 2)
    mesh("SM_Column", cyl(0.22, 0.22, 2.4, 32), P("MAT_ColGlass", (0.8, 0.85, 1.0), 0, 0.05, alpha=0.18), (c.x, c.y, 1.55))
    for z in (0.7, 1.05, 2.05, 2.4):
        mesh("SM_Coil", torus(0.42, 0.13, 48, 12), M["copper"], (c.x, c.y, z), sharp=None)
        mesh("SM_CoilCase", torus(0.42, 0.15, 48, 12), P("MAT_CoilCase", (0.12, 0.11, 0.1), 0.8, 0.4), (c.x, c.y, z + 0.04),
             sharp=None).scale = (1.0, 1.0, 0.45)
    vg = glow("MAT_Anti", VIOLET, 30)
    mesh("SM_Core", sphere(0.15, 24, 12), vg, (c.x, c.y, 1.55), sharp=None)
    mesh("SM_Halo", torus(0.3, 0.015, 48, 6), vg, (c.x, c.y, 1.55), (0.4, 0.2, 0), sharp=None)
    mesh("SM_Halo2", torus(0.36, 0.012, 48, 6), vg, (c.x, c.y, 1.55), (-0.5, 0.3, 0.6), sharp=None)
    mesh("SM_TopCap", cyl(0.3, 0.3, 0.2, 32), M["paint"], (c.x, c.y, 2.85))
    # cryo dewars, frosted
    frost = P("MAT_Frost", (0.82, 0.86, 0.9), 0.3, 0.6)
    for k in range(2):
        dx, dy = x + 1.2, y - 0.4 + k * 0.85
        mesh("SM_Dewar", lathe([(0.3, 0), (0.33, 0.1), (0.33, 1.2), (0.2, 1.4), (0.08, 1.5)], 32, True, True), frost, (dx, dy, 0))
        tube("SM_CryoLine", [(dx, dy, 1.5), (dx - 0.2, dy, 1.8), (c.x + 0.4, c.y, 2.0)], 0.03, M["steel"], 3)
    # control desk with a violet readout
    bevel(mesh("SM_Desk", box(1.3, 0.55, 0.8, 0.9), M["iron"], (x - 0.3, y - 1.45, 0.4), sharp=30), 0.03, 2)
    mesh("SM_Screen", box(0.9, 0.04, 0.35), P("MAT_Screen", (0.05, 0.03, 0.08), 0, 0.1, VIOLET, 2.5), (x - 0.3, y - 1.25, 1.0), (0.3, 0, 0))


def anti_ring(loc):
    """Antimatter Lab B: a compact storage ring; yellow magnet blocks on a beam pipe, a violet bunch circling into a trap."""
    x, y, _ = loc
    pad(loc, concrete=True)
    M = mats()
    c = Vector((x, y + 0.15, 0))
    R_ = 1.35
    mesh("SM_BeamPipe", torus(R_, 0.07, 96, 10), M["bright"], (c.x, c.y, 0.75), sharp=None)
    for k in range(8):
        a = k / 8 * math.tau
        p = Vector((c.x + R_ * math.cos(a), c.y + R_ * math.sin(a), 0.75))
        rot = (0, 0, a)
        bevel(mesh("SM_Magnet", box(0.3, 0.45, 0.4), M["paint"], p, rot, sharp=30), 0.04, 2)
        mesh("SM_MagCoil", box(0.34, 0.2, 0.12), M["copper"], p + Vector((0, 0, 0.2)), rot, sharp=30)
        mesh("SM_Stand", cyl(0.06, 0.08, 0.55, 12), M["steel"], (p.x, p.y, 0.27))
    vg = glow("MAT_Bunch", VIOLET, 12)
    piece("spin")
    for k in range(12):                                       # a bunch running round, fading behind
        a = -0.4 + k * 0.12
        mesh("SM_Bunch", sphere(0.12 - k * 0.006, 12, 6), glow(f"MAT_Bunch{k}", VIOLET, 20 - k * 1.5),
             (c.x + R_ * math.cos(a), c.y + R_ * math.sin(a), 0.75), sharp=None)
    piece("body")
    # central trap vessel
    mesh("SM_Vessel", sphere(0.45, 32, 16), M["bright"], (c.x, c.y, 0.9), sharp=None)
    mesh("SM_VesselPort", cyl(0.14, 0.14, 0.04, 24), vg, (c.x, c.y - 0.45, 0.95), (math.pi / 2, 0, 0))
    mesh("SM_VesselBase", cyl(0.3, 0.4, 0.5, 24), M["iron"], (c.x, c.y, 0.25))
    tube("SM_Transfer", [(c.x + R_ - 0.1, c.y, 0.75), (c.x + 0.8, c.y, 0.85), (c.x + 0.45, c.y, 0.9)], 0.05, M["bright"], 4)
    # power cabinet
    bevel(mesh("SM_Rack", box(0.5, 1.0, 1.3), M["iron"], (x - 1.65, y - 1.3, 0.65), (0, 0, 0.3), sharp=30), 0.03, 2)
    for k in range(4):
        mesh("SM_RLamp", sphere(0.04, 10, 5), glow(f"MAT_RL{k}", VIOLET if k % 2 else (0.3, 1, 0.4), 6),
             (x - 1.42, y - 1.62 + k * 0.08, 1.1 - k * 0.12), sharp=None)


# ================================================================ base buildings
def truck_dock(loc):
    """Truck Dock (3x2): a brick loading shed with three roll-up doors, yellow bumpers, a flatbed backed up and crates."""
    x, y, _ = loc
    pad(loc, 3, 2, concrete=True)
    M = mats()
    back = y + 2.0
    bevel(mesh("SM_Shed", box(11.2, 2.6, 2.3), M["wall"], (x, back + 0.4, 1.3), sharp=30), 0.04, 2)
    roof = P("MAT_Corr", (0.16, 0.15, 0.14), 0.8, 0.45)
    tex_ramp(roof, "ShaderNodeTexWave", [(0.4, (0.1, 0.095, 0.09)), (0.6, (0.24, 0.22, 0.2))], "Base Color", 3, 0)
    bevel(mesh("SM_Roof", box(11.4, 2.9, 0.15), roof, (x, back + 0.45, 2.35), (0.12, 0, 0), sharp=30), 0.02, 2)
    bevel(mesh("SM_Platform", box(11.2, 1.5, 0.8), M["concrete"], (x, back - 1.5, 0.4), sharp=30), 0.03, 2)
    corr = P("MAT_Door", (0.4, 0.38, 0.35), 0.8, 0.4)
    tex_ramp(corr, "ShaderNodeTexWave", [(0.4, (0.28, 0.27, 0.25)), (0.6, (0.48, 0.46, 0.43))], "Base Color", 18, 0)
    for k in range(3):
        dx = x - 3.6 + k * 3.6
        mesh("SM_RollDoor", box(2.2, 0.06, 1.4), corr, (dx, back - 0.88, 1.5), sharp=30)
        mesh("SM_DoorLight", box(2.2, 0.06, 0.08), glow(f"MAT_DLight{k}", (1.0, 0.7, 0.35), 3), (dx, back - 0.9, 0.85))
        for s in (-1, 1):
            bevel(mesh("SM_Bumper", box(0.22, 0.18, 0.4), M["rubber"], (dx + s * 1.0, back - 2.3, 0.45), sharp=30), 0.03, 2)
        mesh("SM_Lamp", sphere(0.08, 12, 6), glow(f"MAT_DockLamp{k}", (1.0, 0.75, 0.4), 8), (dx, back - 0.95, 2.25), sharp=None)
    for bx in (-5.7, 5.7):                                    # yellow bollards at the apron's ends: the trucks drive straight out between them
        mesh("SM_Bollard", cyl(0.1, 0.1, 0.7, 16), M["paint"], (x + bx, y - 3.6, 0.35))
    # a flatbed truck backed up to the middle door (concept only: the game draws the real trucks at the bays)
    piece("concept")
    tx, ty = x, y - 1.0
    bevel(mesh("SM_Bed", box(1.6, 3.2, 0.25), M["steel"], (tx, ty + 0.2, 0.75), sharp=30), 0.03, 2)
    bevel(mesh("SM_Cab", box(1.7, 1.2, 1.2, 0.85), M["paint"], (tx, ty - 1.95, 1.05), sharp=30), 0.12, 3)
    mesh("SM_Windscreen", box(1.3, 0.04, 0.4), P("MAT_TruckWin", (0.08, 0.1, 0.12), 0.3, 0.05, (0.9, 0.7, 0.4), 0.5),
         (tx, ty - 2.56, 1.4), (-0.25, 0, 0))
    for wy in (ty - 1.9, ty - 0.3, ty + 1.0):
        for s in (-1, 1):
            mesh("SM_Tyre", cyl(0.32, 0.32, 0.25, 24), M["rubber"], (tx + s * 0.8, wy, 0.32), (0, math.pi / 2, 0), sharp=40)
    for k in range(3):                                        # load: a crate and an ingot stack
        bevel(mesh("SM_Crate", box(0.6, 0.6, 0.5), rock_mat(f"MAT_Wood{k}", (0.3, 0.18, 0.09), (0.4, 0.26, 0.14), (0.6, 0.85), scale=8),
                   (tx - 0.4 + (k % 2) * 0.75, ty + 0.9 - k * 0.7, 1.13), sharp=30), 0.03, 2)
    for k in range(3):
        bevel(mesh("SM_Ingot", box(0.5, 0.22, 0.12, 0.85), P("MAT_IngotS", (0.5, 0.52, 0.56), 0.9, 0.3),
                   (tx + 0.4, ty - 0.4, 0.93 + k * 0.12), sharp=30), 0.01, 1)
    piece("body")
    # pallets on the platform
    for k in range(4):
        dx = x - 4.8 + k * 3.0 + (1.5 if k > 1 else 0)
        bevel(mesh("SM_PalletStack", box(0.8, 0.7, 0.45), rock_mat("MAT_WoodP", (0.3, 0.18, 0.09), (0.4, 0.26, 0.14), (0.6, 0.85), scale=8),
                   (dx, back - 1.5, 1.03), sharp=30), 0.03, 2)


def coal_plant(loc):
    """Coal Power Plant (2x2): a brick boiler house with a tall banded chimney, a glowing firebox, coal heap and a turbine."""
    x, y, _ = loc
    pad(loc, 2, 2)
    M = mats()
    bx, by = x - 1.0, y + 0.9
    bevel(mesh("SM_Boiler", box(4.2, 3.4, 3.0), M["wall"], (bx, by, 1.5), sharp=30), 0.04, 2)
    bevel(mesh("SM_BRoof", box(4.5, 3.7, 0.25), M["iron"], (bx, by, 3.1), sharp=30), 0.03, 2)
    for k in range(3):
        window((bx - 1.3 + k * 1.3, by - 1.72, 2.0), 0.6, 0.9)
    bevel(mesh("SM_Firebox", box(1.4, 0.3, 0.9), M["iron"], (bx, by - 1.78, 0.6), sharp=30), 0.03, 2)
    mesh("SM_FireGlow", box(1.1, 0.04, 0.55), molten("MAT_Firebox", 0.8, 5, 6), (bx, by - 1.94, 0.6), sharp=None)
    chimney(x + 2.2, y + 2.4, 6.5, 0.55, M)
    tube("SM_Flue", [(bx + 1.6, by + 0.8, 2.6), (x + 1.6, y + 2.4, 2.6), (x + 1.75, y + 2.4, 2.6)], 0.3, M["iron"], 6)
    # turbine hall: a steel casing with copper steam pipes and an alternator
    tx, ty = x + 1.9, y - 1.0
    mesh("SM_Turbine", cyl(0.6, 0.45, 2.2, 32), M["steel"], (tx, ty, 0.75), (math.pi / 2, 0, 0), sharp=40)
    bevel(mesh("SM_Alternator", box(1.3, 1.0, 1.1), M["paint"], (tx, ty - 1.5, 0.55), sharp=30), 0.06, 3)
    for k in range(2):
        tube("SM_Steam", [(bx + 2.1, by - 0.6 + k * 0.5, 2.0), (tx - 0.5, ty + 0.4 + k * 0.4, 2.0), (tx, ty + 0.3 + k * 0.4, 1.3)],
             0.09, M["copper"], 4)
    ins = P("MAT_Ins", (0.45, 0.25, 0.15), 0, 0.15, coat=1)
    for k in range(3):
        mesh("SM_Ins", lathe([(0.07, 0), (0.12, 0.05), (0.06, 0.1), (0.12, 0.15), (0.06, 0.2), (0.04, 0.3)], 16), ins,
             (tx - 0.4 + k * 0.4, ty - 1.5, 1.1), sharp=None)
    mesh("SM_Arc", sphere(0.05, 10, 5), glow("MAT_PlantArc", ARC, 10), (tx, ty - 1.5, 1.48), sharp=None)
    # coal heap fed by a yellow conveyor
    rnd = random.Random(7)
    coal_m = P("MAT_Coal", (0.03, 0.03, 0.03), 0.3, 0.35)
    for k in range(22):
        a, d = rnd.random() * math.tau, rnd.random() ** 0.6 * 1.0
        mesh("SM_CoalLump", rock(0.22, 120 + k, 0.35, cuts=3, sub=2), coal_m,
             (x - 2.4 + d * math.cos(a), y - 2.3 + d * math.sin(a), 0.05 + (1 - d) * 0.5), sharp=28)
    strut((x - 2.0, y - 1.9, 0.3), (bx - 0.2, by - 1.6, 1.4), 0.12, M["paint"], 4)


def research_lab(loc):
    """Research Lab (2x2): a brick hall with a glazed sawtooth roof glowing warm, an assay furnace flue and a test bench."""
    x, y, _ = loc
    pad(loc, 2, 2)
    M = mats()
    hx, hy = x - 0.4, y + 0.6
    bevel(mesh("SM_Hall", box(5.6, 4.2, 2.0), M["wall"], (hx, hy, 1.0), sharp=30), 0.04, 2)
    roof = P("MAT_RoofIron", (0.2, 0.19, 0.18), 0.7, 0.45)
    glaze = P("MAT_Glaze", (0.1, 0.1, 0.1), 0, 0.03, (1.0, 0.62, 0.3), 0.7)
    for k in range(4):                                        # sawtooth roof: steep glazed faces toward the camera (-y)
        y0 = hy - 2.1 + k * 1.05
        bm = bmesh.new()
        v = [bm.verts.new(p) for p in ((-2.8, 0, 0), (2.8, 0, 0), (2.8, 1.05, 0), (-2.8, 1.05, 0), (-2.8, 0, 0.9), (2.8, 0, 0.9))]
        for f in ((0, 1, 2, 3), (0, 1, 5, 4), (4, 5, 2, 3), (0, 4, 3), (1, 2, 5)):
            bm.faces.new([v[i] for i in f])
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        mesh("SM_Tooth", bm, roof, (hx, y0, 2.0), sharp=30)
        for j in range(6):
            mesh("SM_Glazing", box(0.78, 0.04, 0.62), glaze, (hx - 2.25 + j * 0.9, y0 - 0.03, 2.45))
    for k in range(3):
        window((hx - 1.8 + k * 1.8, hy - 2.12, 1.1), 0.9, 1.0, es=2.5)
    mesh("SM_LabDoor", box(0.9, 0.06, 1.4), M["iron"], (hx + 2.0, hy - 2.12, 0.7), sharp=30)
    chimney(hx + 2.4, hy + 1.6, 3.8, 0.3, M, 0.55)
    # test bench outside: an assay crucible and sample ingots
    bevel(mesh("SM_Bench", box(1.6, 0.7, 0.8), M["iron"], (x + 2.3, y - 2.6, 0.4), sharp=30), 0.03, 2)
    mesh("SM_Assay", cyl(0.2, 0.25, 0.4, 24), M["iron"], (x + 1.9, y - 2.6, 1.0))
    mesh("SM_AssayGlow", cyl(0.17, 0.17, 0.02, 24), molten("MAT_Assay", 0.8, 5, 9), (x + 1.9, y - 2.6, 1.21), sharp=None)
    for k, col in enumerate(((0.5, 0.52, 0.56), COPPER, (0.75, 0.77, 0.8))):
        bevel(mesh("SM_Sample", box(0.25, 0.14, 0.08, 0.8), P(f"MAT_Sample{k}", col, 1.0, 0.25), (x + 2.35 + k * 0.3, y - 2.6, 0.84),
                   sharp=30), 0.01, 1)
    mesh("SM_Sign", box(1.4, 0.06, 0.45), P("MAT_Sign", (0.06, 0.05, 0.04), 0.2, 0.4, (1.0, 0.65, 0.2), 1.8), (hx, hy - 2.15, 1.75))


def crew_quarters(loc):
    """Crew Quarters (2x2): two corrugated Quonset huts with warm windows and stovepipes, a lamp post and a bench."""
    x, y, _ = loc
    pad(loc, 2, 2)
    M = mats()
    corr = P("MAT_Quonset", (0.42, 0.4, 0.36), 0.7, 0.45)
    tex_ramp(corr, "ShaderNodeTexWave", [(0.4, (0.3, 0.29, 0.27)), (0.6, (0.5, 0.48, 0.45))], "Base Color", 22, 0)
    for k, (hx, hy) in enumerate(((x - 1.9, y + 0.4), (x + 1.9, y + 0.6))):
        bm = bmesh.new()
        seg, L, R_ = 24, 3.6, 1.3
        rings = [[bm.verts.new((R_ * math.cos(t), yy, R_ * math.sin(t))) for t in (math.pi * i / seg for i in range(seg + 1))]
                 for yy in (-L / 2, L / 2)]
        for i in range(seg):
            bm.faces.new((rings[0][i], rings[0][i + 1], rings[1][i + 1], rings[1][i]))
        for r in rings:
            bm.faces.new(r)
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        mesh("SM_Hut", bm, corr, (hx, hy, 0), sharp=None)
        mesh("SM_HutDoor", box(0.6, 0.05, 1.0), M["iron"], (hx, hy - 1.82, 0.5), sharp=30)
        for s in (-0.75, 0.75):
            window((hx + s, hy - 1.83, 0.6), 0.35, 0.35, es=3)
        mesh("SM_Stove", cyl(0.07, 0.07, 0.8, 12), M["iron"], (hx + 0.5, hy + 0.9, 1.5))
        mesh("SM_StoveTop", cyl(0.11, 0.11, 0.05, 12), glow(f"MAT_Stove{k}", heat_rgb(0.4), 2), (hx + 0.5, hy + 0.9, 1.92))
    mesh("SM_LampPost", cyl(0.05, 0.05, 2.0, 12), M["iron"], (x, y - 2.4, 1.0))
    mesh("SM_LampHead", sphere(0.14, 16, 8), glow("MAT_StreetLamp", (1.0, 0.75, 0.4), 8), (x, y - 2.4, 2.05), sharp=None)
    bevel(mesh("SM_Bench", box(1.2, 0.35, 0.1), rock_mat("MAT_BenchWood", (0.3, 0.18, 0.09), (0.4, 0.26, 0.14), (0.6, 0.85), scale=8),
               (x + 1.2, y - 2.6, 0.45), sharp=30), 0.02, 1)
    for s in (-0.5, 0.5):
        mesh("SM_BenchLeg", box(0.06, 0.3, 0.42), M["iron"], (x + 1.2 + s, y - 2.6, 0.21))


def storage_pile(loc):
    """Storage Pile (1x1): a bay fenced by yellow corner posts; pallets of ingots, a crate and a heap of ore."""
    x, y, _ = loc
    pad(loc, concrete=True)
    M = mats()
    for sx in (-1.6, 1.6):
        for sy in (-1.6, 1.6):
            mesh("SM_Post", cyl(0.08, 0.08, 0.9, 12), M["paint"], (x + sx, y + sy, 0.45))
            mesh("SM_PostCap", sphere(0.1, 12, 6), M["paint"], (x + sx, y + sy, 0.92), sharp=None)
    for a, b in (((-1.6, 1.6), (1.6, 1.6)), ((-1.6, -1.6), (-1.6, 1.6)), ((1.6, -1.6), (1.6, 1.6))):
        strut((x + a[0], y + a[1], 0.7), (x + b[0], y + b[1], 0.7), 0.03, M["paint"], 8)
    wood = rock_mat("MAT_Pallet", (0.3, 0.18, 0.09), (0.4, 0.26, 0.14), (0.6, 0.85), scale=8)
    bevel(mesh("SM_Pallet", box(1.2, 1.0, 0.15), wood, (x - 0.7, y + 0.6, 0.08), sharp=30), 0.02, 1)
    for k in range(9):
        lvl, j = divmod(k, 3)
        bevel(mesh("SM_Ingot", box(0.35, 0.9, 0.16, 0.85), P(f"MAT_PIngot{k}", (0.5, 0.52, 0.56) if lvl != 1 else COPPER, 0.9, 0.3),
                   (x - 1.05 + j * 0.36, y + 0.6, 0.24 + lvl * 0.17), (0, 0, (lvl % 2) * 0.0), sharp=30), 0.015, 1)
    bevel(mesh("SM_Crate", box(0.8, 0.8, 0.7), wood, (x + 0.8, y + 0.7, 0.35), (0, 0, 0.2), sharp=30), 0.03, 2)
    rnd = random.Random(5)
    ore_m = P("MAT_PileOre", (0.18, 0.07, 0.05), 0.5, 0.5)
    cm = P("MAT_PileCr", (1.0, 0.08, 0.04), 0, 0.1, (1.0, 0.08, 0.04), 5)
    for k in range(12):
        a, d = rnd.random() * math.tau, rnd.random() ** 0.6 * 0.75
        r = mesh("SM_PileOre", rock(0.18, 200 + k, 0.3, cuts=3, sub=2), ore_m,
                 (x + 0.2 + d * math.cos(a), y - 0.9 + d * math.sin(a), 0.05 + (1 - d) * 0.25), sharp=28)
        if k % 4 == 0:
            cluster(r.location + Vector((0, 0, 0.1)), (0, 0, 1), cm, 2, 0.07, 400 + k)


def power_pole(loc):
    """Power Pole (1x1): an iron lattice mast with a crossarm, glazed insulators, a work lamp and line stubs."""
    x, y, _ = loc
    pad(loc)
    M = mats()
    top = 3.6
    legs = [(x + 0.45 * math.cos(a), y + 0.45 * math.sin(a)) for a in (math.radians(45 + 90 * k) for k in range(4))]
    head = [(x + 0.14 * math.cos(a), y + 0.14 * math.sin(a)) for a in (math.radians(45 + 90 * k) for k in range(4))]
    for (lx, ly), (hx, hy) in zip(legs, head):
        strut((lx, ly, 0), (hx, hy, top), 0.04, M["steel"], 8)
    for z in (0.9, 1.8, 2.7):
        t = z / top
        ring = [(lx + (hx - lx) * t, ly + (hy - ly) * t, z) for (lx, ly), (hx, hy) in zip(legs, head)]
        for i in range(4):
            strut(ring[i], ring[(i + 1) % 4], 0.02, M["steel"], 6)
    bevel(mesh("SM_Crossarm", box(2.2, 0.14, 0.14), M["paint"], (x, y, top), sharp=30), 0.02, 2)
    ins = P("MAT_PoleIns", (0.2, 0.45, 0.35), 0, 0.1, coat=1.0, trans=0.3)
    for s in (-0.95, 0, 0.95):
        mesh("SM_PoleIns", lathe([(0.06, 0), (0.11, 0.05), (0.05, 0.1), (0.11, 0.15), (0.05, 0.2), (0.03, 0.28)], 16), ins,
             (x + s, y, top + 0.07), sharp=None)
        tube("SM_Line", [(x + s, y, top + 0.33), (x + s * 1.1, y - 1.9, top + 0.1)], 0.012, M["rubber"], 2)
        tube("SM_Line2", [(x + s, y, top + 0.33), (x + s * 1.1, y + 1.9, top + 0.1)], 0.012, M["rubber"], 2)
    mesh("SM_PoleLamp", cyl(0.12, 0.2, 0.15, 16, False), M["iron"], (x + 0.35, y - 0.35, 2.4), sharp=40)
    mesh("SM_PoleBulb", sphere(0.08, 12, 6), glow("MAT_PoleBulb", (1.0, 0.75, 0.4), 9), (x + 0.35, y - 0.35, 2.33), sharp=None)
    mesh("SM_PoleArc", sphere(0.035, 10, 5), glow("MAT_PoleArc", ARC, 10), (x + 0.95, y, top + 0.36), sharp=None)
    bevel(mesh("SM_Footing", box(1.2, 1.2, 0.15), M["concrete"], (x, y, 0.075), sharp=30), 0.03, 2)


def mega_site(loc):
    """Megastructure Site (4x4): a Dyson Sphere stage going up round a captive star; mirror panels close the lower half,
    the open lattice above is being welded, a tower crane lifts the next panel, finished nodes wait on pallets."""
    x, y, _ = loc
    pad(loc, 4, 4, concrete=True)
    M = mats()
    c = Vector((x - 0.6, y + 0.9, 0))
    R_ = 3.0
    zc = R_ * 0.55
    mesh("SM_Cradle", cyl(2.4, 2.8, 0.35, 64), M["iron"], (c.x, c.y, 0.175), sharp=40)
    for k in range(6):
        a = k / 6 * math.tau + 0.3
        strut((c.x + 2.6 * math.cos(a), c.y + 2.6 * math.sin(a), 0.3), (c.x + 1.6 * math.cos(a), c.y + 1.6 * math.sin(a), zc - 1.6),
              0.12, M["paint"], 10)
    mesh("SM_Star", sphere(0.75, 48, 24), glow("MAT_Star", heat_rgb(0.95), 9), (c.x, c.y, zc), sharp=None)
    mesh("SM_Corona", sphere(0.95, 48, 24), P("MAT_Corona", (1, 0.6, 0.2), 0, 0.5, heat_rgb(0.6), 1.5, alpha=0.25), (c.x, c.y, zc), sharp=None)
    # geodesic shell: every edge a strut, the faces below the waist (and a wedge above) closed with mirror panels
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=2, radius=R_)
    lat = bm.copy()
    lat_o = mesh("SM_Lattice", lat, M["paint"], (c.x, c.y, zc), sharp=None)
    w = lat_o.modifiers.new("wire", "WIREFRAME")
    w.thickness = 0.07
    w.use_replace = True
    keep = [f for f in bm.faces if f.calc_center_median().z < -0.4 or (f.calc_center_median().z < 0.9 and f.calc_center_median().x < -0.8)]
    bmesh.ops.delete(bm, geom=[f for f in bm.faces if f not in keep], context="FACES_ONLY")
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context="VERTS")
    bmesh.ops.scale(bm, vec=(0.985, 0.985, 0.985), verts=bm.verts)
    panels = mesh("SM_Panels", bm, P("MAT_Mirror", (0.92, 0.7, 0.38), 1.0, 0.12), (c.x, c.y, zc), sharp=1)
    panels.modifiers.new("thick", "SOLIDIFY").thickness = 0.05
    sparks((c.x + 1.5, c.y - 2.2, zc + 0.6), 22, 33, 0.3, 0.6)
    sparks((c.x - 0.6, c.y - 2.5, zc + 1.2), 14, 34, 0.25, 0.5)
    # scaffold tower beside the shell
    for k in range(4):
        z = k * 1.2
        for (ax, ay) in ((0, 0), (1, 0), (1, 1), (0, 1)):
            strut((x + 3.0 + ax, y - 2.8 + ay, z), (x + 3.0 + ax, y - 2.8 + ay, z + 1.2), 0.04, M["steel"], 6)
        strut((x + 3.0, y - 2.8, z), (x + 4.0, y - 2.8, z + 1.2), 0.025, M["steel"], 4)
        bevel(mesh("SM_Deck", box(1.1, 1.1, 0.05), rock_mat("MAT_Plank", (0.3, 0.18, 0.09), (0.4, 0.26, 0.14), (0.6, 0.85), scale=8),
                   (x + 3.5, y - 2.3, z + 1.2), sharp=30), 0.01, 1)
    # tower crane, braced mast, jib over the shell
    cx, cy, H = x + 5.8, y + 5.6, 7.0
    for k in range(7):
        z = k * 1.0
        for (ax, ay) in ((-0.35, -0.35), (0.35, -0.35), (0.35, 0.35), (-0.35, 0.35)):
            strut((cx + ax, cy + ay, z), (cx + ax, cy + ay, z + 1), 0.05, M["paint"], 6)
        for (a0, a1) in (((-0.35, -0.35), (0.35, -0.35)), ((-0.35, -0.35), (-0.35, 0.35)), ((0.35, -0.35), (0.35, 0.35))):
            strut((cx + a0[0], cy + a0[1], z), (cx + a1[0], cy + a1[1], z + 1), 0.025, M["paint"], 4)
    tip = Vector((c.x + 1.2, c.y - 0.4, H + 0.4))
    for s in (-0.18, 0.18):
        strut((cx + s, cy - s, H + 0.2), (tip.x + s, tip.y - s, tip.z), 0.06, M["paint"], 6)
        strut((cx + s, cy - s, H + 0.2), (cx + 2.0 + s, cy + 2.0 - s, H + 0.4), 0.06, M["paint"], 6)
    strut((cx, cy, H + 1.6), tip, 0.02, M["steel"], 4)
    strut((cx, cy, H + 1.6), (cx + 2.0, cy + 2.0, H + 0.4), 0.02, M["steel"], 4)
    mesh("SM_Apex", cyl(0.12, 0.05, 1.4, 8), M["paint"], (cx, cy, H + 0.9))
    bevel(mesh("SM_CraneCab", box(0.8, 0.8, 0.6), M["paint"], (cx - 0.6, cy - 0.6, H + 0.1), sharp=30), 0.06, 2)
    bevel(mesh("SM_Counter", box(0.9, 0.9, 0.6), M["concrete"], (cx + 1.8, cy + 1.8, H + 0.0), sharp=30), 0.03, 2)
    hook = Vector((tip.x - 0.6, tip.y + 0.25, 0))
    mesh("SM_Hook", cyl(0.015, 0.015, 2.2, 6), M["steel"], (hook.x, hook.y, H + 0.4 - 1.1))
    panel = mesh("SM_LiftPanel", box(1.1, 1.0, 0.06), P("MAT_Mirror2", (0.92, 0.7, 0.38), 1.0, 0.12), (hook.x, hook.y, H - 1.9),
                 (0.3, 0.2, 0.4), sharp=30)
    # finished nodes on pallets at the front
    for k in range(4):
        px, py = x - 6.0 + k * 1.7, y - 6.0
        bevel(mesh("SM_PartPallet", box(1.2, 1.0, 0.15), M["concrete"], (px, py, 0.08), sharp=30), 0.02, 1)
        mesh("SM_PartNode", sphere(0.42, 24, 12), P(f"MAT_PartNode{k}", (0.92, 0.7, 0.38), 1.0, 0.15), (px, py, 0.55), sharp=None)
        mesh("SM_PartBand", torus(0.43, 0.04, 32, 6), molten(f"MAT_PartBand{k}", 0.6, 3, 8), (px, py, 0.55), sharp=None)


# ================================================================ sheets
def place(items, cols, sx, sy, oy=0.0, lbl=0.36):
    for k, (t, fn) in enumerate(items):
        cx = (k % cols - (cols - 1) / 2) * sx
        cy = oy - (k // cols) * sy
        fn((cx, cy, 0))
        label(t, (cx, cy - 2.55, 0.3), lbl)


def sheet_prod1():
    reset()
    engine(64)
    place([("Roaster A: rotary kiln", roaster_kiln), ("Roaster B: hearth tower", roaster_hearth),
           ("Rolling Mill A: two-high stand", mill_two_high), ("Rolling Mill B: rod coiler", mill_rod),
           ("Electrolysis A: potline", cell_potline), ("Electrolysis B: hooded cell", cell_hooded),
           ("Fab A: crystal puller", fab_puller), ("Fab B: diffusion furnace", fab_furnace)], 4, 4.6, 6.6, 3.3, 0.3)
    floor(160, -0.4)
    lights((0, 0, 0), 18)
    camera((0, 0.3, 1.0), 20.5, (2000, 1500))
    render("crew_prod1.png")


def sheet_prod2():
    reset()
    engine(64)
    place([("Assembly A: robot arms", assembly_arms), ("Assembly B: gantry", assembly_gantry),
           ("Clean Room A: sealed module", clean_module), ("Clean Room B: pressure dome", clean_dome),
           ("Antimatter A: Penning trap", anti_trap), ("Antimatter B: storage ring", anti_ring),
           ("Blast Furnace (Forge B, picked)", forge_blast), ("Alloy Forge (Forge A, in game)", forge_crucible)], 4, 4.6, 6.6, 3.3, 0.3)
    floor(160, -0.4)
    lights((0, 0, 0), 18)
    camera((0, 0.3, 1.0), 20.5, (2000, 1500))
    render("crew_prod2.png")


def sheet_base():
    reset()
    engine(64)
    truck_dock((-8.0, 4.5, 0))
    coal_plant((6.0, 4.5, 0))
    research_lab((-10.0, -6.5, 0))
    crew_quarters((-1.0, -6.5, 0))
    storage_pile((6.5, -6.5, 0))
    power_pole((11.0, -6.5, 0))
    for t, p in (("Truck Dock (3x2)", (-8.0, -0.2)), ("Coal Power Plant (2x2)", (6.0, -0.2)), ("Research Lab (2x2)", (-10.0, -11.2)),
                 ("Crew Quarters (2x2)", (-1.0, -11.2)), ("Storage Pile", (6.5, -9.2)), ("Power Pole", (11.0, -9.2))):
        label(t, (p[0], p[1], 0.3), 0.5)
    floor(200, -0.4)
    lights((0, -1, 0), 30)
    camera((0, -2.0, 2.0), 31, (2000, 1500))
    render("crew_base.png")


def sheet_site():
    reset()
    engine(64)
    mega_site((0, 0, 0))
    label("Megastructure Site (4x4)", (0, -8.8, 0.3), 0.6)
    floor(200, -0.4)
    lights((0, 0, 2), 22)
    camera((0, 0.6, 2.5), 19, (1600, 1500))
    render("crew_site.png")


SHEETS = {"prod1": sheet_prod1, "prod2": sheet_prod2, "base": sheet_base, "site": sheet_site}
for _s in globals().get("RUN", list(SHEETS)):
    SHEETS[_s]()
