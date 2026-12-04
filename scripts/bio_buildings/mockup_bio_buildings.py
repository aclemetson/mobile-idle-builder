"""Biology building concepts: each building is a living thing that shows what it makes. Runs INSIDE Blender.

    blender -b --factory-startup -P scripts/bio_buildings/mockup_bio_buildings.py

Physics buildings are light and Chemistry's are machines; Biology's are soft, wet organisms. Mockup only, but made of
what the game can draw: soft_body.py meshes (smooth union, colours in the vertices), clear shells and glow cards. The
materials are unlit maths (`flesh`, `shell`), so a URP Unlit shader can match them. Renders go to renders/ (gitignored).
"""
import math
import os
import pathlib
import random
import sys

import bpy
import numpy as np
from mathutils import Vector

HERE = pathlib.Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
from soft_body import ball, limb, mesh  # noqa: E402

g = {"__name__": "calorimeter_concepts", "CALORIMETER_NO_AUTORUN": True,
     "__file__": str(HERE.parent / "calorimeter_concepts" / "mockup_calorimeter.py")}
exec(open(g["__file__"]).read(), g)
g["SCENE"] = "BioBuildingConcepts"
g["OUT"] = g["_fc"]["OUT"] = HERE / "renders"
g["_fc"]["GROUND"] = "#17332b"
g["_fc"]["GRIDLINE"] = "#2f5a4c"
lin, heat = g["lin"], g["heat"]

TAU = 2 * math.pi
PITCH = 2
CUP = (0, 0.8, 0.6)
LOOK = Vector((0, -6, 8)).normalized()
LIGHT = Vector((-0.5, -0.2, 0.84)).normalized()
HALF = (LIGHT + LOOK).normalized()
MATS = {}


def lerp(a, b, t):
    return a + (b - a) * t


# ---------------------------------------------------------------- materials (all portable to one unlit shader)
class Nodes:
    def __init__(self, name):
        self.mat = bpy.data.materials.new("bio_" + name)
        self.mat.use_nodes = True
        self.t = self.mat.node_tree
        self.t.nodes.clear()

    def add(self, kind, **props):
        n = self.t.nodes.new("ShaderNode" + kind)
        for k, v in props.items():
            setattr(n, k, v)
        return n

    def link(self, a, b):
        if hasattr(a, "outputs") or hasattr(a, "is_output"):
            self.t.links.new(a, b)
        else:
            b.default_value = a

    def math(self, op, a, b=0.0, clamp=False):
        n = self.add("Math", operation=op, use_clamp=clamp)
        self.link(a, n.inputs[0])
        self.link(b, n.inputs[1])
        return n.outputs[0]

    def dot(self, vec):
        n = self.add("VectorMath", operation="DOT_PRODUCT")
        self.t.links.new(self.add("NewGeometry").outputs["Normal"], n.inputs[0])
        n.inputs[1].default_value = vec
        return n.outputs["Value"]

    def mix(self, fac, a, b, mode="MIX"):
        n = self.add("MixRGB", blend_type=mode)
        self.link(fac, n.inputs[0])
        self.link(a, n.inputs[1])
        self.link(b, n.inputs[2])
        return n.outputs[0]

    def emit(self, col):
        n = self.add("Emission")
        self.link(col, n.inputs["Color"])
        return n.outputs[0]

    def facing(self, power):
        lw = self.add("LayerWeight")
        lw.inputs["Blend"].default_value = 0.5
        return self.math("POWER", lw.outputs["Facing"], power)

    def out(self, shader):
        self.t.links.new(shader, self.add("OutputMaterial").inputs["Surface"])
        return self.mat


def flesh():
    """Wet soft tissue: cool shadow to warm light, dark creases, an aqua rim and a small wet highlight."""
    if "flesh" not in MATS:
        n = Nodes("flesh")
        at = n.add("Attribute", attribute_name="Col")
        wrap = n.math("ADD", n.math("MULTIPLY", n.dot(LIGHT), 0.5), 0.5)
        lit = n.math("MULTIPLY", n.math("POWER", wrap, 1.3), n.math("ADD", n.math("MULTIPLY", at.outputs["Alpha"], 0.75), 0.25), True)
        dark = n.mix(1.0, at.outputs["Color"], (0.16, 0.2, 0.38, 1), "MULTIPLY")
        light = n.mix(1.0, at.outputs["Color"], (1.3, 1.2, 1.08, 1), "MULTIPLY")
        col = n.mix(lit, dark, light)
        rim = n.math("MULTIPLY", n.facing(3.0), n.math("MULTIPLY", at.outputs["Alpha"], 0.4))
        col = n.mix(rim, col, (0.45, 0.95, 0.9, 1))
        spec = n.math("MULTIPLY", n.math("POWER", n.math("MAXIMUM", n.dot(HALF), 0.0), 70.0), 0.5)
        MATS["flesh"] = n.out(n.emit(n.mix(spec, col, (1, 1, 1, 1))))
    return MATS["flesh"]


