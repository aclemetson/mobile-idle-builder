"""Clemtek Softworks logo: model, materials, lights (and animation). Runs INSIDE Blender.

Builds everything in its own scene ("ClemtekLogo"), rebuilt from scratch on each run; other scenes
in the open file are left alone. Exec through the Blender MCP, or:

    blender --background --factory-startup --python scripts/clemtek_logo/build_blender.py -- \
        [--format wide|portrait|landscape] [--percent 100] [--step 1] [--out renders/frames] [--video clemtek_logo.mp4]   # renders the animation frames

The word stands in the XZ plane facing -Y. Baseline z=0, cap height z=2. The T is the sword.
"""
import math
import pathlib
import random
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Vector

try:
    HERE = pathlib.Path(__file__).resolve().parent
except NameError:  # exec'd through the MCP: no __file__
    HERE = pathlib.Path(r"E:\Programming\unity\mobile-idle-builder\scripts\clemtek_logo")
OUT = HERE / "renders"

SCENE = "ClemtekLogo"
BACKGROUND = "#000000"
TEAL = "#00e5ff"         # --color-primary
DEPTH = 0.42             # letter thickness
CHAMFER = 0.085

# width, height, lens, where the swoop starts, how high the sword hangs before the drop.
# "portrait" and "landscape" are the game's splash clips (Assets/StreamingAssets/Splash), kept within the
# 1920x1088 H.264 limit of cheap Android decoders. SplashLogoPlayer.cs knows how much of each frame the logo fills.
FORMATS = {
    "wide": (1920, 1080, 85, (-6.5, -9, 8), 3.6),
    "portrait": (864, 1920, 85, (-5, -9, 15), 5.2),
    "landscape": (1920, 864, 69, (-6.5, -9, 8), 3.6),
}

GLYPHS = {
    "C": (1.40, [(1.2, 2), (.4, 2), (0, 1.6), (0, .4), (.4, 0), (1.2, 0), (1.4, .4), (.56, .4),
                 (.4, .56), (.4, 1.44), (.56, 1.6), (1.4, 1.6)]),
    "L": (1.25, [(0, 2), (0, 0), (1.05, 0), (1.25, .4), (.4, .4), (.4, 2)]),
    "E": (1.30, [(0, 2), (0, 0), (1.1, 0), (1.3, .4), (.4, .4), (.4, .8), (.95, .8), (1.13, 1.2),
                 (.4, 1.2), (.4, 1.6), (1.3, 1.6), (1.1, 2)]),
    "M": (1.90, [(0, 0), (.4, 0), (.4, 1.25), (.95, .45), (1.5, 1.25), (1.5, 0), (1.9, 0), (1.9, 2),
                 (1.5, 2), (.95, 1.2), (.4, 2), (0, 2)]),
    "K": (1.48, [(0, 0), (.4, 0), (.4, .56), (.63, .86), (1.0, 0), (1.45, 0), (.92, 1.23), (1.48, 2),
                 (.98, 2), (.4, 1.22), (.4, 2), (0, 2)]),
}
SWORD_W = 1.56
# (glyph, gap before it)
LAYOUT = [("C", 0), ("L", .30), ("E", .22), ("M", .30), ("T", .26), ("E", .26), ("K", .30)]


# --------------------------------------------------------------------------- helpers
def lin(h):
    c = [int(h[i:i + 2], 16) / 255 for i in (1, 3, 5)]
    return tuple(x / 12.92 if x <= .04045 else ((x + .055) / 1.055) ** 2.4 for x in c) + (1.0,)


def new_object(name, mesh, coll, *mats):
    ob = bpy.data.objects.new(name, mesh)
    for m in mats:
        mesh.materials.append(m)
    coll.objects.link(ob)
    return ob


def mesh_from_bm(name, bm):
    me = bpy.data.meshes.new(name)
    bm.normal_update()
    bm.to_mesh(me)
    bm.free()
    return me


def nodes_by_type(tree, t):
    return next(n for n in tree.nodes if n.type == t)


# --------------------------------------------------------------------------- materials
def metal(name, color, rough, brushed=0.0, rough_var=0.1, gradient=0.0):
    """Steel with streaky roughness; `brushed` adds a fine bump."""
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    b = nodes_by_type(nt, "BSDF_PRINCIPLED")
    b.inputs["Base Color"].default_value = color
    b.inputs["Metallic"].default_value = 1
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    tc = nt.nodes.new("ShaderNodeTexCoord")
    mp = nt.nodes.new("ShaderNodeMapping")
    mp.inputs["Scale"].default_value = (1.2, 1.2, 26)
    mp.inputs["Rotation"].default_value = (0, math.radians(24), 0)
    nz = nt.nodes.new("ShaderNodeTexNoise")
    nz.inputs["Scale"].default_value = 2.5
    nz.inputs["Detail"].default_value = 5
    mr = nt.nodes.new("ShaderNodeMapRange")
    mr.inputs["To Min"].default_value = max(.04, rough - rough_var)
    mr.inputs["To Max"].default_value = rough + rough_var
    nt.links.new(tc.outputs["Object"], mp.inputs["Vector"])
    nt.links.new(mp.outputs["Vector"], nz.inputs["Vector"])
    nt.links.new(nz.outputs[0], mr.inputs["Value"])
    nt.links.new(mr.outputs["Result"], b.inputs["Roughness"])
    if brushed:
        bp = nt.nodes.new("ShaderNodeBump")
        bp.inputs["Strength"].default_value = brushed
        bp.inputs["Distance"].default_value = .02
        nt.links.new(nz.outputs[0], bp.inputs["Height"])
        nt.links.new(bp.outputs["Normal"], b.inputs["Normal"])
    if gradient:  # darker towards the baseline
        sep = nt.nodes.new("ShaderNodeSeparateXYZ")
        gr = nt.nodes.new("ShaderNodeMapRange")
        gr.inputs["From Min"].default_value, gr.inputs["From Max"].default_value = 0, 2
        mix = nt.nodes.new("ShaderNodeMix")
        mix.data_type = "RGBA"
        cols = [s for s in mix.inputs if s.type == "RGBA"]
        cols[0].default_value = tuple(c * gradient for c in color[:3]) + (1,)
        cols[1].default_value = color
        nt.links.new(geo.outputs["Position"], sep.inputs[0])
        nt.links.new(sep.outputs["Z"], gr.inputs["Value"])
        nt.links.new(gr.outputs["Result"], mix.inputs["Factor"])
        nt.links.new(next(s for s in mix.outputs if s.type == "RGBA"), b.inputs["Base Color"])
    else:
        nt.nodes.remove(geo)
    return m


