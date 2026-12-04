"""Chemistry look, second round: the buildings are the reaction itself, made of matter. Runs INSIDE Blender.

    blender -b --factory-startup -P scripts/chem_matter/mockup_chem_matter.py

Physics buildings are light and Biology's are living things; the first Chemistry line was machines and broke the set.
Four directions, each on the same three buildings: liquid, crystal, blown glass, liquid held in crystal. Same portable parts and materials as
scripts/bio_buildings. Renders go to renders/ (gitignored).
"""
import math
import pathlib
import random
import sys

import bpy
import numpy as np
from mathutils import Vector

HERE = pathlib.Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "bio_buildings"))
import mockup_bio_buildings as bio  # noqa: E402
from mockup_bio_buildings import (CUP, LIGHT, HALF, LOOK, MATS, TAU, Glows, Nodes, ball, body, bubble, flesh, g, glow, heat, lerp,  # noqa: E402
                                  limb, lin, shadow, shell)

g["SCENE"] = "ChemMatterConcepts"
g["OUT"] = g["_fc"]["OUT"] = HERE / "renders"
g["_fc"]["GROUND"] = "#15323a"
g["_fc"]["GRIDLINE"] = "#3d5c5c"
WATER, H, O, C, N = "#3FB7E8", "#F4F7FF", "#FF4B4B", "#4A5568", "#4D7BFF"
FIRE = ("#FF5A1F", "#FFD65C")


# ---------------------------------------------------------------- materials
def fire():
    """Flame: hot and solid in the middle, gone at the rim."""
    if "fire" not in MATS:
        n = Nodes("fire")
        at = n.add("Attribute", attribute_name="Col")
        f = n.facing(1.4)
        col = n.mix(n.math("SUBTRACT", 0.4, f, True), at.outputs["Color"], (1, 0.85, 0.35, 1))
        m = n.add("MixShader")
        n.link(n.math("SUBTRACT", 1.0, n.math("MULTIPLY", f, 0.9), True), m.inputs[0])
        n.t.links.new(n.add("BsdfTransparent").outputs[0], m.inputs[1])
        n.t.links.new(n.emit(col), m.inputs[2])
        MATS["fire"] = n.out(m.outputs[0])
        g["_fc"]["set_blended"](MATS["fire"])
        MATS["fire"].use_backface_culling = True
        MATS["fire"].use_transparency_overlap = False
    return MATS["fire"]


def gem():
    """Cut crystal: every facet its own tone, glowing from inside, bright at the edges."""
    if "gem" not in MATS:
        n = Nodes("gem")
        at = n.add("Attribute", attribute_name="Col")
        wrap = n.math("ADD", n.math("MULTIPLY", n.dot(LIGHT), 0.5), 0.5)
        lit = n.math("POWER", wrap, 2.2)
        col = n.mix(lit, n.mix(1.0, at.outputs["Color"], (0.28, 0.3, 0.5, 1), "MULTIPLY"), n.mix(1.0, at.outputs["Color"], (1.5, 1.45, 1.4, 1), "MULTIPLY"))
        col = n.mix(n.math("MULTIPLY", n.facing(2.0), 0.35), col, (0.8, 1, 1, 1))
        spec = n.math("MULTIPLY", n.math("POWER", n.math("MAXIMUM", n.dot(HALF), 0.0), 22.0), 0.6)
        MATS["gem"] = n.out(n.emit(n.mix(spec, col, (1, 1, 1, 1))))
    return MATS["gem"]