def flesh_dark():
    return g["solid"]("eye", "#1B1030", 0, 0.15)


def shell(name, edge, body, clear=0.08, rim=0.8, power=1.7, gloss=0.85):
    """Clear skin: see-through in the middle, `edge` coloured at the rim, with a wet highlight."""
    if name not in MATS:
        n = Nodes(name)
        f = n.facing(power)
        spec = n.math("MULTIPLY", n.math("POWER", n.math("MAXIMUM", n.dot(HALF), 0.0), 130.0), gloss)
        bounce = n.math("MULTIPLY", n.math("POWER", n.math("MAXIMUM", n.dot(Vector((0.55, -0.75, 0.1)).normalized()), 0.0), 10.0), 0.22)
        col = n.mix(spec, n.mix(f, (*lin(body), 1), (*lin(edge), 1)), (1, 1, 1, 1))
        a = n.math("ADD", n.math("ADD", n.math("MULTIPLY", f, rim - clear), clear), n.math("ADD", spec, bounce), True)
        m = n.add("MixShader")
        n.link(a, m.inputs[0])
        n.t.links.new(n.add("BsdfTransparent").outputs[0], m.inputs[1])
        n.t.links.new(n.emit(col), m.inputs[2])
        MATS[name] = n.out(m.outputs[0])
        g["_fc"]["set_blended"](MATS[name])
        MATS[name].use_backface_culling = True
        MATS[name].use_transparency_overlap = False   # only the nearest skin shows (Unity: a depth pass first)
    return MATS[name]


# ---------------------------------------------------------------- parts
COARSE = float(os.environ.get("BIO_COARSE", 1))   # above 1: fewer triangles, as on a phone
TRIS = {}


def body(root, name, parts, k=0.05, cell=0.022, mat=None, **kw):
    v, q, nrm, col, _ = mesh(parts, k, cell * COARSE, **kw)
    me = bpy.data.meshes.new(name)
    me.from_pydata(v.tolist(), [], q.tolist())
    ca = me.color_attributes.new("Col", "FLOAT_COLOR", "POINT")
    ca.data.foreach_set("color", col.astype(np.float32).ravel())
    me.polygons.foreach_set("use_smooth", [True] * len(me.polygons))
    me.normals_split_custom_set_from_vertices(nrm.tolist())
    ob = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(ob)
    me.materials.append(mat or flesh())
    ob.parent = root
    TRIS[root.name] = TRIS.get(root.name, 0) + 2 * len(q)
    return ob


def bubble(root, name, r, c, mat, scale=(1, 1, 1)):
    bpy.ops.mesh.primitive_uv_sphere_add(radius=r, location=c, segments=56, ring_count=32)
    ob = bpy.context.object
    ob.name, ob.scale = name, scale
    ob.data.materials.append(mat)
    ob.data.polygons.foreach_set("use_smooth", [True] * len(ob.data.polygons))
    ob.parent = root
    ob.matrix_parent_inverse.identity()
    return ob


class Glows:
    """Soft round glows: discs whose vertex alpha falls off to nothing at the edge."""

    def __init__(self):
        self.v, self.f, self.c = [], [], []

    def card(self, c, size, col, side=(1, 0, 0), up=CUP, rings=8, seg=40):
        s, u, o = Vector(side), Vector(up).normalized(), len(self.v)
        self.v.append(Vector(c))
        self.c.append(col)
        for i in range(1, rings + 1):
            q = i / rings
            for k in range(seg):
                a = k / seg * TAU
                self.v.append(Vector(c) + (s * math.cos(a) + u * math.sin(a)) * size * 0.5 * q)
                self.c.append([*col[:3], col[3] * (1 - q * q) ** 2])
                m, n = o + 1 + (i - 1) * seg, (k + 1) % seg
                self.f.append((o, m + k, m + n) if i == 1 else (m - seg + k, m + k, m + n, m - seg + n))

    def build(self, name, mat, parent):
        me = bpy.data.meshes.new(name)
        me.from_pydata([tuple(v) for v in self.v], [], self.f)
        me.color_attributes.new("Col", "FLOAT_COLOR", "POINT").data.foreach_set("color", [x for c in self.c for x in c])
        ob = bpy.data.objects.new(name, me)
        bpy.context.collection.objects.link(ob)
        me.materials.append(mat)
        ob.parent = parent


