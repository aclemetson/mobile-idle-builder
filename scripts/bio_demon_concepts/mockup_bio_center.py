"""Biology centrepiece concepts: the living thing that replaces Maxwell's Demon in Biology. Runs INSIDE Blender.

    blender -b --factory-startup -P scripts/bio_demon_concepts/mockup_bio_center.py

The Demon is Biology's fixed 4x4 sink: spare items fly to it and it pays entropy for them. Life beats entropy by
eating, so each concept eats what flies in:
  A Phagocyte    - a giant clear cell that engulfs items; they dissolve inside as a glow
  B Reef Heart   - a coral colony whose polyps open to catch items
  C Tree of Life - a kelp tree with one branch per life form (lit = evolved); roots drink items at the floor
Same parts and unlit materials as scripts/bio_buildings (soft_body meshes, clear shells, glow cards), so whichever is
picked can be baked by build_meshes.py. Renders go to renders/ (gitignored).
"""
import math
import pathlib
import random
import sys

import bpy
from mathutils import Vector

HERE = pathlib.Path(__file__).resolve().parent
BIO = HERE.parent / "bio_buildings"
sys.path.insert(0, str(BIO))
from soft_body import ball, limb  # noqa: E402

bio = {"__name__": "bio_buildings", "__file__": str(BIO / "mockup_bio_buildings.py")}
exec(open(bio["__file__"]).read(), bio)
g = bio["g"]
g["SCENE"] = "BioCenterConcepts"
g["OUT"] = g["_fc"]["OUT"] = HERE / "renders"
lin, heat = g["lin"], g["heat"]
body, bubble, shell, Glows, glow = bio["body"], bio["bubble"], bio["shell"], bio["Glows"], bio["glow"]
MATS = bio["MATS"]

TAU = 2 * math.pi
PITCH = 6.5          # concepts sit side by side, each on its own 4x4 footprint
LOOK = bio["LOOK"]
# items the Biology line makes (colours from the bio icons): glucose, protein, nucleic acid, membrane, cell
ITEMS = ["#A6E83C", "#FF9A5C", "#5CC8FF", "#FFD65C", "#5FE0D0", "#FF6F91"]


def lerp(a, b, t):
    return a + (b - a) * t


def footprint(root, mat):
    """The 4x4 tiles the building owns, drawn as a faint inset glow so the size reads."""
    b = Glows()
    for i in range(4):
        for j in range(4):
            b.card((-1.5 + i, -1.5 + j, 0.004), 1.25, heat(lin("#3E8C6A"), 0.0) + [0.18], side=(1, 0, 0), up=(0, 1, 0))
    b.build("tiles", mat, root)


def incoming(root, mat, rng, targets, n=5):
    """Spare items flying in from the map edge to `targets`, each with a fading trail."""
    b = Glows()
    parts = []
    for i in range(n):
        tgt = Vector(targets[i % len(targets)])
        a = rng.uniform(0, TAU)
        start = Vector((3.6 * math.cos(a), 3.6 * math.sin(a), 0.5))
        s = rng.uniform(0.55, 0.8)                     # how far along its flight
        p = start.lerp(tgt, s) + Vector((0, 0, 0.6 * math.sin(math.pi * s)))
        col = ITEMS[i % len(ITEMS)]
        parts.append(ball(tuple(p), 0.085, col))
        glow(b, (p.x, p.y - 0.05, p.z + 0.02), 0.16, col, 0.4, 0.75)
        for k in range(1, 7):                          # trail behind it
            q = start.lerp(tgt, s - 0.045 * k) + Vector((0, 0, 0.6 * math.sin(math.pi * (s - 0.045 * k))))
            glow(b, tuple(q), 0.11 * (1 - k / 8), col, 0.3, 0.5 * (1 - k / 7))
    body(root, "items", parts, 0.01, 0.02, floor=False)
    b.build("item_glow", mat, root)