# ---------------------------------------------------------------- parts
def crystals(root, name, items, sides=6):
    """items: (base, direction, length, radius, base colour, tip colour)."""
    v, f, c = [], [], []
    for base, d, length, r, c0, c1 in items:
        base, d = Vector(base), Vector(d).normalized()
        u = d.cross(Vector((0, 1, 0.3))).normalized()
        w, o = d.cross(u), len(v)
        for at, rr in ((0.0, 0.72), (0.72, 1.0)):
            for k in range(sides):
                a = (k + 0.25 * (k % 2)) / sides * TAU
                v.append(base + d * length * (at + 0.04 * (k % 3) * at) + (u * math.cos(a) + w * math.sin(a)) * r * rr)
                c.append([*(lerp(x, y, at) for x, y in zip(lin(c0), lin(c1))), 1])
        v.append(base + d * length + u * r * 0.2)
        c.append([*heat(lin(c1), 0.35), 1])
        for k in range(sides):
            m = (k + 1) % sides
            f += [(o + k, o + m, o + sides + m, o + sides + k), (o + sides + k, o + sides + m, o + 2 * sides)]
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(p) for p in v], [], f)
    me.color_attributes.new("Col", "FLOAT_COLOR", "POINT").data.foreach_set("color", [x for q in c for x in q])
    ob = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(ob)
    bpy.context.view_layer.objects.active = ob
    ob.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.normals_make_consistent(inside=False)
    bpy.ops.object.mode_set(mode="OBJECT")
    me.materials.append(gem())
    ob.parent = root
    return ob


def molecule(root, name, at, atoms, scale=1.0):
    """atoms: (x, up, colour, radius) in the plane facing the camera; every atom is bonded to the first."""
    U, W = Vector((1, 0, 0)), Vector(CUP).normalized()
    pos = [Vector(at) + (U * x + W * z) * scale for x, z, _, _ in atoms]
    parts = [limb([pos[0], p], (0.026 * scale, 0.026 * scale), "#FFFFFF") for p in pos[1:]]
    parts += [ball(p, r * scale, c, k=0.012) for p, (_, _, c, r) in zip(pos, atoms)]
    body(root, name, parts, 0.012, 0.016, floor=False)


H2O = [(-0.035, 0.02, O, 0.095), (0.1, 0.06, H, 0.062), (-0.06, -0.12, H, 0.062)]   # tumbling: upright, it reads as a face


def ring(r, z, n, off=0.0):
    return [Vector((r * math.cos(i / n * TAU + off), r * math.sin(i / n * TAU + off), z)) for i in range(n)]


def tongue(x, y, z, h, r, lean, seed):
    return limb([(x + lean * s * s + 0.035 * math.sin(s * 5 + seed) * s, y, z + h * s) for s in np.linspace(0, 1, 60)],
                (r * 0.75, r, r * 0.75, r * 0.4, 0.008), *FIRE)


def embers(b, rng, n, z0, z1, r=0.2):
    for _ in range(n):
        glow(b, (rng.uniform(-r, r), rng.uniform(-r, r) * 0.5, rng.uniform(z0, z1)), rng.uniform(0.02, 0.045), "#FFB040", 0.5, 0.9)


def arc(b, rng, p0, p1, amp=0.05):
    """An electric arc: one jagged thread with a soft halo."""
    k = [Vector(p0).lerp(Vector(p1), i / 7) + (Vector((0, 0, rng.uniform(-amp, amp))) if 0 < i < 7 else Vector()) for i in range(8)]
    for a, c in zip(k, k[1:]):
        for s in range(12):
            glow(b, a.lerp(c, s / 12), 0.012, "#BFEFFF", 0.5, 0.6)
        glow(b, a.lerp(c, 0.5), 0.13, "#6FD9FF", 0.1, 0.2)


def bubbles(b, rng, x, z0, z1, n, col, r=0.06):
    for _ in range(n):
        glow(b, (x + rng.uniform(-r, r), -0.05, rng.uniform(z0, z1)), rng.uniform(0.025, 0.05), col, 0.5, 0.8)


# ---------------------------------------------------------------- A: liquid, held together by surface tension
def splash(root, c0, c1, r=0.3, n=7, rng=None):
    parts = [ball((0, 0, 0.03), (r, r, 0.055), c0)]
    for i, p in enumerate(ring(r * 1.02, 0.025, n, 0.2)):
        parts.append(ball(p, (0.1, 0.1, 0.045), c1))
    for p in ring(r * 1.5, 0.02, 5, 0.7):
        parts.append(ball(p, (0.035, 0.035, 0.026), c1))
    return parts


