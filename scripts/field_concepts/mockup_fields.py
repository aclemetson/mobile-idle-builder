"""Resource-field concept mockups (Physics realm, "flowing energy" direction). Runs INSIDE Blender.

    exec(open(r"<repo>/scripts/field_concepts/mockup_fields.py").read())   # via the Blender MCP

Mockup only: the shipped field is code-built in Unity (FieldWireMeshBuilder + FieldWireMesh.shader,
see docs/agents/visual-design.md). Every effect here is flat ribbons / cards / a displaced plane with
emissive vertex-coloured materials, i.e. things a URP Unlit additive shader can reproduce on mobile.

Builds into its own scene "FieldConcepts" (created fresh each run), so other scenes are untouched.
Columns = concepts, rows = field colour (quark orange, lepton teal).
"""
import math
import os
import pathlib
import random
import zlib

import bpy
from mathutils import Vector

try:
    HERE = pathlib.Path(__file__).resolve().parent
except NameError:  # exec'd through the MCP: no __file__
    HERE = pathlib.Path(r"E:\Programming\unity\mobile-idle-builder\scripts\field_concepts")
OUT = HERE / "renders"

SCENE = "FieldConcepts"
GROUND = "#161B22"
GRIDLINE = "#262D36"
FIELDS = [("quark", "#FF6B35"), ("lepton", "#4ECDC4")]
CONCEPTS = ["now", "A_vortex", "B_fountain", "C_updraft", "D_crackle", "E_flowlattice"]
LABELS = {
    "now": "Now: wire grid",
    "A_vortex": "A  Vortex",
    "B_fountain": "B  Fountain",
    "C_updraft": "C  Updraft",
    "D_crackle": "D  Crackle sea",
    "E_flowlattice": "E  Flow lattice",
}
PITCH = 2.0          # tile pitch between concepts (concept tiles sit on integer cells)
RESOLUTION = (2400, 1100)


# ---------------------------------------------------------------- helpers
def srgb_to_linear(c):
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def lin(h):
    h = h.lstrip("#")
    return [srgb_to_linear(int(h[i:i + 2], 16) / 255) for i in (0, 2, 4)]


def heat(col, h):
    """Blend a linear colour toward white-hot by h (0..1)."""
    return [c + (1.0 - c) * h for c in col]


def set_blended(mat):
    for attr, val in (("surface_render_method", "BLENDED"), ("blend_method", "BLEND")):
        try:
            setattr(mat, attr, val)
        except (AttributeError, TypeError):
            pass


def glow_mat(name, strength):
    """Emission coloured by the 'Col' vertex colour; vertex alpha drives transparency."""
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    attr = nt.nodes.new("ShaderNodeAttribute")
    attr.attribute_name = "Col"
    emit = nt.nodes.new("ShaderNodeEmission")
    emit.inputs["Strength"].default_value = strength
    transp = nt.nodes.new("ShaderNodeBsdfTransparent")
    mix = nt.nodes.new("ShaderNodeMixShader")
    nt.links.new(attr.outputs["Color"], emit.inputs["Color"])
    nt.links.new(attr.outputs["Alpha"], mix.inputs["Fac"])
    nt.links.new(transp.outputs[0], mix.inputs[1])
    nt.links.new(emit.outputs[0], mix.inputs[2])
    nt.links.new(mix.outputs[0], out.inputs["Surface"])
    set_blended(mat)
    return mat


def flat_mat(name, hex_color):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    emit = nt.nodes.new("ShaderNodeEmission")
    emit.inputs["Color"].default_value = lin(hex_color) + [1]
    nt.links.new(emit.outputs[0], out.inputs["Surface"])
    return mat