def glow(name, color, strength):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = nodes_by_type(m.node_tree, "BSDF_PRINCIPLED")
    b.inputs["Base Color"].default_value = (0, 0, 0, 1)
    b.inputs["Emission Color"].default_value = color
    b.inputs["Emission Strength"].default_value = strength
    return m


def halo(name, color, radius, strength):
    """Near-black surface with a soft round glow at the object's centre."""
    m = glow(name, color, 0)
    nt = m.node_tree
    b = nodes_by_type(nt, "BSDF_PRINCIPLED")
    b.inputs["Base Color"].default_value = (.004, .006, .012, 1)
    tc = nt.nodes.new("ShaderNodeTexCoord")
    ln = nt.nodes.new("ShaderNodeVectorMath")
    ln.operation = "LENGTH"
    mr = nt.nodes.new("ShaderNodeMapRange")
    mr.interpolation_type = "SMOOTHERSTEP"
    for k, v in (("From Min", 0), ("From Max", radius), ("To Min", strength), ("To Max", 0)):
        mr.inputs[k].default_value = v
    nt.links.new(tc.outputs["Object"], ln.inputs[0])
    nt.links.new(ln.outputs["Value"], mr.inputs["Value"])
    nt.links.new(mr.outputs["Result"], b.inputs["Emission Strength"])
    return m


def fading(name, color, strength=1.0):
    """Emission with an animatable opacity (the MIX_SHADER factor)."""
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    mix = nt.nodes.new("ShaderNodeMixShader")
    em = nt.nodes.new("ShaderNodeEmission")
    tr = nt.nodes.new("ShaderNodeBsdfTransparent")
    em.inputs["Color"].default_value = color
    em.inputs["Strength"].default_value = strength
    mix.inputs[0].default_value = 1
    nt.links.new(tr.outputs[0], mix.inputs[1])
    nt.links.new(em.outputs[0], mix.inputs[2])
    nt.links.new(mix.outputs[0], out.inputs[0])
    m.surface_render_method = "BLENDED"
    return m


# --------------------------------------------------------------------------- letters
def chamfered_prism(pts, depth, chamfer, x0=0.0):
    """Extruded outline with a chamfered front edge (all faces flat)."""
    bm = bmesh.new()
    face = bm.faces.new([bm.verts.new((x0 + x, -depth / 2, z)) for x, z in pts])
    face.normal_update()
    if face.normal.y > 0:
        face.normal_flip()
    front = face
    ext = bmesh.ops.extrude_face_region(bm, geom=[front], use_keep_orig=True)
    for v in (g for g in ext["geom"] if isinstance(g, bmesh.types.BMVert)):
        v.co.y += depth
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    edges = [e for e in bm.edges if all(abs(v.co.y + depth / 2) < 1e-5 for v in e.verts)]
    bmesh.ops.bevel(bm, geom=edges, offset=chamfer, segments=1, profile=.5, affect="EDGES",
                    clamp_overlap=True)
    return bm


def islands(bm):
    seen, out = set(), []
    for f in bm.faces:
        if f.index in seen:
            continue
        stack, isle = [f], []
        seen.add(f.index)
        while stack:
            g = stack.pop()
            isle.append(g.index)
            for e in g.edges:
                for h in e.link_faces:
                    if h.index not in seen:
                        seen.add(h.index)
                        stack.append(h)
        out.append(set(isle))
    return out


def shatter(bm, rng, centre, cuts):
    """Cut a closed mesh into pieces. Cut faces get material 1, so seams can glow."""
    parts = [bm]
    for _ in range(cuts):
        ang = rng.uniform(0, math.pi)
        n = Vector((math.cos(ang), rng.uniform(-.25, .25), math.sin(ang))).normalized()
        co = Vector((centre[0] + rng.uniform(-.45, .45), 0, centre[1] + rng.uniform(-.7, .7)))
        nxt = []
        for p in parts:
            for flip in (False, True):
                c = p.copy()
                r = bmesh.ops.bisect_plane(c, geom=c.verts[:] + c.edges[:] + c.faces[:], plane_co=co,
                                           plane_no=n, clear_outer=not flip, clear_inner=flip)
                if c.faces:
                    edges = [e for e in r["geom_cut"] if isinstance(e, bmesh.types.BMEdge) and e.is_valid
                             and len(e.link_faces) == 1]
                    if edges:
                        for f in bmesh.ops.edgenet_fill(c, edges=edges)["faces"]:
                            f.material_index = 1
                    bmesh.ops.recalc_face_normals(c, faces=c.faces)
                    nxt.append(c)
                else:
                    c.free()
            p.free()
        parts = nxt
    out = []
    for p in parts:
        p.faces.ensure_lookup_table()
        p.faces.index_update()
        for isle in islands(p):
            c = p.copy()
            bmesh.ops.delete(c, geom=[f for f in c.faces if f.index not in isle], context="FACES")
            if len(c.faces) > 3:
                out.append(c)
            else:
                c.free()
        p.free()
    return out


