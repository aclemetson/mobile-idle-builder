"""Metallurgy "Forge glow" concept mockups, v2 (2026-12-07, owner asked for more polygons and a better look).

Run inside Blender (MCP execute_blender_code):
    g = {"__file__": PATH, "RUN": ["items"]}; exec(compile(open(PATH).read(), PATH, "exec"), g)
RUN picks the sheets (items, cooling, buildings, world); default all. Renders go to renders/ next to this file
(gitignored). Concepts only: the approved look gets rebuilt in code (procedural meshes + URP shaders).

Look (owner pick 2026-12-07, "Forge glow"): dark iron and molten orange. Ores are faceted rock with glowing crystals in
their own colour; products leave the forge white-hot and cool through orange and red to their metal on the belt.
Budgets (blender-skills polycount-budgets, mobile): items ~2-6k tris, buildings ~8-25k tris. Cycles + compositor bloom.
"""
import math
import os
import random

import bmesh
import bpy
from mathutils import Euler, Vector, noise

HERE = os.path.dirname(os.path.abspath(__file__))
R = os.path.join(HERE, "renders")
os.makedirs(R, exist_ok=True)
BG = (0.09, 0.059, 0.039)          # world_metallurgy background_color #170f0a
TILE = (0.2, 0.137, 0.102)         # tile_color #33231a
IRON = (0.11, 0.105, 0.1)
PAINT = (0.85, 0.55, 0.08)         # safety-yellow machine paint
CAM_DIR = Vector((0.0, -1.0, 1.15)).normalized()    # from the front, above (grid stays square)
PIECE = "body"         # bake_meshes.py: the part each new object belongs to (stamped by link)
CRUCIBLE_TILT = -60.0  # degrees; the bake builds it upright and the game tips it


# ================================================================ scene
def reset():
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    for coll in (bpy.data.meshes, bpy.data.materials, bpy.data.curves, bpy.data.lights, bpy.data.cameras,
                 bpy.data.metaballs, bpy.data.node_groups):
        for x in list(coll):
            if x.users == 0:
                coll.remove(x)


def engine(samples=64):
    s = bpy.context.scene
    s.render.engine = "CYCLES"
    s.cycles.samples = samples
    s.cycles.use_denoising = True
    s.cycles.use_adaptive_sampling = True
    try:
        prefs = bpy.context.preferences.addons["cycles"].preferences
        for kind in ("OPTIX", "CUDA", "HIP", "ONEAPI", "METAL"):
            try:
                prefs.compute_device_type = kind
                prefs.get_devices()
                if any(d.type == kind for d in prefs.devices):
                    for d in prefs.devices:
                        d.use = True
                    s.cycles.device = "GPU"
                    print("gpu:", kind)
                    break
            except TypeError:
                continue
    except Exception as e:
        print("cpu render:", e)
    s.render.film_transparent = False
    try:
        s.view_settings.view_transform = "AgX"
        s.view_settings.look = "AgX - Medium High Contrast"
    except TypeError:
        pass
    world(s)
    bloom(s)


def world(s):
    """Camera sees the dark Metallurgy background; reflections see a brighter warm room (metals need something)."""
    w = s.world or bpy.data.worlds.new("World")
    s.world = w
    w.use_nodes = True
    nt = w.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputWorld")
    lp = nt.nodes.new("ShaderNodeLightPath")
    mix = nt.nodes.new("ShaderNodeMixShader")
    cam = nt.nodes.new("ShaderNodeBackground")
    cam.inputs[0].default_value = (*BG, 1)
    env = nt.nodes.new("ShaderNodeBackground")
    tc = nt.nodes.new("ShaderNodeTexCoord")
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    ramp.color_ramp.elements[0].color = (0.05, 0.035, 0.025, 1)
    ramp.color_ramp.elements[1].color = (0.75, 0.62, 0.5, 1)
    nt.links.new(tc.outputs["Generated"], sep.inputs[0])
    nt.links.new(sep.outputs["Z"], ramp.inputs["Fac"])
    nt.links.new(ramp.outputs["Color"], env.inputs["Color"])
    env.inputs["Strength"].default_value = 0.35
    nt.links.new(lp.outputs["Is Camera Ray"], mix.inputs["Fac"])
    nt.links.new(env.outputs[0], mix.inputs[1])
    nt.links.new(cam.outputs[0], mix.inputs[2])
    nt.links.new(mix.outputs[0], out.inputs["Surface"])


def bloom(s):
    """Compositor glare, so heat reads as glow."""
    try:
        tree = bpy.data.node_groups.new("metal_bloom", "CompositorNodeTree")
        s.compositing_node_group = tree
        rl = tree.nodes.new("CompositorNodeRLayers")
        gl = tree.nodes.new("CompositorNodeGlare")
        tree.interface.new_socket("Image", in_out="OUTPUT", socket_type="NodeSocketColor")
        go = tree.nodes.new("NodeGroupOutput")
        for name, val in (("Type", "Bloom"), ("Threshold", 1.2), ("Strength", 0.5), ("Size", 0.45)):
            if name in gl.inputs:
                try:
                    gl.inputs[name].default_value = val
                except Exception:
                    pass
        tree.links.new(rl.outputs["Image"], gl.inputs["Image"])
        tree.links.new(gl.outputs["Image"], go.inputs[0])
    except Exception as e:
        print("no bloom:", e)


def lights(center, span):
    c = Vector(center)
    key = bpy.data.objects.new("LGT_Key", bpy.data.lights.new("LGT_Key", "AREA"))
    key.data.energy = 22 * span * span
    key.data.size = span * 0.8
    key.data.color = (1.0, 0.88, 0.75)
    key.location = c + Vector((span * 0.7, -span * 0.6, span * 1.1))
    key.rotation_euler = (key.location - c).to_track_quat("Z", "Y").to_euler()
    rim = bpy.data.objects.new("LGT_Rim", bpy.data.lights.new("LGT_Rim", "AREA"))
    rim.data.energy = 12 * span * span
    rim.data.size = span
    rim.data.color = (0.55, 0.7, 1.0)
    rim.location = c + Vector((-span * 0.8, span * 0.9, span * 0.7))
    rim.rotation_euler = (rim.location - c).to_track_quat("Z", "Y").to_euler()
    for o in (key, rim):
        bpy.context.scene.collection.objects.link(o)


def camera(center, scale, res, dist=40):
    cam = bpy.data.objects.new("CAM_Sheet", bpy.data.cameras.new("CAM_Sheet"))
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = scale
    cam.data.clip_end = 200
    cam.location = Vector(center) + CAM_DIR * dist
    cam.rotation_euler = CAM_DIR.to_track_quat("Z", "Y").to_euler()
    bpy.context.scene.collection.objects.link(cam)
    s = bpy.context.scene
    s.camera = cam
    s.render.resolution_x, s.render.resolution_y = res


def render(name):
    s = bpy.context.scene
    dg = bpy.context.evaluated_depsgraph_get()
    tris = 0
    for inst in dg.object_instances:
        ob = inst.object
        if ob.type == "MESH":
            ob.data.calc_loop_triangles()
            tris += len(ob.data.loop_triangles)
    s.render.filepath = os.path.join(R, name)
    bpy.ops.render.render(write_still=True)
    print("wrote", s.render.filepath, f"(~{tris} tris)")


def label(text, loc, size=0.3):
    cu = bpy.data.curves.new("lbl", "FONT")
    cu.body = text
    cu.size = size
    cu.align_x = "CENTER"
    o = bpy.data.objects.new("lbl", cu)
    bpy.context.scene.collection.objects.link(o)
    o.location = loc
    o.rotation_euler = CAM_DIR.to_track_quat("Z", "Y").to_euler()
    cu.materials.append(P("MAT_Label", (1, 1, 1), emit=(0.9, 0.85, 0.8), es=1.2))
    return o


# ================================================================ materials
def _p(m):
    return next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")


def _set(p, name, v):
    if name in p.inputs:
        try:
            p.inputs[name].default_value = v
        except Exception:
            pass


def P(name, base, metal=0.0, rough=0.5, emit=None, es=0.0, coat=0.0, film=0.0, trans=0.0, alpha=1.0, aniso=0.0, ior=1.45):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    p = _p(m)
    _set(p, "Base Color", (*base, 1))
    _set(p, "Metallic", metal)
    _set(p, "Roughness", rough)
    _set(p, "Coat Weight", coat)
    _set(p, "Thin Film Thickness", film)
    _set(p, "Thin Film IOR", 1.6)
    _set(p, "Transmission Weight", trans)
    _set(p, "IOR", ior)
    _set(p, "Anisotropic", aniso)
    if alpha < 1:
        _set(p, "Alpha", alpha)
    if emit is not None:
        _set(p, "Emission Color", (*emit, 1))
        _set(p, "Emission Strength", es)
    return m


def glow(name, color, es):
    return P(name, (0.02, 0.02, 0.02), 0, 0.4, color, es)


def _rgba(v):
    if isinstance(v, (int, float)):
        return (v, v, v, 1)
    return tuple(v) if len(v) == 4 else (*v, 1)


