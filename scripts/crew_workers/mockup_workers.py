"""Metallurgy "crew" worker concepts (2026-12-07): hired humans who visibly work the map.

Run inside Blender (MCP execute_blender_code):
    PATH = ".../scripts/crew_workers/mockup_workers.py"
    g = {"__file__": PATH, "RUN": ["A"]}; exec(compile(open(PATH).read(), PATH, "exec"), g)
RUN picks sheets: "A", "B", "C" (concept pose sheets), "scale" (all three at game scale), "roles", "promo".
Default: all. Renders go to renders/ next to this file (gitignored; media stays local).

Every worker is ONE bmesh with two float corner-colour layers and one shared material:
    Col  = base colour (vertex colour)          Emit = emission colour (black = none)
so a later phase can bake meshes straight from build_worker(style, outfit, pose) (see bake_worker()).
Workers are built 1.0 m tall facing -Y with feet on z=0; the game scales them to ~0.36 of a tile.
Budget: < 600 triangles per worker including the prop (printed per build); "A+" is the smooth
high-detail A (about 2.1-2.3k triangles: rounder limbs and head, joints, a face, thumbs, rounded boots).

Look: Metallurgy "Forge glow" (warm dark iron, molten orange). Camera direction (0,-1,1.15) like
scripts/metal_items/mockup_metallurgy.py (about 49 degrees down), Cycles + AgX + compositor bloom.
"""
import math
import os
import random

import bmesh
import bpy
from mathutils import Euler, Matrix, Vector

HERE = os.path.dirname(os.path.abspath(globals().get("__file__", "mockup_workers.py")))
R = os.path.join(HERE, "renders")
os.makedirs(R, exist_ok=True)
def _lin(c):
    return tuple(x / 12.92 if x <= 0.04045 else ((x + 0.055) / 1.055) ** 2.4 for x in c)


BG = _lin((0.09, 0.059, 0.039))     # world_metallurgy background #170f0a (sRGB -> linear)
TILE = _lin((0.2, 0.137, 0.102))    # tile colour #33231a (sRGB -> linear: the real in-game darkness)
CAM_DIR = Vector((0.0, -1.0, 1.15)).normalized()
WORKER_TILE_SCALE = 0.36            # worker height as a fraction of one grid tile
BUDGET = 600
TOOL_SIDES = 4                      # set per style in build_worker (tool handles, small rounds)
LOD2 = False                        # set per style in build_worker ("A-": drop hat/tool details)
EMIT_STRENGTH = 4.0
TRIS = {}                           # sheet log: name -> triangle count

# ================================================================ palette (linear RGB)
SKIN = [(0.62, 0.38, 0.25), (0.42, 0.24, 0.14), (0.25, 0.13, 0.07), (0.75, 0.52, 0.38)]
BLACK = (0.02, 0.02, 0.022)
BOOT = (0.08, 0.05, 0.035)
DENIM = (0.06, 0.09, 0.16)
GREY = (0.2, 0.18, 0.15)
GOLD = (1.0, 0.62, 0.12)
SILVER = (0.75, 0.76, 0.8)
WHITE = (0.85, 0.85, 0.82)
REFLECT = (0.9, 0.9, 0.85)
IRON = (0.12, 0.115, 0.11)
WOOD = (0.35, 0.18, 0.07)
HOT = (1.0, 0.35, 0.05)             # forge-orange emission
QMARK = (1.0, 0.78, 0.15)
INGOT = (0.3, 0.31, 0.34)

# role colour = the hat/top read from the game camera
ROLE = {
    "miner":       dict(hat="hardhat_lamp", hatc=(0.95, 0.62, 0.02), top=(0.3, 0.2, 0.12), pants=(0.12, 0.1, 0.09),
                        prop="pickaxe", label="Miner"),
    "smelter":     dict(hat="hood", hatc=(0.78, 0.78, 0.8), top=(0.78, 0.78, 0.8), pants=(0.6, 0.6, 0.62),
                        prop="ladle", label="Smelter"),
    "forger":      dict(hat="bandana", hatc=(0.75, 0.05, 0.03), top=(0.55, 0.5, 0.45), pants=(0.1, 0.08, 0.07),
                        apron=(0.28, 0.13, 0.05), prop="hammer", label="Forger"),
    "operator":    dict(hat="cap", hatc=(0.05, 0.22, 0.75), top=(0.05, 0.16, 0.5), pants=(0.05, 0.16, 0.5),
                        prop="wrench", label="Power operator"),
    "transporter": dict(hat="cap", hatc=(0.08, 0.55, 0.15), top=(0.08, 0.45, 0.13), pants=DENIM,
                        prop="ingots", label="Transporter"),
    "loader":      dict(hat="cap", hatc=(1.0, 0.3, 0.02), top=(1.0, 0.3, 0.02), pants=DENIM, stripes=REFLECT,
                        prop="crate", label="Loader"),
    "builder":     dict(hat="hardhat", hatc=(0.9, 0.9, 0.88), top=(0.7, 0.9, 0.04), pants=(0.3, 0.22, 0.12),
                        stripes=REFLECT, prop="toolbox", label="Builder"),
}


def outfit(role="transporter", level=2, skin=0):
    """Colours + accessories for a role at promotion level 1..5.
    1 plain overalls (grey, no role colour on the body), 2 role colour, 3 + reflective stripes,
    4 + white trim (cuffs, belt, collar, hat band), 5 + gold trim, gold hat crest and a chest badge."""
    r = ROLE[role]
    o = dict(role=role, level=level, skin=SKIN[skin % len(SKIN)], hat=r["hat"], hatc=r["hatc"], top=r["top"],
             pants=r["pants"], arms=r["top"], boots=BOOT, gloves=(0.3, 0.2, 0.1), apron=r.get("apron"),
             stripes=r.get("stripes"), trim=None, badge=None, prop=r["prop"], label=r["label"])
    if level == 1:
        o.update(top=GREY, arms=GREY, pants=(0.1, 0.09, 0.08), hatc=(0.5, 0.44, 0.32), stripes=None)   # khaki hat: still reads on dark tiles
    if level >= 3 and not o["stripes"]:
        o["stripes"] = REFLECT
    if level >= 4:
        o["trim"] = WHITE
    if level >= 5:
        o.update(trim=GOLD, badge=GOLD, crest=GOLD)   # the hat keeps the role colour; gold crest on top
    return o


# ================================================================ styles (1.0 m tall, feet at z=0)
STYLES = {
    # A: chunky toy - big round head, stubby limbs, mitten hands, smooth
    "A": dict(name="A: chunky toy", foot_h=0.05, thigh=0.12, shin=0.12, torso=0.25, neck=0.015, head_r=0.19,
              upper=0.13, fore=0.12, limb_r=(0.055, 0.045), arm_r=(0.045, 0.04), sides=6, torso_sides=8,
              body=(0.15, 0.12, 0.12, 0.1), shoulder_w=0.15, hip_w=0.065, hand_r=0.05, head_seg=(8, 6),
              foot=(0.085, 0.15, 0.06), flat=False, glow=False),
    # B: slim stylised, faceted (flat shaded, 4-sided limbs, low-poly gem head)
    "B": dict(name="B: slim faceted", foot_h=0.035, thigh=0.22, shin=0.21, torso=0.29, neck=0.03, head_r=0.1,
              upper=0.17, fore=0.16, limb_r=(0.045, 0.03), arm_r=(0.035, 0.025), sides=4, torso_sides=6,
              body=(0.12, 0.08, 0.09, 0.06), shoulder_w=0.13, hip_w=0.06, hand_r=0.032, head_seg=(6, 4),
              foot=(0.055, 0.12, 0.045), flat=True, glow=False),
    # C: "glow" - mid proportions, dark work suit with emissive forge-orange trim (the energy look on a human)
    "C": dict(name="C: glow trim", foot_h=0.045, thigh=0.17, shin=0.16, torso=0.27, neck=0.02, head_r=0.14,
              upper=0.15, fore=0.14, limb_r=(0.05, 0.038), arm_r=(0.04, 0.032), sides=5, torso_sides=6,
              body=(0.14, 0.1, 0.11, 0.08), shoulder_w=0.14, hip_w=0.065, hand_r=0.042, head_seg=(8, 5),
              foot=(0.07, 0.13, 0.055), flat=False, glow=True),
}
# A+: the same chunky toy with ~3x the polygons, spent where it shows: round limbs/torso/head, elbow and
# knee joints, a face (eyes, nose, ears), thumbs on the mittens, rounded boots, smoother tools.
STYLES["A+"] = dict(STYLES["A"], name="A+: chunky toy, smooth", sides=10, torso_sides=12, head_seg=(16, 9),
                    hand_seg=(10, 5), small=8, joints=True, face=True, round_boots=True)