def crackle_mat(name, col):
    """Voronoi web on a rippling surface: bright cell edges, faint cell fill."""
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    tex = nt.nodes.new("ShaderNodeTexCoord")
    vor = nt.nodes.new("ShaderNodeTexVoronoi")
    vor.feature = "DISTANCE_TO_EDGE"
    vor.inputs["Scale"].default_value = 7.0
    mapping = nt.nodes.new("ShaderNodeMapping")
    mapping.name = "drift"  # per-frame offset so the web drifts (see set_time)
    nt.links.new(tex.outputs["Object"], mapping.inputs["Vector"])
    nt.links.new(mapping.outputs["Vector"], vor.inputs["Vector"])
    edge = nt.nodes.new("ShaderNodeMapRange")
    edge.inputs["From Min"].default_value = 0.0
    edge.inputs["From Max"].default_value = 0.06
    edge.inputs["To Min"].default_value = 1.0
    edge.inputs["To Max"].default_value = 0.12
    nt.links.new(vor.outputs["Distance"], edge.inputs["Value"])
    # vertex colour carries crest brightness (white-hot on crests) and the edge fade
    attr = nt.nodes.new("ShaderNodeAttribute")
    attr.attribute_name = "Col"
    mulc = nt.nodes.new("ShaderNodeMix")
    mulc.data_type = "RGBA"
    mulc.blend_type = "MULTIPLY"
    mulc.inputs["Factor"].default_value = 1.0
    nt.links.new(attr.outputs["Color"], mulc.inputs["A"])
    nt.links.new(edge.outputs["Result"], mulc.inputs["B"])
    emit = nt.nodes.new("ShaderNodeEmission")
    emit.inputs["Strength"].default_value = 3.0
    nt.links.new(mulc.outputs["Result"], emit.inputs["Color"])
    amul = nt.nodes.new("ShaderNodeMath")
    amul.operation = "MULTIPLY"
    nt.links.new(edge.outputs["Result"], amul.inputs[0])
    nt.links.new(attr.outputs["Alpha"], amul.inputs[1])
    transp = nt.nodes.new("ShaderNodeBsdfTransparent")
    mix = nt.nodes.new("ShaderNodeMixShader")
    nt.links.new(amul.outputs[0], mix.inputs["Fac"])
    nt.links.new(transp.outputs[0], mix.inputs[1])
    nt.links.new(emit.outputs[0], mix.inputs[2])
    nt.links.new(mix.outputs[0], out.inputs["Surface"])
    set_blended(mat)
    return mat


def mesh_obj(name, verts, faces, colors, mat, parent=None):
    """colors: one RGBA per vertex, written to a 'Col' point colour attribute."""
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(v) for v in verts], [], faces)
    me.update()
    ca = me.color_attributes.new("Col", "FLOAT_COLOR", "POINT")
    for i, c in enumerate(colors):
        ca.data[i].color = c
    ob = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(ob)
    ob.data.materials.append(mat)
    if parent:
        ob.parent = parent
    return ob