# --------------------------------------------------------------------------- sword
def lathe(profile, sides, name, coll, mat, squash=1.0):
    """profile: (radius, z) pairs, revolved round Z. squash flattens it front to back."""
    bm = bmesh.new()
    rings = [[bm.verts.new((r * math.cos(2 * math.pi * (i + .5) / sides),
                            r * squash * math.sin(2 * math.pi * (i + .5) / sides), z))
              for i in range(sides)] for r, z in profile]
    for a, b in zip(rings, rings[1:]):
        for i in range(sides):
            bm.faces.new((a[i], a[(i + 1) % sides], b[(i + 1) % sides], b[i]))
    bm.faces.new(rings[0])
    bm.faces.new(rings[-1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return new_object(name, mesh_from_bm(name, bm), coll, mat)


def build_hydrogen(coll, mats, z=1.78, shell=.245):
    """The game's hydrogen atom (BeltItemVisuals.BuildAtom, z=1) in a round setting on the crossguard.
    Sizes are the in-game ones relative to the shell radius. "ElectronOrbit" spins about Y."""
    setting = lathe([(.41, .05), (.41, .27), (.375, .315), (.345, .315), (.325, .26)], 48, "Setting", coll,
                    mats["guard"])
    bm = bmesh.new()
    bmesh.ops.create_circle(bm, cap_ends=True, segments=48, radius=.326)
    well = new_object("AtomWell", mesh_from_bm("AtomWell", bm), coll, mats["well"])
    bm = bmesh.new()
    seg, sides, tube = 72, 10, .021
    v = [[bm.verts.new(((shell + tube * math.cos(q)) * math.cos(t), (shell + tube * math.cos(q)) * math.sin(t),
                        tube * math.sin(q))) for q in (2 * math.pi * k / sides for k in range(sides))]
         for t in (2 * math.pi * i / seg for i in range(seg))]
    for i in range(seg):
        for k in range(sides):
            n, m = (i + 1) % seg, (k + 1) % sides
            bm.faces.new((v[i][k], v[n][k], v[n][m], v[i][m]))
    ring = new_object("Shell", mesh_from_bm("Shell", bm), coll, mats["shell"])

    def ball(name, radius, mat):
        bm = bmesh.new()
        bmesh.ops.create_icosphere(bm, subdivisions=3, radius=radius)
        return new_object(name, mesh_from_bm(name, bm), coll, mat)
    nucleus = ball("Nucleus", shell * .27, mats["nucleus"])
    orbit = bpy.data.objects.new("ElectronOrbit", None)
    coll.objects.link(orbit)
    electron = ball("Electron", shell * .20, mats["electron"])
    electron.parent = orbit
    a = math.radians(52)
    electron.location = (shell * math.cos(a), 0, shell * math.sin(a))

    for ob, y in ((setting, 0), (well, -.262), (ring, -.285)):
        ob.rotation_euler = (math.pi / 2, 0, 0)
        ob.location = (0, y, z)
    for ob in (nucleus, orbit):
        ob.location = (0, -.285, z)
    return [setting, well, ring, nucleus, orbit]


def build_sword(coll, mats, x):
    """Everything is parented to one empty whose origin is the blade tip."""
    tip_z = -1.02
    root = bpy.data.objects.new("Sword", None)
    coll.objects.link(root)
    parts = []

    # Blade: diamond section with a ridge, split by a recessed glowing fuller.
    def blade_ring(bm, z, w, t):
        return [bm.verts.new(p) for p in ((-w, 0, z), (-w * .16, -t, z), (w * .16, -t, z), (w, 0, z),
                                          (w * .16, t, z), (-w * .16, t, z))]
    bm = bmesh.new()
    rings = [blade_ring(bm, z, w, t) for z, w, t in
             ((1.72, .235, .15), (-.55, .165, .11))]
    for a, b in zip(rings, rings[1:]):
        for i in range(6):
            bm.faces.new((a[i], a[(i + 1) % 6], b[(i + 1) % 6], b[i]))
    tip = bm.verts.new((0, 0, tip_z))
    for i in range(6):
        bm.faces.new((rings[-1][i], rings[-1][(i + 1) % 6], tip))
    bm.faces.new(rings[0])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    parts.append(new_object("Blade", mesh_from_bm("Blade", bm), coll, mats["blade"]))

    bm = bmesh.new()
    w = .024
    bm.faces.new([bm.verts.new(p) for p in ((-w, -.152, 1.60), (w, -.152, 1.60), (w * .8, -.130, .0),
                                            (0, -.122, -.30), (-w * .8, -.130, .0))])
    parts.append(new_object("Fuller", mesh_from_bm("Fuller", bm), coll, mats["energy"]))

    # Crossguard: the bar of the T, same height and chamfer as the letters.
    h = SWORD_W / 2
    guard = [(-h, 2), (-h + .13, 1.60), (-.34, 1.60), (-.2, 1.46), (.2, 1.46), (.34, 1.60),
             (h - .13, 1.60), (h, 2)]
    parts.append(new_object("Guard", mesh_from_bm("Guard", chamfered_prism(guard, .46, CHAMFER)),
                            coll, mats["guard"]))
    parts += build_hydrogen(coll, mats)

    # Grip: wrapped leather, then a faceted pommel.
    prof, z, n = [], 2.0, 9
    for i in range(n):
        s = .098 + .022 * math.sin(math.pi * (i + .5) / n)
        prof += [(s - .02, z + i * .085), (s + .012, z + i * .085 + .03), (s - .004, z + i * .085 + .065)]
    grip = lathe(prof, 20, "Grip", coll, mats["grip"])
    for f in grip.data.polygons:
        f.use_smooth = True
    parts.append(grip)
    top = 2.0 + n * .085
    parts.append(lathe([(.10, top - .02), (.15, top + .03), (.10, top + .06), (.19, top + .16), (.19, top + .25),
                        (.09, top + .36)], 8, "Pommel", coll, mats["guard"], .8))

    for p in parts:
        p.parent = root
        p.location.z -= tip_z
    root.location = (x, 0, tip_z)
    return root


# --------------------------------------------------------------------------- "softworks"
# Single-stroke letters, height 1, with the same cut corners as CLEMTEK. (width, [polylines]);
# a polyline that ends where it starts is closed.
CAPS = {
    "S": (.62, [[(.62, 1), (.18, 1), (0, .82), (0, .66), (.16, .5), (.46, .5), (.62, .34), (.62, .18), (.44, 0), (0, 0)]]),
    "O": (.68, [[(.18, 0), (.5, 0), (.68, .18), (.68, .82), (.5, 1), (.18, 1), (0, .82), (0, .18), (.18, 0)]]),
    "F": (.58, [[(0, 0), (0, 1), (.58, 1)], [(0, .5), (.46, .5)]]),
    "T": (.66, [[(0, 1), (.66, 1)], [(.33, 1), (.33, 0)]]),
    "W": (.86, [[(0, 1), (0, .18), (.18, 0), (.43, .25), (.68, 0), (.86, .18), (.86, 1)]]),
    "R": (.62, [[(0, 0), (0, 1), (.44, 1), (.62, .82), (.62, .64), (.46, .48), (0, .48)], [(.3, .48), (.62, 0)]]),
    "K": (.60, [[(0, 0), (0, 1)], [(0, .5), (.12, .5)], [(.6, 1), (.12, .5), (.6, 0)]]),
}
LOWER = {
    "S": (.50, [[(.5, .68), (.13, .68), (0, .55), (0, .46), (.12, .34), (.38, .34), (.5, .22), (.5, .13), (.37, 0), (0, 0)]]),
    "O": (.54, [[(.14, 0), (.4, 0), (.54, .14), (.54, .54), (.4, .68), (.14, .68), (0, .54), (0, .14), (.14, 0)]]),
    "F": (.42, [[(.42, 1), (.26, 1), (.12, .86), (.12, 0)], [(0, .68), (.38, .68)]]),
    "T": (.42, [[(.14, .95), (.14, .14), (.28, 0), (.42, 0)], [(0, .68), (.4, .68)]]),
    "W": (.66, [[(0, .68), (0, .14), (.14, 0), (.33, .19), (.52, 0), (.66, .14), (.66, .68)]]),
    "R": (.40, [[(0, 0), (0, .68)], [(0, .5), (.18, .68), (.4, .68)]]),
    "K": (.46, [[(0, 0), (0, 1)], [(0, .32), (.1, .32)], [(.46, .68), (.1, .32), (.46, 0)]]),
}
STEEL = (.56, .68, .78, 1)
# glyphs, height, stroke, gap between letters, colour (None = teal), emission, flanking blade lines
TAGLINES = {
    "A": (CAPS, .42, .075, .34, STEEL, 1.0, True),
    "B": (CAPS, .42, .060, .34, None, 2.2, False),
    "C": (LOWER, .62, .085, .26, STEEL, 1.0, True),
    "D": (LOWER, .62, .070, .26, None, 2.2, False),
}
TAGLINE_STYLE = "A"   # the owner's pick
KERN = {"FT": -.07, "TW": -.06, "RK": -.02, "KS": -.02}


def ribbon(bm, pts, width):
    """Flat mitred stroke in the XZ plane."""
    pts = [Vector(p) for p in pts]
    closed = (pts[0] - pts[-1]).length < 1e-6
    if closed:
        pts.pop()
    n, pairs = len(pts), []
    for i, p in enumerate(pts):
        dirs = []
        if closed or i > 0:
            dirs.append((p - pts[i - 1]).normalized())
        if closed or i < n - 1:
            dirs.append((pts[(i + 1) % n] - p).normalized())
        normals = [Vector((-d.y, d.x)) for d in dirs]
        m = sum(normals, Vector((0, 0))).normalized()
        off = m * (width / 2 / max(.4, m.dot(normals[0])))
        pairs.append([bm.verts.new((q.x, 0, q.y)) for q in (p + off, p - off)])
    for i in range(n if closed else n - 1):
        a, b = pairs[i], pairs[(i + 1) % n]
        bm.faces.new((a[0], a[1], b[1], b[0]))


def build_tagline(coll, style, base=-1.92):
    glyphs, h, stroke, gap, color, strength, lines = TAGLINES[style]
    word = "SOFTWORKS"
    total = sum(glyphs[c][0] * h for c in word) + gap * (len(word) - 1) + sum(KERN.values())
    bm, x = bmesh.new(), -total / 2
    for i, c in enumerate(word):
        w, strokes = glyphs[c]
        for st in strokes:
            ribbon(bm, [(x + px * h, pz * h) for px, pz in st], stroke)
        x += w * h + gap + KERN.get(word[i:i + 2], 0)
    mat = fading("MAT_Text", color or lin(TEAL), strength)
    ob = new_object("Softworks", mesh_from_bm("Softworks", bm), coll, mat)
    ob.location = (0, 0, base)
    if lines:  # thin blades either side, pointing outwards; origin at the inner end
        mid = h * (.5 if glyphs is CAPS else .34)
        for s in (-1, 1):
            lb = bmesh.new()
            lb.faces.new([lb.verts.new((px, 0, pz)) for px, pz in
                          ((0, 0), (s * .10, .032), (s * 1.55, 0), (s * .10, -.032))])
            ln = new_object("SideBlade" + "LR"[s > 0], mesh_from_bm("SideBlade", lb), coll, mat)
            ln.location = (s * (total / 2 + .45), 0, base + mid)
    return ob


# --------------------------------------------------------------------------- scene
def wipe():
    old = bpy.data.scenes.get(SCENE)
    if old:
        for ob in list(old.collection.all_objects):
            bpy.data.objects.remove(ob, do_unlink=True)
        for c in list(old.collection.children_recursive):
            bpy.data.collections.remove(c)
        old.name = "_old"
    sc = bpy.data.scenes.new(SCENE)
    if old:
        bpy.data.scenes.remove(old)
    if bpy.context.window:
        bpy.context.window.scene = sc
    bpy.data.orphans_purge(do_recursive=True)
    return sc


def build_world(sc):
    """Camera sees the flat background; reflections see a studio of soft light bands."""
    w = bpy.data.worlds.new("LogoWorld")
    sc.world = w
    w.use_nodes = True
    nt = w.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputWorld")
    mix = nt.nodes.new("ShaderNodeMixShader")
    lp = nt.nodes.new("ShaderNodeLightPath")
    cam = nt.nodes.new("ShaderNodeBackground")
    # Khronos PBR Neutral darkens near-black colours; pre-compensate so the backdrop renders as BACKGROUND.
    bg = lin(BACKGROUND)
    lift = math.sqrt(min(bg[:3]) / 6.25) - min(bg[:3])
    cam.inputs[0].default_value = tuple(c + lift for c in bg[:3]) + (1,)
    env = nt.nodes.new("ShaderNodeBackground")
    tc = nt.nodes.new("ShaderNodeTexCoord")
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    mr = nt.nodes.new("ShaderNodeMapRange")
    mr.inputs["From Min"].default_value = -1
    nt.links.new(tc.outputs["Generated"], sep.inputs[0])
    side = nt.nodes.new("ShaderNodeMath")   # tilt the bands, so left and right facets differ
    side.operation = "MULTIPLY_ADD"
    side.inputs[1].default_value = -.35
    nt.links.new(sep.outputs["X"], side.inputs[0])
    nt.links.new(sep.outputs["Z"], side.inputs[2])
    nt.links.new(side.outputs[0], mr.inputs["Value"])
    nt.links.new(mr.outputs["Result"], ramp.inputs[0])
    el = ramp.color_ramp.elements
    el[0].position, el[0].color = 0.0, (.004, .02, .03, 1)
    el[1].position, el[1].color = 1.0, (.5, .62, .75, 1)
    for pos, c in ((.36, (.03, .06, .09, 1)), (.46, (.42, .50, .60, 1)), (.54, (.80, .88, 1.0, 1)),
                   (.66, (1.9, 2.0, 2.1, 1)), (.82, (.5, .6, .75, 1))):
        e = el.new(pos)
        e.color = c
    nt.links.new(ramp.outputs[0], env.inputs[0])
    nt.links.new(lp.outputs["Is Camera Ray"], mix.inputs[0])
    nt.links.new(env.outputs[0], mix.inputs[1])
    nt.links.new(cam.outputs[0], mix.inputs[2])
    nt.links.new(mix.outputs[0], out.inputs[0])


def area(coll, name, loc, target, size, power, color):
    d = bpy.data.lights.new(name, "AREA")
    d.shape, d.size, d.size_y, d.energy, d.color = "RECTANGLE", size[0], size[1], power, color[:3]
    ob = bpy.data.objects.new(name, d)
    ob.location = loc
    ob.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
    coll.objects.link(ob)
    return ob


def build(fmt="wide"):
    sc = wipe()
    colls = {}
    for n in ("COL_Letters", "COL_Sword", "COL_Text", "COL_Lights", "COL_FX"):
        colls[n] = bpy.data.collections.new(n)
        sc.collection.children.link(colls[n])

    mats = {
        "letter": metal("MAT_Letter", (.50, .56, .64, 1), .30, brushed=.06, gradient=.36),
        "seam": glow("MAT_Seam", lin(TEAL), 0),
        "blade": metal("MAT_Blade", (.80, .85, .90, 1), .20, brushed=.05, rough_var=.06),
        "guard": metal("MAT_Guard", (.46, .51, .58, 1), .24, brushed=.05),
        "grip": metal("MAT_Grip", (.03, .035, .045, 1), .5),
        "shell": glow("MAT_Shell", lin("#4ECDC4"), 2.4),
        "electron": glow("MAT_Electron", lin("#E8FFFD"), 4),
        "nucleus": glow("MAT_Nucleus", lin("#D2A8FF"), 2.6),
        "well": halo("MAT_AtomWell", lin("#D2A8FF"), .20, .55),
        "energy": glow("MAT_Energy", lin(TEAL), 5),
    }
    nodes_by_type(mats["grip"].node_tree, "BSDF_PRINCIPLED").inputs["Metallic"].default_value = .2

    total = sum(g + (SWORD_W if c == "T" else GLYPHS[c][0]) for c, g in LAYOUT)
    x, rng, letters, sword = -total / 2, random.Random(7), [], None
    for i, (ch, gap) in enumerate(LAYOUT):
        x += gap
        if ch == "T":
            sword = build_sword(colls["COL_Sword"], mats, x + SWORD_W / 2)
            x += SWORD_W
            continue
        w, pts = GLYPHS[ch]
        pieces = shatter(chamfered_prism(pts, DEPTH, CHAMFER, x), rng, (x + w / 2, 1.0), 5)
        for j, bm in enumerate(pieces):
            c = sum((v.co for v in bm.verts), Vector()) / len(bm.verts)
            bmesh.ops.translate(bm, verts=bm.verts, vec=-c)
            ob = new_object(f"L{i}{ch}_{j:02d}", mesh_from_bm("shard", bm), colls["COL_Letters"],
                            mats["letter"], mats["seam"])
            ob.location = c
            letters.append(ob)
        x += w

    tx = build_tagline(colls["COL_Text"], TAGLINE_STYLE)

    L = colls["COL_Lights"]
    area(L, "Key", (-5, -8, 7), (0, 0, 1), (6, 2), 900, (1, .97, .93))
    area(L, "RimL", (-8, 3, 4), (-1, 0, 1), (2, 6), 700, lin(TEAL))
    area(L, "RimR", (9, 2, 3), (2, 0, 1), (2, 6), 600, (.45, .65, 1))
    build_world(sc)

    cam = bpy.data.objects.new("Cam", bpy.data.cameras.new("Cam"))
    cam.data.lens, cam.data.sensor_fit = FORMATS[fmt][2], "HORIZONTAL"
    cam.location = (0, -34, .48)
    cam.rotation_euler = (math.pi / 2, 0, 0)
    sc.collection.objects.link(cam)
    sc.camera = cam

    r = sc.render
    r.engine = "BLENDER_EEVEE"
    r.resolution_x, r.resolution_y, r.fps = *FORMATS[fmt][:2], 60
    sc.frame_start, sc.frame_end = 0, 251
    sc.eevee.taa_render_samples = 32
    sc.eevee.use_raytracing = True
    sc.view_settings.view_transform = "Khronos PBR Neutral"
    ng = bpy.data.node_groups.new("LogoComp", "CompositorNodeTree")
    ng.interface.new_socket("Image", in_out="OUTPUT", socket_type="NodeSocketColor")
    rl, gl, go = (ng.nodes.new(t) for t in ("CompositorNodeRLayers", "CompositorNodeGlare", "NodeGroupOutput"))
    rl.scene = sc
    for k, v in (("Type", "Bloom"), ("Quality", "High"), ("Threshold", 1.6), ("Strength", .35), ("Size", .45)):
        gl.inputs[k].default_value = v
    ng.links.new(rl.outputs["Image"], gl.inputs["Image"])
    ng.links.new(gl.outputs["Image"], go.inputs[0])
    sc.compositing_node_group = ng
    return dict(scene=sc, letters=letters, sword=sword, mats=mats, text=tx, colls=colls, cam=cam, fmt=fmt)


# --------------------------------------------------------------------------- animation
# sound.py uses the same times (seconds = frame / 60).
F_APEX, F_IMPACT, F_TEXT, F_SWEEP, F_END = 39, 54, 144, 168, 251


def bezier(p, u):
    v = 1 - u
    return p[0] * v ** 3 + p[1] * 3 * v * v * u + p[2] * 3 * v * u * u + p[3] * u ** 3


def smooth(u):
    u = min(1, max(0, u))
    return u * u * (3 - 2 * u)


def key(ob, path, frame, value=None):
    if value is not None:
        setattr(ob, path, value)
    ob.keyframe_insert(path, frame=frame)


def key_socket(sock, *pairs):
    for f, v in pairs:
        sock.default_value = v
        sock.keyframe_insert("default_value", frame=f)


def emission(mat):
    return nodes_by_type(mat.node_tree, "BSDF_PRINCIPLED").inputs["Emission Strength"]


def arrival(dx):
    """Frame a piece `dx` away from the sword locks into place: nearest letters first."""
    return 84 + 6.4 * dx


def animate(L):
    sc, mats, sword, fx = L["scene"], L["mats"], L["sword"], L["colls"]["COL_FX"]
    rng = random.Random(11)
    home = sword.location.copy()
    mid = Vector((0, 0, 2.1))    # the sword turns about its middle; its origin is the tip

    # Sword: swoops in from the top left, rises over its spot, hangs, then slams straight down.
    end = home + mid
    start, hang = FORMATS[L["fmt"]][3:]
    apex = Vector((end.x, -1, hang))
    sword.rotation_mode = "ZXY"    # roll about the blade first, so it never points at the camera
    path = [Vector(start), Vector((-6.5, -13, -3.5)), Vector((end.x, -8, -2)), apex]
    for f in range(0, F_IMPACT + 1):
        s = min(1, max(0, (f - 2) / (F_APEX - 2)))
        turn = 1 - smooth(s)
        sword.rotation_euler = (0, math.radians(-300) * turn, math.radians(360) * turn)
        c = bezier(path, 1 - (1 - s) ** 1.5)
        if f > F_APEX:
            d = (f - F_APEX) / (F_IMPACT - F_APEX)
            c = apex.lerp(end, d ** 4) + Vector((0, 0, .35 * math.sin(math.pi * min(1, d * 1.6)) if d < .625 else 0))
        sword.location = c - sword.rotation_euler.to_matrix() @ mid
        key(sword, "location", f)
        key(sword, "rotation_euler", f)
    for f in range(F_IMPACT + 1, F_IMPACT + 26):      # bites in, then settles
        t = f - F_IMPACT
        key(sword, "location", f, home - Vector((0, 0, .16 * math.sin(t * .42) * math.exp(-t * .17))))
    key(sword, "location", F_IMPACT + 26, home)

    # Energy and the atom ignite on impact.
    I = F_IMPACT
    key_socket(emission(mats["energy"]), (0, 2.5), (I - 1, 2.5), (I + 1, 34), (I + 12, 9), (I + 40, 5))
    for name, rest, peak in (("shell", 2.4, 12), ("electron", 4, 14), ("nucleus", 2.6, 16)):
        key_socket(emission(mats[name]), (0, .04), (I, .04), (I + 5, peak), (I + 34, rest))
    glow_map = nodes_by_type(mats["well"].node_tree, "MAP_RANGE").inputs["To Min"]
    key_socket(glow_map, (0, 0), (I, 0), (I + 5, 2.2), (I + 34, .55))
    orbit = next(o for o in L["colls"]["COL_Sword"].objects if o.name.startswith("ElectronOrbit"))
    for f in range(0, F_END + 1, 4):                   # ends on the still's pose
        key(orbit, "rotation_euler", f, (0, math.radians(260) * (f - F_END) / 60, 0))
    key(orbit, "rotation_euler", F_END, (0, 0, 0))

    flash = bpy.data.objects.new("Flash", bpy.data.lights.new("Flash", "POINT"))
    flash.data.color, flash.data.shadow_soft_size = lin(TEAL)[:3], .6
    flash.location = (home.x, -2.2, .4)
    fx.objects.link(flash)
    for f, e in ((0, 0), (I - 1, 0), (I + 1, 1500), (I + 14, 320), (I + 70, 0)):
        key(flash.data, "energy", f, e)

    # Impact: a line of light along the "ground", an expanding ring, sparks.
    tip = home.copy()
    line_mat, ring_mat = fading("MAT_FlashLine", lin("#8ff4ff"), 7), fading("MAT_Ring", lin(TEAL), 3)
    bm = bmesh.new()
    bm.faces.new([bm.verts.new(v) for v in ((-1, 0, 0), (0, 0, .03), (1, 0, 0), (0, 0, -.03))])
    line = new_object("FlashLine", mesh_from_bm("FlashLine", bm), fx, line_mat)
    line.location = tip + Vector((0, -.4, 0))
    bm = bmesh.new()
    ribbon(bm, [(math.cos(i * math.pi / 48), math.sin(i * math.pi / 48)) for i in range(96)] + [(1, 0)], .010)
    ring = new_object("Ring", mesh_from_bm("Ring", bm), fx, ring_mat)
    ring.location = tip + Vector((0, .6, 0))
    for ob, size, mat, dur in ((line, 8, line_mat, 22), (ring, 9, ring_mat, 26)):
        fac = nodes_by_type(mat.node_tree, "MIX_SHADER").inputs[0]
        key_socket(fac, (0, 0), (I - 1, 0), (I, .9 if ob is line else .35), (I + dur, 0))
        for f in range(I, I + dur + 1, 2):
            u = 1 - (1 - (f - I) / dur) ** 3
            key(ob, "scale", f, (max(.01, size * u), 1, max(.01, size * u) if ob is ring else 1 + 2 * (1 - u)))

    spark_mat = glow("MAT_Spark", lin("#bff8ff"), 14)
    for i in range(70):
        bm = bmesh.new()
        bmesh.ops.create_cone(bm, segments=4, radius1=.016, radius2=.002, depth=.22, cap_ends=True)
        ob = new_object(f"Spark{i:02d}", mesh_from_bm("Spark", bm), fx, spark_mat)
        a = rng.uniform(.08, math.pi - .08)
        v = Vector((math.cos(a) * 1.3, rng.uniform(-.8, .3), math.sin(a))) * rng.uniform(.06, .26)
        pos, life = tip.copy(), rng.randint(16, 44)
        key(ob, "scale", 0, (.001,) * 3)
        key(ob, "scale", I - 1)
        for f in range(I, I + life + 1):
            t = (f - I) / life
            ob.rotation_euler = v.to_track_quat("Z", "Y").to_euler()
            key(ob, "rotation_euler", f)
            key(ob, "location", f, pos)
            key(ob, "scale", f, (max(.001, 1 - t),) * 3)
            pos, v = pos + v, v * .95 - Vector((0, 0, .0055))

    # Letters: the impact throws out shards, which curl round and lock together.
    seams = {}
    for ob in L["letters"]:
        goal, letter = ob.location.copy(), ob.name.split("_")[0]
        if letter not in seams:
            members = [o for o in L["letters"] if o.name.split("_")[0] == letter]
            cx = sum(o.location.x for o in members) / len(members)
            m = mats["seam"].copy()
            lock = arrival(abs(cx - home.x))
            key_socket(emission(m), (0, 7), (lock, 9), (lock + 16, 0))
            seams[letter] = (m, lock)
        m, lock = seams[letter]
        ob.data.materials[1] = m
        start, stop = I + rng.randint(0, 5), round(lock - rng.uniform(0, 9))
        a = rng.uniform(0, 2 * math.pi)
        burst = Vector((math.cos(a) * 3.2, rng.uniform(-5, -1), math.sin(a) * 2.2 + .8))
        near = goal + Vector((rng.uniform(-1.4, 1.4), rng.uniform(-3, -.8), rng.uniform(-1.6, 1.6)))
        path = [tip + Vector((0, -.3, .3)), tip + burst, near, goal]
        spin = Vector([rng.uniform(-5, 5) for _ in range(3)])
        key(ob, "scale", 0, (.001,) * 3)
        key(ob, "scale", start)
        for f in range(start, stop + 1):
            s = (f - start) / (stop - start)
            u = 1 - (1 - s) ** 1.9
            key(ob, "location", f, bezier(path, u))
            key(ob, "rotation_euler", f, spin * (1 - smooth(s)))
        key(ob, "scale", start + 9, (.8,) * 3)
        key(ob, "scale", stop, (.965,) * 3)            # a hair small: the seams still glow
        key(ob, "scale", round(lock) + 3, (.965,) * 3)
        key(ob, "scale", round(lock) + 15, (1,) * 3)

    # SOFTWORKS: appears teal, cools to steel, side blades slide out.
    nt = L["text"].data.materials[0].node_tree
    em = nodes_by_type(nt, "EMISSION").inputs
    key_socket(nodes_by_type(nt, "MIX_SHADER").inputs[0], (0, 0), (F_TEXT, 0), (F_TEXT + 20, 1))
    key_socket(em["Color"], (F_TEXT + 8, lin(TEAL)), (F_TEXT + 44, STEEL))
    key_socket(em["Strength"], (F_TEXT, 4), (F_TEXT + 44, 1))
    for ob in L["colls"]["COL_Text"].objects:
        if ob.name.startswith("SideBlade"):
            for f in range(F_TEXT + 6, F_TEXT + 43, 4):
                u = 1 - (1 - (f - F_TEXT - 6) / 36) ** 3
                key(ob, "scale", f, (max(.001, u), 1, 1))

    # A strip of light slides over the steel.
    strip = area(L["colls"]["COL_Lights"], "Sweep", (-14, -12, 1), (-14, 0, 1), (.5, 7), 0, (.85, .97, 1))
    for f in range(F_SWEEP - 24, F_SWEEP + 37, 4):
        u = (f - F_SWEEP + 24) / 60
        key(strip, "location", f, (-9 + 18 * u, -12, 1))
        key(strip.data, "energy", f, 420 * math.sin(math.pi * u) ** .5 if 0 < u < 1 else 0)

    # Camera: slow push in, shaken by the impact.
    cam, rest = L["cam"], L["cam"].location.copy()
    for f in range(0, F_END + 1):
        t = f - I
        k = .13 * math.exp(-t * .16) if t >= 0 else 0
        push = Vector((0, -2.2 * (1 - smooth(f / 200)), 0))
        key(cam, "location", f, rest + push + Vector((k * math.sin(t * 2.3), 0, k * math.cos(t * 1.9))))

    sc.render.use_motion_blur = True
    sc.render.motion_blur_shutter = .5
    return L


def feather_edges(sc, share=.045):
    """Fade the frame's edges to black, so nothing pops in where a screen is larger than the clip."""
    r = sc.render
    w, h = (int(v * r.resolution_percentage / 100) for v in (r.resolution_x, r.resolution_y))
    edge = share * min(w, h)

    def ramp(n):
        d = np.minimum(np.arange(n) + .5, n - np.arange(n) - .5) / edge
        d = np.clip(d, 0, 1)
        return d * d * (3 - 2 * d)
    m = np.ones((h, w, 4), dtype=np.float32)
    m[..., :3] = (ramp(h)[:, None] * ramp(w)[None, :])[..., None]
    img = bpy.data.images.new("Feather", w, h, float_buffer=True)
    img.colorspace_settings.name = "Non-Color"
    img.pixels.foreach_set(m.ravel())
    ng = sc.compositing_node_group
    out = nodes_by_type(ng, "GROUP_OUTPUT")
    src = out.inputs[0].links[0].from_socket
    im, mix = ng.nodes.new("CompositorNodeImage"), ng.nodes.new("ShaderNodeMix")
    im.image = img
    mix.data_type, mix.blend_type = "RGBA", "MULTIPLY"
    mix.inputs["Factor"].default_value = 1
    a, b = [i for i in mix.inputs if i.type == "RGBA"]
    ng.links.new(src, a)
    ng.links.new(im.outputs["Image"], b)
    ng.links.new(next(o for o in mix.outputs if o.type == "RGBA"), out.inputs[0])
    return lambda: ng.links.new(src, out.inputs[0])    # call to undo


def assemble(frames, wav, target, percent, size=(1920, 1080)):
    """Frames + sound -> MP4, with Blender's own encoder."""
    sc = bpy.data.scenes.new("Assemble")
    sc.render.fps = 60      # before adding the sound: its strip length is set from the frame rate
    files = sorted(f.name for f in frames.glob("f_*.png"))
    strips = sc.sequence_editor_create().strips
    img = strips.new_image("frames", str(frames / files[0]), 1, 1)
    for f in files[1:]:
        img.elements.append(f)
    img.frame_final_duration = len(files)
    strips.new_sound("sound", str(wav), 2, 1)
    r = sc.render
    (r.resolution_x, r.resolution_y), r.resolution_percentage, r.fps = size, percent, 60
    sc.frame_start, sc.frame_end = 1, len(files)
    sc.view_settings.view_transform = "Standard"
    ims = r.image_settings
    ims.media_type = "VIDEO"
    ff = r.ffmpeg
    ff.format, ff.codec, ff.constant_rate_factor = "MPEG4", "H264", "HIGH"
    ff.audio_codec, ff.audio_bitrate, ff.audio_mixrate = "AAC", 256, 44100
    r.filepath, r.use_file_extension = str(target), False
    bpy.ops.render.render(animation=True, scene=sc.name)


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    opt = dict(zip(argv[::2], argv[1::2]))
    fmt = opt.get("--format", "wide")
    L = animate(build(fmt))
    sc = L["scene"]
    sc.render.resolution_percentage = int(opt.get("--percent", 100))
    unfeather = feather_edges(sc)
    sc.frame_step = int(opt.get("--step", 1))
    out = pathlib.Path(opt.get("--out", OUT / "frames")).resolve()
    sc.render.filepath = str(out / "f_")
    bpy.ops.render.render(animation=True, scene=sc.name)
    if "--video" in opt:   # needs renders/clemtek_logo.wav from sound.py
        assemble(out, OUT / "clemtek_logo.wav", OUT / opt["--video"], sc.render.resolution_percentage, FORMATS[fmt][:2])
        if fmt != "wide":
            return
        unfeather()
        sc.frame_set(F_END)
        sc.render.use_motion_blur, sc.render.film_transparent = False, True
        sc.render.image_settings.color_mode = "RGBA"
        sc.render.filepath = str(OUT / "clemtek_logo.png")
        bpy.ops.render.render(write_still=True, scene=sc.name)
        sc.render.film_transparent = False
        bpy.ops.wm.save_as_mainfile(filepath=str(OUT / "clemtek_logo.blend"))


if __name__ == "__main__":
    main()