# smooth-shading split angle: rounds stay smooth (A's 8-sided head/hat has 45 deg facets, A- 60), boxes stay sharp.
# Matching the LODs' shading keeps the LOD0 -> LOD1 swap from showing as "round hat turns octagonal".
STYLES["A"]["sharp"] = 50
# A-: LOD2 stand-in (~150-200 tris): 3-sided limbs, 6-sided torso and hat, no neck/face/trim/stripes; keeps the
# hat shape + colour (the role read), the top colour and the tool silhouette. LOD chain: A+ (LOD0) > A (LOD1) > A-.
STYLES["A-"] = dict(STYLES["A"], name="A-: LOD2 stand-in", sides=3, torso_sides=6, head_seg=(6, 3), hand_seg=(4, 2),
                    small=3, lod2=True, sharp=65)

# ================================================================ poses (degrees)
# p = pitch forward, a = abduction (out to the side), e = elbow / knee bend, optional 4th = forearm abduction
POSES = {
    "stand":    dict(la=(0, 8, 10), ra=(0, 8, 10), ll=(0, 3, 0), rl=(0, 3, 0)),
    "walk":     dict(la=(-32, 6, 20), ra=(32, 6, 25), ll=(28, 2, 8), rl=(-22, 2, 35), bob=0.0),
    "carry":    dict(la=(35, 12, 55), ra=(35, 12, 55), ll=(18, 2, 5), rl=(-14, 2, 25), lean=-4, hold="both"),
    "work":     dict(la=(40, 10, 40), ra=(165, 12, 25), ll=(14, 10, 5), rl=(-10, 10, 10), lean=10, hold="right_up"),
    "confused": dict(la=(15, 35, 60), ra=(10, 120, 0, 215), ll=(0, 5, 0), rl=(0, 9, 0), tilt=-12, qmark=True),
    "push":     dict(la=(62, 10, 12), ra=(62, 10, 12), ll=(24, 2, 6), rl=(-24, 2, 30), lean=14, hold="none"),
}
POSE_ORDER = ["stand", "walk", "carry", "work", "confused"]


# ================================================================ mesh builder
class Body:
    """Accumulates coloured low-poly parts into one bmesh."""

    def __init__(self, flat):
        self.bm = bmesh.new()
        self.col = self.bm.loops.layers.float_color.new("Col")
        self.emi = self.bm.loops.layers.float_color.new("Emit")
        self.flat = flat

    def _paint(self, verts, c, e=None):
        faces = {f for v in verts for f in v.link_faces}
        cc = (*c, 1.0)
        ee = (*(e or (0, 0, 0)), 1.0)
        for f in faces:
            for lp in f.loops:
                lp[self.col] = cc
                lp[self.emi] = ee
        return faces

    def seg(self, a, b, r1, r2, c, sides=6, e=None, sq=1.0, roll=0.0, caps=True):
        """Tapered prism from a to b (radius r1 at a, r2 at b). sq squashes the depth axis."""
        a, b = Vector(a), Vector(b)
        d = b - a
        if d.length < 1e-5:
            return
        q = d.to_track_quat("Z", "Y")
        m = Matrix.Translation((a + b) / 2) @ q.to_matrix().to_4x4() @ Matrix.Rotation(roll, 4, "Z") @ \
            Matrix.Diagonal((1, sq, 1, 1))
        v = bmesh.ops.create_cone(self.bm, cap_ends=bool(caps), cap_tris=False, segments=sides, radius1=r1, radius2=r2,
                                  depth=d.length, matrix=m)["verts"]
        if caps in ("top", "bottom"):      # drop the hidden cap (it is inside the next part)
            zs = [(m.inverted() @ x.co).z for x in v]
            drop = min(zs) if caps == "top" else max(zs)
            for f in [f for f in {f for x in v for f in x.link_faces} if len(f.verts) == sides
                      and all(abs((m.inverted() @ x.co).z - drop) < 1e-5 for x in f.verts)]:
                self.bm.faces.remove(f)
        self._paint(v, c, e)

    def ring(self, a, b, r1, r2, c, sides=8, e=None, sq=1.0):
        """Open band (no caps): stripes and trim rings."""
        a, b = Vector(a), Vector(b)
        d = b - a
        m = Matrix.Translation((a + b) / 2) @ d.to_track_quat("Z", "Y").to_matrix().to_4x4() @ \
            Matrix.Diagonal((1, sq, 1, 1))
        v = bmesh.ops.create_cone(self.bm, cap_ends=False, segments=sides, radius1=r1, radius2=r2,
                                  depth=d.length, matrix=m)["verts"]
        self._paint(v, c, e)

    def ball(self, c0, r, c, u=8, v=5, e=None, scale=(1, 1, 1), rot=(0, 0, 0)):
        m = Matrix.Translation(Vector(c0)) @ Euler(rot).to_matrix().to_4x4() @ Matrix.Diagonal((*scale, 1))
        vv = bmesh.ops.create_uvsphere(self.bm, u_segments=u, v_segments=v, radius=r, matrix=m)["verts"]
        self._paint(vv, c, e)

    def dome(self, c0, r, c, u=8, v=3, e=None, scale=(1, 1, 1), rot=(0, 0, 0)):
        """Upper hemisphere with a flat bottom (hats)."""
        m = Matrix.Translation(Vector(c0)) @ Euler(rot).to_matrix().to_4x4() @ Matrix.Diagonal((*scale, 1))
        bm = self.bm
        rings = []
        for j in range(v):
            phi = (math.pi / 2) * j / v
            rings.append([bm.verts.new(m @ Vector((r * math.cos(phi) * math.cos(t), r * math.cos(phi) * math.sin(t),
                                                   r * math.sin(phi))))
                          for t in (math.tau * i / u for i in range(u))])
        top = bm.verts.new(m @ Vector((0, 0, r)))
        new = [top] + [x for rr in rings for x in rr]
        for a_, b_ in zip(rings, rings[1:]):
            for i in range(u):
                bm.faces.new((a_[i], a_[(i + 1) % u], b_[(i + 1) % u], b_[i]))
        for i in range(u):
            bm.faces.new((rings[-1][i], rings[-1][(i + 1) % u], top))
        bm.faces.new(list(reversed(rings[0])))
        self._paint(new, c, e)

    def box(self, c0, size, c, rot=(0, 0, 0), e=None, taper=1.0):
        m = Matrix.Translation(Vector(c0)) @ Euler(rot).to_matrix().to_4x4() @ Matrix.Diagonal((*size, 1))
        v = bmesh.ops.create_cube(self.bm, size=1.0)["verts"]
        for x in v:
            if x.co.z > 0:
                x.co.x *= taper
                x.co.y *= taper
            x.co = m @ x.co
        self._paint(v, c, e)

    def box_ab(self, a, b, w, t, c, e=None, roll=0.0):
        """Box from a to b (a beam/handle): width w, thickness t."""
        a, b = Vector(a), Vector(b)
        d = b - a
        m = Matrix.Translation((a + b) / 2) @ d.to_track_quat("Z", "Y").to_matrix().to_4x4() @ \
            Matrix.Rotation(roll, 4, "Z") @ Matrix.Diagonal((w, t, d.length, 1))
        v = bmesh.ops.create_cube(self.bm, size=1.0)["verts"]
        for x in v:
            x.co = m @ x.co
        self._paint(v, c, e)

    def finish(self, yaw=0.0, loc=(0, 0, 0), scale=1.0):
        bm = self.bm
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        m = Matrix.Translation(Vector(loc)) @ Matrix.Rotation(yaw, 4, "Z") @ Matrix.Scale(scale, 4)
        bmesh.ops.transform(bm, matrix=m, verts=bm.verts)
        return bm


