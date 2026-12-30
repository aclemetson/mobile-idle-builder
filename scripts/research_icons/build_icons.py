"""Research tree icons (p15), style A "machined metal + glowing chevrons" (owner pick 2026-12-17).

Runs INSIDE Blender (exec through the Blender MCP, or `blender --background --python` this file).
Clears every mesh in the open scene, so use a throwaway scene. Renders 512px transparent PNGs to
scripts/research_icons/renders/<name>_raw.png; post.py adds the glow, shrinks them to 256 and copies
them to Assets/Art/Icons/Research/.

Set ONLY = ["transportation"] (global, before exec) to render a subset.
"""
import math
import pathlib

import bpy
from mathutils import Vector

try:
    HERE = pathlib.Path(__file__).resolve().parent
except NameError:  # exec() through the MCP
    HERE = pathlib.Path(globals().get("HERE_DIR", "."))
OUT = HERE / "renders"
RES = 512
GLOW_SCALE = 0.22  # Standard view clips to white; keep the hue, post.py adds the bloom
VIEW = Vector((1.0, -1.15, 0.95)).normalized()

CYAN = (0.20, 0.85, 1.0)
WHITE = (0.9, 0.97, 1.0)
ORANGE = (1.0, 0.42, 0.12)
VIOLET = (0.62, 0.40, 1.0)
GREEN = (0.40, 1.0, 0.30)
AMBER = (1.0, 0.75, 0.18)
MAGENTA = (1.0, 0.28, 0.80)
LENS = (0.55, 0.62, 1.0)


# ---------------------------------------------------------------- scene
def setup():
    sc = bpy.context.scene
    for eng in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT"):
        try:
            sc.render.engine = eng
            break
        except TypeError:
            pass
    sc.view_settings.view_transform = "Standard"
    sc.view_settings.look = "None"
    sc.render.film_transparent = True
    sc.render.resolution_x = sc.render.resolution_y = RES
    sc.render.resolution_percentage = 100
    sc.render.image_settings.file_format = "PNG"
    sc.render.image_settings.color_mode = "RGBA"
    w = sc.world or bpy.data.worlds.new("World")
    sc.world = w
    w.use_nodes = True
    bg = next(n for n in w.node_tree.nodes if n.type == "BACKGROUND")
    bg.inputs[0].default_value = (0.03, 0.05, 0.06, 1)
    bg.inputs[1].default_value = 1.0

    for o in list(bpy.data.objects):
        if o.type == "LIGHT":
            bpy.data.objects.remove(o, do_unlink=True)
    for name, d, e, col in (("Key", (-0.6, -0.9, 1.0), 3.2, (1.0, 0.98, 0.95)),
                            ("Rim", (0.8, 0.9, 0.35), 2.2, (0.5, 0.85, 1.0)),
                            ("Fill", (0.9, -0.6, 0.2), 0.8, (0.8, 0.9, 1.0))):
        ld = bpy.data.lights.new(name, "SUN")
        ld.energy = e
        ld.color = col
        ld.angle = math.radians(20)
        lo = bpy.data.objects.new(name, ld)
        sc.collection.objects.link(lo)
        lo.rotation_mode = "QUATERNION"
        lo.rotation_quaternion = (-Vector(d).normalized()).to_track_quat("-Z", "Y")

    cam = bpy.data.objects.get("Camera")
    if cam is None:
        cam = bpy.data.objects.new("Camera", bpy.data.cameras.new("Camera"))
        sc.collection.objects.link(cam)
    sc.camera = cam
    cam.data.type = "ORTHO"
    cam.data.clip_end = 200
    cam.rotation_mode = "QUATERNION"
    cam.rotation_quaternion = (-VIEW).to_track_quat("-Z", "Y")


def clear():
    for o in list(bpy.data.objects):
        if o.type in ("MESH", "EMPTY", "CURVE"):
            bpy.data.objects.remove(o, do_unlink=True)
    for m in list(bpy.data.meshes):
        if m.users == 0:
            bpy.data.meshes.remove(m)


