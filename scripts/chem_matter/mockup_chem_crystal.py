"""Chemistry's buildings as growing crystals (direction B, picked 2026-12-04). Runs INSIDE Blender.

    blender -b --factory-startup -P scripts/chem_matter/mockup_chem_crystal.py

Each building is a different mineral habit doing its reaction. Portable: flat-shaded convex pieces with bevelled bright
edges and colours in the vertices, one unlit shader (`gem`), glow cards. Renders go to renders/ (gitignored).
"""
import math
import pathlib
import random
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import mockup_chem_matter as chem  # noqa: E402
from mockup_chem_matter import (CUP, H, H2O, HALF, LIGHT, LOOK, MATS, N, O, TAU, C, Glows, Nodes, arc, ball, body, embers, g, glow, heat,  # noqa: E402
                                lerp, limb, lin, molecule, ring, shadow, shell)

g["SCENE"] = "ChemCrystalConcepts"
TRIS = {}


def gem():
    """Cut stone: every facet its own tone, deep colour in the shade, lit edges."""
    if "cut" not in MATS:
        n = Nodes("cut")
        at = n.add("Attribute", attribute_name="Col")
        wrap = n.math("ADD", n.math("MULTIPLY", n.dot(LIGHT), 0.5), 0.5)
        inner = n.math("MULTIPLY", n.math("POWER", n.math("MAXIMUM", n.dot(Vector((0.6, -0.75, -0.2)).normalized()), 0.0), 2.0), 0.45)   # light passing through
        lit = n.math("ADD", n.math("POWER", wrap, 2.0), inner, True)
        col = n.mix(lit, n.mix(1.0, at.outputs["Color"], (0.3, 0.3, 0.55, 1), "MULTIPLY"), n.mix(1.0, at.outputs["Color"], (1.5, 1.46, 1.42, 1), "MULTIPLY"))
        glint = n.math("POWER", n.math("MAXIMUM", n.dot(Vector((-0.75, -0.6, 0.35)).normalized()), 0.0), 9.0)   # off the side facets: tops stay clear
        col = n.mix(n.math("MULTIPLY", glint, 0.5), col, (1, 1, 1, 1))
        MATS["cut"] = n.out(n.emit(col))
    return MATS["cut"]


# ---------------------------------------------------------------- pieces: (points, base, axis, length, colours, edge width)
def shard(base, d, L, r, c0, c1, rng, sides=6, tip=0.3, flat=False):
    base, d = Vector(base), Vector(d).normalized()
    u = d.cross(Vector((0.13, 1, 0.3))).normalized()
    w, off, pts = d.cross(u), rng.uniform(0, 1), []
    for k in range(sides):
        a = (k + off) / sides * TAU
        e = (u * math.cos(a) + w * math.sin(a)) * r * rng.uniform(0.88, 1.08)
        pts.append(base + e * 0.78)
        pts.append(base + d * L * (1 if flat else 1 - tip + rng.uniform(-0.05, 0.05)) + e * (0.96 if flat else 1))
    if not flat:
        pts.append(base + d * L + (u * rng.uniform(-1, 1) + w * rng.uniform(-1, 1)) * r * 0.2)
    return pts, base, d, L, c0, c1, r * 0.05


def cube(c, s, rot, c0, c1):
    m = Matrix.Rotation(rot[0], 3, "X") @ Matrix.Rotation(rot[1], 3, "Y") @ Matrix.Rotation(rot[2], 3, "Z")
    pts = [Vector(c) + m @ Vector((x, y, z)) * s for x in (-1, 1) for y in (-1, 1) for z in (-1, 1)]
    return pts, Vector(c) - Vector((0, 0, s * 1.4)), Vector((0, 0, 1)), s * 2.8, c0, c1, s * 0.06


def shade(c, k):
    return lerp_hex("#000000", c, k)


def mix(a, b, t):
    return lerp_hex(a, b, t)


def octa(c, r, h, c0, c1, turn=0.3, sides=4):
    pts = [Vector(c) + p for p in ring(r, 0, sides, turn)] + [Vector(c) + Vector((0, 0, h)), Vector(c) - Vector((0, 0, h))]
    return pts, Vector(c) - Vector((0, 0, h)), Vector((0, 0, 1)), 2 * h, c0, c1, r * 0.035