def a_synth(root, mat, rng):
    deep, pale = "#1B6FB8", "#57C8F2"
    parts = splash(root, deep, pale)
    parts.append(limb([(0, 0, 0.02), (0, 0, 0.14), (0, 0, 0.26)], (0.2, 0.085, 0.13), deep, pale))
    body(root, "pool", parts, 0.07, 0.022)
    molecule(root, "mol", (0, -0.03, 0.52), H2O, 1.15)
    skin = [ball((0, 0, 0.5), (0.27, 0.27, 0.25), pale)]
    for x, z, s in ((0.33, 0.6, 0.085), (0.13, 0.83, 0.1), (-0.12, 1.0, 0.055)):
        skin.append(ball((x, 0.02, z), s, pale, k=0.04))
    body(root, "drop", skin, 0.07, 0.022, shell("drop", "#B8F1FF", "#2E9BE0", 0.1, 0.9), floor=False)
    body(root, "feeds", [ball((0.33, 0.02, 0.6), 0.045, H), ball((0.13, 0.02, 0.83), 0.058, O), ball((-0.12, 0.02, 1.0), 0.03, H)], 0.01, 0.018, floor=False)


def a_electro(root, mat, rng):
    deep, pale = "#1B6FB8", "#57C8F2"
    parts = splash(root, deep, pale)
    for x in (-0.18, 0.18):
        parts.append(limb([(x * 0.7, 0, 0.03), (x, 0, 0.15), (x * 1.1, 0, 0.28)], (0.13, 0.06, 0.08), deep, pale))
    body(root, "pool", parts, 0.06, 0.022)
    for x, r, z, col, edge, nm in ((-0.2, 0.2, 0.56, "#9FB6D8", "#FFFFFF", "h"), (0.21, 0.155, 0.48, "#E0423E", "#FFB3A8", "o")):
        body(root, nm, [ball((x, 0, z), (r, r, r * 1.2), col), ball((x, 0, z + r * 1.0), r * 0.5, col)], 0.08, 0.022, shell(nm, edge, col, 0.16, 0.95), floor=False)
    for i, (x, z) in enumerate(((-0.25, 0.5), (-0.14, 0.6), (-0.22, 0.7))):
        molecule(root, f"h{i}", (x, -0.04, z), [(0, 0, H, 0.045), (0.065, 0.03, H, 0.045)], 0.85)
    molecule(root, "o", (0.18, -0.04, 0.48), [(0, 0, O, 0.06), (0.09, 0.03, O, 0.06)], 0.85)
    b = Glows()
    arc(b, rng, (-0.14, -0.12, 0.3), (0.16, -0.12, 0.3))
    bubbles(b, rng, -0.2, 0.15, 0.3, 5, "#FFFFFF")
    b.build("e", mat, root)


def a_combust(root, mat, rng):
    deep, pale = "#8A3A12", "#F59A2E"
    parts = splash(root, deep, pale)
    parts.append(ball((0, 0, 0.16), (0.25, 0.25, 0.16), pale))
    body(root, "fuel", parts, 0.08, 0.022)
    flames(root, 0.2)
    b = Glows()
    embers(b, rng, 12, 0.4, 1.0)
    glow(b, (0, 0.1, 0.45), 0.75, "#FF7A1F", 0.0, 0.35)
    b.build("e", mat, root)


def flames(root, z, s=1.0):
    parts = [ball((0, 0, z + 0.14 * s), (0.2 * s, 0.17 * s, 0.17 * s), FIRE[0])]
    for x, y, h, r, lean, seed in ((0, 0, 0.62, 0.13, 0.04, 0), (-0.14, -0.02, 0.4, 0.085, -0.06, 2), (0.14, 0, 0.45, 0.09, 0.06, 4), (0.02, -0.12, 0.33, 0.08, -0.05, 1)):
        parts.append(tongue(x * s, y * s, z + 0.08 * s, h * s, r * s, lean * s, seed))
    body(root, "flame", parts, 0.05 * s, 0.018, fire(), floor=False)


# ---------------------------------------------------------------- B: crystal, grown out of the ground
def rock(root, c0, c1, r=0.36, n=13, h=0.17, rng=None):
    items = []
    for i, p in enumerate(ring(r, -0.01, n)):
        d = Vector((p.x * 0.9, p.y * 0.9, 0.45 + 0.2 * rng.random()))
        items.append((p * 0.82, d, h * rng.uniform(0.75, 1.3), 0.075, c0, c1))
    items.append(((0, 0, -0.08), (0, 0, 1), 0.2, r, c0, c0))
    crystals(root, "rock", items, 6)