class Batch:
    """Accumulates many ribbons into one mesh (keeps the object count low)."""

    def __init__(self):
        self.v, self.f, self.c = [], [], []

    def ribbon(self, pts, widths, cols, side=None):
        """pts: centreline; widths per point; cols RGBA per point. side: fixed side
        vector, else in-plane (perpendicular to tangent and +Z)."""
        n = len(pts)
        base = len(self.v)
        for i, p in enumerate(pts):
            p = Vector(p)
            a = Vector(pts[max(i - 1, 0)])
            b = Vector(pts[min(i + 1, n - 1)])
            t = (b - a).normalized()
            if side is not None:
                s = Vector(side)
                s = (s - t * s.dot(t)).normalized()
            else:
                s = t.cross(Vector((0, 0, 1)))
                if s.length < 1e-5:
                    s = Vector((1, 0, 0))
                s.normalize()
            w = widths[i] * 0.5
            self.v += [p - s * w, p + s * w]
            # edges of the strip fade out (soft ribbon): centre colour on a mid row
            self.c += [cols[i][:3] + [0.0], cols[i][:3] + [0.0]]
        # add a centre row for a soft profile
        mid_base = len(self.v)
        for i, p in enumerate(pts):
            self.v.append(Vector(p))
            self.c.append(cols[i])
        for i in range(n - 1):
            l0, r0 = base + 2 * i, base + 2 * i + 1
            l1, r1 = base + 2 * (i + 1), base + 2 * (i + 1) + 1
            m0, m1 = mid_base + i, mid_base + i + 1
            self.f += [(l0, m0, m1, l1), (m0, r0, r1, m1)]

    def card(self, centre, size, col, side=(1, 0, 0), up=(0, 0, 1)):
        """A soft glowing quad (spark / ember): bright centre vertex, faded corners."""
        c = Vector(centre)
        s = Vector(side) * size * 0.5
        u = Vector(up) * size * 0.5
        b = len(self.v)
        seg = 10
        self.v.append(c)
        self.c.append(col)
        for i in range(seg):
            a = i / seg * 2 * math.pi
            self.v.append(c + s * math.cos(a) + u * math.sin(a))
            self.c.append(col[:3] + [0.0])
        for i in range(seg):
            self.f.append((b, b + 1 + i, b + 1 + (i + 1) % seg))

    def build(self, name, mat, parent):
        return mesh_obj(name, self.v, self.f, self.c, mat, parent)


def smooth01(x):
    x = max(0.0, min(1.0, x))
    return x * x * (3 - 2 * x)


def env(t, fade_in=0.15, fade_out=0.3):
    """0 at both ends, 1 in the middle."""
    return smooth01(t / fade_in) * smooth01((1 - t) / fade_out)


# camera-facing side vector for vertical streaks (game camera looks along +Y, pitched down)
CAM_SIDE = (1, 0, 0)


# ---------------------------------------------------------------- time
# Every concept is a function of T in [0, 1): one seamless loop of LOOP_SECONDS. Anything that
# moves uses whole-number multiples of T (or a per-element phase wrapped with % 1) so frame 0 and
# the frame after the last match.
TAU = 2 * math.pi
T = 0.0
LOOP_SECONDS = 3.0
FPS = 20


def phase(seed, speed=1):
    return (T * speed + seed) % 1.0


# ---------------------------------------------------------------- concepts
def concept_now(root, col, mats, rng):
    """Baseline: today's wire grid (8x8 lines, gentle sine wobble)."""
    b = Batch()
    res, size = 8, 0.96
    for axis in (0, 1):
        for i in range(res + 1):
            k = -size / 2 + size * i / res
            pts, ws, cs = [], [], []
            for j in range(33):
                m = -size / 2 + size * j / 32
                x, y = (m, k) if axis == 0 else (k, m)
                z = 0.03 + 0.03 * math.sin(x * 6 + 0.7 + TAU * T) * math.sin(y * 7.8 - 0.4 - TAU * T)
                pts.append((x, y, z))
                ws.append(0.022)
                cs.append(col + [0.9])
            b.ribbon(pts, ws, cs)
    b.build("now_grid", mats["glow"], root)


def spiral(a0, t):
    r = 0.47 * (1 - t) + 0.07
    ang = a0 + 2.6 * math.log(0.54 / r) * 1.15
    dip = -0.10 * (1 - min(1, r / 0.5)) ** 2
    return r, ang, dip