def gems(root, name, items, rng):
    v, f, cols = [], [], []
    for pts, base, d, L, c0, c1, edge in items:
        bm = bmesh.new()
        for p in pts:
            bm.verts.new(p)
        res = bmesh.ops.convex_hull(bm, input=bm.verts)
        bmesh.ops.delete(bm, geom=[x for x in res["geom_interior"] + res["geom_unused"] if isinstance(x, bmesh.types.BMVert) and x.is_valid], context="VERTS")
        bmesh.ops.dissolve_limit(bm, angle_limit=0.03, verts=bm.verts, edges=bm.edges)
        bm.faces.ensure_lookup_table()
        rim = set(bmesh.ops.bevel(bm, geom=list(bm.edges), offset=edge, segments=1, affect="EDGES", clamp_overlap=True)["faces"])
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        bm.verts.index_update()
        o, a, b = len(v), lin(c0), [x ** 1.7 for x in lin(c1)]   # deeper than it looks on a swatch
        v += [tuple(p.co) for p in bm.verts]
        for face in bm.faces:
            f.append([o + p.index for p in face.verts])
            tone = rng.uniform(0.72, 1.22)
            for p in face.verts:
                k = tone * rng.uniform(0.6, 1.45)
                t = min(1, max(0, (p.co - base).dot(d) / L)) ** 1.5
                c = [lerp(x, y, t) * k for x, y in zip(a, b)]
                cols += [*(heat(c, 0.12 + 0.4 * t) if face in rim else c), 1]
        bm.free()
    me = bpy.data.meshes.new(name)
    me.from_pydata(v, [], f)
    me.color_attributes.new("Col", "FLOAT_COLOR", "CORNER").data.foreach_set("color", cols)
    me.materials.append(gem())
    ob = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(ob)
    ob.parent = root
    TRIS[root.name] = TRIS.get(root.name, 0) + sum(len(x) - 2 for x in f)
    return ob


def bed(rng, c0, c1, r=0.36, n=11, gap=None, size=1.0):
    """The ground it grows from: a dark slab with uneven little crystals round the rim. gap: an angle left open."""
    dark = shade(c0, 0.55)
    out = [(ring(r * 0.9, -0.01, 9, 0.2) + ring(r * 0.5, 0.05, 7, 0.2), Vector((0, 0, -0.05)), Vector((0, 0, 1)), 0.9, dark, c0, 0.004)]
    for i in range(34):   # sunflower spread, so it never lines up
        a, q = i * 2.4, r * 0.86 * math.sqrt((i + 0.5) / 34)
        if gap is not None:
            break
        p = Vector((q * math.cos(a), q * math.sin(a), 0.0))
        out.append(shard(p, (p.x * 1.2 + rng.uniform(-0.2, 0.2), p.y * 1.2 + rng.uniform(-0.2, 0.2), 0.8), rng.uniform(0.08, 0.15), rng.uniform(0.04, 0.062), dark, mix(c0, c1, 0.6), rng, sides=5, tip=0.5))
    for i in range(n):
        a = (i + rng.uniform(-0.25, 0.25)) / n * TAU
        if gap is not None and abs((a - gap + math.pi) % TAU - math.pi) < 0.55:
            continue
        s = rng.choice((0.6, 0.85, 1.25)) * size
        p = Vector((math.cos(a), math.sin(a), 0)) * r * 0.9
        out.append(shard(p, (p.x * 1.7, p.y * 1.7, 0.6), 0.17 * s, 0.058 * s ** 0.6, c0, c1, rng))
    return out


def pool(b, col, r=1.2, a=0.55):
    """Coloured light on the ground, as Physics has."""
    b.card((0, 0, 0.007), r, heat(lin(col), 0.0) + [a], side=(1, 0, 0), up=(0, 1, 0))