# ---------------------------------------------------------------- A: Phagocyte
def a_phagocyte(root, mat, rng):
    """A giant clear cell. Pseudopods reach across the floor; one wraps an arriving item; eaten items glow inside."""
    skin, deep = "#7FF2D8", "#1E8C7E"
    # floor pad + pseudopods (opaque tissue under the clear dome)
    pads = [ball((0, 0, 0.08), (1.55, 1.45, 0.09), deep)]
    feet = []
    for i in range(7):
        a = i / 7 * TAU + 0.4
        ln = rng.uniform(1.6, 1.95)
        feet.append(limb([(1.1 * math.cos(a), 1.1 * math.sin(a), 0.14), (ln * math.cos(a + 0.12), ln * math.sin(a + 0.12), 0.07)],
                         (0.26, 0.11), deep, "#3FC4AE", k=0.15))
    body(root, "pad", pads + feet, 0.18, 0.04)
    # what is inside: nucleus, organelles, vacuoles holding half-dissolved items
    nuc = Vector((-0.35, 0.3, 0.75))
    body(root, "nucleus", [ball(nuc, (0.42, 0.38, 0.36), "#7B5BE0"), ball(nuc + Vector((-0.08, -0.25, 0.18)), 0.15, "#D9B8FF", k=0.04)],
         0.04, 0.03, floor=False)
    mito = []
    for _ in range(7):
        a, r = rng.uniform(0, TAU), rng.uniform(0.55, 1.05)
        c = Vector((r * math.cos(a), r * math.sin(a), rng.uniform(0.35, 0.8)))
        d = Vector((math.cos(a + 1.3), math.sin(a + 1.3), 0.2)) * 0.11
        mito.append(limb([c - d, c + Vector((0, 0, 0.03)), c + d], (0.07, 0.085, 0.07), "#FF7A3C", "#FFB45C"))
    body(root, "mito", mito, 0.01, 0.03, floor=False)
    b = Glows()
    vac = [((0.55, -0.35, 0.6), 0.3, 0), ((0.25, 0.6, 0.85), 0.24, 1), ((-0.75, -0.55, 0.5), 0.22, 2), ((0.85, 0.35, 0.45), 0.2, 3)]
    for c, r, k in vac:
        col = ITEMS[k]
        bubble(root, f"vac{k}", r, c, shell(f"vac{k}", col, col, 0.12, 0.7, 1.6, 0.5))
        # the item breaking up into glowing crumbs
        for _ in range(9):
            o = Vector((rng.gauss(0, 1), rng.gauss(0, 1), rng.gauss(0, 1))).normalized() * rng.uniform(0, r * 0.65)
            glow(b, tuple(Vector(c) + o), 0.06, col, 0.6, 0.9)
        glow(b, c, r * 1.4, col, 0.2, 0.35)
    # one item being engulfed: the skin bulges into an open cup round it at the front-right
    cup = Vector((1.25, -1.05, 0.5))
    wall = [ball((0, 0, 0.55), (1.6, 1.5, 0.95), skin)]
    for i in range(8):
        a, z = i * 2.35, rng.uniform(-0.2, 0.25)
        wall.append(ball((1.05 * math.cos(a), 1.0 * math.sin(a), 0.6 + z), 0.55, skin))
    for s in (-1, 1):   # two lips closing round the item
        wall.append(limb([(0.95, -0.75, 0.55), (cup.x + 0.15 * s, cup.y - 0.2 + 0.2 * s, cup.z + 0.25 * s),
                          (cup.x + 0.42 + 0.05 * s, cup.y - 0.32 + 0.25 * s, cup.z + 0.12 * s)], (0.3, 0.16, 0.08), skin, k=0.2))
    body(root, "membrane", wall, 0.3, 0.045, shell("phago", "#A8FFF0", "#1FA894", 0.06, 0.85), floor=False)
    body(root, "meal", [ball(tuple(cup + Vector((0.12, -0.05, 0))), 0.12, ITEMS[4])], 0.01, 0.02, floor=False)
    glow(b, tuple(cup + Vector((0.12, -0.12, 0.02))), 0.3, ITEMS[4], 0.4, 0.8)
    for _ in range(30):   # cytoplasm sparkle (ATP-yellow, like the other cells)
        a, r = rng.uniform(0, TAU), rng.uniform(0.2, 1.2)
        glow(b, (r * math.cos(a), r * math.sin(a), rng.uniform(0.3, 1.0)), 0.05, "#FFE38A", 0.5, 0.8)
    b.build("e", mat, root)
    incoming(root, mat, rng, [(1.3, -1.1, 0.5), (-1.2, 1.0, 0.7), (1.4, 0.9, 0.7), (-1.4, -0.9, 0.6)], 5)


# ---------------------------------------------------------------- B: Reef Heart
def branch(parts, rng, p, d, ln, r, depth, cols, tips):
    """A soft coral branch that forks; tips are collected for polyps."""
    pts = [p]
    for k in range(1, 6):
        d = (d + Vector((rng.gauss(0, 0.18), rng.gauss(0, 0.18), 0.12))).normalized()
        pts.append(pts[-1] + d * ln / 5)
    parts.append(limb([tuple(q) for q in pts], (r, r * 0.7), cols[0], cols[1], k=0.04))
    if depth == 0:
        tips.append(pts[-1])
        return
    for s in (-1, 1):
        nd = (d + Vector((s * 0.55, rng.gauss(0, 0.4), 0.1))).normalized()
        branch(parts, rng, pts[-1], nd, ln * 0.7, r * 0.7, depth - 1, cols, tips)


