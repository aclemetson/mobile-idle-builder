"""App icon concepts in the energy look (2026-12-05). Runs INSIDE Blender.

    exec(open(r"<repo>/scripts/app_icon/mockup_icons.py").read())   # via the Blender MCP

Replaces the placeholder atom icon (docs/store/icon-512.png). Four directions, all drawn as light with the
belt-item palette (BeltItemVisuals.cs) and the field_concepts glow material, so the icon matches the game:
  A_belt     a proton riding a warm-white field lattice belt, quarks following upstream (physics + factory)
  B_fusion   three quarks (uud) spiralling together into a proton, gluon threads between them
  C_demon    Maxwell's Demon whirlpool swallowing heat into a white-gold core
  D_lattice  a carbon atom forming over a hexagonal lattice tile (the tutorial's goal)
Built flat in the XY plane under a top-down orthographic camera. The subject stays inside a circle of
radius 0.8 (frame is -1..1) so it survives circle avatars and the Android adaptive-icon mask.
Builds its own scene ("AppIconConcepts"); other scenes in the open file are left alone.
Renders go to scripts/app_icon/renders/ (gitignored); compose_sheet.py makes the size check sheet.
"""
import math
import os
import pathlib
import random

import bpy
from mathutils import Vector

try:
    HERE = pathlib.Path(__file__).resolve().parent
except NameError:
    HERE = pathlib.Path(r"E:\Programming\unity\mobile-idle-builder\scripts\app_icon")

_f = {"__name__": "field_concepts", "FIELD_CONCEPTS_NO_AUTORUN": True}
exec(open(HERE.parent / "field_concepts" / "mockup_fields.py").read(), _f)
lin, heat, Batch, glow_mat, setup_bloom = _f["lin"], _f["heat"], _f["Batch"], _f["glow_mat"], _f["setup_bloom"]

SCENE = "AppIconConcepts"
OUT = HERE / "renders"
TAU = math.tau
SIDE, UP = (1, 0, 0), (0, 1, 0)      # flat cards, facing the top-down camera
RES = 1024
PITCH = 4.0

UP_Q, DOWN_Q = "#FF6B35", "#6E7BFF"
PROTON, GLUON = "#D2A8FF", "#F2E86D"
ELECTRON, ELECTRON_CORE = "#4ECDC4", "#E8FFFD"
CARBON = "#3fb950"
COLOUR_R, COLOUR_G, COLOUR_B = "#FF4D4D", "#4DFF88", "#4D8BFF"   # colour charge (mockup_physics_energy.py)
LATTICE = "#FFE7C4"
GOLD = "#FFC46B"
SPACE = "#060912"
NEBULA = "#18213D"

CONCEPTS = ["A_belt", "B_fusion", "C_demon", "D_lattice", "B2_rgb", "B3_rgb_bold", "B4_rgb_frame"]


def C(hexc, h=0.0, a=1.0):
    return heat(lin(hexc), h) + [a]


def V(x, y, z=0.0):
    return Vector((x, y, z))


def orb(b, c, size, hexc, h=0.35, halo=2.6, a=1.0):
    b.card(c, size * halo, C(hexc, h * 0.5, 0.35 * a), side=SIDE, up=UP)
    b.card(c, size, C(hexc, h, a), side=SIDE, up=UP)


def path(b, pts, width, hexc, h0=0.2, h1=0.2, a0=0.9, a1=0.9, taper=True):
    ws, cs = [], []
    n = len(pts)
    for i in range(n):
        s = i / max(1, n - 1)
        ws.append(width * (math.sin(math.pi * s) if taper else 1.0) + width * 0.15)
        cs.append(C(hexc, h0 + (h1 - h0) * s, a0 + (a1 - a0) * s))
    b.ribbon([Vector(p) for p in pts], ws, cs)


def ring(b, c, R, hexc, width=0.03, h=0.25, a=0.85, seg=72, arc=(0.0, 1.0), squash=1.0, rot=0.0):
    c = Vector(c)
    pts = []
    for k in range(seg + 1):
        t = (arc[0] + (arc[1] - arc[0]) * k / seg) * TAU
        x, y = R * math.cos(t), R * squash * math.sin(t)
        pts.append(c + V(x * math.cos(rot) - y * math.sin(rot), x * math.sin(rot) + y * math.cos(rot)))
    path(b, pts, width, hexc, h, h, a, a, taper=arc != (0.0, 1.0))