def b_synth(root, mat, rng):
    rock(root, "#143A66", "#3FB7E8", rng=rng)
    items = [(p * 0.8, (p.x * 0.5, p.y * 0.5, 1), 0.5 + 0.12 * rng.random() - (0.22 if p.y < -0.1 else 0), 0.07, "#1E5FA8", "#9BE8FF") for p in ring(0.3, 0.03, 7, 0.25)]
    crystals(root, "claws", items)
    molecule(root, "mol", (0, -0.04, 0.56), H2O, 1.35)
    b = Glows()
    glow(b, (0, 0.1, 0.5), 0.6, "#6FD9FF", 0.1, 0.45)
    b.build("e", mat, root)


def b_electro(root, mat, rng):
    rock(root, "#143A66", "#3FB7E8", rng=rng)
    crystals(root, "spires", [((-0.19, 0, 0.02), (-0.12, 0, 1), 0.85, 0.115, "#4D7FC0", "#FFFFFF"), ((-0.3, -0.07, 0.02), (-0.4, -0.1, 1), 0.42, 0.07, "#4D7FC0", "#FFFFFF"),
                              ((0.2, 0, 0.02), (0.12, 0, 1), 0.6, 0.105, "#7A1F4B", "#FF5A50"), ((0.31, -0.07, 0.02), (0.4, -0.1, 1), 0.33, 0.065, "#7A1F4B", "#FF5A50")])
    b = Glows()
    for z in (0.34, 0.5):
        arc(b, rng, (-0.15, -0.1, z), (0.15, -0.1, z))
    glow(b, (0, 0, 0.4), 0.45, "#6FD9FF", 0.1, 0.35)
    b.build("e", mat, root)


def b_combust(root, mat, rng):
    rock(root, "#1A1420", "#4A3038", h=0.22, rng=rng)
    items = []
    for i, p in enumerate(ring(0.17, 0.03, 7, 0.3)):
        items.append((p, (p.x * 1.3, p.y * 1.3, 1), rng.uniform(0.4, 0.6) - (0.12 if p.y < -0.05 else 0), 0.075, "#B3201A", "#FFB03A"))
    items.append(((0, 0.02, 0.03), (0.04, 0, 1), 0.82, 0.12, "#D8341A", "#FFE27A"))
    crystals(root, "fire", items)
    b = Glows()
    embers(b, rng, 12, 0.5, 1.0)
    glow(b, (0, 0.1, 0.4), 0.8, "#FF6A1F", 0.0, 0.45)
    b.build("e", mat, root)


# ---------------------------------------------------------------- C: blown glass, soft as if it had grown
def roots(root, n, c0, c1, off=0.25):
    parts = [ball((0, 0, 0.05), (0.2, 0.2, 0.06), c0)]
    for p in ring(1, 0, n, off):
        parts.append(limb([(p.x * 0.12, p.y * 0.12, 0.1), (p.x * 0.28, p.y * 0.28, 0.045), (p.x * 0.39, p.y * 0.39, 0.03), (p.x * 0.43, p.y * 0.43, 0.06)], (0.07, 0.045, 0.03, 0.03), c0, c1))
    body(root, "roots", parts, 0.06, 0.022)


def curl(x, y, z, side, h=0.3, r=0.05):
    """A glass neck that rises, bends over and opens."""
    pts = [(x + side * (0.02 + 0.24 * s ** 2), y, z + h * math.sin(s * 2.1)) for s in np.linspace(0, 1, 18)]
    return limb(pts, (r * 1.5, r, r * 0.8, r * 0.8, r * 1.25), "#FFFFFF")


