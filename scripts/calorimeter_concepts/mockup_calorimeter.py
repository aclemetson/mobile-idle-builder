"""Calorimeter building concepts (Chemistry world, 2x2 sink at a stream's mouth). Runs INSIDE Blender.

    exec(open(r"<repo>/scripts/calorimeter_concepts/mockup_calorimeter.py").read())   # via the Blender MCP

Direction (2026-11-29): Chemistry is macroscopic, so its buildings read as real machines (painted steel,
brass, rivets, glass) while the *heat they release* is drawn in the flowing-energy field-skin language
(scripts/field_concepts/mockup_fields.py): soft additive ribbons, glow cards, white-hot cores.
Each concept pairs one machine with one of those energy styles.

Mockup only: the shipped structure is code-built in Unity (StructureParts / RevolveMeshBuilder, see
docs/agents/visual-design.md), so every machine part here is a revolve, box, torus or tube.
Builds into its own scene "CalorimeterConcepts"; other scenes are untouched.
"""
import math
import pathlib
import random

import bpy
from mathutils import Vector

try:
    HERE = pathlib.Path(__file__).resolve().parent
except NameError:  # exec'd through the MCP: no __file__
    HERE = pathlib.Path(r"E:\Programming\unity\mobile-idle-builder\scripts\calorimeter_concepts")

# Reuse the field-skin helpers (glow material, soft ribbon Batch, ground, camera, bloom) without
# letting that script build its own scene.
FIELD_CONCEPTS_NO_AUTORUN = True
_fc = {"__name__": "field_concepts", "FIELD_CONCEPTS_NO_AUTORUN": True}
exec(open(HERE.parent / "field_concepts" / "mockup_fields.py").read(), _fc)
lin, heat, glow_mat, flat_mat, Batch, ground, label, camera, setup_bloom = (
    _fc[k] for k in ("lin", "heat", "glow_mat", "flat_mat", "Batch", "ground", "label", "camera", "setup_bloom"))
_fc["SCENE"] = "CalorimeterConcepts"
_fc["OUT"] = HERE / "renders"
OUT = HERE / "renders"

SCENE = "CalorimeterConcepts"
GROUND = "#161B22"
HEAT = "#FF8A3D"        # released energy: warm amber-orange, white-hot at the core
WATER = "#2A6F96"
CONCEPTS = ["A_bomb", "B_furnace", "C_engine", "D_exchanger"]
LABELS = {
    "A_bomb": "A  Bomb calorimeter",
    "B_furnace": "B  Furnace stack",
    "C_engine": "C  Steam engine",
    "D_exchanger": "D  Dial drum",
}
PITCH = 3.0
RESOLUTION = (2400, 1100)
TAU = 2 * math.pi


# ---------------------------------------------------------------- materials
MATS = {}


def solid(name, hex_color, metal=0.0, rough=0.5):
    if name in MATS:
        return MATS[name]
    mat = bpy.data.materials.new("cc_" + name)
    mat.use_nodes = True
    bsdf = next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Base Color"].default_value = lin(hex_color) + [1]
    bsdf.inputs["Metallic"].default_value = metal
    bsdf.inputs["Roughness"].default_value = rough
    MATS[name] = mat
    return mat