def ellipse_point(c, R, squash, rot, t):
    x, y = R * math.cos(t), R * squash * math.sin(t)
    return Vector(c) + V(x * math.cos(rot) - y * math.sin(rot), x * math.sin(rot) + y * math.cos(rot))


def flame(b, c, size, hexc, rng, tendrils=3, curl=1.0):
    """An unstable quark: hot core with whipping tendrils (mockup_particles.flame, flat)."""
    c = Vector(c)
    for k in range(tendrils):
        a0 = k * TAU / tendrils + rng.uniform(-0.4, 0.4)
        pts = []
        for j in range(14):
            s = j / 13
            a = a0 + curl * 1.6 * s
            r = size * (0.3 + 1.6 * s)
            pts.append(c + V(r * math.cos(a), r * math.sin(a)))
        path(b, pts, size * 0.55, hexc, 0.5, 0.1, 0.95, 0.05)
    orb(b, c, size, hexc, h=0.6, halo=2.8)


def proton(b, c, R, rng, flames=True):
    c = Vector(c)
    b.card(c, R * 2.3, C(PROTON, 0.0, 0.3), side=SIDE, up=UP)
    ring(b, c, R, PROTON, R * 0.16, 0.15, 0.95)
    pos = [c + V(0.45 * R * math.cos(a), 0.45 * R * math.sin(a))
           for a in (math.pi / 2, math.pi / 2 + TAU / 3, math.pi / 2 + 2 * TAU / 3)]
    for i in range(3):
        path(b, [pos[i], pos[(i + 1) % 3]], R * 0.07, GLUON, 0.2, 0.2, 0.6, 0.6, taper=False)
    for p, q in zip(pos, (UP_Q, UP_Q, DOWN_Q)):
        if flames:
            flame(b, p, R * 0.2, q, rng, curl=1.0 if q == UP_Q else -1.0)
        else:
            orb(b, p, R * 0.3, q, h=0.5, halo=2.0)


# ---------------------------------------------------------------- backdrop
def backdrop(b, rng, warm=GOLD, warm_a=0.16):
    b.card(V(0, 0, -0.3), 3.4, C(NEBULA, 0.0, 0.95), side=SIDE, up=UP)
    b.card(V(0, 0, -0.29), 1.9, C(warm, 0.0, warm_a), side=SIDE, up=UP)
    for _ in range(70):
        x, y = rng.uniform(-1, 1), rng.uniform(-1, 1)
        s = rng.uniform(0.008, 0.022)
        b.card(V(x, y, -0.28), s, C("#FFFFFF", 0.0, rng.uniform(0.35, 0.85)), side=SIDE, up=UP)


# ---------------------------------------------------------------- concepts
def concept_belt(b, rng):
    """A: proton riding a field-lattice belt, the lattice bulging round it (a wave packet)."""
    ang = math.radians(32)
    d, n = V(math.cos(ang), math.sin(ang)), V(-math.sin(ang), math.cos(ang))
    W = 0.36

    def bulge(t):
        return math.exp(-((t - 0.05) / 0.32) ** 2)

    def at(t, o):
        o2 = o + math.copysign(0.13, o) * bulge(t) * (abs(o) / W) if o else o
        return d * t + n * o2

    def fade(t):
        return max(0.0, 1.0 - (abs(t) / 0.9) ** 3)

    ts = [-0.9 + 1.8 * k / 80 for k in range(81)]
    for o in (-W, -W / 2, 0.0, W / 2, W):
        pts = [at(t, o) for t in ts]
        edge = abs(o) == W
        ws = [(0.034 if edge else 0.02) * (1 + 0.6 * bulge(t)) for t in ts]
        cs = [C(LATTICE, 0.1 + 0.4 * bulge(t), (0.5 if edge else 0.22) * fade(t) + 0.25 * bulge(t) * fade(t))
              for t in ts]
        b.ribbon(pts, ws, cs)
    for k in range(-6, 7):
        t = k * 0.13 + 0.02
        os_ = [-W + 2 * W * j / 16 for j in range(17)]
        pts = [at(t, o) for o in os_]
        a = 0.18 * fade(t) + 0.2 * bulge(t) * fade(t)
        b.ribbon(pts, [0.018] * len(pts), [C(LATTICE, 0.3 + 0.5 * bulge(t), a)] * len(pts))
    b.card(d * 0.05, 1.0, C(LATTICE, 0.1, 0.1), side=SIDE, up=UP)
    b.card(d * 0.05, 0.75, C(SPACE, 0.0, 0.9), side=SIDE, up=UP)   # hides the lattice behind the proton
    # upstream: loose quarks on their way in; downstream: a neutron's faint wake
    flame(b, d * -0.62 + n * 0.12, 0.055, UP_Q, rng, curl=1.0)
    flame(b, d * -0.8 + n * -0.1, 0.05, DOWN_Q, rng, curl=-1.0)
    flame(b, d * -0.48 + n * -0.16, 0.05, UP_Q, rng, curl=1.0)
    proton(b, d * 0.05, 0.3, rng)