def glow(b, c, size, hexc, h=0.4, a=0.9):
    b.card(c, size * 1.5, heat(lin(hexc), h) + [a])


def shadow(root, r=1.35):
    b = Glows()
    b.card((0.03, 0.03, 0.006), r, [0.0, 0.015, 0.02, 0.85], side=(1, 0, 0), up=(0, 1, 0))
    b.build("shadow", MATS["shadow"], root)


# ---------------------------------------------------------------- buildings (all 1x1)
def b_harvester(root, mat, rng):
    """Sea anemone drinking from its pool: arms dip in, and the clear crop on top fills with the pool's colour."""
    deep, skin, pale, sugar = "#0F5A50", "#2FA37A", "#C9F2A0", "#A6E83C"
    parts = [limb([(0, 0, 0.0), (0, 0, 0.12), (0, 0, 0.3), (0, 0, 0.4)], (0.21, 0.13, 0.11, 0.17), deep, skin)]
    for i in range(8):
        a = i / 8 * TAU + 0.2
        parts.append(limb([(lerp(0.1, 0.27, s) * math.cos(a), lerp(0.1, 0.27, s) * math.sin(a), 0.07 - 0.05 * s) for s in (0, 0.5, 1)],
                          (0.07, 0.035), deep, skin))
    tips = []
    for i in range(9):
        a = i / 9 * TAU + 0.17
        lift = rng.uniform(0.16, 0.24)
        pts = []
        for j in range(34):
            s = j / 33
            r = 0.1 + 0.36 * s - 0.1 * max(0, s - 0.75) * 4 * (s - 0.75) * 4
            t = a + 0.45 * s
            pts.append((r * math.cos(t), r * math.sin(t), 0.41 + lift * math.sin(math.pi * min(1, s * 1.15)) - 0.33 * s * s))
        parts.append(limb(pts, (0.055, 0.04, 0.032, 0.026, 0.026), skin, "#8FE07A", k=0.04))
        parts.append(ball(pts[-1], 0.042, "#E4FF6B", k=0.03))
        tips.append(pts[-1])
    body(root, "polyp", parts, 0.06, 0.02)
    crop = (0, 0, 0.6)
    body(root, "nectar", [ball((0, 0, 0.555), (0.14, 0.14, 0.1), sugar), ball((0.03, 0.02, 0.6), (0.08, 0.08, 0.07), "#E9FF9A")], 0.06, 0.022, floor=False)
    bubble(root, "crop", 0.195, crop, shell("crop", "#D8FF8A", sugar), (1, 1, 1.05))
    b = Glows()
    for t in tips:
        glow(b, (t[0], t[1] - 0.02, t[2] + 0.02), 0.09, sugar, 0.5, 0.75)
    for c, s in (((0.05, -0.1, 0.66), 0.03), ((-0.06, -0.1, 0.63), 0.022), ((0.0, -0.1, 0.72), 0.02)):
        glow(b, c, s * 2, "#FFFFFF", 0.5, 0.8)
    b.build("e", mat, root)