def tri_count(bm):
    return sum(len(f.verts) - 2 for f in bm.faces)


def _limb_dir(side, p, a):
    """Direction of a limb hanging down, swung forward by p and out by a (degrees). Character faces -Y."""
    return Matrix.Rotation(math.radians(-side * a), 3, "Y") @ Matrix.Rotation(math.radians(-p), 3, "X") @ Vector((0, 0, -1))


# ================================================================ the worker
def _leg_ik(S, h0, side, target):
    """Two-bone leg IK: (pitch, abduction, knee) in POSES convention so the ankle lands on target."""
    d = Vector(target) - h0
    T, Sh = S["thigh"], S["shin"]
    th = math.atan2(d.x, -d.z) if abs(d.z) > 1e-6 else 0.0          # leg plane tilt about Y
    a = math.degrees(th) * side                                       # abduction (out = positive)
    dz = -math.hypot(d.x, d.z)                                        # in-plane down component
    D = min(math.hypot(d.y, dz), (T + Sh) * 0.9995)
    phi = math.atan2(-d.y, -dz)                                       # hip->ankle pitch
    al = math.acos(max(-1, min(1, (T * T + D * D - Sh * Sh) / (2 * T * D))))
    be = math.acos(max(-1, min(1, (Sh * Sh + D * D - T * T) / (2 * Sh * D))))
    p = math.degrees(phi + al)
    q = math.degrees(phi - be)
    return (p, a, p - q)


def sole_offset(style):
    """Height of the ankle above the boot sole (anim mode grounds on this instead of the mesh minimum)."""
    S = STYLES[style]
    fz = S["foot"][2]
    return S["foot_h"] * 0.45 + fz * (0.54 if S.get("round_boots") else 0.5)