def concept_fusion(b, rng, cols=(UP_Q, UP_Q, DOWN_Q), core=PROTON, trail=(0.11, 0.05), qsize=0.12,
                   gluon_w=0.035, frame=None):
    """B: three quarks spiralling in, gluon threads, a proton igniting at the centre.
    With cols = red/green/blue the quarks show colour charge (a baryon is colour-neutral, so the core is white)
    and each gluon thread blends between the two colours it carries."""
    b.card(V(0, 0), 1.25, C(core, 0.2, 0.28 if core == PROTON else 0.1), side=SIDE, up=UP)
    if frame:
        ring(b, V(0, 0), 0.97, frame, 0.03, 0.2, 0.75, seg=120)
    starts = [math.pi / 2 + k * TAU / 3 for k in range(3)]
    tip = []
    for a0, q in zip(starts, cols):
        for w, al in ((trail[0], 0.55), (trail[1], 0.95)):
            pts = []
            for j in range(60):
                s = j / 59
                r = 0.62 * (1 - s) + 0.04
                a = a0 + 2.1 * s
                pts.append(V(r * math.cos(a), r * math.sin(a)))
            path(b, pts, w, q, 0.15, 0.85, al * 0.15, al, taper=False)
        tip.append(V(0.66 * math.cos(a0), 0.66 * math.sin(a0)))
    for i in range(3):
        j = (i + 1) % 3
        mid = (tip[i] + tip[j]) * 0.35      # control point pulled toward the centre
        ss = [k / 30 for k in range(31)]
        pts = [tip[i] * (1 - s) ** 2 + mid * 2 * s * (1 - s) + tip[j] * s * s for s in ss]
        if cols[i] == cols[j] or cols == (UP_Q, UP_Q, DOWN_Q):
            path(b, pts, gluon_w, GLUON, 0.4, 0.4, 0.75, 0.75)
        else:
            ci, cj = lin(cols[i]), lin(cols[j])
            cs = [heat([x + (y - x) * s for x, y in zip(ci, cj)], 0.1) + [0.9] for s in ss]
            ws = [gluon_w * math.sin(math.pi * s) + gluon_w * 0.15 for s in ss]
            b.ribbon(pts, ws, cs)
    for k, (p, q) in enumerate(zip(tip, cols)):
        flame(b, p, qsize, q, rng, curl=1.0 if k % 2 == 0 else -1.0)
    ring(b, V(0, 0), 0.2, core, 0.05, 0.5, 0.95)
    orb(b, V(0, 0), 0.16, "#FFF4FF" if core == PROTON else "#FFFFFF", h=0.8, halo=3.2)


RGB = (COLOUR_R, COLOUR_G, COLOUR_B)
WHITE_CORE = "#E6EAFF"