def concept_vortex(root, col, mats, rng):
    """A: spiral arms wind into a dark eye; flecks spin off the rim.
    Turning a log spiral reads as inflow: the arms appear to slide inward."""
    b = Batch()
    arms = 5
    spin = -TAU * T / arms          # one arm-spacing per loop -> seamless
    for a in range(arms):
        a0 = a * TAU / arms + spin
        for layer, (wmul, hot, alpha) in enumerate([(1.0, 0.15, 0.85), (0.35, 0.75, 1.0)]):
            pts, ws, cs = [], [], []
            steps = 48
            for i in range(steps + 1):
                t = i / steps
                r, ang, dip = spiral(a0, t)
                pts.append((r * math.cos(ang), r * math.sin(ang), 0.06 + dip + layer * 0.004))
                e = env(t, 0.25, 0.35)
                pulse = 0.75 + 0.25 * math.sin(TAU * 2 * T + t * 12 + a)   # brightness runs inward
                ws.append((0.03 + 0.13 * math.sin(math.pi * t) ** 0.8) * wmul)
                cs.append(heat(col, hot * e * pulse) + [alpha * e * pulse])
            b.ribbon(pts, ws, cs)
    # thin streaks that ride the spiral inward and fade
    for k in range(10):
        a0 = rng.uniform(0, TAU) + spin
        p = phase(rng.random())
        t0 = p * 0.6
        t1 = t0 + 0.35
        pts, ws, cs = [], [], []
        for i in range(25):
            t = t0 + (t1 - t0) * i / 24
            r, ang, dip = spiral(a0, t)
            pts.append((r * math.cos(ang), r * math.sin(ang), 0.065 + dip))
            e = env(i / 24, 0.3, 0.3) * env(p, 0.2, 0.3)
            ws.append(0.012)
            cs.append(heat(col, 0.5 * e) + [0.8 * e])
        b.ribbon(pts, ws, cs)
    # flecks flung off the rim, drifting outward and up
    for k in range(18):
        ang0 = rng.uniform(0, TAU)
        r0 = rng.uniform(0.34, 0.46)
        z0 = rng.uniform(0.06, 0.1)
        size = rng.uniform(0.025, 0.05)
        p = phase(rng.random())
        ang = ang0 - 0.8 * p + spin
        r = r0 + 0.18 * p
        a = env(p, 0.15, 0.5)
        b.card((r * math.cos(ang), r * math.sin(ang), z0 + 0.12 * p), size,
               heat(col, 0.6) + [a], CAM_SIDE)
    b.build("vortex", mats["glow"], root)
    v, f, c = [(0, 0, 0.045)], [], [[0, 0, 0, 1.0]]
    for i in range(32):
        ang = i / 32 * TAU
        v.append((0.16 * math.cos(ang), 0.16 * math.sin(ang), 0.045))
        c.append([0, 0, 0, 0.0])
    for i in range(32):
        f.append((0, 1 + i, 1 + (i + 1) % 32))
    mesh_obj("vortex_eye", v, f, c, mats["dark"], root)