# ---------------------------------------------------------------- the line
def spring(root, b, rng):
    """A geode cracked open at the front, with the stream welling out of it."""
    c0, c1 = "#0B4A63", "#8CF2EE"
    items = bed(rng, c0, c1, gap=-math.pi / 2)
    for p in ring(0.3, 0.02, 9, 0.35):
        if p.y > -0.16:
            items.append(shard(p, (p.x * 0.8, p.y * 0.8, 1), 0.3 + 0.35 * (p.y + 0.2) + rng.uniform(-0.05, 0.08), 0.085, c0, c1, rng))
    gems(root, "geode", items, rng)
    edge = [(0.29 * math.cos(a), 0.29 * math.sin(a) + 0.02, 0.1) for a in np.linspace(-0.85, math.pi + 0.85, 40)]
    edge += [(-0.2, -0.3, 0.07), (-0.2, -0.5, 0.03), (0.2, -0.5, 0.03), (0.2, -0.3, 0.07)]
    me = bpy.data.meshes.new("water")
    me.from_pydata([(0, 0, 0.12)] + edge, [], [(0, i + 1, (i + 1) % len(edge) + 1) for i in range(len(edge))])
    tone = [lin("#8CF2FF")] + [lin("#1277B8")] * 40 + [lin("#2AA3DC"), lin("#57C8F2"), lin("#57C8F2"), lin("#2AA3DC")]
    me.color_attributes.new("Col", "FLOAT_COLOR", "POINT").data.foreach_set("color", [x for c in tone for x in (*c, 1)])
    n = Nodes("flatwater")
    me.materials.append(n.out(n.emit(n.add("Attribute", attribute_name="Col").outputs["Color"])))
    ob = bpy.data.objects.new("water", me)
    bpy.context.collection.objects.link(ob)
    ob.parent = root
    for q in (0.08, 0.15, 0.22):   # ripples
        for k in range(90):
            a = k / 90 * TAU
            b.card((q * math.cos(a), q * math.sin(a) + 0.02, 0.135), 0.022, heat(lin("#BFF6FF"), 0.3) + [0.6 - 2 * q], side=(1, 0, 0), up=(0, 1, 0))
    glow(b, (0, 0.02, 0.17), 0.09, "#E6FFFF", 0.4, 0.8)
    pool(b, "#57C8F2")


def extractor(root, b, rng):
    """A double-pointed crystal spinning down into the vein, shaking the element loose."""
    c0, c1 = "#0F5A50", "#8CFFD0"
    gems(root, "bed", bed(rng, "#123A44", "#4FC7B0"), rng)
    gems(root, "drill", [shard((0, 0, 0.62), (0, 0, 1), 0.36, 0.13, "#1F8C74", "#E6FFF4", rng, tip=0.55), shard((0, 0, 0.66), (0, 0, -1), 0.5, 0.13, "#1F8C74", "#B8FFE2", rng, tip=0.82)], rng)
    gems(root, "bits", [octa((0.27 * math.cos(a), 0.27 * math.sin(a), 0.3 + 0.12 * i), 0.04, 0.06, c0, c1, i) for i, a in enumerate((0.4, 2.6, 4.3, 5.6))], rng)
    for p in ring(0.09, 0.2, 7, 0.3):   # sparks where it bites
        glow(b, p, rng.uniform(0.03, 0.06), c1, 0.5, 0.9)
    glow(b, (0, -0.06, 0.2), 0.14, c1, 0.5, 0.9)
    pool(b, c1)


def synth(root, b, rng):
    """Quartz claws bringing atoms together into a molecule."""
    c0, c1 = "#173E9C", "#9BE4FF"
    items = bed(rng, c0, c1)
    for p in ring(0.25, 0.03, 6, 0.52):
        front = p.y < -0.05
        items.append(shard(p, (p.x * 0.95, p.y * 0.95, 1), rng.uniform(0.2, 0.26) if front else rng.uniform(0.55, 0.7), 0.075, c0, c1, rng))
    gems(root, "claws", items, rng)
    molecule(root, "mol", (0, -0.03, 0.5), H2O, 1.25)
    glow(b, (0, 0.06, 0.48), 0.5, "#6FD9FF", 0.15, 0.4)
    pool(b, "#57B8F2")