def b_reef(root, mat, rng):
    """A coral colony: brain-coral dome in the middle, branching corals round it, polyps opening toward the items."""
    # low rocky base filling the footprint
    base = [ball((0, 0, 0.05), (1.8, 1.75, 0.14), "#5A2A4A")]
    for i in range(11):
        a = i / 11 * TAU + rng.uniform(-0.2, 0.2)
        r = rng.uniform(1.1, 1.6)
        base.append(ball((r * math.cos(a), r * math.sin(a), 0.1), (0.42, 0.35, 0.2), "#7A3558", a))
    body(root, "base", base, 0.2, 0.045)
    # brain coral dome with grooves (a winding ridge on top)
    dome = [ball((0, 0, 0.35), (0.85, 0.8, 0.55), "#E8875A")]
    ridge = []
    for i in range(140):
        s = i / 139
        a = s * TAU * 4.2
        rr = 0.12 + 0.62 * s
        z = 0.35 + 0.55 * math.sqrt(max(0, 1 - (rr / 0.85) ** 2)) + 0.03
        ridge.append((rr * math.cos(a) * 0.98, rr * math.sin(a) * 0.93, z))
    dome.append(limb(ridge, (0.06, 0.06), "#FFC29A", "#FFB07A", k=0.02))
    body(root, "dome", dome, 0.04, 0.03)
    tips, cols = [], [("#C2387A", "#FF7AB8"), ("#6E3FC9", "#B08CFF"), ("#E8594F", "#FFB46B"), ("#1E9C8E", "#7FF2D8")]
    for i in range(9):
        a = i / 9 * TAU + 0.3
        rad = rng.uniform(1.05, 1.55)
        parts = []
        branch(parts, rng, Vector((rad * math.cos(a), rad * math.sin(a), 0.15)),
               Vector((0.25 * math.cos(a), 0.25 * math.sin(a), 1)).normalized(), rng.uniform(0.6, 0.85), 0.11, 2, cols[i % 4], tips)
        body(root, f"coral{i}", parts, 0.05, 0.028)
    # polyps: little open crowns on each tip, glowing where they feed
    b = Glows()
    crowns = []
    for i, t in enumerate(tips):
        col = ("#FFE36B", "#FF9AE0", "#8CF5FF")[i % 3]
        for k in range(6):
            a = k / 6 * TAU
            crowns.append(limb([tuple(t), tuple(t + Vector((0.07 * math.cos(a), 0.07 * math.sin(a), 0.06)))], (0.022, 0.012), col, k=0.01))
        glow(b, tuple(t + Vector((0, -0.03, 0.05))), 0.1, col, 0.4, 0.7)
    body(root, "polyps", crowns, 0.01, 0.016, floor=False)
    # anemones on the rim, like the harvester, to tie it to the set
    for _ in range(14):
        a, r = rng.uniform(0, TAU), rng.uniform(1.5, 1.85)
        glow(b, (r * math.cos(a), r * math.sin(a), 0.2), 0.08, "#E4FF6B", 0.5, 0.6)
    glow(b, (0, -0.2, 0.9), 1.4, "#FFB07A", 0.0, 0.12)
    b.build("e", mat, root)
    hi = sorted(tips, key=lambda t: -t.z)[:5]
    incoming(root, mat, rng, [tuple(t) for t in hi], 5)


# ---------------------------------------------------------------- C: Tree of Life
FORMS = [("Bacterium", "#5FE0D0"), ("Complex Cell", "#7B5BE0"), ("Worm", "#FF86AE"), ("Fish", "#5CC8FF"),
         ("Amphibian", "#8BE36B"), ("Reptile", "#E8B04F"), ("Mammal", "#FF9A5C"), ("Early Humans", "#FFE9A8")]
EVOLVED = 4   # the mockup shows a run part-way up the climb