def concept_fountain(root, col, mats, rng):
    """B: an energy column rises from the tile; jagged crackle splashes out across the floor."""
    b = Batch()
    for k in range(22):
        ang = k / 22 * TAU + rng.uniform(-0.1, 0.1)
        r = 0.11 + rng.uniform(-0.015, 0.015)
        h = rng.uniform(0.42, 0.62)
        ph = rng.uniform(0, TAU)
        pts, ws, cs = [], [], []
        for i in range(21):
            t = i / 20
            wob = 0.012 * math.sin(t * 9 + k + TAU * T)
            rr = r * (1 + 0.25 * t) + wob
            pts.append((rr * math.cos(ang), rr * math.sin(ang), 0.02 + h * t))
            e = smooth01((1 - t) / 0.55)
            front = 0.55 + 0.45 * max(0.0, -math.sin(ang))
            band = 0.5 + 0.5 * math.sin(t * 10 - TAU * 2 * T + ph)   # bright bands scroll up
            ws.append(0.028 * (1 - 0.5 * t))
            cs.append(heat(col, 0.55 * e * front * band) + [0.9 * e * front * (0.45 + 0.55 * band)])
        b.ribbon(pts, ws, cs, side=(-math.sin(ang), math.cos(ang), 0))

    def crackle(start, ang, length, width, depth, ph):
        p = Vector(start)
        pts, ws, cs = [p.copy()], [width], [heat(col, 0.8) + [1.0]]
        steps = 10
        for i in range(1, steps + 1):
            ang += rng.uniform(-0.6, 0.6)
            p = p + Vector((math.cos(ang), math.sin(ang), 0)) * (length / steps)
            t = i / steps
            surge = 0.5 + 0.5 * math.sin(TAU * 2 * T - t * 7 + ph)   # pulse runs outward
            pts.append(p.copy())
            ws.append(width * (1 - t) + 0.004)
            cs.append(heat(col, 0.8 * (1 - t) * surge + 0.1) + [(1.0 - t * 0.9) * (0.35 + 0.65 * surge)])
            if depth < 2 and rng.random() < 0.18:
                crackle(p, ang + rng.choice((-1, 1)) * rng.uniform(0.5, 1.0),
                        length * (1 - t) * 0.6, ws[-1] * 0.8, depth + 1, ph - t * 7)
        b.ribbon([(q.x, q.y, 0.025) for q in pts], ws, cs)
    for k in range(9):
        ang = k / 9 * TAU + rng.uniform(-0.25, 0.25)
        crackle((0.12 * math.cos(ang), 0.12 * math.sin(ang), 0.025), ang,
                rng.uniform(0.26, 0.36), 0.022, 0, rng.uniform(0, TAU))
    for k in range(16):
        ang = rng.uniform(0, TAU)
        reach = rng.uniform(0.18, 0.42)
        lift = rng.uniform(0.6, 1.2)
        size = rng.uniform(0.02, 0.04)
        t = phase(rng.random())
        r = 0.1 + reach * t
        z = 0.03 + 0.5 * t * (1 - t) * lift
        b.card((r * math.cos(ang), r * math.sin(ang), z), size,
               heat(col, 0.7) + [env(t, 0.1, 0.25)], CAM_SIDE)
    v, f, c = [(0, 0, 0.012)], [], [heat(col, 0.3) + [0.6 + 0.15 * math.sin(TAU * 2 * T)]]
    for i in range(32):
        ang = i / 32 * TAU
        v.append((0.3 * math.cos(ang), 0.3 * math.sin(ang), 0.012))
        c.append(col + [0.0])
    for i in range(32):
        f.append((0, 1 + i, 1 + (i + 1) % 32))
    mesh_obj("fountain_pool", v, f, c, mats["glow_soft"], root)
    b.build("fountain", mats["glow"], root)


def concept_updraft(root, col, mats, rng):
    """C: tapered streaks rise off the tile at a slight lean and burn out; embers drift above."""
    b = Batch()
    for k in range(18):
        x, y = rng.uniform(-0.4, 0.4), rng.uniform(-0.4, 0.4)
        h = rng.uniform(0.25, 0.55)
        lean = rng.uniform(0.05, 0.14)
        speed = rng.choice((1, 2))
        p = phase(rng.random(), speed)
        z0 = 0.02 + 0.45 * p
        fade = env(p, 0.15, 0.45)
        pts, ws, cs = [], [], []
        for i in range(21):
            t = i / 20
            pts.append((x + lean * (t + p) ** 2 * 0.5, y, z0 + h * t))
            e = smooth01(t / 0.12) * smooth01((1 - t) / 0.7) * fade
            ws.append(0.035 * (1 - t) ** 0.7 + 0.003)
            cs.append(heat(col, 0.65 * (1 - t)) + [0.95 * e])
        b.ribbon(pts, ws, cs, side=CAM_SIDE)
    for k in range(24):
        x, y = rng.uniform(-0.45, 0.45), rng.uniform(-0.45, 0.45)
        size = rng.uniform(0.02, 0.04)
        p = phase(rng.random())
        b.card((x + 0.05 * math.sin(TAU * p + k), y, 0.05 + 0.95 * p), size,
               heat(col, 0.7) + [env(p, 0.1, 0.4)], CAM_SIDE)
    b.build("updraft", mats["glow"], root)
    v, f, c = [], [], []
    n = 8
    breathe = 0.85 + 0.15 * math.sin(TAU * T)
    for j in range(n + 1):
        for i in range(n + 1):
            x, y = -0.5 + i / n, -0.5 + j / n
            e = smooth01((0.5 - abs(x)) / 0.35) * smooth01((0.5 - abs(y)) / 0.35)
            v.append((x, y, 0.012))
            c.append(col + [0.22 * e * breathe])
    for j in range(n):
        for i in range(n):
            a = j * (n + 1) + i
            f.append((a, a + 1, a + n + 2, a + n + 1))
    mesh_obj("updraft_floor", v, f, c, mats["glow_soft"], root)