def c_synth(root, mat, rng):
    roots(root, 6, "#14566B", "#4FC7D9")
    body(root, "liquid", [ball((0, 0, 0.33), (0.235, 0.235, 0.15), "#1E9BD0"), ball((0.04, 0, 0.4), (0.17, 0.17, 0.08), "#5CD6F5")], 0.05, 0.022, floor=False)
    molecule(root, "mol", (0, -0.12, 0.53), H2O, 1.0)
    body(root, "flask", [ball((0, 0, 0.43), (0.31, 0.31, 0.3), H), curl(0.02, 0, 0.64, 1, 0.34)], 0.07, 0.023, shell("glass", "#D8FBFF", "#5CB8D0", 0.06, 0.85), floor=False)
    b = Glows()
    bubbles(b, rng, 0, 0.3, 0.5, 8, "#FFFFFF", 0.15)
    b.build("e", mat, root)


def c_electro(root, mat, rng):
    roots(root, 6, "#14566B", "#4FC7D9")
    fills = [limb([(-0.2, 0, 0.45), (-0.17, 0, 0.27), (0, 0, 0.2), (0.17, 0, 0.27), (0.2, 0, 0.5)], (0.06, 0.07, 0.085, 0.07, 0.06), "#2AA3DC", "#2AA3DC")]
    body(root, "water", fills, 0.04, 0.021, floor=False)
    body(root, "h", [ball((-0.23, 0, 0.7), (0.125, 0.125, 0.15), "#E6EEFF")], 0.02, 0.022, floor=False)
    body(root, "o", [ball((0.23, 0, 0.7), (0.085, 0.085, 0.09), "#FF5A50")], 0.02, 0.02, floor=False)
    body(root, "glass", [limb([(-0.2, 0, 0.5), (-0.18, 0, 0.27), (0, 0, 0.2), (0.18, 0, 0.27), (0.2, 0, 0.5)], (0.09, 0.1, 0.12, 0.1, 0.09), H),
                         ball((-0.23, 0, 0.7), (0.17, 0.17, 0.2), H), ball((0.23, 0, 0.69), (0.14, 0.14, 0.165), H)], 0.07, 0.022,
         shell("glass", "#D8FBFF", "#5CB8D0", 0.06, 0.85), floor=False)
    b = Glows()
    bubbles(b, rng, -0.19, 0.3, 0.6, 9, "#FFFFFF", 0.03)
    bubbles(b, rng, 0.19, 0.3, 0.6, 5, "#FFC2B8", 0.03)
    glow(b, (0, -0.1, 0.22), 0.2, "#FFF3A0", 0.4, 0.8)
    b.build("e", mat, root)


def c_combust(root, mat, rng):
    roots(root, 6, "#6B2A14", "#E8843A")
    flames(root, 0.12, 0.95)
    lantern = [ball((0, 0, 0.38), (0.31, 0.31, 0.29), H), limb([(0, 0, 0.6), (0, 0, 0.76), (0, 0, 0.88), (0, 0, 0.95)], (0.17, 0.1, 0.09, 0.13), H)]
    body(root, "glass", lantern, 0.07, 0.023, shell("amber", "#FFE3B8", "#E8843A", 0.05, 0.85), floor=False)
    b = Glows()
    embers(b, rng, 10, 0.75, 1.15, 0.12)
    glow(b, (0, 0.1, 0.4), 0.7, "#FF8A2F", 0.0, 0.3)
    b.build("e", mat, root)


# ---------------------------------------------------------------- D: liquid held in crystal
def basin(root, c0, c1, liquid, shine, rng, r=0.36):
    """A ring of crystals, taller at the back, with a pool in the middle."""
    items = []
    for i, p in enumerate(ring(r, -0.02, 13, 0.1)):
        back = 0.5 + 0.5 * p.y / r
        items.append((p * 0.86, (p.x * 0.75, p.y * 0.75, 0.5 + 0.3 * back), rng.uniform(0.15, 0.22) + 0.2 * back * rng.uniform(0.5, 1.2), rng.uniform(0.06, 0.085), c0, c1))
    crystals(root, "basin", items)
    body(root, "pool", [ball((0, 0, 0.06), (0.31, 0.31, 0.075), liquid), ball((0.07, -0.05, 0.1), (0.15, 0.15, 0.05), shine)], 0.05, 0.022, floor=False)