def b_biosynthesizer(root, mat, rng):
    """A ribosome: two lobes clamp a strand of instructions, and a folded chain grows out of the top."""
    lo1, lo2, hi1, hi2 = "#4B2E83", "#8F5FD0", "#C4452F", "#FF9A5C"
    small = [ball((0, 0, 0.17), (0.3, 0.24, 0.13), lo2), ball((-0.2, -0.04, 0.2), 0.11, lo2), ball((0.2, 0.03, 0.18), 0.13, lo2)]
    for i in range(7):
        a = i / 7 * TAU + 0.3
        small.append(limb([(0.16 * math.cos(a), 0.14 * math.sin(a), 0.1), (0.33 * math.cos(a), 0.31 * math.sin(a), 0.03),
                           (0.42 * math.cos(a + 0.2), 0.4 * math.sin(a + 0.2), 0.015)], (0.08, 0.05, 0.034), lo2, lo1))
    body(root, "small", small, 0.06, 0.022)
    big = [ball((0, 0.05, 0.5), (0.27, 0.23, 0.19), hi1)]
    for i, (x, y, z, r) in enumerate([(-0.22, -0.02, 0.46, 0.12), (0.22, 0.0, 0.47, 0.13), (-0.12, -0.12, 0.54, 0.12), (0.11, -0.13, 0.52, 0.125),
                                      (0.0, 0.17, 0.58, 0.14), (-0.17, 0.12, 0.6, 0.12), (0.18, 0.12, 0.6, 0.115), (0.0, -0.15, 0.42, 0.11)]):
        big.append(ball((x, y, z), r, (hi2, hi1, "#FF7A4A")[i % 3], k=0.035))
    body(root, "big", big, 0.035, 0.021)
    strand, marks = [], []
    for i in range(60):
        s = i / 59
        strand.append((lerp(-0.47, 0.47, s), -0.2 - 0.06 * math.cos((s - 0.5) * 7), 0.3 + 0.035 * math.sin(s * 13)))
    parts = [limb(strand, (0.018, 0.02, 0.018), "#39D7E6", "#8CF5FF")]
    for i in range(3, 60, 4):
        x, y, z = strand[i]
        parts.append(limb([(x, y, z), (x, y - 0.012, z + 0.06)], (0.017, 0.015), ("#FFE066", "#FF6FA5", "#8CF5FF")[i % 3], k=0.012))
    body(root, "strand", parts, 0.012, 0.0135, floor=False)
    cols = ["#FFD65C", "#FF6F91", "#8BE36B", "#5CC8FF"]
    pts = []
    for i in range(20):
        s = i / 19
        a = s * TAU * 2.2 - 0.6
        r = 0.02 + 0.15 * math.sin(math.pi * min(1, s * 0.85 + 0.05))
        pts.append((r * math.cos(a), 0.0 + r * math.sin(a), 0.66 + 0.34 * s))
    beads = [limb(pts, (0.02, 0.02), "#FFE9CF")] + [ball(p, 0.04, cols[(i * 7) % 4], k=0.012) for i, p in enumerate(pts)]
    body(root, "chain", beads, 0.012, 0.0165, floor=False)
    b = Glows()
    glow(b, (0, -0.28, 0.31), 0.34, "#39D7E6", 0.1, 0.16)
    b.build("e", mat, root)


def b_cell(root, mat, rng):
    """A living cell on soft feet: nucleus, folded membranes and power plants inside a clear skin."""
    teal, pale = "#0E6C78", "#5FE0D0"
    feet = []
    for i in range(7):
        a = i / 7 * TAU + 0.25
        feet.append(limb([(0.2 * math.cos(a), 0.2 * math.sin(a), 0.07), (0.36 * math.cos(a), 0.36 * math.sin(a), 0.045),
                          (0.46 * math.cos(a + 0.15), 0.46 * math.sin(a + 0.15), 0.02)], (0.09, 0.058, 0.036), teal, pale))
    feet.append(ball((0, 0, 0.07), (0.28, 0.28, 0.06), teal))
    body(root, "feet", feet, 0.07, 0.023)
    c = Vector((0.03, 0.06, 0.42))
    body(root, "nucleus", [ball(c, 0.145, "#7B5BE0"), ball(c + Vector((-0.03, -0.1, 0.06)), 0.06, "#D9B8FF", k=0.02)], 0.02, 0.02, floor=False)
    folds = []   # membranes folded round the nucleus
    for j, (r, z) in enumerate(((0.185, 0.5), (0.225, 0.46), (0.265, 0.42))):
        folds.append(limb([(c.x + r * math.cos(t), c.y + r * math.sin(t), z + 0.018 * math.sin(5 * t)) for t in
                           np.linspace(-0.75 + 0.2 * j, 2.3 - 0.25 * j, 40)], (0.016, 0.026, 0.016), "#FF8FB8", "#FFC2D6"))
    body(root, "folds", folds, 0.015, 0.0165, floor=False)
    mito = []
    for x, y, z, a in ((-0.23, 0.03, 0.47, 1.2), (0.17, -0.2, 0.42, 0.5), (-0.13, 0.22, 0.52, 0.5), (-0.09, -0.24, 0.4, -0.3)):
        d = Vector((math.cos(a), math.sin(a), 0)) * 0.05
        mito.append(limb([Vector((x, y, z)) - d, Vector((x, y, z + 0.015)), Vector((x, y, z)) + d], (0.038, 0.044, 0.038), "#FF7A3C", "#FFB45C"))
    body(root, "mito", mito, 0.01, 0.018, floor=False)
    wall = [ball((0, 0, 0.41), (0.375, 0.375, 0.335), pale)]
    for i in range(9):   # a soft, uneven skin
        a, z = i * 2.4, -0.12 + 0.3 * rng.random()
        wall.append(ball((0.27 * math.cos(a), 0.27 * math.sin(a), 0.41 + z), 0.125, pale))
    body(root, "wall", wall, 0.14, 0.028, shell("cell", "#8CFFF0", "#23A79E", 0.07, 0.85), floor=False)
    b = Glows()
    for i in range(16):
        a, r = rng.uniform(0, TAU), rng.uniform(0.12, 0.29)
        glow(b, (r * math.cos(a), r * math.sin(a), rng.uniform(0.35, 0.6)), 0.035, "#FFE38A", 0.5, 0.9)
    b.build("e", mat, root)