def concept_crackle(root, col, mats, rng):
    """D: a rippling energy surface with a glowing cell web; crests flare white, spray flicks off."""
    n = 40
    v, f, c = [], [], []
    for j in range(n + 1):
        for i in range(n + 1):
            x, y = -0.48 + 0.96 * i / n, -0.48 + 0.96 * j / n
            w = (math.sin(x * 9 + 1.0 + TAU * T) * math.cos(y * 7 - 0.5 + TAU * T)
                 + 0.6 * math.sin((x + y) * 13 - TAU * 2 * T)) / 1.6
            z = 0.06 + 0.035 * w
            edge = smooth01((0.48 - abs(x)) / 0.12) * smooth01((0.48 - abs(y)) / 0.12)
            v.append((x, y, z))
            c.append(heat(col, max(0.0, w) * 0.8) + [edge])
    for j in range(n):
        for i in range(n):
            a = j * (n + 1) + i
            f.append((a, a + 1, a + n + 2, a + n + 1))
    mesh_obj("crackle_sea", v, f, c, mats["crackle"], root)
    b = Batch()
    for k in range(7):
        x, y = rng.uniform(-0.35, 0.35), rng.uniform(-0.35, 0.35)
        p = phase(rng.random())
        burst = env(p, 0.1, 0.6)
        for s in range(4):
            ang = rng.uniform(0, TAU)
            h = rng.uniform(0.08, 0.22) * (0.3 + 0.7 * p)
            pts, ws, cs = [], [], []
            for i in range(9):
                t = i / 8
                pts.append((x + 0.06 * t * math.cos(ang), y + 0.06 * t * math.sin(ang), 0.08 + h * t))
                ws.append(0.016 * (1 - t) + 0.002)
                cs.append(heat(col, 0.8) + [(1.0 - t) * burst])
            b.ribbon(pts, ws, cs, side=CAM_SIDE)
    b.build("crackle_spray", mats["glow"], root)


def concept_flowlattice(root, col, mats, rng):
    """E: today's grid, lines swept into a swirl that breathes; beads ride inward."""
    b = Batch()
    res, size = 8, 0.96

    def warp(x, y):
        r = math.hypot(x, y)
        twist = 1.6 * math.exp(-r * r / 0.09) * (1 + 0.3 * math.sin(TAU * T - r * 9))
        ca, sa = math.cos(twist), math.sin(twist)
        return x * ca - y * sa, x * sa + y * ca, twist

    for axis in (0, 1):
        for i in range(res + 1):
            k = -size / 2 + size * i / res
            pts, ws, cs = [], [], []
            for j in range(49):
                m = -size / 2 + size * j / 48
                x, y = (m, k) if axis == 0 else (k, m)
                wx, wy, tw = warp(x, y)
                z = 0.03 + 0.05 * tw / 1.6
                edge = smooth01((0.48 - max(abs(x), abs(y))) / 0.1) * 0.7 + 0.3
                pts.append((wx, wy, z))
                ws.append(0.02 + 0.012 * min(tw, 2) / 1.6)
                cs.append(heat(col, 0.7 * min(tw, 2) / 1.6) + [0.95 * edge])
            b.ribbon(pts, ws, cs)
    for k in range(12):
        ang = rng.uniform(0, TAU)
        p = phase(rng.random())
        r = 0.45 * (1 - p) + 0.04
        x, y = r * math.cos(ang), r * math.sin(ang)
        wx, wy, tw = warp(x, y)
        b.card((wx, wy, 0.06 + 0.05 * tw / 1.6), 0.05, heat(col, 0.8) + [env(p, 0.15, 0.3)], CAM_SIDE)
    b.build("flowlattice", mats["glow"], root)