def concept_demon(b, rng):
    """C: the whirlpool, heat swirling in from blue-violet edges to a white-gold core."""
    arms = 7
    for k in range(arms):
        a0 = k * TAU / arms
        for w, al in ((0.12, 0.35), (0.045, 0.95)):
            pts, ws, cs = [], [], []
            for j in range(90):
                s = j / 89
                r = 0.82 * (1 - s) ** 1.25 + 0.05
                a = a0 + 3.4 * s ** 0.9
                pts.append(V(r * math.cos(a), r * math.sin(a)))
                ws.append(w * (0.35 + 0.9 * math.sin(math.pi * min(1, s * 1.15)) ** 0.7))
                cin = [x + (y - x) * min(1, max(0, (s - 0.2) / 0.6)) for x, y in zip(lin("#6E7BFF"), lin(GOLD))]
                cs.append(heat(cin, 0.2 + 0.7 * s ** 2) + [al * min(1.0, s * 4) * (0.6 + 0.4 * s)])
            b.ribbon(pts, ws, cs)
    for _ in range(26):
        r = rng.uniform(0.25, 0.8)
        a = rng.uniform(0, TAU)
        orb(b, V(r * math.cos(a), r * math.sin(a)), rng.uniform(0.012, 0.024), GOLD if r < 0.5 else "#9FB0FF",
            h=0.5, halo=2.2, a=0.85)
    b.card(V(0, 0), 0.9, C(GOLD, 0.3, 0.35), side=SIDE, up=UP)
    orb(b, V(0, 0), 0.17, "#FFF6E0", h=0.9, halo=3.0)


def concept_lattice(b, rng):
    """D: a carbon atom forming above a glowing hexagonal lattice tile."""
    hx = 0.17
    for q in range(-7, 8):
        for r in range(-7, 8):
            cx = hx * 1.5 * q
            cy = hx * math.sqrt(3) * (r + q / 2)
            dist = math.hypot(cx, cy)
            if dist > 1.05:
                continue
            a = 0.42 * max(0.0, 1 - (dist / 0.95) ** 2)
            if a < 0.02:
                continue
            pts = [V(cx + hx * math.cos(TAU * k / 6), cy + hx * math.sin(TAU * k / 6), -0.05) for k in range(7)]
            b.ribbon(pts, [0.016] * 7, [C(LATTICE, 0.25, a)] * 7)
    b.card(V(0, 0, -0.04), 1.5, C(CARBON, 0.0, 0.18), side=SIDE, up=UP)
    # carbon: period 2 -> inner + outer ring, 4 valence sparks on the outer one
    b.card(V(0, 0), 0.55, C(CARBON, 0.1, 0.4), side=SIDE, up=UP)
    for R, rot, sq, w, al in ((0.36, 0.5, 0.42, 0.03, 0.6), (0.62, -0.55, 0.42, 0.045, 0.95)):
        ring(b, V(0, 0), R, ELECTRON, w, 0.35, al, seg=96, squash=sq, rot=rot)
    for e in range(4):
        t = e * TAU / 4 + 0.4
        orb(b, ellipse_point(V(0, 0), 0.62, 0.42, -0.55, t), 0.05, ELECTRON_CORE, h=0.7, halo=2.6)
    orb(b, V(0, 0), 0.15, CARBON, h=0.6, halo=2.4)
    orb(b, V(0, 0), 0.07, "#F2FFF4", h=0.9, halo=1.6)


BUILDERS = {"A_belt": concept_belt, "B_fusion": concept_fusion, "C_demon": concept_demon,
            "D_lattice": concept_lattice,
            # round 2 (owner pick B, 2026-12-05): red/green/blue colour charge instead of up/down flavour
            "B2_rgb": lambda b, rng: concept_fusion(b, rng, RGB, WHITE_CORE),
            "B3_rgb_bold": lambda b, rng: concept_fusion(b, rng, RGB, WHITE_CORE, (0.17, 0.08), 0.16, 0.055),
            "B4_rgb_frame": lambda b, rng: concept_fusion(b, rng, RGB, WHITE_CORE, (0.17, 0.08), 0.16, 0.055,
                                                          frame=GOLD)}
WARM = {"A_belt": (GOLD, 0.14), "B_fusion": (PROTON, 0.14), "C_demon": (GOLD, 0.1), "D_lattice": (CARBON, 0.1),
        "B2_rgb": (WHITE_CORE, 0.05), "B3_rgb_bold": (WHITE_CORE, 0.05), "B4_rgb_frame": (GOLD, 0.06)}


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