def c_tree(root, mat, rng):
    """A kelp-like tree: roots spread over the floor and drink items; one branch per life form, lit once evolved."""
    trunk_c, pale = "#2F6B3A", "#7FD08A"
    parts = []
    # roots reaching to the four edges (items land on them)
    ends = []
    for i in range(10):
        a = i / 10 * TAU + 0.15
        ln = rng.uniform(1.55, 1.9)
        mid = (0.8 * math.cos(a + 0.25), 0.8 * math.sin(a + 0.25), 0.1)
        end = (ln * math.cos(a), ln * math.sin(a), 0.04)
        parts.append(limb([(0.2 * math.cos(a), 0.2 * math.sin(a), 0.3), mid, end], (0.16, 0.08, 0.035), trunk_c, "#4FA35E", k=0.1))
        ends.append(end)
    # trunk: two strands twisting up (a nod to the helix)
    for s in (0, math.pi):
        pts = [(0.17 * math.cos(z * 4 + s), 0.17 * math.sin(z * 4 + s), z) for z in (k / 30 * 1.9 for k in range(31))]
        parts.append(limb(pts, (0.24, 0.15, 0.11), trunk_c, pale, k=0.12))
    body(root, "trunk", parts, 0.12, 0.035)
    # one branch per form, spiralling up the trunk in the order they evolve
    b = Glows()
    for i, (name, col) in enumerate(FORMS):
        lit = i < EVOLVED
        a = i * 2.4 + 0.5
        z0 = 0.55 + i * 0.17
        out = 0.85 + 0.25 * (i % 2)
        pts = []
        for k in range(13):
            s = k / 12
            r = 0.15 + out * s
            pts.append((r * math.cos(a + 0.35 * s), r * math.sin(a + 0.35 * s), z0 + 0.55 * s + 0.12 * math.sin(s * 5)))
        leaf = "#4FA35E" if lit else "#2B4A33"
        body(root, f"br{i}", [limb(pts, (0.08, 0.04), trunk_c, leaf, k=0.03)], 0.03, 0.025, floor=False)
        tip = Vector(pts[-1]) + Vector((0, 0, 0.12))
        if lit:   # a ripe bud: clear skin with the form glowing inside
            body(root, f"seed{i}", [ball(tuple(tip), 0.1, col)], 0.01, 0.02, floor=False)
            bubble(root, f"bud{i}", 0.19, tuple(tip), shell(f"bud{i}", col, col, 0.1, 0.85, 1.7, 0.7))
            glow(b, tuple(tip + Vector((0, -0.08, 0.02))), 0.45, col, 0.3, 0.6)
        else:     # still closed: a dark seed pod
            body(root, f"pod{i}", [ball(tuple(tip), (0.11, 0.11, 0.16), "#24402C")], 0.01, 0.02, floor=False)
    # sap glowing up the trunk, roots glowing where items land
    for k in range(14):
        z = 0.2 + k * 0.12
        glow(b, (0.17 * math.cos(z * 4), 0.17 * math.sin(z * 4) - 0.18, z), 0.12, "#B8FF8A", 0.4, 0.55)
    for e in ends:
        glow(b, e, 0.3, "#B8FF8A", 0.2, 0.35)
    glow(b, (0, 0, 0.05), 2.6, "#4FA35E", 0.0, 0.25)
    b.build("e", mat, root)
    incoming(root, mat, rng, ends[:5], 5)


CONCEPTS = [("A  Phagocyte", a_phagocyte), ("B  Reef Heart", b_reef), ("C  Tree of Life", c_tree)]


def build():
    g["MATS"].clear()
    MATS.clear()
    sc = g["fresh_scene"]()
    g["setup_render"](sc)
    g["ground"](sc, (-4, (len(CONCEPTS) - 1) * PITCH + 4), (-4, 4.5))
    MATS["shadow"] = g["glow_mat"]("bio_shadow", 1.0)
    mat = g["glow_mat"]("bio_glow", 1.5)
    for i, (name, make) in enumerate(CONCEPTS):
        r = bpy.data.objects.new(name, None)
        sc.collection.objects.link(r)
        r.location = (i * PITCH, 0, 0)
        footprint(r, mat)
        make(r, mat, random.Random(i + 11))
        g["label"](name, (r.location.x, -2.7, 0.01))
    for ob in sc.objects:
        if ob.type == "FONT":
            ob.data.size = 0.38
            ob.data.materials[0] = g["emissive"]("lbl", "#DDE8DF", 1)
    sc.eevee.taa_render_samples = 64
    return sc


def render_all(sc, only=None):
    sc.render.resolution_x, sc.render.resolution_y = 2400, 820
    if only is None:
        g["render"](sc, g["camera"]("sheet", ((len(CONCEPTS) - 1) * PITCH / 2, 0, 0.5), LOOK * 26, 50), "bio_center_sheet.png")
    sc.render.resolution_x = sc.render.resolution_y = 1100
    low = Vector((0.55, -1.0, 0.45)).normalized()
    for i, (name, _) in enumerate(CONCEPTS):
        if only is not None and i != only:
            continue
        key = name.split()[0]
        g["render"](sc, g["camera"]("game" + key, (i * PITCH, 0.1, 0.6), LOOK * 9.5, 40), f"{key}_game.png")
        g["render"](sc, g["camera"]("low" + key, (i * PITCH, 0, 0.8), low * 7.5, 40), f"{key}_close.png")


if __name__ == "__main__":
    SC = build()
    print("TRIS", bio["TRIS"])
    if bpy.app.background:
        render_all(SC)