def tex_ramp(m, tex_type, stops, into, scale=5.0, detail=4.0, coords="Object"):
    """Texture -> ColorRamp(stops = [(pos, colour or value)]) -> principled input `into`."""
    nt = m.node_tree
    tc = nt.nodes.new("ShaderNodeTexCoord")
    t = nt.nodes.new(tex_type)
    if "Scale" in t.inputs:
        t.inputs["Scale"].default_value = scale
    if "Detail" in t.inputs:
        t.inputs["Detail"].default_value = detail
    nt.links.new(tc.outputs[coords], t.inputs["Vector"])
    r = nt.nodes.new("ShaderNodeValToRGB")
    els = r.color_ramp.elements
    while len(els) < len(stops):
        els.new(0.5)
    for e, (pos, val) in zip(els, stops):
        e.position = pos
        e.color = _rgba(val)
    nt.links.new(t.outputs["Fac"], r.inputs["Fac"])
    nt.links.new(r.outputs["Color"], _p(m).inputs[into])
    return r


def rock_mat(name, a, b, rough=(0.55, 0.85), metal=0.0, scale=4.0):
    m = P(name, a, metal, rough[0])
    tex_ramp(m, "ShaderNodeTexNoise", [(0.35, a), (0.7, b)], "Base Color", scale, 6)
    tex_ramp(m, "ShaderNodeTexNoise", [(0.3, rough[0]), (0.75, rough[1])], "Roughness", scale * 2.3, 3)
    return m


def heat_rgb(h):
    """0 = dull red, 1 = white-hot (a rough blackbody)."""
    stops = [(0.0, (0.5, 0.02, 0.0)), (0.35, (1.0, 0.18, 0.0)), (0.7, (1.0, 0.55, 0.12)), (1.0, (1.0, 0.92, 0.7))]
    for (a, ca), (b, cb) in zip(stops, stops[1:]):
        if h <= b:
            t = (h - a) / (b - a)
            return tuple(x + (y - x) * t for x, y in zip(ca, cb))
    return stops[-1][1]


def hot(m, h):
    if h > 0:
        p = _p(m)
        _set(p, "Emission Color", (*heat_rgb(h), 1))
        _set(p, "Emission Strength", 0.4 + 2.6 * h * h)
    return m


def _edge_mask(nt, coords, scale, width):
    """Voronoi distance-to-edge mapped to 1 on the cell edges, 0 inside."""
    tc = nt.nodes.new("ShaderNodeTexCoord")
    v = nt.nodes.new("ShaderNodeTexVoronoi")
    v.feature = "DISTANCE_TO_EDGE"
    v.inputs["Scale"].default_value = scale
    nt.links.new(tc.outputs[coords], v.inputs["Vector"])
    mr = nt.nodes.new("ShaderNodeMapRange")
    mr.inputs["From Min"].default_value = 0.0
    mr.inputs["From Max"].default_value = width
    mr.inputs["To Min"].default_value = 1.0
    mr.inputs["To Max"].default_value = 0.0
    nt.links.new(v.outputs["Distance"], mr.inputs["Value"])
    return mr.outputs["Result"], tc


def _mul(nt, a, b):
    n = nt.nodes.new("ShaderNodeMath")
    n.operation = "MULTIPLY"
    if isinstance(a, (int, float)):
        n.inputs[0].default_value = a
    else:
        nt.links.new(a, n.inputs[0])
    if isinstance(b, (int, float)):
        n.inputs[1].default_value = b
    else:
        nt.links.new(b, n.inputs[1])
    return n.outputs[0]


def molten(name, h=0.9, es=4.0, scale=6.0):
    """Molten metal with dark crust plates drifting on it: Voronoi cells = crust, edges = glowing melt."""
    m = P(name, (0.03, 0.015, 0.01), 0, 0.35, heat_rgb(min(h, 0.55)), es)   # deep orange: AgX bleaches hotter colours
    nt = m.node_tree
    edge, _ = _edge_mask(nt, "Object", scale, 0.06)
    add = nt.nodes.new("ShaderNodeMath")
    add.operation = "MAXIMUM"
    add.inputs[1].default_value = 0.1           # the crust still glows a little
    es *= 0.55                                  # keep the melt orange, not clipped white
    nt.links.new(edge, add.inputs[0])
    nt.links.new(_mul(nt, add.outputs[0], es), _p(m).inputs["Emission Strength"])
    return m


def seam_ground(name, ore, es=3.5, scale=3.0):
    """Ground with glowing cracks in the ore's colour: Voronoi edges, masked to a band of vein by noise."""
    m = rock_mat(name, (0.16, 0.11, 0.08), (0.25, 0.17, 0.12), (0.7, 0.95), scale=3)
    nt = m.node_tree
    edge, tc = _edge_mask(nt, "Object", scale, 0.022)
    es *= 0.6
    n = nt.nodes.new("ShaderNodeTexNoise")
    n.inputs["Scale"].default_value = 0.9
    nt.links.new(tc.outputs["Object"], n.inputs["Vector"])
    band = nt.nodes.new("ShaderNodeMapRange")
    band.inputs["From Min"].default_value = 0.56
    band.inputs["From Max"].default_value = 0.62
    nt.links.new(n.outputs["Fac"], band.inputs["Value"])
    _set(_p(m), "Emission Color", (*ore, 1))
    nt.links.new(_mul(nt, _mul(nt, edge, band.outputs["Result"]), es), _p(m).inputs["Emission Strength"])
    return m


def brick(name, a=(0.3, 0.12, 0.07), b=(0.22, 0.08, 0.05), scale=6.0):
    m = P(name, a, 0, 0.85)
    nt = m.node_tree
    tc = nt.nodes.new("ShaderNodeTexCoord")
    t = nt.nodes.new("ShaderNodeTexBrick")
    t.inputs["Scale"].default_value = scale
    t.inputs["Color1"].default_value = (*a, 1)
    t.inputs["Color2"].default_value = (*b, 1)
    t.inputs["Mortar"].default_value = (0.05, 0.04, 0.035, 1)
    t.inputs["Mortar Size"].default_value = 0.025
    nt.links.new(tc.outputs["Object"], t.inputs["Vector"])
    nt.links.new(t.outputs["Color"], _p(m).inputs["Base Color"])
    return m


def film_from(m, socket, lo, hi):
    """Drive the thin-film thickness (nm) from a 0..1 socket: iridescent tarnish / anodising."""
    nt = m.node_tree
    if "Thin Film Thickness" not in _p(m).inputs:
        return
    mr = nt.nodes.new("ShaderNodeMapRange")
    mr.inputs["To Min"].default_value = lo
    mr.inputs["To Max"].default_value = hi
    nt.links.new(socket, mr.inputs["Value"])
    nt.links.new(mr.outputs["Result"], _p(m).inputs["Thin Film Thickness"])


# ================================================================ geometry
def link(name, data, m, loc=(0, 0, 0), rot=(0, 0, 0)):
    o = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(o)
    o.location = loc
    o.rotation_euler = rot
    o["piece"] = PIECE
    if m is not None and data is not None:
        data.materials.append(m)
    return o


def mesh(name, bm, m, loc=(0, 0, 0), rot=(0, 0, 0), sharp=35):
    """bmesh -> object. Faces smooth, edges sharper than `sharp` degrees kept hard (None = all flat)."""
    for f in bm.faces:
        f.smooth = sharp is not None
    if sharp is not None:
        lim = math.radians(sharp)
        for e in bm.edges:
            if len(e.link_faces) == 2 and e.calc_face_angle(0) > lim:
                e.smooth = False
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    return link(name, me, m, loc, rot)


def bevel(o, w=0.03, seg=3, limit=30):
    b = o.modifiers.new("bevel", "BEVEL")
    b.width = w
    b.segments = seg
    b.limit_method = "ANGLE"
    b.angle_limit = math.radians(limit)
    b.harden_normals = True
    return o


def subsurf(o, lv=2):
    s = o.modifiers.new("sub", "SUBSURF")
    s.levels = lv
    s.render_levels = lv
    return o


def box(x, y, z, top=1.0):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1)
    for v in bm.verts:
        v.co.x *= x
        v.co.y *= y
        v.co.z *= z
        if v.co.z > 0:
            v.co.x *= top
            v.co.y *= top
    return bm


def cyl(r1, r2, depth, seg=32, cap=True):
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=cap, segments=seg, radius1=r1, radius2=r2, depth=depth)
    return bm


def sphere(r, u=32, v=16):
    bm = bmesh.new()
    bmesh.ops.create_uvsphere(bm, u_segments=u, v_segments=v, radius=r)
    return bm


def lathe(profile, seg=48, cap_bottom=True, cap_top=False):
    """profile = [(radius, z)] bottom to top; spun about Z."""
    bm = bmesh.new()
    rings = [[bm.verts.new((r * math.cos(a), r * math.sin(a), z)) for a in (math.tau * i / seg for i in range(seg))]
             for r, z in profile]
    for a, b in zip(rings, rings[1:]):
        for i in range(seg):
            bm.faces.new((a[i], a[(i + 1) % seg], b[(i + 1) % seg], b[i]))
    if cap_bottom:
        bm.faces.new(list(reversed(rings[0])))
    if cap_top:
        bm.faces.new(rings[-1])
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    return bm


def torus(R_, r, seg=48, rs=12):
    bm = bmesh.new()
    rings = [[bm.verts.new(((R_ + r * math.cos(b)) * math.cos(a), (R_ + r * math.cos(b)) * math.sin(a), r * math.sin(b)))
              for b in (math.tau * j / rs for j in range(rs))] for a in (math.tau * i / seg for i in range(seg))]
    for i in range(seg):
        a, b = rings[i], rings[(i + 1) % seg]
        for j in range(rs):
            bm.faces.new((a[j], b[j], b[(j + 1) % rs], a[(j + 1) % rs]))
    return bm