def electro(root, b, rng):
    """Water pulled apart between two spires: white for hydrogen, red for oxygen."""
    items = bed(rng, "#173E9C", "#7FC8FF")
    for x, s, c0, c1 in ((-1, 1.0, "#5A78C8", "#FFFFFF"), (1, 0.72, "#8C1830", "#FF7466")):
        items += [shard((x * 0.2, 0.03, 0.02), (x * 0.16, 0, 1), 0.88 * s, 0.11, c0, c1, rng), shard((x * 0.31, -0.04, 0.02), (x * 0.5, -0.1, 1), 0.46 * s, 0.07, c0, c1, rng),
                  shard((x * 0.22, 0.17, 0.02), (x * 0.4, 0.2, 1), 0.55 * s, 0.07, c0, c1, rng)]
    gems(root, "spires", items, rng)
    for z in (0.28, 0.45):
        arc(b, rng, (-0.12, -0.08, z), (0.13, -0.08, z))
    pool(b, "#6FD9FF")


def combust(root, b, rng):
    """Fire frozen into crystal, over char."""
    items = bed(rng, "#1A1018", "#7A3A34")
    for p in ring(0.17, 0.03, 7, 0.3):
        items.append(shard(p, (p.x * 1.5, p.y * 1.5, 1), rng.uniform(0.42, 0.62) - (0.16 if p.y < -0.05 else 0), 0.075, "#B3140F", "#FFB63A", rng, tip=0.5))
    items.append(shard((0, 0.02, 0.03), (0.04, 0, 1), 0.86, 0.12, "#D82A12", "#FFE88A", rng, tip=0.5))
    gems(root, "fire", items, rng)
    embers(b, rng, 12, 0.5, 1.0)
    glow(b, (0, 0.06, 0.4), 0.6, "#FF6A1F", 0.0, 0.4)
    pool(b, "#FF6A1F", a=0.8)


def sabatier(root, b, rng):
    """Copper-red crystals lean into an arch; methane forms in the gap."""
    c0, c1 = "#6B2410", "#FFB48A"
    items = bed(rng, c0, c1)
    for x in (-1, 1):
        items += [shard((x * 0.33, 0.04, 0.02), (-x * 0.16, 0, 1), 0.5, 0.095, c0, c1, rng, flat=True), shard((x * 0.27, 0.04, 0.44), (-x * 0.85, 0, 1), 0.37, 0.085, "#B85A30", "#FFE0C8", rng),
                  shard((x * 0.3, 0.2, 0.02), (x * 0.1, 0.2, 1), 0.4, 0.07, c0, c1, rng)]
    gems(root, "arch", items, rng)
    molecule(root, "ch4", (0, -0.06, 0.36), [(0, 0, C, 0.085), (0.1, 0.06, H, 0.05), (-0.09, 0.08, H, 0.05), (0.04, -0.12, H, 0.05), (-0.1, -0.05, H, 0.05)], 1.05)
    glow(b, (0, 0.0, 0.36), 0.4, "#FFB070", 0.2, 0.45)
    pool(b, "#FF9A5C")


def photo(root, b, rng):
    """An emerald fan opened to the light."""
    c0, c1 = "#0B4A2A", "#A6FF9A"
    items = bed(rng, c0, c1)
    for i in range(9):
        a = lerp(-1.15, 1.15, i / 8)
        items.append(shard((0.1 * math.sin(a), 0.08, 0.03), (math.sin(a), 0.12, math.cos(a) * 0.95 + 0.12), 0.74 - 0.14 * abs(a), 0.07, c0, c1, rng, sides=5, tip=0.22))
    for i in range(5):
        a = lerp(-0.9, 0.9, i / 4)
        items.append(shard((0.1 * math.sin(a), -0.07, 0.03), (math.sin(a), -0.35, math.cos(a)), 0.4, 0.06, c0, "#D8FF9A", rng, sides=5, tip=0.22))
    gems(root, "fan", items, rng)
    for _ in range(12):
        glow(b, (rng.uniform(-0.4, 0.4), -0.05, rng.uniform(0.3, 1.0)), rng.uniform(0.025, 0.045), "#E6FF9A", 0.4, 0.9)
    pool(b, "#6FE07A")