def build_worker(style="A", o=None, pose="stand", seed=0):
    """Returns (bmesh, info). The whole worker - body, hat, prop, '?' - is one bmesh, vertex coloured.
    pose is a POSES name or a pose dict. Animation keys (all optional, see animate_workers.py):
      base   POSES name the prop logic uses for a dict pose (stand/walk/carry/work/confused)
      hip    (x, y, z) hip offset: bob, sway, crouch       feet   {"ll": (x,y,z), "rl": ...} ankle targets (IK)
      squash torso scale along the spine (volume kept)     twist  upper-body yaw (deg)  turn/nod  head yaw/pitch
      wrist  tool pitch vs the forearm (deg)               troll  tool roll about the view axis (deg)
      pour   ladle cup tilt (deg)   prop_scale  0 hides the prop (topology kept)   extra  fn(B, ctx) for FX
    With "feet" set the worker is grounded on the soles (bob is real) instead of the mesh minimum."""
    S = STYLES[style]
    o = o or outfit()
    if isinstance(pose, str):
        P = dict(POSES[pose])
    else:
        P = dict(POSES[pose.get("base", "stand")])
        P.update(pose)
        pose = pose.get("base", "stand")
    lod2 = S.get("lod2", False)
    glow = S["glow"]
    B = Body(S["flat"])
    sides = S["sides"]
    small = S.get("small", 5)
    global TOOL_SIDES, LOD2
    TOOL_SIDES = S.get("small", 4)
    LOD2 = lod2
    trim_e = None
    if glow:                               # concept C: suit goes dark, role colour moves into the glow trim
        role_c = o["hatc"] if o["level"] > 1 else (0.6, 0.45, 0.3)
        suit = (0.05, 0.045, 0.045) if o["level"] < 5 else (0.08, 0.06, 0.03)
        o = dict(o, top=_mix(o["top"], suit, 0.7), arms=_mix(o["arms"], suit, 0.75), pants=suit)
        trim_e = _mix(role_c, HOT, 0.25) if o["level"] < 5 else GOLD

    lean = math.radians(P.get("lean", 0))
    leg_len = S["thigh"] + S["shin"]
    hip_z = S["foot_h"] + leg_len
    hip = Vector((0, 0, hip_z)) + Vector(P.get("hip", (0, 0, 0)))
    if "feet" in P:
        for side, key in ((-1, "ll"), (1, "rl")):
            P[key] = _leg_ik(S, hip + Vector((side * S["hip_w"], 0, 0)), side, P["feet"][key])
    up = Vector((0, -math.sin(lean), math.cos(lean)))
    chest = hip + up * S["torso"]
    neck = chest + up * S["neck"]
    tilt = math.radians(P.get("tilt", 0))
    head = neck + up * S["head_r"] * 0.95 + Vector((math.sin(tilt) * S["head_r"] * 0.25, 0, 0))

    # ---- legs
    feet = []
    for side, key in ((-1, "ll"), (1, "rl")):
        p, a, kn = P[key]
        h0 = hip + Vector((side * S["hip_w"], 0, 0))
        knee = h0 + _limb_dir(side, p, a) * S["thigh"]
        ankle = knee + _limb_dir(side, p - kn, a) * S["shin"]
        B.seg(h0, knee, S["limb_r"][0], S["limb_r"][0] * 0.88, o["pants"], sides, caps=not lod2)
        B.seg(knee, ankle, S["limb_r"][0] * 0.88, S["limb_r"][1], o["pants"], sides, caps=not lod2)
        if S.get("joints"):
            B.ball(knee, S["limb_r"][0] * 0.9, o["pants"], sides, max(4, sides // 2))
        if glow:
            B.ring(ankle + (knee - ankle) * 0.12, ankle + (knee - ankle) * 0.22, S["limb_r"][1] * 1.12,
                   S["limb_r"][1] * 1.12, trim_e, sides, trim_e)
        fx, fy, fz = S["foot"]
        if S.get("round_boots"):    # rounded toe cap on a flat sole
            fc = ankle + Vector((0, -fy * 0.25, -S["foot_h"] * 0.45))
            B.dome(fc - Vector((0, 0, fz * 0.5)), 0.5, o["boots"], sides, 4, scale=(fx, fy, fz * 1.6))
            B.box(fc - Vector((0, 0, fz * 0.45)), (fx * 1.05, fy * 1.05, fz * 0.18), _mix(o["boots"], BLACK, 0.5))
        else:
            B.box(ankle + Vector((0, -fy * 0.25, -S["foot_h"] * 0.45)), (fx, fy, fz), o["boots"], taper=0.85)
        feet.append(ankle)
    legs_v = set(B.bm.verts)        # vertex sets per part (bmesh reuses freed slots, so no index ranges)

    # ---- torso (hip -> chest, elliptical), overalls/vest colours
    bw, bd, hw, hd = S["body"]
    ts = S["torso_sides"]
    pelvis_top = hip + up * S["torso"] * 0.3
    B.seg(hip - up * 0.03, pelvis_top, hw, hw * 0.98, o["pants"], ts, sq=hd / hw, caps=False if lod2 else "bottom")
    if lod2:    # LOD2: one tapered top block, no stripes/trim/badge
        B.seg(pelvis_top, chest + up * 0.035, hw * 0.98, bw * 0.85, o["top"], ts, sq=bd / bw, caps="top")
        o = dict(o, stripes=None, trim=None, badge=None, crest=None)      # apron kept: part of the forger read
    else:
        B.seg(pelvis_top, chest, hw * 0.98, bw, o["top"], ts, sq=bd / bw, caps=False)
        B.seg(chest, chest + up * 0.035, bw, bw * 0.7, o["top"], ts, sq=bd / bw, caps="top")     # shoulders
    if o.get("stripes"):
        for k in (0.45, 0.7):
            z0 = hip + up * S["torso"] * k
            r = hw * 0.98 + (bw - hw * 0.98) * ((k - 0.3) / 0.7)
            B.ring(z0, z0 + up * 0.03, r * 1.06, r * 1.06, o["stripes"], ts, None, sq=bd / bw)
    if o.get("trim") or glow:
        tc = trim_e if glow else o["trim"]
        B.ring(pelvis_top - up * 0.012, pelvis_top + up * 0.018, hw * 1.06, hw * 1.06, tc, ts, trim_e, sq=hd / hw)   # belt
        B.ring(chest + up * 0.02, chest + up * 0.04, bw * 0.95, bw * 0.75, tc, ts, trim_e, sq=bd / bw)               # collar
    if o.get("apron"):
        B.box(hip + up * S["torso"] * 0.55 + Vector((0, -bd * 1.02, -0.03)), (bw * 1.5, 0.02, S["torso"] * 1.05),
              o["apron"], rot=(-lean, 0, 0), taper=0.8)
    if o.get("badge"):
        B.seg(chest - up * 0.07 + Vector((-bw * 0.4, -bd * 1.0, 0)), chest - up * 0.07 + Vector((-bw * 0.4, -bd * 1.15, 0)),
              0.035, 0.03, o["badge"], small, (0.6, 0.35, 0.05))

    # ---- head + hat
    torso_v = set(B.bm.verts)
    hr = S["head_r"]
    u, v = S["head_seg"]
    if not lod2:
        B.seg(chest, head, hr * 0.35, hr * 0.35, o["skin"], small, caps=False)
    B.ball(head, hr, o["skin"], u, v, scale=(1, 0.95, 1.02))
    if S.get("face") and not glow:
        fwd = Vector((math.sin(tilt) * 0.2, -1, 0)).normalized()
        for sx in (-1, 1):
            B.ball(head + Vector((sx * hr * 0.36, 0, hr * 0.02)) + fwd * hr * 0.86, hr * 0.12, BLACK, 8, 5,
                   scale=(1, 0.6, 1.25))                                                              # eyes
            B.ball(head + Vector((sx * hr * 0.98, 0, -hr * 0.05)), hr * 0.18, o["skin"], 8, 5,
                   scale=(0.5, 0.8, 1))                                                               # ears
        B.ball(head + Vector((0, 0, -hr * 0.18)) + fwd * hr * 0.93, hr * 0.15, _mix(o["skin"], (0.8, 0.35, 0.3), 0.25),
               8, 5)                                                                                  # nose
    if glow:   # eye visor band
        B.ring(head + Vector((0, 0, hr * 0.05)), head + Vector((0, 0, hr * 0.3)), hr * 1.04, hr * 1.02, BLACK, u, None)
    _hat(B, o, head, hr, u, glow, trim_e, tilt)
    if o.get("crest"):      # gold star-ish crest on the hat top: the level-5 read from above
        ctop = head + Vector((0, 0, hr * 1.38))
        B.seg(ctop - Vector((0, 0, hr * 0.12)), ctop + Vector((0, 0, hr * 0.12)), hr * 0.45, hr * 0.2, o["crest"], small,
              (0.8, 0.45, 0.05))
    head_v = set(B.bm.verts) - torso_v

    # ---- arms
    hands = {}
    for side, key in ((-1, "la"), (1, "ra")):
        p, a, el = P[key][:3]
        fa = P[key][3] if len(P[key]) > 3 else a
        sh = chest + Vector((side * S["shoulder_w"], 0, -0.02))
        elbow = sh + _limb_dir(side, p, a) * S["upper"]
        wrist = elbow + _limb_dir(side, p + el, fa) * S["fore"]
        B.seg(sh, elbow, S["arm_r"][0], S["arm_r"][0] * 0.9, o["arms"], sides, caps=not lod2)
        B.seg(elbow, wrist, S["arm_r"][0] * 0.9, S["arm_r"][1], o["arms"], sides, caps=not lod2)
        if S.get("joints"):
            B.ball(sh, S["arm_r"][0] * 1.15, o["arms"], sides, max(4, sides // 2))    # shoulder
            B.ball(elbow, S["arm_r"][0] * 0.9, o["arms"], sides, max(4, sides // 2))
        if o.get("trim") or glow:
            tc = trim_e if glow else o["trim"]
            B.ring(wrist + (elbow - wrist) * 0.1, wrist + (elbow - wrist) * 0.25, S["arm_r"][1] * 1.15,
                   S["arm_r"][1] * 1.15, tc, sides, trim_e)
        hand = wrist + (wrist - elbow).normalized() * S["hand_r"] * 0.6
        hu, hv = S.get("hand_seg", (6, 3))
        B.ball(hand, S["hand_r"], o["gloves"], hu, hv)
        if S.get("face"):           # mitten thumb, pointing forward-in
            tdir = (Vector((-side * 0.5, -1, 0)).normalized() + (wrist - elbow).normalized() * 0.3).normalized()
            B.ball(hand + tdir * S["hand_r"] * 0.85, S["hand_r"] * 0.42, o["gloves"], 8, 5)
        hands[side] = (hand, (wrist - elbow).normalized())

    arms_v = set(B.bm.verts)
    _prop(B, o, P, hands, chest, up, S, pose)
    prop_v = set(B.bm.verts) - arms_v
    if P.get("extra"):          # animation FX (sparks, pour stream): fixed topology, collapsed when off
        P["extra"](B, dict(hands=hands, chest=chest, head=head, hip=hip, up=up, S=S, o=o, P=P))
    body_tris = tri_count(B.bm)
    body_v = set(B.bm.verts)
    if P.get("qmark"):
        _qmark(B, head + Vector((0, 0, hr + 0.24 + P.get("qbob", 0.0))), 0.09, P.get("qspin", 0.0))

    # ---- animation transforms on vertex ranges (built order: legs | torso | head+hat | arms | prop | fx | '?')
    upper = [x for x in B.bm.verts if x not in legs_v]
    if P.get("prop_scale", 1.0) != 1.0 and prop_v:
        part = list(prop_v)
        c = sum((x.co for x in part), Vector()) / len(part)
        for x in part:
            x.co = c + (x.co - c) * P["prop_scale"]
    sq = P.get("squash", 1.0)
    if sq != 1.0:               # along the spine about the hip, volume kept
        k = 1 / math.sqrt(sq)
        M = Matrix.Identity(3) * k
        M += Matrix(tuple(tuple((sq - k) * up[i] * up[j] for j in range(3)) for i in range(3)))
        for x in upper:
            x.co = hip + M @ (x.co - hip)
    if P.get("turn") or P.get("nod"):
        pivot = neck if sq == 1.0 else hip + M @ (neck - hip)
        R = Matrix.Rotation(math.radians(P.get("turn", 0)), 3, "Z") @ Matrix.Rotation(math.radians(-P.get("nod", 0)), 3, "X")
        for x in list(head_v) + [x for x in B.bm.verts if x not in body_v]:
            x.co = pivot + R @ (x.co - pivot)
    if P.get("twist"):
        R = Matrix.Rotation(math.radians(P["twist"]), 3, "Z")
        for x in upper:
            x.co = hip + R @ (x.co - hip)

    if "feet" in P:             # anim mode: soles on z=0, so the hip bob is real
        bmesh.ops.translate(B.bm, verts=B.bm.verts, vec=(0, 0, -(S["foot_h"] - sole_offset(style))))
    else:                       # feet on the ground (stride lifts the hip)
        zmin = min(vv.co.z for vv in B.bm.verts)
        bmesh.ops.translate(B.bm, verts=B.bm.verts, vec=(0, 0, -zmin))
    info = dict(tris=body_tris, icon_tris=tri_count(B.bm) - body_tris, style=style, role=o["role"], level=o["level"], pose=pose,
                hands=hands)
    return B, info


def _mix(a, b, t):
    return tuple(x + (y - x) * t for x, y in zip(a, b))


def _hat(B, o, head, hr, u, glow, trim_e, tilt):
    kind, c = o["hat"], o["hatc"]
    top = head + Vector((0, 0, hr * 0.15))
    rot = (0, tilt * 0.5, 0)
    if kind in ("hardhat", "hardhat_lamp"):
        top = head + Vector((0, 0, hr * 0.3))
        B.dome(top, hr * 1.02, c, u, 2 if LOD2 else 3, rot=rot)
        B.seg(top - Vector((0, 0, 0.012)), top + Vector((0, 0, 0.004)), hr * 1.18, hr * 1.16, c, u, sq=1.0,
              caps="top" if LOD2 else True)
        if LOD2:
            return
        B.box(top + Vector((0, 0, hr * 0.95)), (hr * 0.22, hr * 1.4, hr * 0.16), _mix(c, WHITE, 0.2))   # ridge
        if o.get("trim"):
            B.ring(top + Vector((0, 0, 0.004)), top + Vector((0, 0, hr * 0.25)), hr * 1.04, hr * 1.0,
                   o["trim"], u, trim_e if glow else None)
        if kind == "hardhat_lamp":
            B.seg(top + Vector((0, -hr * 1.05, hr * 0.4)), top + Vector((0, -hr * 1.25, hr * 0.42)), hr * 0.22,
                  hr * 0.24, (1, 0.95, 0.7), max(6, TOOL_SIDES), (1.0, 0.85, 0.5))
    elif kind == "cap":
        top = head + Vector((0, 0, hr * 0.35))
        B.dome(top, hr * (1.06 if LOD2 else 0.97), c, u, 2 if LOD2 else 3, rot=rot)     # LOD2: cover the 6-sided head
        B.box(top + Vector((0, -hr * 0.92, hr * 0.12)), (hr * 0.95, hr * 0.5, hr * 0.07), c, rot=(-0.25, 0, 0))
        if o.get("trim"):
            B.ring(top + Vector((0, 0, 0.0)), top + Vector((0, 0, hr * 0.22)), hr * 1.08, hr * 1.04,
                   o["trim"], u, trim_e if glow else None)
    elif kind == "hood":     # aluminised hood + dark (glowing in C) visor
        B.dome(head - Vector((0, 0, hr * 0.15)), hr * 1.2, c, u, 2 if LOD2 else 3, scale=(1, 1, 1.15))
        B.seg(head - Vector((0, 0, hr * 1.25)), head - Vector((0, 0, hr * 0.15)), hr * 1.35, hr * 1.2, c, u,
              caps="bottom" if LOD2 else True)
        B.box(head + Vector((0, -hr * 1.08, hr * 0.0)), (hr * 1.3, hr * 0.12, hr * 0.7), (0.1, 0.06, 0.02),
              e=HOT if glow else (0.25, 0.08, 0.0))
    elif kind == "bandana":
        B.ring(top - Vector((0, 0, hr * 0.05)), top + Vector((0, 0, hr * 0.3)), hr * 1.06, hr * 0.98, c, u)
        B.dome(top + Vector((0, 0, hr * 0.25)), hr * (1.04 if LOD2 else 0.93), c, u, 2, scale=(1, 1, 0.8))   # LOD2: covers the 6-sided head
        B.box(head + Vector((0, hr * 1.05, hr * 0.1)), (hr * 0.35, hr * 0.2, hr * 0.6), c, rot=(0.4, 0, 0))  # knot tails


def _prop(B, o, P, hands, chest, up, S, pose):
    """Role tool. hold: both (stack in front), right_up (swing tool overhead), none (hands free)."""
    hold = P.get("hold")
    prop = o["prop"]
    (lh, ld), (rh, rd) = hands[-1], hands[1]
    if pose == "carry" or (hold == "both" and prop in ("ingots", "crate")):
        mid = (lh + rh) / 2 + Vector((0, 0, 0.02))
        if prop == "crate":
            B.box(mid + Vector((0, 0, 0.06)), (0.24, 0.16, 0.14), WOOD)
            if not LOD2:
                B.box(mid + Vector((0, -0.081, 0.06)), (0.2, 0.005, 0.03), (0.6, 0.4, 0.15))
        elif LOD2:
            B.box(mid + Vector((0, 0, 0.055)), (0.2, 0.2, 0.11), INGOT, taper=0.85)
        else:
            ingot_stack(B, mid + Vector((0, 0, 0.0)), 4)
        return
    if hold == "none" or pose in ("walk", "stand", "confused"):
        if pose in ("stand", "walk") and prop in ("toolbox",):
            B.box(rh + Vector((0, 0, -0.07)), (0.07, 0.15, 0.08), (0.75, 0.1, 0.05))
            B.box_ab(rh + Vector((0, -0.04, -0.02)), rh + Vector((0, 0.04, -0.02)), 0.012, 0.012, IRON)
        elif pose in ("stand", "walk") and prop not in ("ingots", "crate"):
            _tool(B, prop, rh, Vector((0, -0.25, -0.97)).normalized(), short=True)
        return
    if hold == "right_up":
        d = Matrix.Rotation(math.radians(P.get("troll", 0)), 3, "Y") @ \
            Matrix.Rotation(math.radians(-P.get("wrist", 0)), 3, "X") @ rd
        tool = prop if prop not in ("ingots", "crate", "toolbox") else ("hammer" if prop == "toolbox" else "shovel")
        _tool(B, tool, rh, d, pour=P.get("pour", 0.0))


def _tool(B, prop, hand, d, short=False, pour=0.0):
    """Tools are built along d from the hand: handle then head."""
    L = 0.28 if short else 0.34
    tip = hand + d * L * 0.75
    butt = hand - d * L * 0.25
    side = d.cross(Vector((1, 0, 0)))
    if side.length < 1e-3:
        side = Vector((0, 1, 0))
    side.normalize()
    if prop == "pickaxe":
        B.seg(butt, tip, 0.014, 0.014, WOOD, TOOL_SIDES)
        B.box_ab(tip + side * 0.12, tip - side * 0.12, 0.03, 0.025, (0.4, 0.4, 0.42))
    elif prop == "hammer":
        B.seg(butt, tip, 0.014, 0.014, WOOD, TOOL_SIDES)
        B.box_ab(tip + side * 0.08, tip - side * 0.08, 0.085, 0.075, (0.25, 0.24, 0.24))
    elif prop == "shovel":
        B.seg(butt, tip, 0.013, 0.013, WOOD, TOOL_SIDES)
        B.box(tip + d * 0.06, (0.1, 0.02, 0.12), (0.4, 0.4, 0.42), rot=d.to_track_quat("Z", "Y").to_euler())
    elif prop == "ladle":   # long iron ladle with glowing melt in the cup
        B.seg(butt, tip + d * 0.08, 0.011, 0.011, IRON, TOOL_SIDES)
        cup = tip + d * 0.12
        ax = Matrix.Rotation(math.radians(-pour), 3, "X") @ Vector((0, 0, 1))     # pour tilts the cup forward
        cs = 5 if LOD2 else max(8, TOOL_SIDES + 4)
        B.seg(cup - ax * 0.03, cup + ax * 0.04, 0.04, 0.065, IRON, cs, caps="bottom" if LOD2 else True)
        B.seg(cup + ax * 0.035, cup + ax * 0.042, 0.06, 0.06, HOT, cs, HOT, caps="top" if LOD2 else True)
    elif prop == "wrench":
        B.box_ab(butt, tip, 0.04, 0.02, (0.45, 0.45, 0.5))
        B.box_ab(tip - side * 0.05, tip + side * 0.05, 0.07, 0.025, (0.45, 0.45, 0.5))
        if LOD2:
            return
        B.box_ab(tip + d * 0.03 - side * 0.04, tip + d * 0.05 - side * 0.04, 0.02, 0.02, (0.45, 0.45, 0.5))
        B.box_ab(tip + d * 0.03 + side * 0.04, tip + d * 0.05 + side * 0.04, 0.02, 0.02, (0.45, 0.45, 0.5))


def ingot_stack(B, base, n=4, glow_top=False):
    """Trapezoid ingots, alternating rows. ~12 tris each."""
    rows = [(-0.045, 0), (0.045, 0)] if n >= 2 else [(0, 0)]
    k = 0
    for layer in range(2):
        for x, _ in rows:
            if k >= n:
                break
            if layer == 0:
                B.box(base + Vector((x * 1.3, 0, 0.03)), (0.11, 0.2, 0.055), INGOT, taper=0.8)
            else:
                B.box(base + Vector((0, x * 1.3, 0.085)), (0.2, 0.11, 0.055), INGOT, rot=(0, 0, 0), taper=0.8)
            k += 1


def _qmark(B, c0, s, spin=0.0):
    """A chunky 3D '?' (arc of prism segments + dot), emissive yellow; faces -Y. spin = yaw wobble (deg)."""
    c0 = Vector(c0)
    R = Matrix.Rotation(math.radians(spin), 3, "Z")
    n, sides = (4, 3) if LOD2 else (6, 5)
    pts = []
    for i in range(n):
        t = math.radians(160 - i * 250 / (n - 1))
        pts.append(c0 + R @ Vector((math.cos(t) * s, 0, math.sin(t) * s + s * 0.6)))
    pts.append(c0 + Vector((0, 0, -s * 0.35)))
    for a, b in zip(pts, pts[1:]):
        B.seg(a, b, s * 0.28, s * 0.28, QMARK, sides, QMARK)
    B.ball(c0 + Vector((0, 0, -s * 0.95)), s * 0.32, QMARK, 4 if LOD2 else 6, 3 if LOD2 else 4, QMARK)


def hand_cart(B, base, yaw=0.0):
    """Two-wheel hand cart with an ingot load (the transporter's upgrade over carrying)."""
    m = Matrix.Translation(Vector(base)) @ Matrix.Rotation(yaw, 4, "Z")
    tray = m @ Vector((0, 0, 0.14))
    B.box(tray, (0.3, 0.36, 0.05), WOOD, rot=(0, 0, yaw))
    for s in (-1, 1):
        w = m @ Vector((s * 0.17, 0.05, 0.08))
        B.seg(w - (m.to_3x3() @ Vector((0.02, 0, 0))), w + (m.to_3x3() @ Vector((0.02, 0, 0))), 0.08, 0.08, IRON, 8)
        B.box_ab(m @ Vector((s * 0.12, 0.16, 0.16)), m @ Vector((s * 0.12, 0.42, 0.42)), 0.02, 0.02, WOOD)
    ingot_stack(B, m @ Vector((0, 0.02, 0.165)), 4)


# ================================================================ scene
def reset():
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    for coll in (bpy.data.meshes, bpy.data.materials, bpy.data.curves, bpy.data.lights, bpy.data.cameras,
                 bpy.data.node_groups):
        for x in list(coll):
            if x.users == 0:
                coll.remove(x)


def engine(samples=48):
    s = bpy.context.scene
    try:
        s.render.engine = "CYCLES"
    except TypeError as e:
        print(e)
    s.cycles.samples = samples
    s.cycles.use_denoising = True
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
    env.inputs[0].default_value = (0.5, 0.4, 0.32, 1)
    env.inputs[1].default_value = 0.35
    nt.links.new(lp.outputs["Is Camera Ray"], mix.inputs["Fac"])
    nt.links.new(env.outputs[0], mix.inputs[1])
    nt.links.new(cam.outputs[0], mix.inputs[2])
    nt.links.new(mix.outputs[0], out.inputs["Surface"])
    try:
        tree = bpy.data.node_groups.new("crew_bloom", "CompositorNodeTree")
        s.compositing_node_group = tree
        rl = tree.nodes.new("CompositorNodeRLayers")
        gl = tree.nodes.new("CompositorNodeGlare")
        tree.interface.new_socket("Image", in_out="OUTPUT", socket_type="NodeSocketColor")
        go = tree.nodes.new("NodeGroupOutput")
        for name, val in (("Type", "Bloom"), ("Threshold", 1.2), ("Strength", 0.45), ("Size", 0.4)):
            if name in gl.inputs:
                try:
                    gl.inputs[name].default_value = val
                except Exception:
                    pass
        tree.links.new(rl.outputs["Image"], gl.inputs["Image"])
        tree.links.new(gl.outputs["Image"], go.inputs[0])
    except Exception as e:
        print("no bloom:", e)


def worker_material():
    """The one shared worker material: vertex colour base + vertex colour emission."""
    m = bpy.data.materials.get("MAT_Worker")
    if m:
        return m
    m = bpy.data.materials.new("MAT_Worker")
    m.use_nodes = True
    nt = m.node_tree
    p = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    a = nt.nodes.new("ShaderNodeAttribute")
    a.attribute_name = "Col"
    e = nt.nodes.new("ShaderNodeAttribute")
    e.attribute_name = "Emit"
    nt.links.new(a.outputs["Color"], p.inputs["Base Color"])
    nt.links.new(e.outputs["Color"], p.inputs["Emission Color"])
    p.inputs["Emission Strength"].default_value = EMIT_STRENGTH
    p.inputs["Roughness"].default_value = 0.6
    return m


def P_(name, base, rough=0.6, metal=0.0, emit=None, es=0.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    p = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    p.inputs["Base Color"].default_value = (*base, 1)
    p.inputs["Roughness"].default_value = rough
    p.inputs["Metallic"].default_value = metal
    if emit:
        p.inputs["Emission Color"].default_value = (*emit, 1)
        p.inputs["Emission Strength"].default_value = es
    return m


def to_object(name, B, flat, mat=None, sharp=40):
    bm = B.bm
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    for poly in me.polygons:
        poly.use_smooth = not flat
    if not flat:
        try:
            me.set_sharp_from_angle(angle=math.radians(sharp))
        except Exception:
            pass
    me.materials.append(mat or worker_material())
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    return o


def place_worker(name, style, o, pose, loc, yaw=0.0, scale=1.0):
    B, info = build_worker(style, o, pose)
    B.finish(yaw, loc, scale)
    TRIS[name] = info["tris"]
    return to_object(name, B, STYLES[style]["flat"], sharp=STYLES[style].get("sharp", 40)), info


def bake_worker(style, role, level, pose):
    """For later phases: returns a Blender mesh (1 m tall, facing -Y, Col/Emit corner colours)."""
    B, info = build_worker(style, outfit(role, level), pose)
    B.finish()
    me = bpy.data.meshes.new(f"SM_Worker_{style}_{role}_{level}_{pose}")
    B.bm.to_mesh(me)
    B.bm.free()
    return me, info


def lights(center, span, warm=None):
    c = Vector(center)
    for name, e, size, col, off in (("Key", 22, 0.8, (1.0, 0.88, 0.75), (0.7, -0.6, 1.1)),
                                    ("Rim", 10, 1.0, (0.55, 0.7, 1.0), (-0.8, 0.9, 0.7))):
        L = bpy.data.objects.new("LGT_" + name, bpy.data.lights.new("LGT_" + name, "AREA"))
        L.data.energy = e * span * span
        L.data.size = span * size
        L.data.color = col
        L.location = c + Vector(off) * span
        L.rotation_euler = (L.location - c).to_track_quat("Z", "Y").to_euler()
        bpy.context.scene.collection.objects.link(L)


def point_light(loc, energy, color=(1.0, 0.45, 0.12), r=0.3):
    L = bpy.data.objects.new("LGT_Glow", bpy.data.lights.new("LGT_Glow", "POINT"))
    L.data.energy = energy
    L.data.color = color
    L.data.shadow_soft_size = r
    L.location = loc
    bpy.context.scene.collection.objects.link(L)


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
    s.render.resolution_percentage = 100


def render(name):
    s = bpy.context.scene
    s.render.filepath = os.path.join(R, name)
    bpy.ops.render.render(write_still=True)
    print("wrote", s.render.filepath)


def label(text, loc, size=0.3):
    cu = bpy.data.curves.new("lbl", "FONT")
    cu.body = text
    cu.size = size
    cu.align_x = "CENTER"
    o = bpy.data.objects.new("lbl", cu)
    bpy.context.scene.collection.objects.link(o)
    o.location = loc
    o.rotation_euler = CAM_DIR.to_track_quat("Z", "Y").to_euler()
    m = bpy.data.materials.get("MAT_Label") or P_("MAT_Label", (1, 1, 1), emit=(0.9, 0.85, 0.8), es=1.2)
    cu.materials.append(m)
    return o


def tiles(x0, y0, nx, ny, t=1.0, seed=1, gap=0.05):
    """Dark Metallurgy ground tiles (one mesh, vertex coloured, slight per-tile variation)."""
    rnd = random.Random(seed)
    B = Body(True)
    for i in range(nx):
        for j in range(ny):
            k = rnd.uniform(0.85, 1.12)
            B.box((x0 + (i + 0.5) * t, y0 + (j + 0.5) * t, -0.04 * t), (t - gap * t, t - gap * t, 0.08 * t),
                  tuple(c * k for c in TILE))
    o = to_object("SM_Tiles", B, True, bpy.data.materials.get("MAT_Tile") or _tile_mat())
    return o


def _tile_mat():
    m = P_("MAT_Tile", (1, 1, 1), 0.85)
    nt = m.node_tree
    a = nt.nodes.new("ShaderNodeAttribute")
    a.attribute_name = "Col"
    p = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    nt.links.new(a.outputs["Color"], p.inputs["Base Color"])
    return m


def floor(z=-0.09):
    bpy.ops.mesh.primitive_plane_add(size=300, location=(0, 0, z))
    bpy.context.active_object.data.materials.append(P_("MAT_Floor", tuple(c * 0.7 for c in BG), 0.95))


def furnace(c, t=1.0):
    """Stand-in for the Metallurgy crucible furnace (2x2 tiles): octagonal iron body, glowing crucible, mould row."""
    c = Vector(c)
    iron = P_("MAT_FIron", (0.11, 0.105, 0.1), 0.4, 0.8)
    melt = P_("MAT_FMelt", (0.05, 0.02, 0.01), 0.3, 0, HOT, 4)
    B = Body(False)
    B.seg(c, c + Vector((0, 0, 0.7 * t)), 0.62 * t, 0.5 * t, IRON, 8)
    B.seg(c + Vector((0, 0, 0.7 * t)), c + Vector((0, 0, 0.8 * t)), 0.56 * t, 0.56 * t, (0.2, 0.18, 0.16), 8)
    B.seg(c + Vector((0, 0, 0.8 * t)), c + Vector((0, 0, 1.25 * t)), 0.18 * t, 0.12 * t, IRON, 8)
    for k in range(8):
        a = k / 8 * math.tau + math.pi / 8
        B.box(c + Vector((math.cos(a) * 0.55 * t, math.sin(a) * 0.55 * t, 0.35 * t)), (0.08 * t, 0.08 * t, 0.7 * t),
              (0.18, 0.16, 0.14), rot=(0, 0, a))
    o = to_object("SM_Furnace", B, False, iron)
    _a = nt_attr(iron)
    m2 = bpy.data.meshes.new("melt")
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=True, segments=16, radius1=0.4 * t, radius2=0.4 * t, depth=0.02,
                          matrix=Matrix.Translation(c + Vector((0, 0, 0.81 * t))))
    bmesh.ops.create_cone(bm, cap_ends=True, segments=8, radius1=0.15 * t, radius2=0.15 * t, depth=0.02,
                          matrix=Matrix.Translation(c + Vector((0.0, -0.75 * t, 0.12 * t))))
    for k in range(3):
        bmesh.ops.create_cube(bm, size=1, matrix=Matrix.Translation(c + Vector(((k - 1) * 0.3 * t, -1.05 * t, 0.07 * t)))
                              @ Matrix.Diagonal((0.22 * t, 0.14 * t, 0.06 * t, 1)))
    bm.to_mesh(m2)
    bm.free()
    m2.materials.append(melt)
    om = bpy.data.objects.new("SM_Melt", m2)
    bpy.context.scene.collection.objects.link(om)
    point_light(c + Vector((0, -0.6 * t, 1.2 * t)), 25 * t * t)
    return o


def nt_attr(m):
    nt = m.node_tree
    a = nt.nodes.new("ShaderNodeAttribute")
    a.attribute_name = "Col"
    p = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    nt.links.new(a.outputs["Color"], p.inputs["Base Color"])
    return a


# ================================================================ sheets
def sheet_concept(style):
    reset()
    engine(48)
    S = STYLES[style]
    gap = 1.25
    n = len(POSE_ORDER)
    o = outfit("transporter", 2)
    tiles(-n * gap / 2 - 0.2, -0.9, int(n * gap / 0.62) + 1, 3, 0.62, seed=3, gap=0.04)
    floor()
    for k, pose in enumerate(POSE_ORDER):
        x = (k - (n - 1) / 2) * gap
        yaw = math.radians(-35) if pose in ("walk", "carry", "work") else math.radians(-12)
        oo = o if pose != "work" else outfit("miner", 2)
        ob, info = place_worker(f"W_{style}_{pose}", style, oo, pose, (x, 0, 0), yaw)
        extra = f" + {info['icon_tris']} '?'" if info["icon_tris"] else ""
        label(f"{pose}  {info['tris']} tris{extra}", (x, -0.75, 0), 0.12)
        print(style, pose, info["tris"], "tris")
    label(S["name"] + "  (transporter, miner at work)", (0, -1.05, 0), 0.16)
    lights((0, 0, 0.5), 5)
    camera((0, -0.25, 0.25), n * gap * 1.02, (2000, 700))
    render(f"concept_{style}.png")


def sheet_scale():
    """All three concepts at game scale: 1 tile = 1 unit, worker 0.36 tall, phone-ish pixel density."""
    reset()
    engine(48)
    T = 1.0
    W = 7
    rnd = random.Random(7)
    plan = [("transporter", "carry"), ("transporter", "walk"), ("miner", "work"), ("forger", "work"),
            ("loader", "carry"), ("builder", "walk"), ("smelter", "stand"), ("transporter", "confused"),
            ("operator", "walk"), ("transporter", "walk")]
    spots = [(1.4, 1.2), (2.6, 1.6), (4.6, 3.6), (1.7, 3.3), (5.4, 1.2), (3.6, 0.6), (2.9, 3.7), (5.8, 2.6),
             (0.7, 0.5), (4.2, 2.2)]
    for k, style in enumerate("ABC"):
        x0 = (k - 1) * (W + 0.6) - W / 2
        tiles(x0, -0.5, W, 5, T, seed=10 + k)
        furnace(Vector((x0 + 3.5, 3.0, 0)), T)
        for j, ((role, pose), (sx, sy)) in enumerate(zip(plan, spots)):
            yaw = rnd.uniform(-math.pi, math.pi) if pose == "walk" else rnd.uniform(-0.6, 0.6)
            if pose == "confused":
                yaw = 0.2
            place_worker(f"W_{style}_{j}", style, outfit(role, rnd.choice((1, 2, 2, 2, 3, 3, 4, 5)), j), pose,
                         (x0 + sx, sy - 0.5, 0), yaw, WORKER_TILE_SCALE * T)
        label(STYLES[style]["name"], (x0 + W / 2, -1.0, 0), 0.32)
    floor()
    lights((0, 2, 0), 14)
    camera((0, 2.0, 0), 3 * W + 1.6, (3240, 880))   # ~140 px per tile: a 1080p phone showing ~7.7 tiles
    render("scale_ABC.png")


def sheet_roles(style):
    reset()
    engine(48)
    roles = list(ROLE)
    gap = 1.15
    n = len(roles)
    tiles(-n * gap / 2 - 0.2, -0.9, int(n * gap / 0.62) + 1, 3, 0.62, seed=4, gap=0.04)
    floor()
    poses = {"miner": "work", "smelter": "stand", "forger": "work", "operator": "stand", "transporter": "carry",
             "loader": "carry", "builder": "stand"}
    for k, role in enumerate(roles):
        x = (k - (n - 1) / 2) * gap
        ob, info = place_worker(f"W_role_{role}", style, outfit(role, 2, k), poses[role], (x, 0, 0),
                                math.radians(-25))
        label(f"{ROLE[role]['label']}  {info['tris']}", (x, -0.75, 0), 0.11)
        print("role", role, info["tris"], "tris")
    # transporter with the hand cart (later upgrade), behind the line
    B, info = build_worker(style, outfit("transporter", 2), "push")
    hand_cart(B, Vector((0, -0.66, 0)), 0)
    B.finish(math.radians(-60), (n * gap / 2 + 0.55, 0.35, 0))
    TRIS["transporter+cart"] = info["tris"]
    to_object("W_cart", B, STYLES[style]["flat"])
    label(f"+ hand cart {tri_count_obj('W_cart')}", (n * gap / 2 + 0.55, -0.75, 0), 0.11)
    label(f"Roles - concept {style}", (0, -1.05, 0), 0.16)
    lights((0, 0, 0.5), 6)
    camera((0.3, -0.25, 0.25), n * gap + 1.6, (2200, 620))
    render(f"roles_{style}.png")


def tri_count_obj(name):
    me = bpy.data.objects[name].data
    me.calc_loop_triangles()
    return len(me.loop_triangles)


def sheet_promo(style):
    reset()
    engine(48)
    gap = 1.0
    tiles(-3.2, -0.9, 11, 4, 0.62, seed=5, gap=0.04)
    floor()
    names = ["1 plain", "2 role colour", "3 striped", "4 trimmed", "5 gold + badge"]
    for k in range(5):
        x = (k - 2) * gap
        ob, info = place_worker(f"W_promo_{k}", style, outfit("transporter", k + 1, 0), "stand", (x, 0, 0),
                                math.radians(-15))
        label(f"{names[k]}  {info['tris']}", (x, -0.75, 0), 0.11)
        print("promo", k + 1, info["tris"], "tris")
    # the same five at game scale, bottom right
    for k in range(5):
        place_worker(f"W_promo_s{k}", style, outfit("transporter", k + 1, 0), "walk",
                     (-0.9 + k * 0.45, 1.3, 0), math.radians(-30), WORKER_TILE_SCALE)
    label("same at game scale", (0, 0.95, 0), 0.09)
    label(f"Promotion - transporter, concept {style}", (0, -1.05, 0), 0.15)
    lights((0, 0, 0.5), 5)
    camera((0, 0.05, 0.3), 5.6, (1800, 800))
    render(f"promotion_{style}.png")


def sheet_detail():
    """A next to A+: three roles close up, then the same at game scale (bottom)."""
    reset()
    engine(48)
    tiles(-4.2, -0.9, 14, 5, 0.62, seed=6, gap=0.04)
    floor()
    picks = [("miner", 2, "work"), ("transporter", 3, "carry"), ("forger", 5, "work")]
    for k, style in enumerate(("A", "A+")):
        x0 = -1.85 + k * 3.7
        for j, (role, lvl, pose) in enumerate(picks):
            x = x0 + (j - 1) * 1.05
            ob, info = place_worker(f"W_d_{style}_{j}", style, outfit(role, lvl, j), pose, (x, 0, 0), math.radians(-25))
            label(f"{info['tris']}", (x, -0.72, 0), 0.11)
            print("detail", style, role, info["tris"], "tris")
            place_worker(f"W_ds_{style}_{j}", style, outfit(role, lvl, j), pose, (x0 - 0.4 + j * 0.4, 1.45, 0),
                         math.radians(-25), WORKER_TILE_SCALE)
        label(STYLES[style]["name"], (x0, -1.0, 0), 0.15)
    label("same at game scale", (0, 1.1, 0), 0.09)
    lights((0, 0, 0.5), 6)
    camera((0, 0.15, 0.3), 7.6, (2200, 900))
    render("detail_A_vs_Aplus.png")


RECOMMENDED = globals().get("STYLE", "A")
SHEETS = {"A": lambda: sheet_concept("A"), "B": lambda: sheet_concept("B"), "C": lambda: sheet_concept("C"),
          "A+": lambda: sheet_concept("A+"), "detail": sheet_detail, "scale": sheet_scale, "roles": lambda: sheet_roles(RECOMMENDED), "promo": lambda: sheet_promo(RECOMMENDED)}
for _s in globals().get("RUN", list(SHEETS)):
    SHEETS[_s]()
print("TRIS", TRIS)