def setup(sc):
    for engine in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT", sc.render.engine):
        try:
            sc.render.engine = engine
            break
        except TypeError:
            continue
    sc.render.resolution_x = sc.render.resolution_y = RES
    try:
        sc.view_settings.view_transform = "Standard"
    except TypeError:
        pass
    world = bpy.data.worlds.new("AppIconWorld")
    sc.world = world
    world.use_nodes = True
    bg = next(n for n in world.node_tree.nodes if n.type == "BACKGROUND")
    bg.inputs["Color"].default_value = lin(SPACE) + [1]
    setup_bloom(sc)


def camera(name, x):
    cd = bpy.data.cameras.new(name)
    cd.type = "ORTHO"
    cd.ortho_scale = 2.0
    cam = bpy.data.objects.new(name, cd)
    bpy.context.collection.objects.link(cam)
    cam.location = (x, 0, 10)
    return cam


def build():
    sc = fresh_scene()
    setup(sc)
    glow = glow_mat("ai_glow", 1.5)
    cams = {}
    for i, key in enumerate(CONCEPTS):
        root = bpy.data.objects.new(f"ai_{key}", None)
        sc.collection.objects.link(root)
        root.location = (i * PITCH, 0, 0)
        bg = Batch()
        backdrop(bg, random.Random(7 + i), *WARM[key])
        bg.build(f"ai_{key}_bg", glow_mat(f"ai_bg_{key}", 1.0), root)
        b = Batch()
        BUILDERS[key](b, random.Random(11 + i))
        b.build(f"ai_{key}_energy", glow, root)
        cams[key] = camera(f"cam_{key}", i * PITCH)
    return sc, cams


def render(sc, cam, filename):
    sc.camera = cam
    OUT.mkdir(parents=True, exist_ok=True)
    sc.render.filepath = os.fspath(OUT / filename)
    bpy.ops.render.render(write_still=True)
    return sc.render.filepath


def render_all(sc, cams, keys=None):
    return [render(sc, cams[k], f"{k}.png") for k in (keys or CONCEPTS)]


if globals().get("APP_ICON_NO_AUTORUN") is not True:
    SC, CAMS = build()


# ---------------------------------------------------------------- final exports (owner pick B3_rgb_bold, 2026-12-05)
FINAL = "B3_rgb_bold"
ADAPTIVE_SCALE = 3.0   # Android adaptive layers: the subject (radius ~0.92) must sit in the 66/108 dp safe circle


def export_final(sc, cams, out_dir):
    """Writes the icon set: full 1024 icon, Android adaptive foreground/background layers, and the bare
    backdrop (the feature graphic samples its colours)."""
    out_dir = pathlib.Path(out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)
    cam = cams[FINAL]
    root = bpy.data.objects[f"ai_{FINAL}"]
    bg_ob = next(c for c in root.children if c.name.endswith("_bg"))
    fg_ob = next(c for c in root.children if c.name.endswith("_energy"))
    sc.render.image_settings.file_format = "PNG"
    sc.camera = cam
    shots = []

    def shot(name, scale, show_bg, show_fg, transparent):
        cam.data.ortho_scale = scale
        bg_ob.hide_render = not show_bg
        fg_ob.hide_render = not show_fg
        sc.render.film_transparent = transparent
        sc.render.image_settings.color_mode = "RGBA" if transparent else "RGB"
        sc.render.filepath = os.fspath(out_dir / name)
        bpy.ops.render.render(write_still=True)
        shots.append(sc.render.filepath)

    # Transparent renders wash the glow colours out (straight alpha + bloom), so every layer is opaque:
    # the adaptive foreground is the whole icon shrunk into the safe zone, over a matching backdrop layer.
    shot("icon_1024.png", 2.0, True, True, False)
    shot("adaptive_fg.png", ADAPTIVE_SCALE, True, True, False)
    shot("adaptive_bg.png", ADAPTIVE_SCALE, True, False, False)
    shot("backdrop.png", 2.0, True, False, False)
    cam.data.ortho_scale = 2.0
    bg_ob.hide_render = fg_ob.hide_render = False
    sc.render.film_transparent = False
    sc.render.image_settings.color_mode = "RGB"
    return shots