def compound(root, b, rng):
    """Salt cubes locking together, one more settling into place."""
    c0, c1 = "#4B2490", "#E0B8FF"
    items = bed(rng, c0, c1)
    for x, y, z, s, t in ((-0.12, 0.08, 0.2, 0.17, 0.25), (0.16, 0.04, 0.17, 0.14, 0.7), (-0.02, -0.17, 0.13, 0.11, 0.1), (0.04, 0.12, 0.42, 0.13, 0.5), (-0.24, -0.1, 0.12, 0.08, 0.6),
                          (0.2, -0.16, 0.1, 0.075, 0.9), (-0.16, 0.0, 0.42, 0.07, 1.0), (0.2, 0.06, 0.36, 0.06, 0.2), (0.07, -0.02, 0.3, 0.07, 1.2), (-0.1, -0.24, 0.08, 0.055, 0.8)):
        items.append(cube((x, y, z), s, (0.08, -0.06, t), c0, c1))
    gems(root, "cubes", items, rng)
    gems(root, "next", [cube((0.0, 0.02, 0.76), 0.085, (0.6, 0.5, 0.4), "#B8902A", "#FFF0A8")], rng)
    glow(b, (0, 0.02, 0.6), 0.22, "#FFE88A", 0.3, 0.5)
    pool(b, "#B88CFF")


def catalytic(root, b, rng):
    """A honeycomb of hexagonal columns, molten in the cracks, as a zeolite catalyst is full of channels."""
    c0, c1 = "#7A4A08", "#FFE08A"
    items, spots = bed(rng, c0, c1, r=0.38), []
    for q in range(-2, 3):
        for s in range(-2, 3):
            if abs(q + s) <= 2:
                spots.append((0.132 * (q + s / 2) * 1.12, 0.132 * s * 0.97))
    for x, y in spots:
        d = math.hypot(x, y)
        if d < 0.05:
            continue
        h = 0.62 - d * 1.2 + rng.uniform(-0.05, 0.07) - (0.1 if y < -0.05 else 0)
        pts = [Vector((x, y, 0)) + p for p in ring(0.066, 0.02, 6, TAU / 12)] + [Vector((x, y, 0)) + p for p in ring(0.066, max(0.1, h), 6, TAU / 12)]
        items.append((pts, Vector((x, y, 0)), Vector((0, 0, 1)), 0.65, c0, c1, 0.006))
    gems(root, "comb", items, rng)
    for z in np.linspace(0.3, 0.95, 12):
        glow(b, (0.02 * math.sin(z * 20), -0.01, z), 0.13 * (1.15 - z), "#FF9A2F", 0.3, 0.6)
    glow(b, (0, -0.02, 0.5), 0.35, "#FF7A1F", 0.2, 0.5)
    pool(b, "#FFB84D")


def organic(root, b, rng):
    """Six crystals standing as a carbon ring, its shared electrons circling the middle."""
    c0, c1 = "#7A1450", "#FF9AD0"
    items = bed(rng, c0, c1)
    for i, p in enumerate(ring(0.25, 0.03, 6, TAU / 12)):
        items.append(shard(p, (p.x * 0.45, p.y * 0.45, 1), (0.34 if p.y < -0.05 else 0.6) + 0.05 * (i % 2), 0.1, c0, c1, rng, tip=0.35))
    gems(root, "hexagon", items, rng)
    for k in range(70):
        a = k / 70 * TAU
        glow(b, (0.19 * math.cos(a), 0.19 * math.sin(a), 0.62), 0.028, "#FFE0F2", 0.5, 0.7)
    for a in (0.4, 2.5, 4.6):
        glow(b, (0.19 * math.cos(a), 0.19 * math.sin(a), 0.62), 0.08, "#FFFFFF", 0.6, 0.9)
    pool(b, "#FF7ABF")