def d_synth(root, mat, rng):
    basin(root, "#1C3F8C", "#7FD4FF", "#1F7FC4", "#57C8F2", rng)
    molecule(root, "mol", (0, -0.03, 0.5), H2O, 1.2)
    skin = [ball((0, 0, 0.48), (0.25, 0.25, 0.24), H), limb([(0, 0, 0.1), (0, 0, 0.2), (0, 0, 0.3)], (0.12, 0.035, 0.08), H)]
    skin += [ball((0.27, 0.02, 0.7), 0.075, H, k=0.03), ball((0.08, 0.02, 0.83), 0.09, H, k=0.03)]
    body(root, "drop", skin, 0.07, 0.022, shell("drop", "#B8F1FF", "#2E9BE0", 0.1, 0.9), floor=False)
    body(root, "feeds", [ball((0.27, 0.02, 0.7), 0.04, H), ball((0.08, 0.02, 0.83), 0.052, O)], 0.01, 0.018, floor=False)


def d_electro(root, mat, rng):
    basin(root, "#1C3F8C", "#7FD4FF", "#1F7FC4", "#57C8F2", rng)
    crystals(root, "poles", [((-0.2, 0, 0.04), (-0.1, 0, 1), 0.42, 0.065, "#5F7FB8", "#FFFFFF"), ((0.2, 0, 0.04), (0.1, 0, 1), 0.42, 0.065, "#8C2438", "#FF6A5C")])
    for x, r, col, edge, nm in ((-0.24, 0.185, "#9FB6D8", "#FFFFFF", "h"), (0.24, 0.135, "#E0423E", "#FFB3A8", "o")):
        body(root, nm, [ball((x, 0, 0.5 + r), (r, r, r * 1.1), col), ball((x, 0, 0.47), r * 0.35, col)], 0.08, 0.022, shell(nm, edge, col, 0.14, 0.95), floor=False)
    for i, (x, z) in enumerate(((-0.31, 0.66), (-0.21, 0.76))):
        molecule(root, f"h{i}", (x, -0.04, z), [(0, 0, H, 0.045), (0.06, 0.035, H, 0.045)], 0.9)
    molecule(root, "o", (0.21, -0.04, 0.61), [(0, 0, O, 0.055), (0.07, 0.04, O, 0.055)], 0.9)
    b = Glows()
    arc(b, rng, (-0.2, -0.09, 0.32), (0.2, -0.09, 0.32), 0.06)
    b.build("e", mat, root)


def d_combust(root, mat, rng):
    basin(root, "#2A1830", "#B0543A", "#E8741E", "#FFB84D", rng)
    flames(root, 0.1, 1.05)
    b = Glows()
    embers(b, rng, 12, 0.4, 1.0)
    glow(b, (0, 0.1, 0.4), 0.8, "#FF7A1F", 0.0, 0.35)
    b.build("e", mat, root)


ROWS = [("A_liquid", (a_synth, a_electro, a_combust)), ("B_crystal", (b_synth, b_electro, b_combust)), ("C_glass", (c_synth, c_electro, c_combust)),
        ("D_liquid_in_crystal", (d_synth, d_electro, d_combust))]


def build():
    g["MATS"].clear()
    MATS.clear()
    sc = g["fresh_scene"]()
    g["setup_render"](sc)
    g["ground"](sc, (-3, 27), (-3, 4))
    MATS["shadow"] = g["glow_mat"]("chem_shadow", 1.0)
    mat = g["glow_mat"]("chem_glow", 1.5)
    for i, make in enumerate(m for _, row in ROWS for m in row):
        r = bpy.data.objects.new(make.__name__, None)
        sc.collection.objects.link(r)
        r.location = (i * 2, 0, 0)
        shadow(r)
        make(r, mat, random.Random(i + 3))
    sc.eevee.taa_render_samples = 48
    sc.render.resolution_x = sc.render.resolution_y = 600
    for i, make in enumerate(m for _, row in ROWS for m in row):
        g["render"](sc, g["camera"]("c" + make.__name__, (i * 2, 0.03, 0.45), LOOK * 2.9, 32), make.__name__ + ".png")


if __name__ == "__main__":
    build()