def tube(name, pts, radius, m, res=6):
    cu = bpy.data.curves.new(name, "CURVE")
    cu.dimensions = "3D"
    cu.bevel_depth = radius
    cu.bevel_resolution = res
    cu.use_fill_caps = True
    sp = cu.splines.new("POLY")
    sp.points.add(len(pts) - 1)
    for p, q in zip(sp.points, pts):
        p.co = (*q, 1)
    return link(name, cu, m)


def strut(a, b, r, m, seg=10):
    a, b = Vector(a), Vector(b)
    d = b - a
    return mesh("SM_Strut", cyl(r, r, d.length, seg), m, (a + b) / 2, d.to_track_quat("Z", "Y").to_euler(), sharp=40)


def rock(r, seed, rough=0.32, squash=0.78, cuts=5, sub=4):
    """Faceted rock: multi-octave displaced ico sphere, then flat cleavage planes sliced off (crisp facets)."""
    rnd = random.Random(seed)
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=sub, radius=r)
    off = Vector((seed * 3.1, seed * 1.7, seed * 0.9))
    for v in bm.verts:
        v.co *= 1 + rough * noise.fractal(v.co * (1.6 / r) + off, 0.55, 2.1, 4)
        v.co.z *= squash
    for _ in range(cuts):
        nrm = Vector((rnd.uniform(-1, 1), rnd.uniform(-1, 1), rnd.uniform(-0.3, 1))).normalized()
        bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], plane_co=nrm * r * rnd.uniform(0.55, 0.8),
                               plane_no=nrm, clear_outer=True)
        edges = [e for e in bm.edges if e.is_boundary]
        if edges:
            bmesh.ops.contextual_create(bm, geom=edges)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bmesh.ops.translate(bm, verts=bm.verts, vec=(0, 0, -min(v.co.z for v in bm.verts) - r * 0.55))
    return bm


def crystal(r, h, tip=0.45, sides=6):
    """Hex prism with a pointed termination, base at z=0."""
    bm = bmesh.new()
    lo = [bm.verts.new((r * math.cos(a), r * math.sin(a), 0)) for a in (math.tau * i / sides for i in range(sides))]
    hi = [bm.verts.new((r * math.cos(a), r * math.sin(a), h)) for a in (math.tau * i / sides for i in range(sides))]
    apex = bm.verts.new((0, 0, h + r * tip * 2.2))
    bm.faces.new(list(reversed(lo)))
    for i in range(sides):
        j = (i + 1) % sides
        bm.faces.new((lo[i], lo[j], hi[j], hi[i]))
        bm.faces.new((hi[i], hi[j], apex))
    return bm


def cluster(at, normal, m, n, size, seed, spread=0.5):
    """A spray of crystals rooted at `at`, leaning out along `normal`."""
    rnd = random.Random(seed)
    nrm = Vector(normal).normalized()
    for _ in range(n):
        d = (nrm + Vector((rnd.uniform(-1, 1), rnd.uniform(-1, 1), rnd.uniform(-1, 1))) * spread).normalized()
        s = size * rnd.uniform(0.55, 1.2)
        q = d.to_track_quat("Z", "Y") @ Euler((0, 0, rnd.random() * 3)).to_quaternion()
        mesh("SM_Crystal", crystal(s * 0.3, s * rnd.uniform(0.8, 1.6)), m, Vector(at) - d * s * 0.25, q.to_euler(), sharp=20)


def surface_points(o, n, seed, min_z=0.0):
    """n points on an object's upper surface with their normals (world space; object unrotated, unscaled)."""
    rnd = random.Random(seed)
    polys = [p for p in o.data.polygons if p.normal.z > min_z]
    return [(o.location + p.center, p.normal.copy()) for p in (rnd.choice(polys) for _ in range(n))]


def metaballs(name, balls, res=0.035):
    """Union of spheres as one smooth mesh (botryoidal / bubbly forms)."""
    mb = bpy.data.metaballs.new(name)
    mb.resolution = res
    mb.render_resolution = res
    mb.threshold = 0.6
    for co, r in balls:
        e = mb.elements.new()
        e.co = co
        e.radius = r
    o = bpy.data.objects.new(name, mb)
    bpy.context.scene.collection.objects.link(o)
    bpy.context.view_layer.update()
    me = bpy.data.meshes.new_from_object(o.evaluated_get(bpy.context.evaluated_depsgraph_get()))
    bpy.data.objects.remove(o, do_unlink=True)
    for p in me.polygons:
        p.use_smooth = True
    return me


# ================================================================ ores (fit in a radius of ~0.8)
def hematite(loc):
    """Kidney ore: botryoidal steel-grey bubbles, red-earth streaks, a few red crystals."""
    rnd = random.Random(11)
    balls = [((0, 0, 0), 0.5)] + [((rnd.uniform(-0.45, 0.45), rnd.uniform(-0.4, 0.4), rnd.uniform(-0.05, 0.3)),
                                    rnd.uniform(0.18, 0.32)) for _ in range(22)]
    m = P("MAT_Hematite", (0.2, 0.19, 0.2), 0.75, 0.22)
    tex_ramp(m, "ShaderNodeTexNoise", [(0.45, (0.2, 0.19, 0.2)), (0.62, (0.45, 0.06, 0.04))], "Base Color", 3.5, 5)
    o = link("SM_Hematite", metaballs("hem", balls, 0.05), m, (loc[0], loc[1], loc[2] - 0.2))
    cm = P("MAT_HemCrystal", (1, 0.1, 0.05), 0, 0.1, (1, 0.08, 0.03), 7)
    for k, (p, nrm) in enumerate(surface_points(o, 2, 5, 0.4)):
        cluster(p, nrm, cm, 3, 0.17, 50 + k)


def coal(loc):
    """Anthracite: black glassy facets, embers caught in the cracks."""
    r = mesh("SM_Coal", rock(0.64, 2, 0.28, 0.72, cuts=8), P("MAT_Coal", (0.018, 0.018, 0.022), 0.35, 0.18, coat=0.6),
             loc, sharp=22)
    cm = glow("MAT_Ember", heat_rgb(0.45), 6)
    for p, nrm in surface_points(r, 5, 9, 0.2):
        mesh("SM_Ember", crystal(0.05, 0.06, 0.3), cm, p, nrm.to_track_quat("Z", "Y").to_euler(), sharp=None)


def silica(loc):
    """Quartz sand mound with a clear crystal cluster growing out of it."""
    bm = bmesh.new()
    bmesh.ops.create_grid(bm, x_segments=40, y_segments=40, size=0.75)
    for v in list(bm.verts):
        d = Vector((v.co.x, v.co.y)).length / 0.72
        k = max(abs(v.co.x), abs(v.co.y)) / 0.75          # square grid -> disc, so the rim stays round
        if d > 0:
            v.co.x, v.co.y = v.co.x * k * 0.72 / (d * 0.72), v.co.y * k * 0.72 / (d * 0.72)
        d = k
        v.co.z = 0.42 * max(0, 1 - d) ** 1.4 + 0.025 * noise.noise(v.co * 9)
    sand = P("MAT_Sand", (0.86, 0.8, 0.68), 0, 0.92)
    tex_ramp(sand, "ShaderNodeTexNoise", [(0.4, (0.72, 0.66, 0.55)), (0.6, (0.95, 0.9, 0.8))], "Base Color", 60, 2)
    mesh("SM_Sand", bm, sand, (loc[0], loc[1], loc[2] - 0.45), sharp=None)
    q = P("MAT_Quartz", (0.92, 0.96, 1.0), 0, 0.03, (0.6, 0.8, 1.0), 0.6, trans=1.0, ior=1.54)
    cluster((loc[0] + 0.05, loc[1], loc[2] - 0.12), (0, 0, 1), q, 5, 0.55, 3, 0.45)


def bauxite(loc):
    """Pisolitic ore: ochre-red rock studded with round cream-orange pisoliths."""
    r = mesh("SM_Bauxite", rock(0.56, 4, 0.22), rock_mat("MAT_Bauxite", (0.42, 0.14, 0.06), (0.6, 0.28, 0.12)), loc, sharp=30)
    pm = P("MAT_Pisolith", (0.78, 0.42, 0.18), 0, 0.45, (1, 0.45, 0.15), 0.8)
    rnd = random.Random(14)
    for p, nrm in surface_points(r, 16, 4, -0.2):
        mesh("SM_Pisolith", sphere(rnd.uniform(0.06, 0.11), 16, 8), pm, p, sharp=None)


def chalcopyrite(loc):
    """Brassy metallic rock with peacock tarnish (thin film) and green-violet crystals."""
    m = P("MAT_Chalco", (0.62, 0.5, 0.16), 1.0, 0.28)
    nt = m.node_tree
    tc = nt.nodes.new("ShaderNodeTexCoord")
    n = nt.nodes.new("ShaderNodeTexNoise")
    n.inputs["Scale"].default_value = 3.5
    nt.links.new(tc.outputs["Object"], n.inputs["Vector"])
    film_from(m, n.outputs["Fac"], 0, 900)
    r = mesh("SM_Chalco", rock(0.6, 5, 0.3), m, loc, sharp=25)
    for k, ((p, nrm), col) in enumerate(zip(surface_points(r, 3, 15, 0.3), [(0.2, 1, 0.5), (0.6, 0.3, 1), (0.2, 1, 0.5)])):
        cluster(p, nrm, P(f"MAT_ChalcoCr{k}", col, 0.3, 0.1, col, 5), 3, 0.17, 60 + k)