def frame(margin=1.14):
    sc = bpy.context.scene
    cam = sc.camera
    rot = cam.rotation_quaternion.to_matrix()
    right, up = rot.col[0], rot.col[1]
    xs, ys, pts = [], [], []
    dg = bpy.context.evaluated_depsgraph_get()
    for o in sc.objects:
        if o.type != "MESH":
            continue
        oe = o.evaluated_get(dg)
        for c in oe.bound_box:
            p = oe.matrix_world @ Vector(c)
            pts.append(p)
            xs.append(p.dot(right))
            ys.append(p.dot(up))
    cx, cy = (min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2
    cam.data.ortho_scale = max(max(xs) - min(xs), max(ys) - min(ys)) * margin
    centre = sum(pts, Vector()) / len(pts)
    depth = centre.dot(VIEW)
    cam.location = right * cx + up * cy + VIEW * (depth + 50)


def render(name):
    frame()
    OUT.mkdir(parents=True, exist_ok=True)
    bpy.context.scene.render.filepath = str(OUT / f"{name}_raw.png")
    bpy.ops.render.render(write_still=True)


# ---------------------------------------------------------------- materials
_mats = {}


def steel():
    if "steel" not in _mats:
        m = bpy.data.materials.new("RI_steel")
        m.use_nodes = True
        b = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
        b.inputs["Base Color"].default_value = (0.16, 0.24, 0.28, 1)
        b.inputs["Metallic"].default_value = 0.85
        b.inputs["Roughness"].default_value = 0.30
        _mats["steel"] = m
    return _mats["steel"]


def glass(rgb=CYAN):
    key = ("glass", rgb)
    if key not in _mats:
        m = bpy.data.materials.new("RI_glass")
        m.use_nodes = True
        b = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
        b.inputs["Base Color"].default_value = (rgb[0] * 0.05, rgb[1] * 0.07, rgb[2] * 0.08, 1)
        b.inputs["Metallic"].default_value = 0.4
        b.inputs["Roughness"].default_value = 0.12
        b.inputs["Emission Color"].default_value = (*rgb, 1)
        b.inputs["Emission Strength"].default_value = 0.06
        _mats[key] = m
    return _mats[key]


def glow(rgb=CYAN, strength=5.0):
    key = ("glow", rgb, strength)
    if key not in _mats:
        m = bpy.data.materials.new("RI_glow")
        m.use_nodes = True
        nt = m.node_tree
        for n in list(nt.nodes):
            nt.nodes.remove(n)
        out = nt.nodes.new("ShaderNodeOutputMaterial")
        em = nt.nodes.new("ShaderNodeEmission")
        em.inputs[0].default_value = (*rgb, 1)
        em.inputs[1].default_value = strength * GLOW_SCALE
        nt.links.new(em.outputs[0], out.inputs[0])
        _mats[key] = m
    return _mats[key]


# ---------------------------------------------------------------- shapes
def _finish(o, mat, bevel):
    o.data.materials.append(mat)
    if bevel:
        md = o.modifiers.new("bev", "BEVEL")
        md.width = bevel
        md.segments = 3
        md.limit_method = "ANGLE"
    for p in o.data.polygons:
        p.use_smooth = False
    return o


def box(size, loc, mat=None, rot=(0, 0, 0), bevel=0.03, parent=None):
    bpy.ops.mesh.primitive_cube_add(size=1, location=loc, rotation=rot)
    o = bpy.context.active_object
    o.scale = size
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    if parent:
        o.parent = parent
    return _finish(o, mat or steel(), bevel)


def cyl(r, h, loc, mat=None, rot=(0, 0, 0), bevel=0.02, verts=48):
    bpy.ops.mesh.primitive_cylinder_add(radius=r, depth=h, location=loc, rotation=rot, vertices=verts)
    o = bpy.context.active_object
    o = _finish(o, mat or steel(), bevel)
    for p in o.data.polygons:
        p.use_smooth = len(p.vertices) == 4
    return o


def ball(r, loc, mat, subdiv=3):
    bpy.ops.mesh.primitive_ico_sphere_add(radius=r, location=loc, subdivisions=subdiv)
    o = bpy.context.active_object
    o.data.materials.append(mat)
    for p in o.data.polygons:
        p.use_smooth = subdiv > 1
    return o


def ring(R, r, loc, mat, rot=(0, 0, 0)):
    bpy.ops.mesh.primitive_torus_add(major_radius=R, minor_radius=r, location=loc, rotation=rot,
                                     major_segments=64, minor_segments=16)
    o = bpy.context.active_object
    o.data.materials.append(mat)
    for p in o.data.polygons:
        p.use_smooth = True
    return o


def chevron(loc, angle=0.0, size=0.32, width=0.09, mat=None, z_up=False):
    """A flat V pointing along `angle` (radians, in the XY plane), lying on top of a surface."""
    mat = mat or glow(CYAN, 6)
    emp = bpy.data.objects.new("chev", None)
    bpy.context.scene.collection.objects.link(emp)
    emp.location = loc
    emp.rotation_euler = (math.pi / 2, 0, angle) if z_up else (0, 0, angle)
    L = size
    for s in (1, -1):
        a = math.radians(135 * s)
        c = (math.cos(a) * L / 2, math.sin(a) * L / 2, 0)
        box((L + width * 0.5, width, 0.04), c, mat, rot=(0, 0, a), bevel=0.012, parent=emp)
    return emp


def belt(length, loc, angle=0.0, legs=True, chevrons=3, width=1.2, leg_h=0.45, roll=True):
    """Style A belt: steel frame, dark glass deck, cyan edge strips, white rollers, glowing chevrons."""
    emp = bpy.data.objects.new("belt", None)
    bpy.context.scene.collection.objects.link(emp)
    emp.location = loc
    emp.rotation_euler = (0, 0, angle)

    def P(o):
        o.parent = emp
        return o

    P(box((length + 0.1, width + 0.1, 0.12), (0, 0, -0.06)))
    P(box((length, width, 0.06), (0, 0, 0.03), glass(), bevel=0.02))
    for s in (1, -1):
        P(box((length + 0.1, 0.06, 0.06), (0, s * (width / 2 + 0.03), 0.04), glow(CYAN, 5), bevel=0.01))
    if roll:
        for s in (1, -1):
            o = cyl(0.11, width - 0.15, (s * (length / 2 - 0.2), 0, 0.09), glow(WHITE, 7), rot=(math.pi / 2, 0, 0), bevel=0)
            P(o)
    n = chevrons
    for i in range(n):
        x = (i - (n - 1) / 2) * min(0.45, (length - 0.9) / max(n, 1))
        P(chevron((x, 0, 0.09), 0))
    if legs:
        for sx in (1, -1):
            for sy in (1, -1):
                P(box((0.12, 0.12, leg_h), (sx * (length / 2 - 0.15), sy * (width / 2 - 0.1), -0.12 - leg_h / 2)))
    return emp


def platform(size, z, accent=CYAN, thick=0.16):
    box((size + 0.08, size + 0.08, thick), (0, 0, z))
    box((size - 0.1, size - 0.1, 0.04), (0, 0, z + thick / 2 + 0.01), glass(accent), bevel=0.01)
    for s in (1, -1):
        box((size + 0.1, 0.05, 0.05), (0, s * (size / 2 + 0.04), z + thick / 2), glow(accent, 5), bevel=0.01)
        box((0.05, size + 0.1, 0.05), (s * (size / 2 + 0.04), 0, z + thick / 2), glow(accent, 5), bevel=0.01)


# ---------------------------------------------------------------- icons
def i_transportation():
    belt(3.0, (0, 0, 0))


def i_overpasses():
    belt(3.4, (0, 0, 0), angle=0, chevrons=3, leg_h=0.3)
    belt(3.4, (0, 0, 1.25), angle=math.pi / 2, legs=False, chevrons=2)
    for s in (1, -1):
        box((0.9, 0.16, 1.6), (0, s * 1.35, 0.32))
        box((1.1, 0.25, 0.08), (0, s * 1.35, -0.5))


def i_belt_filters():
    belt(1.9, (-1.15, 0, 0), chevrons=2, roll=False)
    belt(1.9, (1.15, 0, 0), chevrons=2, roll=False)
    belt(1.6, (0, -1.25, 0), angle=-math.pi / 2, chevrons=2, roll=False)
    # the sorter box on the split
    box((0.95, 1.4, 0.9), (0, 0, 0.45))
    for s in (1, -1):
        box((0.06, 1.1, 0.06), (0.48 * s, 0, 0.62), glow(CYAN, 6), bevel=0.01)
    for i, c in enumerate((CYAN, AMBER, CYAN)):
        box((0.7, 0.18, 0.05), (0, -0.4 + 0.4 * i, 0.92), glow(c, 6), bevel=0.01)


def i_grid_expansion():
    for gx in range(-1, 2):
        for gy in range(-1, 2):
            inner = gx == 0 and gy == 0
            box((0.92, 0.92, 0.16), (gx * 1.02, gy * 1.02, 0))
            box((0.8, 0.8, 0.04), (gx * 1.02, gy * 1.02, 0.09), glass() if inner else glass(CYAN), bevel=0.01)
            if not inner:
                for s in (1, -1):
                    box((0.86, 0.04, 0.04), (gx * 1.02, gy * 1.02 + s * 0.44, 0.1), glow(CYAN, 3.5), bevel=0.0)
                    box((0.04, 0.86, 0.04), (gx * 1.02 + s * 0.44, gy * 1.02, 0.1), glow(CYAN, 3.5), bevel=0.0)
    ball(0.16, (0, 0, 0.3), glow(WHITE, 7))
    for k in range(4):
        a = k * math.pi / 2
        chevron((math.cos(a) * 2.15, math.sin(a) * 2.15, 0.05), a, size=0.6, width=0.16)


def i_preventive_maintenance():
    z = 0
    cyl(1.0, 0.3, (0, 0, z), bevel=0.03, verts=64)
    for k in range(10):
        a = k * 2 * math.pi / 10
        box((0.36, 0.34, 0.3), (math.cos(a) * 1.1, math.sin(a) * 1.1, z), rot=(0, 0, a), bevel=0.04)
    cyl(0.62, 0.06, (0, 0, z + 0.16), glass(), bevel=0.01)
    ring(0.62, 0.04, (0, 0, z + 0.18), glow(CYAN, 6))
    cyl(0.28, 0.42, (0, 0, z + 0.08), bevel=0.03)
    ring(0.2, 0.05, (0, 0, z + 0.3), glow(WHITE, 6))
    # wrench across the gear
    a = math.radians(35)
    box((2.3, 0.34, 0.14), (0.2, -0.1, 0.7), rot=(0, 0, a), bevel=0.04)
    hx, hy = 0.2 + math.cos(a) * 1.3, -0.1 + math.sin(a) * 1.3
    cyl(0.4, 0.14, (hx, hy, 0.7), bevel=0.03)
    box((0.36, 0.28, 0.2), (hx + math.cos(a) * 0.22, hy + math.sin(a) * 0.22, 0.7), glass(), rot=(0, 0, a), bevel=0.01)
    box((1.6, 0.08, 0.05), (0.2, -0.1, 0.79), glow(CYAN, 8), rot=(0, 0, a), bevel=0.01)


def i_surplus_containment():
    for i, x in enumerate((-0.75, 0.75)):
        cx, h = x, 2.0 if i == 0 else 1.5
        cyl(0.62, 0.18, (cx, 0, 0.09))
        fill = h * (0.8 if i == 0 else 0.6)
        cyl(0.5, fill, (cx, 0, fill / 2 + 0.15), glow(CYAN, 4.5), bevel=0)
        cyl(0.5, h - fill - 0.1, (cx, 0, fill + 0.15 + (h - fill - 0.1) / 2), glass(), bevel=0)
        cyl(0.62, 0.18, (cx, 0, h + 0.15))
        for f in (0.35, 0.7):
            cyl(0.56, 0.08, (cx, 0, h * f), bevel=0.01)
        for k in range(4):
            a = k * math.pi / 2 + math.pi / 4
            box((0.08, 0.08, h), (cx + math.cos(a) * 0.58, math.sin(a) * 0.58, h / 2 + 0.12), bevel=0.01)


def i_appraisal():
    cyl(0.8, 0.22, (0, 0, 0.11))
    ring(0.75, 0.04, (0, 0, 0.23), glow(CYAN, 5))
    bpy.ops.mesh.primitive_ico_sphere_add(radius=0.55, location=(0, 0, 0.85), subdivisions=1)
    gem = bpy.context.active_object
    gem.scale = (1, 1, 1.3)
    gm = bpy.data.materials.new("RI_gem")
    gm.use_nodes = True
    b = next(n for n in gm.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    b.inputs["Base Color"].default_value = (0.06, 0.28, 0.40, 1)
    b.inputs["Roughness"].default_value = 0.05
    b.inputs["Emission Color"].default_value = (*CYAN, 1)
    b.inputs["Emission Strength"].default_value = 0.12
    b.inputs["Metallic"].default_value = 0.3
    gem.data.materials.append(gm)
    for p in gem.data.polygons:
        p.use_smooth = False
    # magnifier ring held in front, lower right (open ring, so the gem shows through)
    lx, ly, lz = 1.15, -0.55, 0.9
    tilt = (math.radians(80), 0, math.radians(55))
    ring(0.5, 0.1, (lx, ly, lz), steel(), rot=tilt)
    ring(0.42, 0.03, (lx, ly, lz), glow(CYAN, 7), rot=tilt)
    box((0.18, 0.18, 0.8), (lx + 0.12, ly - 0.08, lz - 0.88), rot=(0, 0, math.radians(55)), bevel=0.05)


def i_atp_reserves():
    cyl(0.75, 2.2, (0, 0, 1.1), bevel=0.05)
    cyl(0.3, 0.25, (0, 0, 2.3), bevel=0.04)
    ring(0.3, 0.04, (0, 0, 2.43), glow(AMBER, 6))
    # charge window
    box((0.5, 0.2, 1.6), (0.0, -0.7, 1.1), glass(AMBER), bevel=0.02)
    for i in range(4):
        box((0.36, 0.08, 0.26), (0.0, -0.8, 0.5 + i * 0.36), glow(AMBER, 6 if i < 3 else 1.2), bevel=0.02)
    for f in (0.15, 2.05):
        ring(0.76, 0.05, (0, 0, f), glow(AMBER, 3.5))


def _stack(accent, levels=3):
    zs = [0, 0.75, 1.5][:levels]
    for i, z in enumerate(zs):
        platform(1.8 - i * 0.25, z, accent)
        if i:
            for sx in (1, -1):
                for sy in (1, -1):
                    s = (1.8 - i * 0.25) / 2 - 0.2
                    box((0.1, 0.1, 0.6), (sx * s, sy * s, z - 0.37), bevel=0.01)
    return zs[-1]


def i_fusion_stacking():
    top = _stack(ORANGE)
    ball(0.38, (0, 0, top + 0.6), glow((1.0, 0.75, 0.4), 8))
    ring(0.6, 0.05, (0, 0, top + 0.6), glow(ORANGE, 7), rot=(math.radians(70), 0, math.radians(20)))
    ring(0.6, 0.05, (0, 0, top + 0.6), glow(ORANGE, 7), rot=(math.radians(70), 0, math.radians(110)))


def i_spallation_stacking():
    top = _stack(VIOLET)
    cyl(0.08, 3.2, (0, 0, top - 0.3), glow((0.85, 0.75, 1.0), 9), bevel=0)
    ball(0.28, (0, 0, top + 0.35), glow(VIOLET, 7))
    for k in range(6):
        a = k * math.pi / 3
        ball(0.07, (math.cos(a) * 0.55, math.sin(a) * 0.55, top + 0.35 + 0.15 * math.sin(a * 2)), glow(WHITE, 8), subdiv=2)


def i_decay_stacking():
    top = _stack(GREEN)
    ball(0.34, (0, 0, top + 0.5), glow(GREEN, 6))
    for k, (r, h) in enumerate(((0.7, 0.75), (0.9, 0.35), (0.6, 1.0), (1.0, 0.6))):
        a = k * math.pi / 2 + 0.5
        ball(0.07, (math.cos(a) * r, math.sin(a) * r, top + h), glow((0.8, 1.0, 0.6), 8), subdiv=2)


def i_field_synthesis():
    box((2.6, 2.6, 0.16), (0, 0, 0))
    box((2.4, 2.4, 0.04), (0, 0, 0.09), glass(), bevel=0.01)
    for sx, sy in ((1, 1), (-1, 1), (1, -1), (-1, -1)):
        cyl(0.12, 0.9, (sx * 1.15, sy * 1.15, 0.5))
        ball(0.13, (sx * 1.15, sy * 1.15, 1.0), glow(WHITE, 8))
    bpy.ops.mesh.primitive_grid_add(x_subdivisions=28, y_subdivisions=28, size=2.1, location=(0, 0, 0.6))
    g = bpy.context.active_object
    for v in g.data.vertices:
        d = math.hypot(v.co.x, v.co.y)
        v.co.z = 0.22 * math.cos(d * 4.2) * math.exp(-d * 0.5)
    wf = g.modifiers.new("wire", "WIREFRAME")
    wf.thickness = 0.018
    g.data.materials.append(glow(CYAN, 6))


def i_containment():
    tilt = (math.radians(15), 0, 0)
    ring(1.3, 0.17, (0, 0, 0.5), glow(MAGENTA, 10), rot=tilt)
    for k in range(8):
        a = k * 2 * math.pi / 8
        x, y = math.cos(a) * 1.3, math.sin(a) * 1.3
        c = ring(0.3, 0.08, (0, 0, 0), steel(), rot=(math.pi / 2, 0, a + math.pi / 2))
        e = bpy.data.objects.new("coil", None)
        bpy.context.scene.collection.objects.link(e)
        e.location = (0, 0, 0.5)
        e.rotation_euler = tilt
        c.location = (x, y, 0)
        c.parent = e
    cyl(0.55, 0.25, (0, 0, -0.45), bevel=0.03)
    ring(0.5, 0.03, (0, 0, -0.32), glow(MAGENTA, 6))
    box((0.16, 0.16, 0.9), (0, 0, 0.0))


def i_structures():
    R = 1.5
    pts = [(math.cos(k * math.pi / 3) * R, math.sin(k * math.pi / 3) * R, 0) for k in range(6)]
    for k in range(6):
        a, b = Vector(pts[k]), Vector(pts[(k + 1) % 6])
        mid, d = (a + b) / 2, b - a
        for dz in (-0.2, 0.2):
            box((d.length, 0.1, 0.1), (mid.x, mid.y, dz), rot=(0, 0, math.atan2(d.y, d.x)), bevel=0.01)
        for t in (0.25, 0.75):
            p = a + d * t
            box((0.07, 0.07, 0.45), (p.x, p.y, 0), rot=(0, 0, 0), bevel=0)
        spoke = Vector(pts[k])
        box((R - 0.35, 0.09, 0.09), (spoke.x / 2 * (1 + 0.35 / R), spoke.y / 2 * (1 + 0.35 / R), 0),
            rot=(0, 0, math.atan2(spoke.y, spoke.x)), bevel=0.01)
        for dz in (-0.2, 0.2):
            ball(0.1, (a.x, a.y, dz), glow(CYAN, 7), subdiv=2)
    cyl(0.38, 0.5, (0, 0, 0), bevel=0.03)
    ring(0.38, 0.05, (0, 0, 0.26), glow(WHITE, 7))


def i_gravitics():
    ring(1.55, 0.14, (0, 0, 0.6), steel())
    ring(1.55, 0.04, (0, 0, 0.75), glow(CYAN, 6))
    for k in range(4):
        a = k * math.pi / 2 + math.pi / 4
        box((0.3, 0.3, 0.7), (math.cos(a) * 1.55, math.sin(a) * 1.55, 0.25), bevel=0.04)
    for i, (r, z) in enumerate(((1.22, 0.5), (0.92, 0.25), (0.66, -0.05), (0.44, -0.38))):
        ring(r, 0.045, (0, 0, z), glow(LENS, 6 + i * 2))
    ball(0.24, (0, 0, -0.62), glow(WHITE, 10))


ICONS = {
    "transportation": i_transportation,
    "overpasses": i_overpasses,
    "belt_filters": i_belt_filters,
    "grid_expansion": i_grid_expansion,
    "preventive_maintenance": i_preventive_maintenance,
    "surplus_containment": i_surplus_containment,
    "appraisal": i_appraisal,
    "atp_reserves": i_atp_reserves,
    "fusion_stacking": i_fusion_stacking,
    "spallation_stacking": i_spallation_stacking,
    "decay_stacking": i_decay_stacking,
    "field_synthesis": i_field_synthesis,
    "containment": i_containment,
    "structures": i_structures,
    "gravitics": i_gravitics,
}


def main(only=None):
    setup()
    done = []
    for name, fn in ICONS.items():
        if only and name not in only:
            continue
        clear()
        _mats.clear()
        fn()
        render(name)
        done.append(name)
    return done


RESULT = main(globals().get("ONLY"))