def b_tissue(root, mat, rng):
    """Tissue growing: one skin over a mound of packed cells, with the top cell splitting in two."""
    spots = [((0.29 * math.cos(a), 0.29 * math.sin(a), 0.17), 0.145) for a in (i / 7 * TAU + 0.22 for i in range(7))]
    spots += [((0.165 * math.cos(a), 0.165 * math.sin(a), 0.345), 0.135) for a in (i / 4 * TAU + 0.78 for i in range(4))]
    pair = [((-0.075, 0.05, 0.53), 0.135), ((0.07, -0.06, 0.5), 0.115)]
    base = [ball((0, 0, 0.05), (0.42, 0.42, 0.07), "#7A1F4B")]
    for i in range(9):
        a = i / 9 * TAU
        base.append(limb([(0.3 * math.cos(a), 0.3 * math.sin(a), 0.05), (0.46 * math.cos(a + 0.1), 0.46 * math.sin(a + 0.1), 0.02)], (0.07, 0.036),
                         "#7A1F4B", "#C9406F"))
    base.append(ball((0, 0.02, 0.22), (0.2, 0.2, 0.27), "#8E2453"))   # fills the middle, so nuclei read against it
    body(root, "base", base, 0.06, 0.024)
    cores = [ball(Vector(c) + Vector((0, -0.01, 0.015)), s * 0.4, "#D12F74") for c, s in spots]
    for i, (c, s) in enumerate(pair):
        side = -1 if i == 0 else 1   # its threads, pulled towards each end
        d = Vector((0.65, 0.75, 0))
        mid = Vector(c) + Vector((0.03, -0.028, 0.02)) * side
        cores.append(limb([mid - d * 0.05, mid, mid + d * 0.05], (0.022, 0.028, 0.022), "#FFC04D"))
    body(root, "cores", cores, 0.005, 0.018, floor=False)
    skin = [ball(c, s, "#FF86AE") for c, s in spots] + [ball(c, s, "#FF86AE", k=0.06 if i else 0.03) for i, (c, s) in enumerate(pair)]
    body(root, "skin", skin, 0.03, 0.021, shell("skin", "#FFC4D8", "#FF5C94", 0.2, 0.95, 1.5, 0.6), floor=False)
    b = Glows()
    for c, _ in pair:
        glow(b, (c[0], c[1] - 0.06, c[2] + 0.05), 0.2, "#FFC04D", 0.1, 0.3)
    b.build("e", mat, root)