def rutile(loc):
    """Dark host rock bristling with sprays of thin golden needles."""
    r = mesh("SM_Rutile", rock(0.55, 6, 0.28), rock_mat("MAT_RutHost", (0.07, 0.055, 0.05), (0.14, 0.1, 0.08), (0.35, 0.6)),
             loc, sharp=28)
    nm = P("MAT_Needle", (0.95, 0.65, 0.2), 0.8, 0.2, (1, 0.6, 0.15), 2.5)
    rnd = random.Random(16)
    for p, nrm in surface_points(r, 4, 16, 0.2):
        for _ in range(6):
            d = (nrm + Vector((rnd.uniform(-1, 1), rnd.uniform(-1, 1), rnd.uniform(-0.5, 1))) * 0.45).normalized()
            mesh("SM_Needle", crystal(0.018, rnd.uniform(0.35, 0.65), 0.6), nm, p, d.to_track_quat("Z", "Y").to_euler(), sharp=20)


# ================================================================ products
def iron_oxide(loc, h=0.0):
    """Roasted pellets on a drift of red oxide powder."""
    pm = hot(rock_mat("MAT_FeO_Pellet", (0.36, 0.08, 0.04), (0.5, 0.14, 0.06), (0.6, 0.85)), h)
    pos = [(0, 0, 0.12)] + [(0.33 * math.cos(a), 0.33 * math.sin(a), -0.02) for a in (i / 7 * math.tau for i in range(7))] + \
          [(0.15 * math.cos(a), 0.15 * math.sin(a), 0.32) for a in (i / 3 * math.tau + 0.4 for i in range(3))]
    for i, p in enumerate(pos):
        bm = sphere(0.19, 16, 8)
        for v in bm.verts:
            v.co *= 1 + 0.08 * noise.noise(v.co * 6 + Vector((i, 0, 0)))
        mesh("SM_Pellet", bm, pm, (loc[0] + p[0], loc[1] + p[1], loc[2] - 0.22 + p[2]), sharp=None)
    mesh("SM_Powder", lathe([(0.62, 0), (0.55, 0.04), (0.3, 0.1), (0.0, 0.12)], 48), P("MAT_FeO_Powder", (0.45, 0.1, 0.05), 0, 0.95),
         (loc[0], loc[1], loc[2] - 0.45), sharp=None)