def emissive(name, hex_color, strength):
    if name in MATS:
        return MATS[name]
    mat = bpy.data.materials.new("cc_" + name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    em = nt.nodes.new("ShaderNodeEmission")
    em.inputs["Color"].default_value = lin(hex_color) + [1]
    em.inputs["Strength"].default_value = strength
    nt.links.new(em.outputs[0], out.inputs["Surface"])
    MATS[name] = mat
    return mat


def glass(name, hex_color):
    if name in MATS:
        return MATS[name]
    mat = bpy.data.materials.new("cc_" + name)
    mat.use_nodes = True
    bsdf = next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Base Color"].default_value = lin(hex_color) + [1]
    bsdf.inputs["Roughness"].default_value = 0.05
    bsdf.inputs["Alpha"].default_value = 0.35
    for attr, val in (("surface_render_method", "BLENDED"), ("blend_method", "BLEND")):
        try:
            setattr(mat, attr, val)
        except (AttributeError, TypeError):
            pass
    MATS[name] = mat
    return mat


# ---------------------------------------------------------------- primitives (all code-buildable)
def _finish(ob, mat, parent, smooth=True):
    ob.data.materials.append(mat)
    if smooth:
        for p in ob.data.polygons:
            p.use_smooth = True
    if parent:
        ob.parent = parent
        ob.matrix_parent_inverse.identity()
    return ob


def revolve(name, profile, mat, parent, loc=(0, 0, 0), seg=40):
    """profile: [(r, z), ...] bottom to top, revolved around local Z (RevolveMeshBuilder)."""
    verts, faces = [], []
    n = len(profile)
    for s in range(seg):
        a = s / seg * TAU
        for r, z in profile:
            verts.append((r * math.cos(a), r * math.sin(a), z))
    for s in range(seg):
        s1 = (s + 1) % seg
        for i in range(n - 1):
            faces.append((s * n + i, s1 * n + i, s1 * n + i + 1, s * n + i + 1))
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    ob = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(ob)
    ob.location = loc
    return _finish(ob, mat, parent)


def box(name, size, loc, mat, parent, bevel=0.03, rot=(0, 0, 0)):
    bpy.ops.mesh.primitive_cube_add(size=1, location=loc, rotation=rot)
    ob = bpy.context.object
    ob.name = name
    ob.scale = size
    bpy.ops.object.transform_apply(scale=True)
    if bevel:
        m = ob.modifiers.new("bevel", "BEVEL")
        m.width = bevel
        m.segments = 3
    return _finish(ob, mat, parent, smooth=bool(bevel))


def cyl(name, r, h, loc, mat, parent, rot=(0, 0, 0), seg=32):
    bpy.ops.mesh.primitive_cylinder_add(radius=r, depth=h, location=loc, rotation=rot, vertices=seg)
    ob = bpy.context.object
    ob.name = name
    return _finish(ob, mat, parent)


def torus(name, R, r, loc, mat, parent, rot=(0, 0, 0)):
    bpy.ops.mesh.primitive_torus_add(major_radius=R, minor_radius=r, location=loc, rotation=rot,
                                     major_segments=48, minor_segments=12)
    ob = bpy.context.object
    ob.name = name
    return _finish(ob, mat, parent)


def sphere(name, r, loc, mat, parent, scale=(1, 1, 1)):
    bpy.ops.mesh.primitive_uv_sphere_add(radius=r, location=loc, segments=24, ring_count=12)
    ob = bpy.context.object
    ob.name = name
    ob.scale = scale
    return _finish(ob, mat, parent)


def tube(name, pts, r, mat, parent):
    """A pipe along a polyline (curve bevel); in code this is StructureParts.StretchBetween per segment."""
    cu = bpy.data.curves.new(name, "CURVE")
    cu.dimensions = "3D"
    cu.bevel_depth = r
    cu.bevel_resolution = 4
    sp = cu.splines.new("POLY")
    sp.points.add(len(pts) - 1)
    for i, p in enumerate(pts):
        sp.points[i].co = (p[0], p[1], p[2], 1)
    ob = bpy.data.objects.new(name, cu)
    bpy.context.collection.objects.link(ob)
    ob.data.materials.append(mat)
    ob.parent = parent
    return ob


def rivets(prefix, R, z, count, mat, parent, r=0.018):
    for i in range(count):
        a = i / count * TAU
        sphere(f"{prefix}_{i}", r, (R * math.cos(a), R * math.sin(a), z), mat, parent)


def heat_col(h=0.0, a=1.0):
    return heat(lin(HEAT), h) + [a]


# ---------------------------------------------------------------- context: stream into the mouth
def stream_in(root, mats):
    """Two tiles of channel arriving at the building's front-left input cell (from -Y)."""
    water = solid("water", WATER, rough=0.1)
    bank = solid("bank", "#2A323C", rough=0.9)
    for k, y in enumerate((-1.5,)):
        box(f"{root.name}_ch{k}", (0.6, 1.0, 0.04), (-0.5, y, 0.02), water, root, bevel=0)
        box(f"{root.name}_bkL{k}", (0.12, 1.0, 0.07), (-0.86, y, 0.035), bank, root, bevel=0.02)
        box(f"{root.name}_bkR{k}", (0.12, 1.0, 0.07), (-0.14, y, 0.035), bank, root, bevel=0.02)


def plinth(root, hex_color="#3A424D"):
    """2x2 footprint base slab all concepts share (cell centres at +-0.5)."""
    box(f"{root.name}_plinth", (1.9, 1.9, 0.08), (0, 0, 0.04), solid("plinth", hex_color, 0.2, 0.7), root, 0.04)


# ---------------------------------------------------------------- concepts
def concept_bomb(root, mats, rng):
    """A: bomb calorimeter. Insulated water-jacket drum, bolted steel lid with the 'bomb' inside,
    a stirrer motor and a tall thermometer whose mercury climbs. Heat leaves as Updraft streaks."""
    plinth(root)
    enamel = solid("enamel_teal", "#2F7F86", 0.1, 0.35)
    steel = solid("steel", "#9AA4AE", 0.9, 0.3)
    brass = solid("brass", "#C8A24A", 1.0, 0.3)
    dark = solid("iron", "#2B2F35", 0.6, 0.5)
    # jacket drum (revolve with a rolled top lip)
    revolve(f"{root.name}_drum",
            [(0.0, 0.08), (0.66, 0.08), (0.70, 0.12), (0.70, 0.78), (0.74, 0.80), (0.74, 0.86), (0.6, 0.86)],
            enamel, root)
    for z in (0.22, 0.66):
        torus(f"{root.name}_band{z}", 0.705, 0.025, (0, 0, z), steel, root)
    # bolted lid + bomb dome
    revolve(f"{root.name}_lid", [(0.0, 0.86), (0.62, 0.86), (0.62, 0.92), (0.0, 0.92)], steel, root)
    rivets(f"{root.name}_bolt", 0.55, 0.93, 12, brass, root, 0.025)
    revolve(f"{root.name}_bomb",
            [(0.30, 0.92), (0.32, 1.02), (0.28, 1.12), (0.18, 1.19), (0.0, 1.21)], dark, root)
    # stirrer motor (offset) with a belt-wheel
    box(f"{root.name}_motor", (0.26, 0.2, 0.22), (0.38, 0.28, 1.03), solid("motor", "#B5452F", 0.2, 0.4), root)
    cyl(f"{root.name}_wheel", 0.11, 0.04, (0.38, 0.16, 1.03), brass, root, rot=(math.radians(90), 0, 0))
    # thermometer column (glass tube, glowing mercury ~70% up, bulb at the bottom)
    tx, ty = -0.5, 0.42
    cyl(f"{root.name}_thermo_post", 0.05, 0.9, (tx, ty, 1.15), dark, root)
    cyl(f"{root.name}_thermo_glass", 0.045, 0.85, (tx, ty - 0.06, 1.2), glass("glass", "#CFE8FF"), root)
    cyl(f"{root.name}_mercury", 0.022, 0.6, (tx, ty - 0.06, 1.07), emissive("mercury", "#FF5A2A", 6), root)
    sphere(f"{root.name}_bulb", 0.06, (tx, ty - 0.06, 0.78), emissive("mercury", "#FF5A2A", 6), root)
    # intake chute from the stream cell into the drum
    tube(f"{root.name}_chute", [(-0.5, -0.95, 0.06), (-0.5, -0.75, 0.3), (-0.42, -0.55, 0.55)], 0.07, steel, root)
    # energy: Updraft streaks rising off the bomb, embers, soft heat pool on the lid
    b = Batch()
    for i in range(16):
        a = rng.random() * TAU
        rr = 0.05 + rng.random() * 0.25
        x, y = rr * math.cos(a), rr * math.sin(a)
        z0 = 1.15 + rng.random() * 0.25
        L = 0.35 + rng.random() * 0.45
        lean = rng.uniform(-0.12, 0.12)
        pts = [(x + lean * s * s, y, z0 + L * s) for s in (k / 8 for k in range(9))]
        b.ribbon(pts, [0.035 * (1 - s) + 0.008 for s in (k / 8 for k in range(9))],
                 [heat_col(0.7 * (1 - s), (1 - s) * 0.95) for s in (k / 8 for k in range(9))], side=(1, 0, 0))
    for i in range(10):
        b.card((rng.uniform(-0.4, 0.4), rng.uniform(-0.2, 0.3), 1.3 + rng.random() * 0.8),
               0.05, heat_col(0.6, 0.9), side=(1, 0, 0), up=(0, 0, 1))
    b.build(f"{root.name}_updraft", mats["glow"], root)
    g = Batch()
    g.card((0, 0, 1.22), 0.9, heat_col(0.2, 0.5), side=(1, 0, 0), up=(0, 1, 0))
    g.build(f"{root.name}_pool", mats["glow_soft"], root)


def concept_furnace(root, mats, rng):
    """B: furnace stack. A riveted iron firebox with a grate mouth facing the stream (coals glow),
    a tall chimney; the heat leaves the chimney as a Vortex swirl spinning up and out."""
    plinth(root)
    iron = solid("iron_body", "#4A4F57", 0.7, 0.45)
    brick = solid("brick", "#8C4A35", 0.0, 0.85)
    brass = solid("brass", "#C8A24A", 1.0, 0.3)
    dark = solid("iron", "#2B2F35", 0.6, 0.5)
    # brick base course + iron firebox
    box(f"{root.name}_course", (1.6, 1.5, 0.18), (0, 0.05, 0.17), brick, root, 0.03)
    box(f"{root.name}_firebox", (1.3, 1.2, 0.6), (0, 0.1, 0.56), iron, root, 0.08)
    # rounded top shoulder (revolve, squashed) to the chimney
    revolve(f"{root.name}_shoulder",
            [(0.6, 0.86), (0.55, 0.95), (0.38, 1.04), (0.26, 1.08)], iron, root, loc=(0.15, 0.25, 0))
    revolve(f"{root.name}_chimney",
            [(0.22, 1.05), (0.2, 1.1), (0.18, 1.9), (0.23, 1.94), (0.23, 2.0), (0.17, 2.0)], dark, root,
            loc=(0.15, 0.25, 0))
    for z in (1.3, 1.6):
        torus(f"{root.name}_ring{z}", 0.19, 0.02, (0.15, 0.25, z), brass, root)
    # furnace mouth facing the stream (front, -Y) with grate bars and glowing coals behind
    box(f"{root.name}_mouthframe", (0.6, 0.06, 0.36), (-0.3, -0.5, 0.55), brass, root, 0.02)
    box(f"{root.name}_coals", (0.5, 0.04, 0.28), (-0.3, -0.47, 0.55), emissive("coals", "#FF6A1F", 8), root, 0.02)
    for k in range(5):
        cyl(f"{root.name}_bar{k}", 0.014, 0.3, (-0.5 + k * 0.1, -0.53, 0.55), dark, root)
    rivets(f"{root.name}_rv", 0.0, 0, 0, dark, root)
    for k in range(8):
        sphere(f"{root.name}_rv{k}", 0.02, (-0.6 + k * 0.17, -0.51, 0.82), brass, root)
    # pressure gauge on the side
    cyl(f"{root.name}_gauge", 0.1, 0.04, (0.66, -0.15, 0.62), brass, root, rot=(0, math.radians(90), 0))
    cyl(f"{root.name}_gface", 0.085, 0.045, (0.665, -0.15, 0.62), solid("dial", "#EDE6D2", 0, 0.6), root,
        rot=(0, math.radians(90), 0))
    # intake: stream drops straight into a hopper above the mouth
    revolve(f"{root.name}_hopper", [(0.08, 0.0), (0.2, 0.22), (0.21, 0.24)], dark, root, loc=(-0.5, -0.75, 0.05))
    # energy: Vortex swirl leaving the chimney, spiralling up and widening
    cx, cy, ztop = 0.15, 0.25, 2.0
    b = Batch()
    arms = 4
    for a_i in range(arms):
        pts, ws, cs = [], [], []
        for k in range(40):
            s = k / 39
            ang = a_i * TAU / arms + s * TAU * 1.6
            r = 0.06 + s * 0.55
            pts.append((cx + r * math.cos(ang), cy + r * math.sin(ang), ztop + 0.05 + s * 0.75))
            ws.append(0.02 + 0.07 * math.sin(math.pi * s))
            cs.append(heat_col(0.8 * (1 - s), 0.95 * (1 - s * 0.85)))
        b.ribbon(pts, ws, cs, side=(0, 0, 1))
    for i in range(12):
        ang = rng.random() * TAU
        r = 0.2 + rng.random() * 0.5
        b.card((cx + r * math.cos(ang), cy + r * math.sin(ang), ztop + 0.2 + rng.random() * 0.7), 0.05,
               heat_col(0.6, 0.9), side=(1, 0, 0), up=(0, 0, 1))
    b.card((cx, cy, ztop + 0.03), 0.35, heat_col(0.9, 1.0), side=(1, 0, 0), up=(0, 1, 0))
    b.build(f"{root.name}_vortex", mats["glow"], root)


def concept_engine(root, mats, rng):
    """C: steam engine. A horizontal boiler on cradles, a big flywheel that spins faster with heat,
    a piston rod; energy runs along the boiler as a glowing Flow-lattice coil that swirls toward the
    flywheel (heat turned into work)."""
    plinth(root)
    green = solid("engine_green", "#2E5E4E", 0.2, 0.35)
    brass = solid("brass", "#C8A24A", 1.0, 0.3)
    steel = solid("steel", "#9AA4AE", 0.9, 0.3)
    dark = solid("iron", "#2B2F35", 0.6, 0.5)
    # boiler along X, domed ends (revolve around Z then rotate to X)
    boiler = revolve(f"{root.name}_boiler",
                     [(0.0, -0.62), (0.2, -0.6), (0.3, -0.52), (0.33, -0.4), (0.33, 0.4), (0.3, 0.52),
                      (0.2, 0.6), (0.0, 0.62)], green, root, loc=(-0.15, 0.1, 0.52))
    boiler.rotation_euler = (0, math.radians(90), 0)
    for x in (-0.55, -0.15, 0.25):
        torus(f"{root.name}_hoop{x}", 0.335, 0.018, (x, 0.1, 0.52), brass, root, rot=(0, math.radians(90), 0))
    for x in (-0.5, 0.2):
        box(f"{root.name}_cradle{x}", (0.12, 0.6, 0.3), (x, 0.1, 0.2), dark, root, 0.03)
    # steam dome + whistle
    revolve(f"{root.name}_dome", [(0.12, 0.8), (0.12, 0.92), (0.09, 0.98), (0.0, 1.0)], brass, root, loc=(-0.3, 0.1, 0))
    # flywheel at +X end
    fx = 0.66
    torus(f"{root.name}_fly", 0.42, 0.04, (fx, 0.1, 0.5), dark, root, rot=(0, math.radians(90), 0))
    for k in range(6):
        a = k / 6 * TAU
        tube(f"{root.name}_spoke{k}", [(fx, 0.1, 0.5), (fx, 0.1 + 0.4 * math.cos(a), 0.5 + 0.4 * math.sin(a))],
             0.018, steel, root)
    cyl(f"{root.name}_hub", 0.06, 0.12, (fx, 0.1, 0.5), brass, root, rot=(0, math.radians(90), 0))
    box(f"{root.name}_bearing", (0.1, 0.12, 0.45), (fx + 0.08, 0.1, 0.25), dark, root, 0.02)
    # piston cylinder + rod to the crank
    cyl(f"{root.name}_pcyl", 0.09, 0.32, (0.3, -0.35, 0.42), steel, root, rot=(0, math.radians(90), 0))
    tube(f"{root.name}_rod", [(0.46, -0.35, 0.42), (fx, 0.0, 0.62)], 0.02, steel, root)
    # firebox under the boiler, fed by the stream
    box(f"{root.name}_firebox", (0.5, 0.5, 0.2), (-0.45, -0.45, 0.18), dark, root, 0.03)
    box(f"{root.name}_glowdoor", (0.24, 0.03, 0.1), (-0.45, -0.71, 0.18), emissive("coals", "#FF6A1F", 8), root, 0.01)
    # chimney stub
    cyl(f"{root.name}_stack", 0.07, 0.55, (-0.7, 0.1, 1.05), dark, root)
    # energy: glowing coil spiralling along the boiler toward the flywheel, plus a rim glow on the flywheel
    b = Batch()
    for strand in range(2):
        pts, ws, cs = [], [], []
        for k in range(120):
            s = k / 119
            x = -0.75 + s * 1.35
            ang = strand * math.pi + s * TAU * 4.5
            r = 0.36
            pts.append((x, 0.1 + r * math.cos(ang), 0.52 + r * math.sin(ang)))
            ws.append(0.03 + 0.02 * s)
            cs.append(heat_col(0.3 + 0.6 * s, 0.55 + 0.4 * s))
        b.ribbon(pts, ws, cs, side=(1, 0, 0))
    pts = [(fx + 0.01, 0.1 + 0.46 * math.cos(a), 0.5 + 0.46 * math.sin(a)) for a in (k / 60 * TAU * 0.7 for k in range(61))]
    b.ribbon(pts, [0.03 + 0.05 * (k / 60) for k in range(61)], [heat_col(0.9, k / 60) for k in range(61)], side=(1, 0, 0))
    for i in range(10):
        b.card((rng.uniform(-0.7, 0.7), 0.1 + rng.uniform(-0.45, 0.45), 0.6 + rng.random() * 0.6), 0.045,
               heat_col(0.6, 0.9), side=(1, 0, 0), up=(0, 0, 1))
    b.build(f"{root.name}_flow", mats["glow"], root)


def concept_exchanger(root, mats, rng):
    """D: dial drum. A squat copper drum on a heat plate with a big front temperature dial whose needle
    swings with each burn; the floor plate glows as a Crackle sea, and a Fountain of sparks spills
    from the top vent on every burn."""
    copper = solid("copper", "#B87333", 1.0, 0.3)
    brass = solid("brass", "#C8A24A", 1.0, 0.3)
    dark = solid("iron", "#2B2F35", 0.6, 0.5)
    # crackle plate floor (dark slab + glowing voronoi web)
    box(f"{root.name}_plate", (1.9, 1.9, 0.06), (0, 0, 0.03), dark, root, 0.03)
    cr = _fc["crackle_mat"]("cc_crackle", lin(HEAT))
    me = bpy.data.meshes.new(f"{root.name}_web")
    me.from_pydata([(-0.9, -0.9, 0.065), (0.9, -0.9, 0.065), (0.9, 0.9, 0.065), (-0.9, 0.9, 0.065)], [], [(0, 1, 2, 3)])
    ca = me.color_attributes.new("Col", "FLOAT_COLOR", "POINT")
    for i in range(4):
        ca.data[i].color = heat_col(0.3, 0.9)
    web = bpy.data.objects.new(f"{root.name}_web", me)
    bpy.context.collection.objects.link(web)
    web.data.materials.append(cr)
    web.parent = root
    # squat drum on short legs
    for k in range(4):
        a = (k + 0.5) / 4 * TAU
        cyl(f"{root.name}_leg{k}", 0.04, 0.2, (0.5 * math.cos(a), 0.5 * math.sin(a), 0.16), dark, root)
    revolve(f"{root.name}_drum",
            [(0.0, 0.24), (0.6, 0.24), (0.66, 0.3), (0.68, 0.4), (0.68, 0.82), (0.64, 0.92), (0.5, 0.98),
             (0.2, 1.0), (0.0, 1.0)], copper, root)
    for z in (0.36, 0.86):
        torus(f"{root.name}_band{z}", 0.68, 0.022, (0, 0, z), brass, root)
    # top vent (revolved crown)
    revolve(f"{root.name}_vent", [(0.16, 0.98), (0.17, 1.12), (0.22, 1.16), (0.12, 1.16)], dark, root)
    # big front dial facing camera (-Y), angled a bit up
    tilt = math.radians(70)
    dial_c = Vector((0.0, -0.66, 0.62))
    cyl(f"{root.name}_bezel", 0.26, 0.06, tuple(dial_c), brass, root, rot=(tilt, 0, 0))
    cyl(f"{root.name}_face", 0.225, 0.065, tuple(dial_c + Vector((0, -0.005, 0))), solid("dial", "#EDE6D2", 0, 0.6),
        root, rot=(tilt, 0, 0))
    # coloured arc (cold blue -> hot red) and needle
    face_n = Vector((0, -math.sin(tilt), math.cos(tilt)))
    face_up = Vector((0, math.cos(tilt), math.sin(tilt)))
    face_x = Vector((1, 0, 0))
    centre = dial_c + face_n * 0.035
    arc = Batch()
    pts, cs = [], []
    for k in range(31):
        a = math.radians(210 - 240 * k / 30)
        pts.append(tuple(centre + face_x * 0.17 * math.cos(a) + face_up * 0.17 * math.sin(a)))
        t = k / 30
        cs.append([0.2 + 0.8 * t, 0.45 * (1 - t) + 0.15, 1.0 - 0.9 * t, 1.0])
    arc.ribbon(pts, [0.035] * 31, cs, side=tuple(face_n))
    arc.build(f"{root.name}_arc", mats["glow"], root)
    na = math.radians(210 - 240 * 0.78)
    tip = centre + face_n * 0.004 + face_x * 0.19 * math.cos(na) + face_up * 0.19 * math.sin(na)
    tube(f"{root.name}_needle", [tuple(centre + face_n * 0.004), tuple(tip)], 0.012, dark, root)
    # intake trough from the stream cell
    box(f"{root.name}_trough", (0.18, 0.4, 0.08), (-0.5, -0.8, 0.22), copper, root, 0.02, rot=(math.radians(-20), 0, 0))
    # energy: Fountain of sparks + tendrils out of the vent
    b = Batch()
    for i in range(18):
        a = rng.random() * TAU
        sp = 0.3 + rng.random() * 0.4
        h = 0.5 + rng.random() * 0.5
        pts = []
        for k in range(14):
            s = k / 13
            pts.append((math.cos(a) * sp * s, math.sin(a) * sp * s, 1.16 + h * 4 * s * (1 - s) * 0.9 + 0.1 * s))
        b.ribbon(pts, [0.03 * (1 - 0.6 * s) for s in (k / 13 for k in range(14))],
                 [heat_col(0.8 * (1 - s), 1 - 0.7 * s) for s in (k / 13 for k in range(14))], side=(1, 0, 0))
    for i in range(14):
        a = rng.random() * TAU
        r = 0.2 + rng.random() * 0.6
        b.card((r * math.cos(a), r * math.sin(a), 0.9 + rng.random() * 0.9), 0.05, heat_col(0.6, 0.9))
    b.card((0, 0, 1.17), 0.4, heat_col(0.95, 1.0), side=(1, 0, 0), up=(0, 1, 0))
    b.build(f"{root.name}_fountain", mats["glow"], root)


BUILDERS = {
    "A_bomb": concept_bomb,
    "B_furnace": concept_furnace,
    "C_engine": concept_engine,
    "D_exchanger": concept_exchanger,
}


# ---------------------------------------------------------------- scene
def fresh_scene():
    old = bpy.data.scenes.get(SCENE)
    if old:
        for ob in list(old.objects):
            bpy.data.objects.remove(ob, do_unlink=True)
        bpy.data.scenes.remove(old)
    sc = bpy.data.scenes.new(SCENE)
    bpy.context.window.scene = sc
    return sc


def setup_render(sc):
    for engine in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT", sc.render.engine):
        try:
            sc.render.engine = engine
            break
        except TypeError:
            continue
    sc.render.resolution_x, sc.render.resolution_y = RESOLUTION
    try:
        sc.view_settings.view_transform = "Standard"
    except TypeError:
        pass
    world = bpy.data.worlds.new("CalorimeterConceptsWorld")
    sc.world = world
    world.use_nodes = True
    bg = next(n for n in world.node_tree.nodes if n.type == "BACKGROUND")
    bg.inputs["Color"].default_value = lin(GROUND) + [1]
    bg.inputs["Strength"].default_value = 4.0   # soft fill so the metals read
    setup_bloom(sc)
    sun_d = bpy.data.lights.new("cc_sun", "SUN")
    sun_d.energy = 3.5
    sun = bpy.data.objects.new("cc_sun", sun_d)
    sc.collection.objects.link(sun)
    sun.rotation_euler = (math.radians(40), math.radians(-15), math.radians(25))


def build():
    MATS.clear()
    sc = fresh_scene()
    setup_render(sc)
    n = len(CONCEPTS)
    ground(sc, (-3.0, (n - 1) * PITCH + 3.0), (-4.0, 6.0))
    mats = {"glow": glow_mat("cc_glow", 2.6), "glow_soft": glow_mat("cc_soft", 1.2)}
    for ci, cname in enumerate(CONCEPTS):
        root = bpy.data.objects.new(cname, None)
        sc.collection.objects.link(root)
        root.location = (ci * PITCH, 0, 0)
        stream_in(root, mats)
        BUILDERS[cname](root, mats, random.Random(ci + 7))
        lb = label(LABELS[cname], (ci * PITCH, -2.35, 0.01))
    for ob in sc.objects:
        if ob.type == "FONT":
            ob.data.size = 0.2
    cx = (n - 1) * PITCH / 2
    cam = camera("cam_sheet", (cx, -0.5, 0.7), Vector((0, -6, 8)).normalized() * 11.5, 52)
    return sc, cam


def render(sc, cam, filename):
    import os
    sc.camera = cam
    OUT.mkdir(parents=True, exist_ok=True)
    sc.render.filepath = os.fspath(OUT / filename)
    bpy.ops.render.render(write_still=True)
    return sc.render.filepath


if globals().get("CALORIMETER_NO_AUTORUN") is not True:
    SC, CAM = build()
    print("rendered:", render(SC, CAM, "calorimeter_concepts_sheet.png"))