def b_bioreactor(root, mat, rng):
    """An egg held by soft petals, with a young animal curled up inside and its heart beating."""
    wine, coral, gold = "#7A2340", "#E8594F", "#FFC46B"
    cup = [ball((0, 0, 0.1), (0.27, 0.27, 0.1), wine)]
    for ring, (n, rad, z, tall) in enumerate(((7, 0.33, 0.2, 0.17), (7, 0.37, 0.11, 0.12))):
        for i in range(n):
            a = (i + 0.5 * ring) / n * TAU + 0.22
            back = 0.05 * max(0, math.sin(a))
            cup.append(ball((rad * math.cos(a), rad * math.sin(a), z + back), (0.055, 0.15, tall + back), (coral, gold)[ring], a, k=0.018))
    body(root, "petals", cup, 0.018, 0.021)
    c = Vector((0.0, -0.02, 0.54))
    U, W = Vector((1, 0, 0)), Vector((0, 0.45, 0.89)).normalized()   # the plane the young animal curls in, tipped to the camera

    def at(r, a, out=0.0):
        return c + U * (r * math.cos(a)) + W * (r * math.sin(a)) + LOOK * out

    spine = [at(0.145 - 0.035 * s, lerp(1.9, -3.3, s)) for s in (i / 40 for i in range(41))]
    young = [limb(spine, (0.06, 0.06, 0.068, 0.06, 0.042, 0.026, 0.014), "#FFA07A", "#FF5F6B"),
             ball(at(0.155, 2.25, 0.02), 0.1, "#FFB491", k=0.03), ball(at(0.125, 2.75, 0.02), 0.06, "#FFC7A8", k=0.03)]
    young.append(limb([at(0.1, 0.75, 0.05), at(0.045, 0.9, 0.085)], (0.028, 0.03), "#FF9C78", "#FFD0B5", k=0.02))
    young.append(limb([at(0.1, -0.9, 0.04), at(0.045, -1.0, 0.07)], (0.028, 0.03), "#FF8A6E", "#FFD0B5", k=0.02))
    body(root, "young", young, 0.02, 0.0155, floor=False, ao=0.06)
    bubble(root, "eye", 0.026, at(0.15, 2.42, 0.108), flesh_dark())
    bubble(root, "egg", 0.32, (0, 0, 0.53), shell("egg", "#FFE9A8", "#F2A93B", 0.1, 0.85, 1.9), (1, 1, 1.22))
    b = Glows()
    glow(b, at(0.14, 0.95, 0.08), 0.12, "#FF2E4A", 0.1, 0.8)
    glow(b, (0, 0.1, 0.5), 0.7, "#FFB84D", 0.0, 0.2)
    b.build("e", mat, root)


BUILDINGS = [("Organic Harvester", b_harvester), ("Biosynthesizer", b_biosynthesizer), ("Cell Assembler", b_cell),
             ("Tissue Culture", b_tissue), ("Bioreactor", b_bioreactor)]


def build():
    g["MATS"].clear()
    MATS.clear()
    sc = g["fresh_scene"]()
    g["setup_render"](sc)
    g["ground"](sc, (-3, len(BUILDINGS) * PITCH + 2), (-3, 4))
    MATS["shadow"] = g["glow_mat"]("bio_shadow", 1.0)
    mat = g["glow_mat"]("bio_glow", 1.5)
    for i, (name, make) in enumerate(BUILDINGS):
        r = bpy.data.objects.new(name, None)
        sc.collection.objects.link(r)
        r.location = (i * PITCH, 0, 0)
        shadow(r)
        if i == 0:   # the harvester stands in its pool
            b = Glows()
            b.card((0, 0, 0.008), 1.3, heat(lin("#8BC34A"), 0.0) + [0.75], side=(1, 0, 0), up=(0, 1, 0))
            b.build("pool", mat, r)
        make(r, mat, random.Random(i + 3))
        g["label"](name, (r.location.x, -0.85, 0.01))
    for ob in sc.objects:
        if ob.type == "FONT":
            ob.data.size = 0.17
            ob.data.materials[0] = g["emissive"]("lbl", "#DDE8DF", 1)
    sc.eevee.taa_render_samples = 64
    return sc


def render_all(sc):
    sc.render.resolution_x, sc.render.resolution_y = 2400, 640
    g["render"](sc, g["camera"]("sheet", ((len(BUILDINGS) - 1) * PITCH / 2, 0, 0.25), LOOK * 11, 50), "bio_buildings_sheet.png")
    sc.render.resolution_x = sc.render.resolution_y = 900
    for i, (name, _) in enumerate(BUILDINGS):
        cam = g["camera"]("c" + name, (i * PITCH, 0.03, 0.4), LOOK * 2.6, 32)
        g["render"](sc, cam, name.lower().replace(" ", "_") + ".png")


if __name__ == "__main__":
    SC = build()
    print("TRIS", TRIS)
    if bpy.app.background:
        render_all(SC)