def steel(loc, h=0.0):
    """Structural steel: a short I-beam with blue-grey mill scale."""
    bm = bmesh.new()
    W, H, T, F = 0.55, 0.5, 0.07, 0.09     # flange width, height, web, flange thickness
    prof = [(-W / 2, -H / 2), (W / 2, -H / 2), (W / 2, -H / 2 + F), (T / 2, -H / 2 + F), (T / 2, H / 2 - F), (W / 2, H / 2 - F),
            (W / 2, H / 2), (-W / 2, H / 2), (-W / 2, H / 2 - F), (-T / 2, H / 2 - F), (-T / 2, -H / 2 + F), (-W / 2, -H / 2 + F)]
    L = 1.25
    a = [bm.verts.new((-L / 2, y, z)) for y, z in prof]
    b = [bm.verts.new((L / 2, y, z)) for y, z in prof]
    bm.faces.new(list(reversed(a)))
    bm.faces.new(b)
    for i in range(len(prof)):
        j = (i + 1) % len(prof)
        bm.faces.new((a[i], a[j], b[j], b[i]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    m = P("MAT_Steel", (0.45, 0.48, 0.53), 0.85, 0.38)
    tex_ramp(m, "ShaderNodeTexNoise", [(0.4, (0.36, 0.39, 0.45)), (0.65, (0.55, 0.57, 0.6))], "Base Color", 6, 6)
    tex_ramp(m, "ShaderNodeTexNoise", [(0.35, 0.28), (0.7, 0.55)], "Roughness", 14, 3)
    bevel(mesh("SM_Steel", bm, hot(m, h), (loc[0], loc[1], loc[2] - 0.15), (0, 0, 0.35), sharp=30), 0.012, 2)


def aluminium_ingot(loc, h=0.0):
    """Notched ingot: bright brushed aluminium, ribs across the top."""
    m = hot(P("MAT_Alu", (0.9, 0.91, 0.94), 1.0, 0.22, aniso=0.6), h)
    o = bevel(mesh("SM_Alu", box(1.2, 0.55, 0.3, 0.82), m, (loc[0], loc[1], loc[2] - 0.2), (0, 0, 0.3), sharp=30), 0.03, 3)
    for k in range(4):
        rib = bevel(mesh("SM_AluRib", box(0.09, 0.42, 0.08), m, sharp=30), 0.02, 2)
        rib.parent = o
        rib.location = (-0.36 + k * 0.24, 0, 0.17)


def copper_wire(loc, h=0.0):
    """A real helix of copper wire, three layers deep, on a steel spool lying on its side."""
    cu = hot(P("MAT_Copper", (0.96, 0.5, 0.3), 1.0, 0.2), h)
    fl = P("MAT_Spool", (0.18, 0.18, 0.2), 0.8, 0.35)
    x0, y0, z0 = loc
    for layer, R_ in enumerate((0.3, 0.36, 0.42)):
        pts = []
        n = 9 * 14
        for i in range(n + 1):
            t = i / n
            a = t * 9 * math.tau
            x = -0.32 + t * 0.64 if layer % 2 == 0 else 0.32 - t * 0.64
            pts.append((x0 + x, y0 + R_ * math.cos(a), z0 + R_ * math.sin(a)))
        tube("SM_Wire", pts, 0.034, cu, 2)
    for s in (-0.38, 0.38):
        bm = lathe([(0.12, -0.03), (0.56, -0.03), (0.58, 0.0), (0.56, 0.03), (0.12, 0.03)], 48, False, False)
        bevel(mesh("SM_Flange", bm, fl, (x0 + s, y0, z0), (0, math.pi / 2, 0), sharp=40), 0.01, 2)
    mesh("SM_Hub", cyl(0.26, 0.26, 0.76, 32), fl, (x0, y0, z0), (0, math.pi / 2, 0), sharp=40)
    mesh("SM_Bore", cyl(0.1, 0.1, 0.8, 24), P("MAT_Bore", (0.02, 0.02, 0.02), 0, 0.9), (x0, y0, z0), (0, math.pi / 2, 0))


def carbon_fiber(loc, h=0.0):
    """A roll of carbon-fibre cloth with a twill weave, its end flap hanging toward the camera."""
    m = P("MAT_CarbonFiber", (0.03, 0.03, 0.035), 0.2, 0.25, coat=1.0)
    nt = m.node_tree
    tc = nt.nodes.new("ShaderNodeTexCoord")
    wx = nt.nodes.new("ShaderNodeTexWave")
    wx.bands_direction = "X"
    wy = nt.nodes.new("ShaderNodeTexWave")
    wy.bands_direction = "Y"
    ch = nt.nodes.new("ShaderNodeTexChecker")
    for t in (wx, wy, ch):
        t.inputs["Scale"].default_value = 18
        nt.links.new(tc.outputs["UV"], t.inputs["Vector"])
    mix = nt.nodes.new("ShaderNodeMix")
    mix.data_type = "FLOAT"
    nt.links.new(ch.outputs["Fac"], mix.inputs["Factor"])
    nt.links.new(wx.outputs["Fac"], mix.inputs[2])
    nt.links.new(wy.outputs["Fac"], mix.inputs[3])
    r = nt.nodes.new("ShaderNodeValToRGB")
    r.color_ramp.elements[0].color = (0.01, 0.01, 0.012, 1)
    r.color_ramp.elements[1].color = (0.16, 0.16, 0.18, 1)
    nt.links.new(mix.outputs[0], r.inputs["Fac"])
    nt.links.new(r.outputs["Color"], _p(m).inputs["Base Color"])
    hot(m, h)
    bm = bmesh.new()
    W, seg = 1.15, 96
    rows = []
    for i in range(seg + 1):                               # three wraps of cloth, spiralling out
        a = i / seg * 3 * math.tau
        rr = 0.12 + i / seg * 0.2
        rows.append((rr * math.cos(a), rr * math.sin(a)))
    ey, ez = rows[-1]
    rows += [(ey - 0.03 * k, ez - 0.08 * k) for k in range(1, 9)]   # the flap hangs down the front
    left = [bm.verts.new((-W / 2, yy, zz)) for yy, zz in rows]
    right = [bm.verts.new((W / 2, yy, zz)) for yy, zz in rows]
    uv = bm.loops.layers.uv.new()
    for i in range(len(rows) - 1):
        f = bm.faces.new((left[i], right[i], right[i + 1], left[i + 1]))
        for lp, (u, v) in zip(f.loops, [(0, i), (6, i), (6, i + 1), (0, i + 1)]):
            lp[uv].uv = (u, v / 8)
    o = mesh("SM_CarbonRoll", bm, m, (loc[0], loc[1], loc[2] + 0.0), (0, 0, 0.3), sharp=None)
    o.modifiers.new("thick", "SOLIDIFY").thickness = 0.02
    mesh("SM_RollCore", cyl(0.1, 0.1, W + 0.12, 24), P("MAT_Core", (0.6, 0.5, 0.35), 0, 0.7), o.location, (0, math.pi / 2, 0.3))


def titanium_alloy(loc, h=0.0):
    """A turbine fan blade, twisted and cambered, anodised blue-violet-gold (thin film)."""
    bm = bmesh.new()
    nu, nv = 24, 8
    grid = []
    for i in range(nu + 1):
        u = i / nu
        L = -0.65 + u * 1.3
        chord = 0.38 - 0.12 * u
        tw = math.radians(-35 + 55 * u)
        row = []
        for j in range(nv + 1):
            v = j / nv - 0.5
            yy0, zz0 = v * chord * 2, 0.08 * (1 - (2 * v) ** 2)
            row.append(bm.verts.new((L, yy0 * math.cos(tw) - zz0 * math.sin(tw), yy0 * math.sin(tw) + zz0 * math.cos(tw))))
        grid.append(row)
    for i in range(nu):
        for j in range(nv):
            bm.faces.new((grid[i][j], grid[i + 1][j], grid[i + 1][j + 1], grid[i][j + 1]))
    m = P("MAT_Titanium", (0.55, 0.55, 0.6), 1.0, 0.22, film=420)
    nt = m.node_tree
    tc = nt.nodes.new("ShaderNodeTexCoord")
    g = nt.nodes.new("ShaderNodeTexGradient")
    nt.links.new(tc.outputs["Object"], g.inputs["Vector"])
    film_from(m, g.outputs["Fac"], 260, 620)
    hot(m, h)
    o = mesh("SM_Blade", bm, m, (loc[0] + 0.05, loc[1], loc[2] + 0.02), (0.15, 0, 0.4), sharp=None)
    o.modifiers.new("thick", "SOLIDIFY").thickness = 0.04
    subsurf(o, 1)
    root = bevel(mesh("SM_BladeRoot", box(0.18, 0.3, 0.16, 0.8), m, sharp=30), 0.02, 2)
    root.parent = o
    root.location = (-0.72, 0, 0)


def semiconductor_wafer(loc, h=0.0):
    """A silicon wafer with a flat, its dies catching thin-film rainbows."""
    bm = cyl(0.68, 0.68, 0.035, 96)
    for v in bm.verts:
        v.co.y = max(v.co.y, -0.6)                        # the orientation flat
    m = P("MAT_Wafer", (0.62, 0.64, 0.7), 1.0, 0.08)
    nt = m.node_tree
    tc = nt.nodes.new("ShaderNodeTexCoord")
    br = nt.nodes.new("ShaderNodeTexBrick")
    br.offset = 0
    br.inputs["Scale"].default_value = 14
    br.inputs["Mortar Size"].default_value = 0.04
    br.inputs["Brick Width"].default_value = 0.5
    br.inputs["Row Height"].default_value = 0.5
    nt.links.new(tc.outputs["Object"], br.inputs["Vector"])
    n = nt.nodes.new("ShaderNodeTexNoise")
    n.inputs["Scale"].default_value = 2.5
    nt.links.new(tc.outputs["Object"], n.inputs["Vector"])
    film_from(m, _mul(nt, br.outputs["Fac"], n.outputs["Fac"]), 0, 900)
    hot(m, h)
    mesh("SM_Wafer", bm, m, loc, (0.75, 0, 0.25), sharp=45)


def aerogel(loc, h=0.0):
    """Frozen blue smoke: a soft-edged block of volume scatter with a faint glassy skin."""
    m = bpy.data.materials.new("MAT_Aerogel")
    m.use_nodes = True
    nt = m.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    gl = nt.nodes.new("ShaderNodeBsdfGlossy")
    gl.inputs["Roughness"].default_value = 0.15
    tr = nt.nodes.new("ShaderNodeBsdfTransparent")
    fr = nt.nodes.new("ShaderNodeFresnel")
    fr.inputs["IOR"].default_value = 1.05
    mx = nt.nodes.new("ShaderNodeMixShader")
    nt.links.new(fr.outputs[0], mx.inputs[0])
    nt.links.new(tr.outputs[0], mx.inputs[1])
    nt.links.new(gl.outputs[0], mx.inputs[2])
    nt.links.new(mx.outputs[0], out.inputs["Surface"])
    vs = nt.nodes.new("ShaderNodeVolumePrincipled")
    vs.inputs["Color"].default_value = (0.7, 0.85, 1.0, 1)
    vs.inputs["Density"].default_value = 2.2
    vs.inputs["Anisotropy"].default_value = 0.3
    if "Emission Strength" in vs.inputs:
        vs.inputs["Emission Strength"].default_value = 0.15
        vs.inputs["Emission Color"].default_value = (0.4, 0.65, 1.0, 1)
    nt.links.new(vs.outputs[0], out.inputs["Volume"])
    bevel(mesh("SM_Aerogel", box(0.95, 0.8, 0.7), m, loc, (0, 0, 0.4), sharp=None), 0.14, 4, 60)


def superconductor(loc, h=0.0):
    """A frosted ceramic puck with a magnet floating above it, wrapped in glowing field lines."""
    x, y, z = loc
    mesh("SM_Puck", lathe([(0.001, 0), (0.58, 0), (0.6, 0.03), (0.6, 0.2), (0.57, 0.23), (0.001, 0.23)], 64, False, False),
         P("MAT_YBCO", (0.05, 0.05, 0.065), 0.5, 0.3), (x, y, z - 0.42), sharp=40)
    mesh("SM_Frost", torus(0.58, 0.035, 64, 10), P("MAT_Frost", (0.75, 0.88, 1.0), 0, 0.6, (0.4, 0.75, 1), 1.0),
         (x, y, z - 0.19), sharp=None)
    bevel(mesh("SM_Magnet", box(0.42, 0.42, 0.16), P("MAT_Magnet", (0.72, 0.72, 0.76), 1.0, 0.18), (x, y, z + 0.22),
               (0, 0, 0.5), sharp=30), 0.03, 3)
    fm = glow("MAT_Field", (0.35, 0.8, 1.0), 5)
    for k in range(6):
        a = k / 6 * math.tau
        pts = []
        for i in range(41):
            t = i / 40 * math.pi
            rr = 0.25 + 0.42 * math.sin(t)
            pts.append((x + rr * math.cos(a), y + rr * math.sin(a), z + 0.14 + 0.42 * math.cos(t)))
        tube("SM_FieldLine", pts, 0.012, fm, 3)


def metamaterial(loc, h=0.0):
    """An octet-truss lattice, struts in iridescent thin film, a cyan light trapped in the core."""
    m = P("MAT_Meta", (0.6, 0.55, 0.75), 1.0, 0.15, (0.45, 0.3, 1.0), 0.6, film=500)
    nodes = [Vector((i, j, k)) * 0.34 for i in (-1, 0, 1) for j in (-1, 0, 1) for k in (-1, 0, 1)]
    root = bpy.data.objects.new("SM_Meta", None)
    bpy.context.scene.collection.objects.link(root)
    root.location = loc
    root.rotation_euler = (0.5, 0.35, 0.6)
    for ai, a in enumerate(nodes):
        for bi, b in enumerate(nodes):
            d = (a - b).length / 0.34
            if ai < bi and (abs(d - 1) < 0.01 or abs(d - math.sqrt(2)) < 0.01):
                strut(a, b, 0.017, m, 6).parent = root
    for n in nodes:
        mesh("SM_MetaNode", sphere(0.04, 10, 6), m, n, sharp=None).parent = root
    mesh("SM_MetaCore", sphere(0.15, 32, 16), glow("MAT_MetaCore", (0.25, 0.95, 1.0), 9), sharp=None).parent = root


def pig_iron(loc, h=0.0):
    """Pig iron (owner ask 2026-12-09): two sand-cast pigs, rough dark grey iron with a rusty bloom. Each pig is a row of
    rounded lumps joined low down (the notches where it is broken up); one lies across the other. Leaves the Blast Furnace
    hot (heat-masked)."""
    m = rock_mat("MAT_PigIron", (0.17, 0.175, 0.185), (0.31, 0.3, 0.3), (0.75, 0.95), metal=0.5, scale=16)
    m = hot(m, h)
    for dx, dy, dz, yaw in ((0.0, 0.08, -0.34, 0.12), (0.02, -0.06, -0.13, -0.5)):
        base = bevel(mesh("SM_PigWeb", box(1.0, 0.24, 0.08), m, (loc[0] + dx, loc[1] + dy, loc[2] + dz - 0.06), (0, 0, yaw), sharp=30), 0.02, 2)
        for n in range(4):                      # the lumps
            lump = bevel(mesh("SM_PigLump", box(0.22, 0.28, 0.2, 0.82), m, sharp=30), 0.022, 1)
            lump.parent = base
            lump.location = (-0.375 + n * 0.25, 0, 0.1)


def alumina(loc, h=0.0):
    """Alumina (owner ask 2026-12-09): a heap of fine white aluminium oxide powder, a few glinting granules on top."""
    bm = lathe([(0.62, 0), (0.56, 0.05), (0.38, 0.2), (0.16, 0.34), (0.0, 0.38)], 48)
    for v in bm.verts:
        v.co.z += 0.03 * noise.noise(v.co * 5)
    mesh("SM_Alumina", bm, rock_mat("MAT_Al2O3", (0.86, 0.86, 0.84), (0.95, 0.95, 0.93), (0.85, 0.98), scale=12),
         (loc[0], loc[1], loc[2] - 0.42), sharp=None)
    gm = P("MAT_Al2O3Grain", (0.97, 0.97, 1.0), 0.0, 0.08, coat=1.0)
    for i in range(7):
        a = i / 7 * math.tau + 0.3
        r = 0.12 + 0.2 * ((i * 37) % 10) / 10
        mesh("SM_Grain", sphere(0.035, 8, 4), gm,
             (loc[0] + r * math.cos(a), loc[1] + r * math.sin(a), loc[2] - 0.42 + 0.36 - 0.5 * r), sharp=None)


ITEMS = [("Hematite", hematite), ("Coal", coal), ("Silica", silica), ("Bauxite", bauxite),
         ("Chalcopyrite", chalcopyrite), ("Rutile", rutile), ("Iron Oxide", iron_oxide), ("Steel", steel),
         ("Aluminium Ingot", aluminium_ingot), ("Copper Wire", copper_wire), ("Carbon Fiber", carbon_fiber),
         ("Titanium Alloy", titanium_alloy), ("Semiconductor Wafer", semiconductor_wafer), ("Aerogel", aerogel),
         ("Superconductor", superconductor), ("Metamaterial", metamaterial),
         ("Pig Iron", pig_iron), ("Alumina", alumina)]   # crew-world intermediates (owner ask 2026-12-09)


def floor(size=80, z=-0.85):
    mesh("SM_Floor", box(size, size, 0.1), rock_mat("MAT_Floor", TILE, (0.24, 0.165, 0.12), (0.8, 0.95), scale=0.6),
         (0, 0, z), sharp=None)


def sheet_items():
    reset()
    engine(96)
    sx, sy = 2.9, 3.0
    for k, (name, fn) in enumerate(ITEMS):
        x, y = (k % 4 - 1.5) * sx, -(k // 4 - 1.5) * sy
        fn((x, y, 0))
        label(name, (x, y - 1.15, -0.8), 0.26)
    floor()
    lights((0, 0, 0), 12)
    camera((0, -0.5, -0.3), 12.2, (1500, 1500))
    render("items.png")


def sheet_cooling():
    reset()
    engine(64)
    rows = [("Steel", steel), ("Aluminium", aluminium_ingot), ("Copper Wire", copper_wire), ("Titanium", titanium_alloy)]
    heats = [1.0, 0.7, 0.45, 0.2, 0.0]
    belt = P("MAT_Belt", (0.06, 0.055, 0.055), 0.5, 0.6)
    for r_, (name, fn) in enumerate(rows):
        y = -(r_ - 1.5) * 2.4
        bevel(mesh("SM_Belt", box(13, 1.5, 0.12), belt, (1.0, y, -0.5), sharp=30), 0.03, 2)
        label(name, (-6.4, y, -0.3), 0.32)
        for c, h in enumerate(heats):
            fn(((c - 2) * 2.4 + 1.2, y, 0), h)
    floor(80, -0.62)
    for c, t in enumerate(["leaves the forge", "", "", "", "cooled"]):
        if t:
            label(t, ((c - 2) * 2.4 + 1.2, -4.8, -0.4), 0.3)
    lights((0, 0, 0), 12)
    camera((0.3, -0.4, 0), 14.5, (1700, 1250))
    render("cooling.png")


# ================================================================ buildings (a tile is 4 x 4)
def tile(loc, seam=None):
    global PIECE
    keep, PIECE = PIECE, "tile"
    _tile(loc, seam)
    PIECE = keep


def _tile(loc, seam=None):
    m = seam_ground(f"MAT_Seam_{loc[0]}", seam) if seam else rock_mat("MAT_Tile", TILE, (0.24, 0.165, 0.12), (0.8, 0.95), scale=1)
    bm = box(3.9, 3.9, 0.25)
    bmesh.ops.subdivide_edges(bm, edges=bm.edges[:], cuts=12, use_grid_fill=True)
    for v in bm.verts:
        if v.co.z > 0:
            v.co.z += 0.05 * noise.noise(v.co * 1.4 + Vector(loc))
    bevel(mesh("SM_Tile", bm, m, (loc[0], loc[1], -0.125), sharp=50), 0.04, 2)


def forge_crucible(loc):
    """Forge A: an octagonal iron furnace with a crusted molten pool; a lathed crucible on a yoke pours into moulds."""
    global PIECE
    x, y, _ = loc
    tile(loc)
    PIECE = "body"
    iron = rock_mat("MAT_CastIron", IRON, (0.18, 0.16, 0.15), (0.35, 0.65), metal=0.8, scale=3)
    bolt = P("MAT_Bolt", (0.35, 0.33, 0.3), 1.0, 0.35)
    c = Vector((x - 0.3, y + 0.45, 0))
    body = lathe([(1.25, 0), (1.25, 0.15), (1.15, 0.2), (1.15, 1.25), (1.25, 1.3), (1.25, 1.45), (1.0, 1.45), (1.0, 1.2)], 8)
    bevel(mesh("SM_ForgeBody", body, iron, c, (0, 0, math.pi / 8), sharp=30), 0.04, 3)
    for zb in (0.45, 0.9):
        mesh("SM_Band", torus(1.2, 0.05, 8, 8), iron, (c.x, c.y, zb), (0, 0, math.pi / 8), sharp=20)
    for a in (i / 16 * math.tau for i in range(16)):
        mesh("SM_Bolt", cyl(0.045, 0.035, 0.05, 6), bolt, (c.x + 1.22 * math.cos(a), c.y + 1.22 * math.sin(a), 0.45),
             Vector((math.cos(a), math.sin(a), 0)).to_track_quat("Z", "Y").to_euler(), sharp=30)
    mesh("SM_Lining", lathe([(1.0, 1.2), (0.92, 1.2), (0.92, 1.42)], 32, False, False), brick("MAT_Firebrick", scale=9), c, sharp=40)
    mesh("SM_Pool", cyl(0.93, 0.93, 0.04, 48), molten("MAT_Pool", 0.85, 5, 5), (c.x, c.y, 1.33), sharp=None)
    mesh("SM_Door", box(0.9, 0.12, 0.55), iron, (c.x, c.y - 1.15, 0.55), sharp=30)
    mesh("SM_DoorGlow", box(0.7, 0.04, 0.12), glow("MAT_DoorGlow", heat_rgb(0.7), 6), (c.x, c.y - 1.22, 0.65))
    mesh("SM_Flue", cyl(0.22, 0.18, 1.6, 24, False), iron, (c.x + 0.6, c.y + 0.75, 2.1), sharp=40)
    mesh("SM_FlueGlow", cyl(0.17, 0.17, 0.03, 24), glow("MAT_FlueGlow", heat_rgb(0.5), 4), (c.x + 0.6, c.y + 0.75, 2.88))
    # yoke + crucible, tipped toward the moulds
    yk = Vector((x + 1.15, y - 0.65, 0))
    for s in (-0.55, 0.55):
        bevel(mesh("SM_YokePost", box(0.14, 0.14, 1.9), iron, (yk.x + s, yk.y, 0.95), sharp=30), 0.02, 2)
    mesh("SM_Axle", cyl(0.06, 0.06, 1.3, 16), bolt, (yk.x, yk.y, 1.75), (0, math.pi / 2, 0))
    PIECE = "crucible"
    cru = lathe([(0.001, -0.45), (0.3, -0.45), (0.42, -0.2), (0.46, 0.25), (0.5, 0.32), (0.44, 0.32), (0.4, 0.22), (0.36, -0.15),
                 (0.001, -0.35)], 48, False, False)
    for v in cru.verts:                                   # a pour spout on one side
        if v.co.z > 0.2 and v.co.y < -0.3:
            v.co.y -= 0.12
            v.co.z += 0.05
    crucible = mesh("SM_Crucible", cru, P("MAT_Graphite", (0.14, 0.13, 0.13), 0.2, 0.55), (yk.x, yk.y, 1.75),
                    (math.radians(CRUCIBLE_TILT), 0, 0), sharp=40)
    melt = mesh("SM_CrucibleMelt", cyl(0.36, 0.36, 0.02, 32), molten("MAT_CruMelt", 0.95, 6, 9), sharp=None)
    melt.parent = crucible
    melt.location = (0, 0, 0.18)
    PIECE = "pour"
    sp = Vector((yk.x, yk.y - 0.62, 1.92))
    tgt = Vector((yk.x - 0.1, yk.y - 1.0, 0.32))
    pts = [(sp.x + (tgt.x - sp.x) * t, sp.y + (tgt.y - sp.y) * t ** 0.5, sp.z + (tgt.z - sp.z) * t * t) for t in (i / 16 for i in range(17))]
    tube("SM_Pour", pts, 0.045, glow("MAT_Pour", heat_rgb(0.95), 9), 4)
    PIECE = "body"
    bevel(mesh("SM_Tray", box(2.1, 0.75, 0.22), iron, (x + 0.2, y - 1.6, 0.11), sharp=30), 0.03, 2)
    for k, hh in enumerate([0.95, 0.45, 0.0]):
        PIECE = f"ingot{k}"
        mm = hot(P(f"MAT_MouldIngot{k}", (0.45, 0.48, 0.53), 0.85, 0.35), hh)
        bevel(mesh("SM_MouldIngot", box(0.55, 0.4, 0.08, 0.85), mm, (x + 0.85 - k * 0.65, y - 1.6, 0.25), sharp=30), 0.02, 2)
    PIECE = "pour"
    rnd = random.Random(11)
    sm = glow("MAT_Spark", heat_rgb(1.0), 12)
    for _ in range(26):
        p = Vector((tgt.x + rnd.uniform(-0.5, 0.5), tgt.y + rnd.uniform(-0.4, 0.3), 0.35 + rnd.random() * 0.9))
        d = Vector((rnd.uniform(-1, 1), rnd.uniform(-1, 1), rnd.uniform(0.3, 1))).normalized()
        strut(p, p + d * rnd.uniform(0.06, 0.16), 0.008, sm, 4)


def forge_blast(loc):
    """Forge B: a brick blast furnace in steel bands; bustle pipe, tuyeres, gas uptakes, tap runner into a torpedo ladle."""
    x, y, _ = loc
    tile(loc)
    c = Vector((x - 0.2, y + 0.5, 0))
    iron = rock_mat("MAT_BFIron", IRON, (0.2, 0.17, 0.15), (0.35, 0.6), metal=0.8, scale=3)
    shell = lathe([(1.05, 0), (1.05, 0.5), (1.25, 1.1), (1.25, 1.35), (0.95, 2.6), (0.7, 2.9), (0.7, 3.05)], 48)
    mesh("SM_BFShell", shell, brick("MAT_BFBrick", scale=7), c, sharp=50)
    for zb in (0.25, 0.75, 1.2, 1.75, 2.3):
        rr = 1.07 if zb < 0.5 else (1.27 if zb < 1.4 else 1.25 - (zb - 1.35) * 0.24)
        mesh("SM_BFBand", torus(rr, 0.045, 48, 8), iron, (c.x, c.y, zb), sharp=None)
    mesh("SM_Bustle", torus(1.5, 0.12, 48, 12), iron, (c.x, c.y, 1.25), sharp=None)
    tg = glow("MAT_Tuyere", heat_rgb(0.85), 8)
    for k in range(10):
        a = k / 10 * math.tau
        top = Vector((c.x + 1.5 * math.cos(a), c.y + 1.5 * math.sin(a), 1.2))
        nose = Vector((c.x + 1.1 * math.cos(a), c.y + 1.1 * math.sin(a), 0.62))
        strut(top, nose, 0.05, iron, 12)
        mesh("SM_TuyereEye", sphere(0.06, 16, 8), tg, nose, sharp=None)
    mesh("SM_Throat", cyl(0.68, 0.68, 0.04, 40), molten("MAT_Throat", 0.6, 3, 4), (c.x, c.y, 3.0), sharp=None)
    for s in (-1, 1):
        pts = [(c.x + s * 0.45, c.y, 3.0), (c.x + s * 0.5, c.y, 3.5), (c.x + s * 0.75, c.y - 0.1, 3.75),
               (c.x + s * 1.2, c.y - 0.3, 3.7), (c.x + s * 1.55, c.y - 0.4, 3.2), (c.x + s * 1.65, c.y - 0.45, 2.2)]
        tube("SM_Uptake", pts, 0.13, iron, 6)
    for s in (-0.25, 0.25):                               # skip hoist rails from the ground to the throat
        strut((x + 1.75, y + 1.7 + s, 0.0), (c.x + 0.55, c.y + s, 3.05), 0.04, iron, 8)
    mesh("SM_TapHole", sphere(0.12, 16, 8), glow("MAT_Tap", heat_rgb(0.95), 9), (c.x, c.y - 1.05, 0.25), sharp=None)
    runner = [(c.x, c.y - 1.1, 0.12), (c.x + 0.1, c.y - 1.5, 0.08), (c.x + 0.35, c.y - 1.85, 0.06), (c.x + 0.8, c.y - 2.0, 0.06)]
    tube("SM_RunnerBed", runner, 0.1, iron, 4)
    tube("SM_RunnerMelt", [(p[0], p[1], p[2] + 0.06) for p in runner], 0.065, molten("MAT_Runner", 0.9, 5, 12), 4)
    lad = lathe([(0.001, -0.75), (0.25, -0.72), (0.38, -0.5), (0.42, 0.0), (0.38, 0.5), (0.25, 0.72), (0.001, 0.75)], 32, False, False)
    mesh("SM_Torpedo", lad, P("MAT_Ladle", (0.2, 0.19, 0.18), 0.7, 0.45), (c.x + 1.35, c.y - 2.05, 0.55), (0, math.pi / 2, 0),
         sharp=60)
    mesh("SM_LadleMouth", cyl(0.17, 0.17, 0.08, 24), molten("MAT_LadleMelt", 0.9, 5, 10), (c.x + 1.15, c.y - 2.05, 0.98))
    for s in (-0.5, 0.5):
        for t in (-0.2, 0.2):
            mesh("SM_Wheel", cyl(0.14, 0.14, 0.06, 20), iron, (c.x + 1.35 + s, c.y - 2.05 + t, 0.14), (math.pi / 2, 0, 0))


def harvester_drill(loc, seam):
    """Harvester A: a yellow lattice derrick, finned motor and gearbox, an auger with a carbide tip in a glowing seam."""
    global PIECE
    x, y, _ = loc
    tile(loc, seam)
    PIECE = "body"
    paint = P("MAT_Paint", PAINT, 0.3, 0.38, coat=0.4)
    iron = P("MAT_DrillIron", (0.22, 0.21, 0.2), 0.9, 0.35)
    top = 2.9
    legs = [(x + 1.35 * math.cos(a), y + 1.35 * math.sin(a)) for a in (math.radians(45 + 90 * k) for k in range(4))]
    head = [(x + 0.38 * math.cos(a), y + 0.38 * math.sin(a)) for a in (math.radians(45 + 90 * k) for k in range(4))]

    def ring_at(z):
        t = z / top
        return [(lx + (hx - lx) * t, ly + (hy - ly) * t, z) for (lx, ly), (hx, hy) in zip(legs, head)]

    for (lx, ly), (hx, hy) in zip(legs, head):
        strut((lx, ly, 0), (hx, hy, top), 0.06, paint, 12)
    levels = [0.8, 1.6, 2.3, top]
    for lvl, nxt in zip(levels, levels[1:] + [None]):
        ring = ring_at(lvl)
        for i in range(4):
            strut(ring[i], ring[(i + 1) % 4], 0.03, paint, 8)
            if nxt:
                strut(ring[i], ring_at(nxt)[(i + 1) % 4], 0.022, paint, 6)
    bevel(mesh("SM_Gearbox", box(0.9, 0.9, 0.35), paint, (x, y, top + 0.15), sharp=30), 0.04, 3)
    mesh("SM_Motor", cyl(0.3, 0.3, 0.8, 32), iron, (x + 0.1, y, top + 0.55), (0, math.pi / 2, 0), sharp=40)
    for k in range(9):
        mesh("SM_Fin", cyl(0.36, 0.36, 0.025, 32), iron, (x - 0.25 + k * 0.08, y, top + 0.55), (0, math.pi / 2, 0), sharp=40)
    tube("SM_Hose", [(x + 0.5, y, top + 0.55), (x + 0.8, y - 0.2, top + 0.2), (x + 0.9, y - 0.5, 1.6), (x + 1.1, y - 0.8, 0.3),
                     (x + 1.3, y - 1.1, 0.05)], 0.04, P("MAT_Hose", (0.03, 0.03, 0.03), 0, 0.6), 4)
    mesh("SM_Kelly", cyl(0.07, 0.07, top - 1.2, 6), iron, (x, y, 1.2 + (top - 1.2) / 2), sharp=30)
    PIECE = "auger"
    bm = bmesh.new()
    n = 140
    inner, outer = [], []
    for i in range(n + 1):
        t = i / n
        a = t * 3.5 * math.tau
        z = 0.15 + t * 1.15
        ro = 0.42 * (0.6 + 0.4 * min(1, t * 4))
        inner.append(bm.verts.new((0.09 * math.cos(a), 0.09 * math.sin(a), z)))
        outer.append(bm.verts.new((ro * math.cos(a), ro * math.sin(a), z)))
    for i in range(n):
        bm.faces.new((inner[i], outer[i], outer[i + 1], inner[i + 1]))
    flight = mesh("SM_Flight", bm, P("MAT_Flight", (0.65, 0.66, 0.68), 1.0, 0.22), (x, y, 0), sharp=None)
    flight.modifiers.new("thick", "SOLIDIFY").thickness = 0.035
    mesh("SM_Shaft", cyl(0.09, 0.09, 1.2, 24), iron, (x, y, 0.75), sharp=40)
    mesh("SM_Tip", cyl(0.001, 0.12, 0.3, 6), P("MAT_Carbide", (0.3, 0.3, 0.33), 1.0, 0.3), (x, y, 0.02), sharp=30)
    PIECE = "hole"
    mesh("SM_Hole", cyl(0.55, 0.62, 0.06, 40), molten("MAT_HoleGlow", 0.7, 3, 7), (x, y, 0.0), sharp=None)
    PIECE = "chunks"
    ore = P("MAT_Chunk", (0.12, 0.08, 0.08), 0.5, 0.5)
    cm = P("MAT_ChunkCr", seam, 0, 0.1, seam, 6)
    rnd = random.Random(12)
    for i in range(7):
        a = rnd.random() * math.tau
        d = rnd.uniform(0.7, 1.1)
        r = mesh("SM_Chunk", rock(0.17, 40 + i, 0.3, cuts=3, sub=3), ore, (x + d * math.cos(a), y + d * math.sin(a), 0.12), sharp=28)
        cluster(r.location + Vector((0, 0, 0.08)), (0, 0, 1), cm, 2, 0.08, 300 + i)
    PIECE = "body"


def seam_rock(loc, seed, col):
    """The rock that sits on an ore seam in the game: faceted, crystals in the ore's colour (tinted in the game)."""
    r = mesh("SM_SeamRock", rock(0.5, 60 + seed, 0.3, cuts=4, sub=4),
             rock_mat(f"MAT_SR{seed}", (0.12, 0.09, 0.08), (0.2, 0.14, 0.1)), loc, sharp=28)
    cm = P(f"MAT_SeamCr{seed}", col, 0, 0.1, col, 6)
    for j, (p, nrm) in enumerate(surface_points(r, 3, 90 + seed, 0.2)):
        cluster(p, nrm, cm, 3, 0.16, 900 + seed * 10 + j)


def harvester_wheel(loc, seam):
    """Harvester B: a tracked bucket-wheel excavator; the wheel bites an ore outcrop and a boom conveyor carries the ore."""
    x, y, _ = loc
    tile(loc, seam)
    paint = P("MAT_Paint2", PAINT, 0.3, 0.38, coat=0.4)
    iron = P("MAT_WheelIron", (0.2, 0.19, 0.18), 0.9, 0.35)
    out = mesh("SM_Outcrop", rock(1.05, 9, 0.3, 0.7, cuts=6), rock_mat("MAT_Outcrop", (0.12, 0.09, 0.08), (0.2, 0.14, 0.11)),
               (x + 0.95, y + 0.95, 0.45), sharp=28)
    cm = P("MAT_OutcropCr", seam, 0, 0.1, seam, 6)
    for k, (p, nrm) in enumerate(surface_points(out, 5, 21, 0.1)):
        cluster(p, nrm, cm, 3, 0.18, 700 + k)
    base = Vector((x - 0.85, y - 0.85, 0))
    for s in (-0.45, 0.45):
        bevel(mesh("SM_Track", box(1.5, 0.35, 0.32), iron, (base.x, base.y + s, 0.16), sharp=30), 0.1, 3)
        for k in range(12):
            mesh("SM_Tread", box(0.05, 0.37, 0.04), iron, (base.x - 0.7 + k * 0.127, base.y + s, 0.33))
    mesh("SM_Turntable", cyl(0.6, 0.6, 0.14, 40), iron, (base.x, base.y, 0.4), sharp=40)
    bevel(mesh("SM_House", box(1.0, 0.8, 0.55), paint, (base.x - 0.1, base.y, 0.75), (0, 0, math.radians(45)), sharp=30), 0.05, 3)
    mesh("SM_Window", box(0.4, 0.02, 0.18), P("MAT_Window", (0.1, 0.15, 0.2), 0, 0.05, (1.0, 0.7, 0.35), 1.5),
         (base.x + 0.12, base.y - 0.32, 0.88), (0, 0, math.radians(45)))
    hub = Vector((x + 0.45, y + 0.45, 1.35))
    a0 = Vector((base.x + 0.2, base.y + 0.2, 1.0))
    side = Vector((-0.7071, 0.7071, 0)) * 0.18
    low = Vector((0, 0, -0.28))
    for s in (-1, 1):
        strut(a0 + side * s, hub + side * s, 0.045, paint, 10)
        strut(a0 + side * s + low, hub + side * s + low, 0.035, paint, 10)
    for k in range(6):
        p = a0 + (hub - a0) * ((k + 0.5) / 6)
        strut(p + side, p - side + low, 0.02, paint, 6)
    belt = mesh("SM_BoomBelt", box(0.24, (hub - a0).length, 0.03), P("MAT_Rubber", (0.04, 0.04, 0.04), 0, 0.8),
                (a0 + hub) / 2 + Vector((0, 0, 0.06)), sharp=None)
    belt.rotation_euler = (hub - a0).to_track_quat("Y", "Z").to_euler()
    for k in range(4):
        p = a0 + (hub - a0) * (0.2 + k * 0.2) + Vector((0, 0, 0.14))
        mesh("SM_BeltOre", rock(0.08, 80 + k, 0.3, cuts=2, sub=2), P("MAT_BOre", (0.14, 0.09, 0.08), 0.4, 0.5), p, sharp=28)
    cw = base + Vector((-0.75, -0.75, 1.0))
    strut(a0, cw, 0.04, paint, 8)
    bevel(mesh("SM_Counterweight", box(0.5, 0.5, 0.45), iron, cw, (0, 0, math.radians(45)), sharp=30), 0.04, 2)
    wheel_rot = Euler((math.pi / 2, 0, math.radians(45)))
    wq = wheel_rot.to_quaternion()
    mesh("SM_Rim", torus(0.78, 0.05, 64, 10), iron, hub, wheel_rot, sharp=None)
    mesh("SM_Rim2", torus(0.55, 0.04, 64, 10), iron, hub, wheel_rot, sharp=None)
    for k in range(8):
        a = k / 8 * math.tau
        strut(hub, hub + wq @ Vector((0.78 * math.cos(a), 0.78 * math.sin(a), 0)), 0.025, iron, 6)
    bkt = P("MAT_Bucket", (0.28, 0.27, 0.26), 0.9, 0.4)
    teeth = P("MAT_Teeth", (0.55, 0.55, 0.58), 1, 0.25)
    for k in range(10):
        a = k / 10 * math.tau
        p = Vector((0.86 * math.cos(a), 0.86 * math.sin(a), 0))
        tangent = wq @ Vector((-math.sin(a), math.cos(a), 0))
        b = mesh("SM_Bucket", lathe([(0.001, 0.0), (0.16, 0.0), (0.2, 0.22)], 16, False, False), bkt, hub + wq @ p,
                 tangent.to_track_quat("Z", "Y").to_euler(), sharp=40)
        b.modifiers.new("thick", "SOLIDIFY").thickness = 0.02
        for t in (-0.1, 0, 0.1):
            tip = hub + wq @ (p + Vector((0, 0, t))) + tangent * 0.26
            strut(tip - tangent * 0.06, tip, 0.015, teeth, 5)
    mesh("SM_Hub", cyl(0.14, 0.14, 0.5, 24), iron, hub, wheel_rot, sharp=40)


SEAMS = [("Hematite Seam", (1.0, 0.08, 0.04)), ("Coal Seam", (1.0, 0.35, 0.05)), ("Bauxite Bed", (1.0, 0.45, 0.15)),
         ("Chalcopyrite Vein", (0.2, 1.0, 0.5)), ("Rutile Sands", (0.95, 0.65, 0.15)), ("Quartz Sand", (0.7, 0.85, 1.0))]


def sheet_buildings():
    reset()
    engine(64)
    forge_crucible((-6.6, 3.0, 0))
    forge_blast((-2.2, 3.0, 0))
    harvester_drill((2.2, 3.0, 0), SEAMS[0][1])
    harvester_wheel((6.6, 3.0, 0), SEAMS[4][1])
    for k, t in enumerate(["Forge A: crucible pour", "Forge B: blast furnace", "Harvester A: screw drill",
                           "Harvester B: bucket wheel"]):
        label(t, ((k - 1.5) * 4.4, 0.4, 0.3), 0.36)
    for k, (t, col) in enumerate(SEAMS):
        sx = (k - 2.5) * 2.95
        bm = box(2.7, 2.7, 0.2)
        bmesh.ops.subdivide_edges(bm, edges=bm.edges[:], cuts=10, use_grid_fill=True)
        for v in bm.verts:
            if v.co.z > 0:
                v.co.z += 0.06 * noise.noise(v.co * 1.7 + Vector((k * 5, 0, 0)))
        bevel(mesh("SM_SeamTile", bm, seam_ground(f"MAT_SeamSheet{k}", col, 4, 2.4), (sx, -2.6, -0.1), sharp=50), 0.03, 2)
        r = mesh("SM_SeamRock", rock(0.38, 60 + k, 0.3, cuts=4, sub=3), rock_mat(f"MAT_SR{k}", (0.12, 0.09, 0.08), (0.2, 0.14, 0.1)),
                 (sx + 0.55, -2.2, 0.15), sharp=28)
        cm = P(f"MAT_SeamCr{k}", col, 0, 0.1, col, 6)
        for j, (p, nrm) in enumerate(surface_points(r, 2, 90 + k, 0.2)):
            cluster(p, nrm, cm, 3, 0.13, 900 + k * 10 + j)
        label(t, (sx, -4.35, -0.1), 0.28)
    floor(120, -0.4)
    lights((0, 0, 0), 16)
    camera((0, 0.1, 0.8), 19.5, (2000, 1300))
    render("buildings.png")


def sheet_world():
    """A slice of the map: hematite seam + drill, ore riding to the forge, cooling steel leaving it."""
    reset()
    engine(64)
    for i in range(-1, 4):
        for j in range(-1, 2):
            if (i, j) not in ((0, 1), (2, 1)):
                tile((i * 4, j * 4, 0), SEAMS[0][1] if (i, j) == (-1, 1) else None)
    harvester_drill((0, 4, 0), SEAMS[0][1])
    forge_crucible((8, 4, 0))
    belt = P("MAT_Belt", (0.06, 0.055, 0.055), 0.5, 0.6)
    for i in range(5):
        bevel(mesh("SM_Belt", box(3.95, 1.3, 0.12), belt, (i * 4, 0, 0.06), sharp=30), 0.03, 2)
    for k, h in enumerate([0.95, 0.7, 0.45, 0.2, 0.0]):
        steel((14.5 - k * 1.9, 0, 0.42), h)
    for k in range(3):
        hematite((0.6 + k * 1.6, 0, 0.42))
    floor(120, -0.3)
    lights((6, 2, 0), 20)
    camera((6.5, 2.0, 0), 21, (1900, 1100))
    render("world.png")


SHEETS = {"items": sheet_items, "cooling": sheet_cooling, "buildings": sheet_buildings, "world": sheet_world}
for _s in globals().get("RUN", list(SHEETS)):
    SHEETS[_s]()