def storage(root, b, rng):
    """One great fluorite octahedron, filling with light, in a low crown."""
    c0, c1 = "#26408C", "#C8D8FF"
    gems(root, "bed", bed(rng, c0, c1, n=9, size=1.25), rng)
    gems(root, "octa", [octa((0, 0, 0.53), 0.25, 0.4, "#1F6F9C", "#D8F0FF", 0.2, 6)], rng)
    for k in range(260):
        a = k / 260 * TAU
        glow(b, (0.35 * math.cos(a), 0.35 * math.sin(a), 0.53), 0.02, "#7CFF9A", 0.3, 0.6)
    pool(b, "#7CFFB0")


def calorimeter(root, b, rng):
    """2x2: an obsidian crater that burns what it is fed, the heat spiralling out."""
    c0, c1 = "#120C1C", "#6A5488"
    items = []
    for n, r, h, w in ((17, 0.8, 0.34, 0.14), (13, 0.58, 0.62, 0.14)):
        for p in ring(r, -0.02, n, r):
            items.append(shard(p, (p.x * 0.45, p.y * 0.45, 1), h * rng.uniform(0.75, 1.2) * (0.62 if p.y < -0.2 else 1.1), w, c0, c1, rng))
    for p in ring(0.36, 0, 9, 0.2):
        items.append(shard(p, (p.x * 0.3, p.y * 0.3, 1), 0.36 * rng.uniform(0.8, 1.25) * (0.75 if p.y < -0.1 else 1), 0.1, "#A81408", "#FFB03A", rng, tip=0.5))
    gems(root, "crater", items, rng)
    body(root, "lava", [ball((0, 0, 0.12), (0.36, 0.36, 0.12), "#FF8A1F"), ball((0, 0, 0.18), (0.2, 0.2, 0.1), "#FFE88A")], 0.08, 0.03)
    for arm in range(3):
        for s in np.linspace(0, 1, 110):
            a = arm / 3 * TAU + s * 5
            r = 0.1 + 0.28 * s
            glow(b, (r * math.cos(a), r * math.sin(a), 0.35 + 0.95 * s), 0.085 - 0.03 * s, lerp_hex("#FFE88A", "#FF5A1F", s), 0.3, 0.8 * (1 - s) ** 0.7)
    glow(b, (0, 0, 0.35), 0.9, "#FF7A1F", 0.1, 0.4)
    pool(b, "#FF6A1F", 2.4, 0.7)


def lerp_hex(a, b, t):
    p = [int(round(lerp(int(a[i:i + 2], 16), int(b[i:i + 2], 16), t))) for i in (1, 3, 5)]
    return "#%02X%02X%02X" % tuple(p)


LINE = [("Spring", spring), ("Extractor", extractor), ("Molecular Synthesizer", synth), ("Electrolyzer", electro),
        ("Combustor", combust), ("Sabatier Reactor", sabatier), ("Photobioreactor", photo), ("Compound Synthesizer", compound),
        ("Catalytic Reactor", catalytic), ("Organic Synthesizer", organic), ("Storage", storage), ("Calorimeter (2x2)", calorimeter)]


def build():
    g["MATS"].clear()
    MATS.clear()
    sc = g["fresh_scene"]()
    g["setup_render"](sc)
    g["ground"](sc, (-3, 3 * len(LINE) + 2), (-3, 4))
    MATS["shadow"] = g["glow_mat"]("cr_shadow", 1.0)
    mat = g["glow_mat"]("cr_glow", 1.5)
    for i, (name, make) in enumerate(LINE):
        r = bpy.data.objects.new(name, None)
        sc.collection.objects.link(r)
        r.location = (i * 3, 0, 0)
        shadow(r, 2.6 if make is calorimeter else 1.35)
        b = Glows()
        make(r, b, random.Random(i + 11))
        b.build("glow", mat, r)
    sc.eevee.taa_render_samples = 48
    sc.render.resolution_x = sc.render.resolution_y = 600
    for i, (name, make) in enumerate(LINE):
        big = make is calorimeter
        g["render"](sc, g["camera"]("c" + name, (i * 3, 0.03, 0.5 if big else 0.43), LOOK * (5.2 if big else 2.8), 32), f"x_{make.__name__}.png")
    print("TRIS", TRIS)


if __name__ == "__main__":
    build()