BUILDERS = {
    "now": concept_now,
    "A_vortex": concept_vortex,
    "B_fountain": concept_fountain,
    "C_updraft": concept_updraft,
    "D_crackle": concept_crackle,
    "E_flowlattice": concept_flowlattice,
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
    world = bpy.data.worlds.new("FieldConceptsWorld")
    sc.world = world
    world.use_nodes = True
    bg = next(n for n in world.node_tree.nodes if n.type == "BACKGROUND")
    bg.inputs["Color"].default_value = lin(GROUND) + [1]
    setup_bloom(sc)


def setup_bloom(sc):
    """Compositor glare so bright cores bloom like the reference (approximates a URP bloom)."""
    try:
        if hasattr(sc, "compositing_node_group"):
            tree = bpy.data.node_groups.new("FieldConceptsComp", "CompositorNodeTree")
            sc.compositing_node_group = tree
            inp = tree.nodes.new("CompositorNodeRLayers")
            glare = tree.nodes.new("CompositorNodeGlare")
            out = tree.nodes.new("NodeGroupOutput")
            tree.interface.new_socket("Image", in_out="OUTPUT", socket_type="NodeSocketColor")
        else:
            sc.use_nodes = True
            tree = sc.node_tree
            tree.nodes.clear()
            inp = tree.nodes.new("CompositorNodeRLayers")
            glare = tree.nodes.new("CompositorNodeGlare")
            out = tree.nodes.new("CompositorNodeComposite")
        if "Type" in glare.inputs:
            glare.inputs["Type"].default_value = "Bloom"
        else:
            glare.glare_type = "BLOOM"
        for key, val in (("Threshold", 0.6), ("Size", 0.6), ("Strength", 0.8)):
            if key in glare.inputs:
                try:
                    glare.inputs[key].default_value = val
                except TypeError:
                    pass
        tree.links.new(inp.outputs["Image"], glare.inputs["Image"])
        tree.links.new(glare.outputs["Image"], out.inputs[0])
        return True
    except Exception as exc:  # bloom is a nice-to-have; never block the render
        print("bloom setup skipped:", exc)
        return False


def ground(sc, xs, ys):
    """Dark floor with faint tile seams, like the game grid."""
    mats = flat_mat("fc_ground", GROUND)
    bpy.ops.mesh.primitive_plane_add(size=1, location=((xs[0] + xs[1]) / 2, (ys[0] + ys[1]) / 2, 0))
    pl = bpy.context.object
    pl.name = "fc_floor"
    pl.scale = (xs[1] - xs[0], ys[1] - ys[0], 1)
    pl.data.materials.append(mats)
    lines = Batch()
    gcol = lin(GRIDLINE) + [1.0]
    for x in range(int(xs[0]), int(xs[1]) + 1):
        lines.ribbon([(x + 0.5, ys[0], 0.002), (x + 0.5, ys[1], 0.002)], [0.02, 0.02], [gcol, gcol])
    for y in range(int(ys[0]), int(ys[1]) + 1):
        lines.ribbon([(xs[0], y + 0.5, 0.002), (xs[1], y + 0.5, 0.002)], [0.02, 0.02], [gcol, gcol])
    lines.build("fc_seams", glow_mat("fc_seam_mat", 1.0), None)


def label(text, loc):
    cu = bpy.data.curves.new("lbl_" + text, "FONT")
    cu.body = text
    cu.size = 0.22
    cu.align_x = "CENTER"
    ob = bpy.data.objects.new("lbl_" + text, cu)
    bpy.context.collection.objects.link(ob)
    ob.location = loc
    ob.rotation_euler = (math.radians(53), 0, 0)
    ob.data.materials.append(flat_mat("fc_label", "#8B949E"))


def camera(name, target, offset, fov_deg):
    cd = bpy.data.cameras.new(name)
    cd.angle = math.radians(fov_deg)
    cam = bpy.data.objects.new(name, cd)
    bpy.context.collection.objects.link(cam)
    cam.location = Vector(target) + Vector(offset)
    cam.rotation_mode = "QUATERNION"
    cam.rotation_quaternion = (Vector(target) - cam.location).to_track_quat("-Z", "Y")
    return cam


ROOTS = []   # (root empty, concept name, linear colour, mats)
CRACKLE_MATS = []


def build():
    """Static set-up: scene, floor, labels, camera, one empty per concept tile."""
    ROOTS.clear()
    CRACKLE_MATS.clear()
    sc = fresh_scene()
    setup_render(sc)
    n = len(CONCEPTS)
    ground(sc, (-1.5, (n - 1) * PITCH + 1.5), (-1.8, PITCH * (len(FIELDS) - 1) + 1.5))
    for row, (fname, hexc) in enumerate(FIELDS):
        col = lin(hexc)
        mats = {
            "glow": glow_mat(f"fc_glow_{fname}", 2.6),
            "glow_soft": glow_mat(f"fc_soft_{fname}", 1.2),
            "dark": glow_mat(f"fc_dark_{fname}", 0.0),
            "crackle": crackle_mat(f"fc_crackle_{fname}", col),
        }
        CRACKLE_MATS.append(mats["crackle"])
        for ci, cname in enumerate(CONCEPTS):
            root = bpy.data.objects.new(f"{cname}_{fname}", None)
            sc.collection.objects.link(root)
            root.location = (ci * PITCH, row * PITCH, 0)
            ROOTS.append((root, cname, col, mats))
    for ci, cname in enumerate(CONCEPTS):
        label(LABELS[cname], (ci * PITCH, -1.05, 0.01))
    cx = (n - 1) * PITCH / 2
    cy = PITCH * (len(FIELDS) - 1) / 2
    sheet = camera("cam_sheet", (cx, cy - 0.15, 0.2), Vector((0, -6, 8)).normalized() * 13.5, 50)
    return sc, sheet


def set_time(t):
    """Rebuild every concept's geometry for loop time t (0..1)."""
    global T
    T = t % 1.0
    for root, _, _, _ in ROOTS:
        for ch in list(root.children):
            me = ch.data
            bpy.data.objects.remove(ch, do_unlink=True)
            if me is not None and me.users == 0:
                bpy.data.meshes.remove(me)
    for root, cname, col, mats in ROOTS:
        BUILDERS[cname](root, col, mats, random.Random(zlib.crc32(cname.encode())))
    for mat in CRACKLE_MATS:
        m = mat.node_tree.nodes["drift"]
        m.inputs["Location"].default_value = (0.08 * math.cos(TAU * T), 0.08 * math.sin(TAU * T), 0)


def render(sc, cam, filename):
    sc.camera = cam
    OUT.mkdir(parents=True, exist_ok=True)
    sc.render.filepath = os.fspath(OUT / filename)
    bpy.ops.render.render(write_still=True)
    return sc.render.filepath


def frame_count():
    return int(LOOP_SECONDS * FPS)


def render_frames(sc, cam, start, stop):
    """Render loop frames [start, stop) to renders/frames/f####.png (call in chunks via the MCP)."""
    total = frame_count()
    for i in range(start, min(stop, total)):
        set_time(i / total)
        render(sc, cam, f"frames/f{i:04d}.png")


if __name__ == "__main__" or "__file__" not in globals():
    if globals().get("FIELD_CONCEPTS_NO_AUTORUN") is not True:
        SC, CAM = build()
        set_time(0.0)
        print("rendered:", render(SC, CAM, "field_concepts_sheet.png"))
