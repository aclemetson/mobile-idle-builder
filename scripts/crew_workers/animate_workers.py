"""Crew worker animation loops + LOD chain (2026-12-07), built on mockup_workers.py.

Run inside Blender (MCP execute_blender_code):
    PATH = ".../scripts/crew_workers/animate_workers.py"
    g = {"__file__": PATH, "ARUN": ["walk"]}; exec(compile(open(PATH, encoding="utf-8").read(), PATH, "exec"), g)
ARUN picks jobs (default none): any LOOPS name (a close-up clip), "busy" (game-scale scene), "lod_sheet",
"pop" (LOD zoom-out pop check), "budget" (prints tris/verts/memory). Clips take FRAMES=(start, end) to render
in chunks; ENCODE=True turns a finished frame folder into MP4 + GIF with the system ffmpeg.
Renders go to renders/anim/ (gitignored; media stays local).

How it animates: no armature. Every loop is a function of phase t in [0, 1) that returns a pose dict for
build_worker (limb angles, hip offset, IK foot targets, squash, twist, head turn/nod, tool wrist ...).
A loop of N frames samples t = i / N and rebuilds the mesh, exactly how the game bakes its flipbooks:
N frozen meshes per loop, the renderer picks frame floor(time * fps) % N. Topology is constant inside a
loop (hidden parts collapse instead of vanishing), so the frames can also go into a vertex-animation
texture and be lerped on the GPU.

Walk: feet are IK targets. A stance foot slides back at exactly the walk speed (no foot sliding when the
game moves the worker at WALK_SPEED); the swing foot eases forward on an arc. Hip bob is lowest just after
contact (down) and highest at passing (up); arms swing opposite the legs, a few % late (overlap).
Work loops: keyed poses with anticipation (wind-up hold), ease-in strikes, an impact squash, a rebound
and sparks for a few frames (follow-through).
"""
import math
import os
import shutil
import subprocess

import bmesh
import bpy
from mathutils import Matrix, Vector

_HERE = os.path.dirname(os.path.abspath(globals().get("__file__", "animate_workers.py")))
_MW = os.path.join(_HERE, "mockup_workers.py")
_G = globals()
_G["RUN"] = []                       # load the builder only, no sheets
exec(compile(open(_MW, encoding="utf-8").read(), _MW, "exec"), _G)

RA = os.path.join(_HERE, "renders", "anim")
os.makedirs(RA, exist_ok=True)
SCENE_FPS = 30
TOOL_LEN = 0.34                      # _tool(): long tool length (tip at 0.75 L from the hand)


# ================================================================ interpolation
def ease(u, kind="io"):
    if kind == "in":                 # accelerate into the key (strikes)
        return u * u
    if kind == "out":                # decelerate into the key (lifts, settles)
        return 1 - (1 - u) * (1 - u)
    if kind == "lin":
        return u
    return u * u * (3 - 2 * u)       # ease in/out (holds, turns)


def _lerp(a, b, e):
    if isinstance(a, (tuple, list)):
        return tuple(x + (y - x) * e for x, y in zip(a, b))
    return a + (b - a) * e


STEP = {"fx", "stream", "prop_scale"}   # switched, never blended (sparks, pour stream, a placed crate)


def keyed(keys, t, defaults):
    """keys: [(time, {field: value}, ease into this key)], times in [0, 1), cyclic. Missing fields hold the
    previous key's value (or the default), so every key is complete before blending."""
    full = []
    cur = dict(defaults)
    for tk, vals, ek in keys:
        cur = dict(cur, **vals)
        full.append((tk, dict(cur), ek))
    n = len(full)
    for k in range(n):
        t0, v0, _ = full[k]
        t1, v1, e1 = full[(k + 1) % n]
        span = (t1 - t0) % 1.0 or 1.0
        u = (t - t0) % 1.0
        if u < span - 1e-9 or n == 1:
            u /= span
            e = ease(u, e1)
            return {f: (v0[f] if f in STEP else _lerp(v0[f], v1[f], e)) for f in v0}
    return dict(full[0][1])


def wave(t, cycles=1.0, phase=0.0):
    return math.sin(math.tau * (cycles * t - phase))


# ================================================================ helpers
def stand_feet(S, wide=0.0, fwd=(0.0, 0.0)):
    x = S["hip_w"] + 0.0125 + wide
    return {"ll": (-x, fwd[0], S["foot_h"]), "rl": (x, fwd[1], S["foot_h"])}


def tool_frame(ctx):
    """Right hand and tool direction as _prop() builds them (for FX attached to the tool)."""
    P = ctx["P"]
    hand, rd = ctx["hands"][1]
    d = Matrix.Rotation(math.radians(P.get("troll", 0)), 3, "Y") @ \
        Matrix.Rotation(math.radians(-P.get("wrist", 0)), 3, "X") @ rd
    return hand, d


SPARK_DIRS = [Vector(v).normalized() for v in ((1, -0.3, 0.9), (-1, -0.4, 0.8), (0.3, -1, 1.1), (-0.4, 0.6, 1.0),
                                                 (0.9, 0.5, 0.6))]


def fx_sparks(B, ctx):
    """Impact sparks at the tool head; P['fx'] = burst age 0..1 (0 = off: collapsed, same topology)."""
    hand, d = tool_frame(ctx)
    head = hand + d * TOOL_LEN * 0.75
    a = ctx["P"].get("fx", 0.0)
    on = a > 0
    for k, sd in enumerate(SPARK_DIRS[:2] if _G.get("LOD2") else SPARK_DIRS):     # LOD2: 2 sparks
        r = (0.03 + 0.16 * a) * (0.7 + 0.1 * k) if on else 0.0
        size = 0.03 * (1.1 - 0.7 * a) if on else 1e-5
        c = head + sd * r - Vector((0, 0, 0.12 * a * a))
        B.box(c, (size, size, size), HOT, e=(1.0, 0.55, 0.12))


def fx_pour(B, ctx):
    """Molten stream from the ladle lip to the mould (P['stream'] 0/1; collapsed when off)."""
    P = ctx["P"]
    hand, d = tool_frame(ctx)
    cup = hand + d * (TOOL_LEN * 0.75 + 0.12)
    pr = math.radians(P.get("pour", 0))
    ax = Matrix.Rotation(-pr, 3, "X") @ Vector((0, 0, 1))
    lip = cup + ax * 0.04 + Vector((0, -0.065, 0)) * math.cos(pr) * (1 if pr > 0 else 0)
    S = ctx["S"]
    ground = S["foot_h"] - sole_offset(P.get("style", "A+")) + 0.07
    on = P.get("stream", 0) > 0
    end = Vector((lip.x, lip.y, ground)) if on else lip - Vector((0, 0, 0.002))
    r = 0.014 if on else 1e-4
    B.seg(lip, end, r, r * 0.8, HOT, 5, HOT, caps=False)


# ================================================================ loops
WALK = dict(L=0.09, duty=0.6, lift=0.045, period=0.7)       # half stride (m), stance share, foot lift, cycle s
CARRY = dict(L=0.075, duty=0.62, lift=0.032, period=0.8)


def walk_speed(cfg):
    """Model-space speed (m/s for a 1 m worker) at which the stance foot stays planted."""
    return 2 * cfg["L"] / (cfg["duty"] * cfg["period"])


def pose_walk(t, S, carry=False):
    c = CARRY if carry else WALK
    L, duty, lift = c["L"], c["duty"], c["lift"]
    feet = {}
    for key, side, ph in (("ll", -1, 0.0), ("rl", 1, 0.5)):
        u = (t + ph) % 1.0
        if u < duty:                                   # stance: slides back at walk speed (planted in world)
            y, z = -L + 2 * L * u / duty, S["foot_h"]
        else:                                          # swing: eased forward on an arc
            s = (u - duty) / (1 - duty)
            y, z = L - 2 * L * ease(s), S["foot_h"] + lift * math.sin(math.pi * s) ** 0.8
        feet[key] = (side * (S["hip_w"] + 0.005), y, z)
    bob = -0.024 - 0.008 * math.cos(math.tau * (2 * t - 0.2))      # down just after contact, up at passing
    sway = -0.012 * math.sin(math.tau * t - 0.1 * math.pi)          # over the stance foot
    P = dict(base="carry" if carry else "walk", feet=feet, hip=(sway, 0, bob),
             squash=1 - 0.02 * math.cos(math.tau * (2 * t - 0.25)),
             nod=2.5 * math.cos(math.tau * (2 * t - 0.35)))
    if carry:   # arms locked on the load, which bounces a touch late (overlap)
        b = math.cos(math.tau * (2 * t - 0.35))
        P.update(la=(35 + 3 * b, 12, 55 - 5 * b), ra=(35 + 3 * b, 12, 55 - 5 * b), lean=-4,
                 twist=-3 * math.cos(math.tau * (t - 0.03)))
    else:
        A = 30
        sw = A * math.cos(math.tau * (t - 0.06))       # right arm forward while the left leg leads
        P.update(ra=(sw, 6, 18 + 16 * max(0, sw) / A), la=(-sw, 6, 18 + 16 * max(0, -sw) / A), lean=6,
                 twist=-7 * math.cos(math.tau * (t - 0.03)))
    return P


def pose_idle(t, S):
    b = wave(t, 2)                                     # two breaths per loop
    look = keyed([(0.0, {"turn": 0}, "io"), (1 / 6, {"turn": 0}, "io"), (1 / 3, {"turn": 28}, "io"),
                  (0.5, {"turn": 28}, "io"), (2 / 3, {"turn": -22}, "io"), (5 / 6, {"turn": -22}, "io")],
                 t, {"turn": 0})
    return dict(base="stand", feet=stand_feet(S), hip=(0.01 * wave(t, 1), 0, -0.006 + 0.003 * b),
                squash=1 + 0.014 * b, la=(2 + 2 * b, 8 + 2.5 * b, 10 + 3 * b), ra=(2 + 2 * b, 8 + 2.5 * b, 10 + 3 * b),
                turn=look["turn"], nod=1.5 * b - 2, twist=look["turn"] * 0.15)


def pose_confused(t, S):
    s2 = wave(t, 2)
    return dict(base="confused", feet=stand_feet(S), hip=(0.01 * wave(t), 0, -0.004),
                la=(15, 35, 60), ra=(8 * s2, 165, 0, 250 + 12 * s2),          # elbow out, scratching behind the ear
                tilt=-10 + 5 * wave(t), turn=8 * wave(t, 1, 0.1), nod=3 * s2, squash=1 + 0.01 * s2,
                qbob=0.025 * wave(t), qspin=15 * wave(t, 1, 0.25))


WORK_DEF = dict(ra=(90, 12, 20), la=(60, 5, 35), lean=8, hip=(0, 0, -0.02), squash=1.0, wrist=0.0, nod=0.0,
                twist=0.0, fx=0.0, troll=0.0, pour=0.0, stream=0, prop_scale=1.0)


def _work(keys, feet, extra=None, base="work", **const):
    def f(t, S):
        P = keyed(keys, t, WORK_DEF)
        P.update(base=base, feet=feet(S), **const)
        if extra:
            P["extra"] = extra
        return P
    return f


def _fe(n):
    return lambda i: i / n


_12, _10 = _fe(12), _fe(10)
pose_miner = _work([
    (_12(0), dict(ra=(95, 12, 22), la=(80, -12, 25), wrist=0, lean=12, hip=(0, 0, -0.03)), "io"),
    (_12(4), dict(ra=(170, 10, 30), la=(150, -14, 30), wrist=30, lean=-8, hip=(0, 0, -0.008), squash=1.05, nod=8), "out"),
    (_12(5), dict(ra=(176, 10, 33), la=(156, -14, 33), wrist=36, lean=-10, squash=1.06, nod=9), "io"),     # hold
    (_12(7), dict(ra=(48, 12, 6), la=(42, -16, 8), wrist=-18, lean=24, hip=(0, 0, -0.05), squash=0.92,
                  nod=-10, fx=0.05), "in"),                                                              # impact
    (_12(8), dict(ra=(56, 12, 9), la=(50, -16, 10), wrist=-14, lean=22, squash=0.97, fx=0.5), "out"),    # rebound
    (_12(9), dict(ra=(66, 12, 13), la=(60, -15, 14), lean=19, hip=(0, 0, -0.042), squash=1.0, nod=-6, fx=0.9), "io"),
    (_12(10), dict(ra=(80, 12, 18), la=(70, -13, 20), wrist=-6, lean=15, hip=(0, 0, -0.035), nod=-2, fx=0), "io"),
], lambda S: stand_feet(S, 0.025, (-0.04, 0.05)), fx_sparks)

# 2026-12-09 (owner): a miner works the Metal Harvester's screw drill, not a rock face, so in game it shovels the ore
# chunks the auger brings up: dig in low, lift, turn and toss them onto the pile, turn back. Baked with prop "shovel".
pose_drill = _work([
    (_12(0), dict(ra=(48, 12, 8), la=(62, -12, 26), wrist=-26, lean=28, hip=(0, 0, -0.06), twist=8), "io"),
    (_12(2), dict(ra=(56, 12, 6), la=(70, -12, 22), wrist=-32, lean=33, hip=(0, 0, -0.068), squash=0.95, twist=10), "in"),   # dig in
    (_12(3), dict(ra=(58, 12, 7), la=(72, -12, 22), wrist=-30, lean=32, squash=0.97), "out"),
    (_12(6), dict(ra=(88, 12, 20), la=(70, -10, 30), wrist=-6, lean=12, hip=(0, 0, -0.028), squash=1.02, twist=0, nod=4), "out"),  # lift
    (_12(8), dict(ra=(104, 14, 26), la=(62, -8, 34), wrist=22, lean=6, twist=-38, squash=1.03, nod=6), "out"),     # toss
    (_12(9), dict(ra=(98, 14, 24), wrist=26, lean=8, twist=-40), "io"),
    (_12(11), dict(ra=(62, 12, 12), la=(64, -12, 28), wrist=-14, lean=22, hip=(0, 0, -0.05), twist=-6), "io"),
], lambda S: stand_feet(S, 0.03, (-0.03, 0.05)))

pose_forger = _work([
    (_10(0), dict(ra=(100, 12, 25), la=(55, -6, 40), wrist=0, lean=10, hip=(0, 0, -0.018)), "io"),
    (_10(3), dict(ra=(150, 12, 32), wrist=25, lean=2, squash=1.03, hip=(0, 0, -0.006), nod=4), "out"),
    (_10(4), dict(ra=(156, 12, 34), wrist=28, lean=1, squash=1.04), "io"),                               # hold
    (_10(6), dict(ra=(68, 12, 6), la=(52, -6, 42), wrist=-34, lean=17, squash=0.93, hip=(0, 0, -0.034), nod=-8,
                  fx=0.05), "in"),                                                                         # impact
    (_10(7), dict(ra=(80, 12, 10), la=(55, -6, 40), wrist=-24, lean=15, squash=0.98, fx=0.5), "out"),
    (_10(8), dict(ra=(90, 12, 18), wrist=-12, lean=13, hip=(0, 0, -0.025), nod=-3, squash=1.0, fx=0.9), "io"),
    (_10(9), dict(ra=(96, 12, 22), wrist=-4, lean=11, fx=0), "io"),
], lambda S: stand_feet(S, 0.015, (-0.02, 0.04)), fx_sparks)

pose_builder = _work([      # crouched, two quick taps on a stake
    (_12(0), dict(ra=(80, 12, 20), la=(48, -8, 25), wrist=8, lean=30, hip=(0, 0, -0.07)), "io"),
    (_12(2), dict(ra=(122, 12, 36), wrist=30, lean=26, squash=1.03, hip=(0, 0, -0.065)), "out"),
    (_12(4), dict(ra=(42, 12, 8), wrist=-17, lean=34, squash=0.95, hip=(0, 0, -0.078), fx=0.05), "in"),
    (_12(5), dict(ra=(55, 12, 12), wrist=-14, lean=32, squash=0.99, fx=0.6), "out"),
    (_12(6), dict(ra=(80, 12, 20), wrist=8, lean=30, hip=(0, 0, -0.07), fx=0), "io"),
    (_12(8), dict(ra=(118, 12, 34), wrist=28, lean=27, squash=1.03, hip=(0, 0, -0.066)), "out"),
    (_12(10), dict(ra=(44, 12, 8), wrist=-16, lean=34, squash=0.95, hip=(0, 0, -0.078), fx=0.05), "in"),
    (_12(11), dict(ra=(58, 12, 13), wrist=-12, lean=32, squash=0.99, fx=0.6), "out"),
], lambda S: stand_feet(S, 0.04, (-0.03, 0.05)), fx_sparks)

pose_smelter = _work([      # dip in the crucible (left), lift, turn right, pour into the mould, back
    (_12(0), dict(ra=(62, 10, 8), la=(40, 12, 30), wrist=-4, lean=20, twist=40, hip=(0, 0, -0.04), pour=0), "io"),
    (_12(2), dict(ra=(78, 10, 10), la=(30, 12, 30), wrist=-10, lean=6, twist=34, hip=(0, 0, -0.015), squash=1.02), "out"),
    (_12(4), dict(ra=(80, 10, 10), wrist=-10, lean=8, twist=-40, squash=1.0), "io"),
    (_12(5), dict(ra=(76, 10, 10), wrist=-14, lean=10, twist=-42, pour=45, hip=(0, 0, -0.02)), "out"),
    (_12(6), dict(ra=(72, 10, 10), wrist=-16, lean=12, pour=85, stream=1, hip=(0, 0, -0.025)), "out"),
    (_12(8), dict(pour=90, twist=-40, stream=1), "io"),
    (_12(9), dict(ra=(78, 10, 10), wrist=-10, lean=9, pour=30, stream=0, hip=(0, 0, -0.018)), "out"),
    (_12(10), dict(ra=(70, 10, 10), lean=12, twist=-10, pour=0), "io"),
], lambda S: stand_feet(S, 0.015, (0.0, 0.02)), fx_pour)

pose_operator = _work([     # wrench on a bolt at chest height: wind back, lean in and pull, ratchet back
    (_12(0), dict(ra=(84, 22, 6), la=(35, 4, 40), wrist=90, troll=-38, lean=6, hip=(0, 0, -0.02)), "io"),
    (_12(3), dict(ra=(80, 30, 10), wrist=90, troll=-50, lean=-3, squash=1.03, twist=6, hip=(0, 0, -0.012)), "out"),
    (_12(6), dict(ra=(96, 2, 2), wrist=88, troll=38, lean=13, squash=0.96, twist=-12, hip=(0, 0, -0.032)), "in"),
    (_12(7), dict(ra=(95, 4, 3), troll=42, lean=12, squash=0.99), "out"),
    (_12(9), dict(ra=(90, 12, 4), troll=10, lean=9, twist=-4), "io"),
], lambda S: stand_feet(S, 0.02, (-0.02, 0.04)))

pose_loader = _work([       # grab from the left pile, lift, turn, place on the right pile, turn back
    (_12(0), dict(ra=(72, 12, 14), la=(72, 12, 14), lean=42, twist=55, hip=(0, 0, -0.075), prop_scale=1.0), "io"),
    (_12(1), dict(lean=44, squash=0.95, hip=(0, 0, -0.08)), "io"),                                   # brace
    (_12(3), dict(ra=(35, 12, 55), la=(35, 12, 55), lean=4, twist=28, hip=(0, 0, -0.02), squash=1.03), "out"),
    (_12(5), dict(ra=(38, 12, 55), la=(38, 12, 55), lean=2, twist=-55, squash=1.0), "io"),
    (_12(7), dict(ra=(72, 12, 14), la=(72, 12, 14), lean=42, hip=(0, 0, -0.075)), "io"),
    (_12(8), dict(ra=(66, 14, 22), la=(66, 14, 22), lean=40, prop_scale=0.0), "io"),                 # released
    (_12(10), dict(ra=(18, 10, 20), la=(18, 10, 20), lean=8, twist=15, hip=(0, 0, -0.015)), "io"),
], lambda S: stand_feet(S, 0.025), base="carry")

# name: (pose fn, frames N, loop fps, roles shown, note). Frame time = 1 / fps; loop length = N / fps.
LOOPS = {
    "idle":     (pose_idle, 12, 5, "transporter", "breathing x2, look right/left"),
    "walk":     (lambda t, S: pose_walk(t, S), 12, 12 / WALK["period"], "builder", "contact/down/pass/up x2"),
    "carry":    (lambda t, S: pose_walk(t, S, True), 12, 12 / CARRY["period"], "transporter", "ingots, heavier"),
    "carry_crate": (lambda t, S: pose_walk(t, S, True), 12, 12 / CARRY["period"], "loader", "crate"),
    "miner":    (pose_miner, 12, 12, "miner", "pickaxe: wind-up hold, strike, sparks"),
    "drill":    (pose_drill, 12, 9, "miner", "shovel the drill's ore chunks: dig, lift, toss, back"),
    "forger":   (pose_forger, 10, 15, "forger", "hammer on the anvil"),
    "smelter":  (pose_smelter, 12, 8, "smelter", "dip, turn, pour"),
    "builder":  (pose_builder, 12, 16, "builder", "crouched double tap"),
    "operator": (pose_operator, 12, 10, "operator", "wrench pull + ratchet back"),
    "loader":   (pose_loader, 12, 8, "loader", "lift from pile, place on pile"),
    "confused": (pose_confused, 10, 8, "transporter", "'?' bob + head scratch"),
}


def loop_pose(loop, i, style="A+"):
    fn, N = LOOPS[loop][0], LOOPS[loop][1]
    return fn(i / N, STYLES[style])


# ================================================================ meshes
def frame_bm(style, o, pose):
    B, info = build_worker(style, o, pose)
    return B, info


def bm_to_mesh(name, B, flat=False, sharp=40):
    me = bpy.data.meshes.new(name)
    B.bm.to_mesh(me)
    B.bm.free()
    for poly in me.polygons:
        poly.use_smooth = not flat
    if not flat:
        try:
            me.set_sharp_from_angle(angle=math.radians(sharp))
        except Exception:
            pass
    me.materials.append(worker_material())
    return me


def bake_loop(style, o, loop, name=None):
    """N frame meshes for a loop (the flipbook). Checks the topology stays constant across frames."""
    fn, N = LOOPS[loop][0], LOOPS[loop][1]
    S = STYLES[style]
    meshes, counts = [], set()
    for i in range(N):
        P = fn(i / N, S)
        P["style"] = style
        B, info = build_worker(style, o, P)
        B.finish()
        counts.add((len(B.bm.verts), len(B.bm.faces)))
        meshes.append(bm_to_mesh(f"{name or 'F'}_{loop}_{i:02d}", B, S["flat"], S.get("sharp", 40)))
    return meshes, counts


def gpu_verts(me):
    """Vertex count after the split a GPU needs: unique (position, corner normal, Col, Emit) per corner."""
    try:
        nrm = [tuple(round(c, 3) for c in n.vector) for n in me.corner_normals]
    except AttributeError:
        me.calc_normals_split()
        nrm = [tuple(round(c, 3) for c in lp.normal) for lp in me.loops]
    col = me.color_attributes.get("Col")
    emi = me.color_attributes.get("Emit")
    keys = set()
    for k, lp in enumerate(me.loops):
        keys.add((lp.vertex_index, nrm[k], tuple(round(c, 3) for c in col.data[k].color),
                  tuple(round(c, 3) for c in emi.data[k].color)))
    return len(keys)


# ================================================================ flipbook actors in a scene
def _key_vis(ob, frames_on, last):
    """Keys hide_render/hide_viewport so the object shows only on frames_on (bool keys are constant)."""
    on = set(frames_on)
    prev = None
    for f in range(1, last + 2):
        vis = f in on
        if vis != prev:
            ob.hide_render = ob.hide_viewport = not vis
            ob.keyframe_insert("hide_render", frame=f)
            ob.keyframe_insert("hide_viewport", frame=f)
            prev = vis
    ob.hide_render = ob.hide_viewport = 1 not in on


def actor(name, style, o, loop, loc, yaw, scale, nframes, offset=0.0, move=None, meshes=None, only=None):
    """A flipbook worker: an empty (root motion) with one child object per baked frame.
    move = speed in world units/s along the facing (walk loops), offset = loop phase in seconds,
    only = scene frames this actor may show on at all (LOD switching)."""
    _, N, fps = LOOPS[loop][:3]
    if meshes is None:
        meshes, _ = bake_loop(style, o, loop, name)
    root = bpy.data.objects.new(name, None)
    bpy.context.scene.collection.objects.link(root)
    root.location = loc
    root.rotation_euler = (0, 0, yaw)
    root.scale = (scale, scale, scale)
    if move:
        fwd = Matrix.Rotation(yaw, 3, "Z") @ Vector((0, -1, 0))
        prefs = bpy.context.preferences.edit
        old = prefs.keyframe_new_interpolation_type
        prefs.keyframe_new_interpolation_type = "LINEAR"
        root.keyframe_insert("location", frame=1)
        root.location = Vector(loc) + fwd * move * (nframes / SCENE_FPS)
        root.keyframe_insert("location", frame=nframes + 1)
        prefs.keyframe_new_interpolation_type = old
        root.location = loc
    shown = {i: [] for i in range(N)}
    for f in range(1, nframes + 1):
        if only is None or f in only:
            shown[int(((f - 1) / SCENE_FPS + offset) * fps) % N].append(f)
    for i, me in enumerate(meshes):
        ob = bpy.data.objects.new(f"{name}_f{i:02d}", me)
        bpy.context.scene.collection.objects.link(ob)
        ob.parent = root
        _key_vis(ob, shown[i], nframes)
    return root


def eevee(samples=16):
    engine(16)
    s = bpy.context.scene
    try:
        s.render.engine = "BLENDER_EEVEE"
    except TypeError as e:
        print("engine:", e)
    try:
        s.eevee.taa_render_samples = samples
    except AttributeError:
        pass
    s.render.fps = SCENE_FPS


def frames_out(name, nframes, rng=None):
    """Render PNG frames (optionally a chunk) to renders/anim/<name>/."""
    s = bpy.context.scene
    d = os.path.join(RA, name)
    os.makedirs(d, exist_ok=True)
    s.render.image_settings.media_type = "IMAGE"
    s.render.image_settings.file_format = "PNG"
    a, b = rng or (1, nframes)
    for f in range(a, min(b, nframes) + 1):
        s.frame_set(f)
        s.render.filepath = os.path.join(d, f"{f:04d}.png")
        bpy.ops.render.render(write_still=True)
    print("frames", name, a, min(b, nframes), "->", d)
    return d


def encode(name, fps=SCENE_FPS, gif_width=480):
    """PNG frames -> <name>.mp4 (H.264) and a small looping <name>.gif with the system ffmpeg."""
    ff = shutil.which("ffmpeg")
    d = os.path.join(RA, name)
    if not ff:
        print("no ffmpeg on PATH: frames stay in", d)
        return None
    mp4 = os.path.join(RA, name + ".mp4")
    gif = os.path.join(RA, name + ".gif")
    subprocess.run([ff, "-y", "-loglevel", "error", "-framerate", str(fps), "-i", os.path.join(d, "%04d.png"),
                    "-c:v", "libx264", "-pix_fmt", "yuv420p", "-crf", "20", mp4], check=True)
    subprocess.run([ff, "-y", "-loglevel", "error", "-framerate", str(fps), "-i", os.path.join(d, "%04d.png"),
                    "-vf", f"fps=15,scale={gif_width}:-1:flags=lanczos,split[a][b];[a]palettegen=max_colors=96[p];"
                           "[b][p]paletteuse=dither=bayer", "-loop", "0", gif], check=True)
    print("wrote", mp4, gif)
    return mp4


# ================================================================ scene props (stand-ins, not baked)
def _box_obj(name, c, size, col, emit=None, es=0.0, rot=(0, 0, 0)):
    B = Body(True)
    B.box(c, size, col, rot=rot)
    m = P_("MAT_" + name, col, 0.6, 0.0, emit, es)
    return to_object(name, B, True, m)


def set_props(loop, loc, yaw, s=1.0):
    """World stand-ins next to a working worker (rock, anvil, crucible + mould, valve, crate piles)."""
    R = Matrix.Rotation(yaw, 3, "Z")

    def at(x, y, z=0.0):
        return Vector(loc) + R @ Vector((x * s, y * s, z * s))
    if loop == "miner":
        _box_obj("P_rock", at(0.2, -0.52, 0.045), (0.3 * s, 0.22 * s, 0.1 * s), (0.22, 0.12, 0.06), rot=(0, 0.2, yaw + 0.4))
        _box_obj("P_ore", at(0.12, -0.55, 0.1), (0.1 * s, 0.08 * s, 0.05 * s), (0.5, 0.25, 0.08), (0.6, 0.25, 0.05), 1.5,
                 rot=(0, 0, yaw))
    elif loop == "forger":
        _box_obj("P_anvil", at(0.17, -0.5, 0.075), (0.14 * s, 0.26 * s, 0.15 * s), IRON, rot=(0, 0, yaw))
        _box_obj("P_bar", at(0.17, -0.5, 0.165), (0.05 * s, 0.16 * s, 0.03 * s), HOT, HOT, 3, rot=(0, 0, yaw))
    elif loop == "builder":
        _box_obj("P_beam", at(0.2, -0.47, 0.025), (0.5 * s, 0.1 * s, 0.05 * s), (0.4, 0.4, 0.42), rot=(0, 0, yaw))
    elif loop == "smelter":     # crucible where the ladle dips (twist +40), mould under the pour (twist -40)
        _box_obj("P_crucible", at(0.5, -0.36, 0.09), (0.22 * s, 0.22 * s, 0.18 * s), IRON, rot=(0, 0, yaw))
        _box_obj("P_melt", at(0.5, -0.36, 0.185), (0.17 * s, 0.17 * s, 0.01 * s), HOT, HOT, 4, rot=(0, 0, yaw))
        _box_obj("P_mould", at(-0.33, -0.66, 0.035), (0.24 * s, 0.16 * s, 0.07 * s), IRON, rot=(0, 0, yaw - 0.7))
    elif loop == "operator":    # pipe + flange at chest height where the wrench jaw works
        _box_obj("P_pipe", at(0.08, -0.44, 0.7), (0.6 * s, 0.1 * s, 0.1 * s), (0.25, 0.27, 0.3), rot=(0, 0, yaw))
        _box_obj("P_flange", at(0.08, -0.4, 0.7), (0.06 * s, 0.05 * s, 0.17 * s), (0.4, 0.4, 0.42), rot=(0, 0, yaw))
        _box_obj("P_post", at(0.08, -0.44, 0.33), (0.08 * s, 0.08 * s, 0.66 * s), (0.25, 0.27, 0.3), rot=(0, 0, yaw))
    elif loop == "loader":
        for a in (55, -55):
            c = Matrix.Rotation(math.radians(a), 3, "Z") @ Vector((0, -0.45, 0))
            for k in range(2):
                _box_obj(f"P_crate{a}_{k}", at(c.x, c.y, 0.07 + 0.14 * k), (0.24 * s, 0.16 * s, 0.14 * s), WOOD,
                         rot=(0, 0, yaw + math.radians(a)))


# ================================================================ clips
def clip_close(loop, style="A+", rng=None, cycles=None):
    """720p close-up of one loop at the game camera angle (CAM_DIR). Walk loops walk across the tiles
    so foot sliding would show; the others loop in place with their world stand-ins."""
    reset()
    eevee(16)
    fn, N, fps, role, note = LOOPS[loop]
    dur = N / fps
    cyc = cycles or max(2, math.ceil(2.6 / dur))
    nframes = round(cyc * dur * SCENE_FPS)
    s = bpy.context.scene
    s.frame_start, s.frame_end = 1, nframes
    o = outfit(role, 3, 0)
    moving = loop in ("walk", "carry", "carry_crate")
    # walkers cross the frame so their legs show; the operator works in profile so his pipe is not in front of him
    yaw = math.radians(-75 if moving else (90 if loop == "operator" else -30))
    if moving:
        cfg = CARRY if loop.startswith("carry") else WALK
        v = walk_speed(cfg)
        dist = v * nframes / SCENE_FPS
        fwd = Matrix.Rotation(yaw, 3, "Z") @ Vector((0, -1, 0))
        start = -fwd * dist / 2
        actor("W", style, o, loop, start, yaw, 1.0, nframes, move=v)
        center = Vector((0, 0, 0.5))
        span = max(2.4, dist + 1.4)
    else:
        actor("W", style, o, loop, (0, 0, 0), yaw, 1.0, nframes)
        set_props(loop, (0, 0, 0), yaw)
        center = Vector((0, -0.12, 0.7)) if loop == "confused" else Vector((0, -0.25, 0.6))
        span = 2.2 if loop in ("idle", "confused") else 2.8
    tiles(-span / 2 - 0.62, -span / 2 - 0.62, int(span / 0.62) + 3, int(span / 0.62) + 3, 0.62, seed=8, gap=0.04)
    floor()
    lights((0, 0, 0.5), 5)
    camera(center, span * 0.95, (1280, 720))
    label(f"{loop}: {N} frames @ {fps:.1f} fps ({dur:.2f} s)  {note}", center + Vector((0, -span * 0.32, -0.45)),
          0.055 * span)
    name = f"close_{loop}"
    frames_out(name, nframes, rng)
    return name, nframes


BUSY_PLAN = [   # (role, loop, x, y, yaw deg, level, phase s)  - a 14 x 8 tile view, furnace in the middle
    ("transporter", "carry", 3.2, 2.2, -70, 2, 0.0), ("transporter", "carry", 8.6, 4.6, 110, 3, 0.3),
    ("loader", "carry_crate", 9.6, 2.2, 160, 2, 0.1), ("builder", "walk", 4.2, 5.6, 20, 2, 0.2),
    ("operator", "walk", 10.4, 5.3, -150, 4, 0.5), ("transporter", "walk", 5.0, 1.4, 95, 1, 0.1),
    ("forger", "walk", 7.7, 1.2, -100, 5, 0.4),
    ("miner", "miner", 3.0, 4.5, 15, 2, 0.0), ("miner", "miner", 2.2, 3.6, -20, 3, 0.45),
    ("forger", "forger", 8.0, 3.2, 200, 3, 0.2), ("smelter", "smelter", 6.4, 3.1, -10, 2, 0.0),
    ("builder", "builder", 5.3, 6.4, 30, 3, 0.1), ("operator", "operator", 10.6, 3.8, 60, 2, 0.3),
    ("loader", "loader", 11.0, 1.6, -20, 2, 0.6), ("transporter", "confused", 6.8, 5.6, 10, 2, 0.0),
    ("smelter", "idle", 4.6, 3.6, -40, 5, 0.7),
]


def clip_busy(style="A+", rng=None, seconds=4.0, styles=None):
    """Game scale: 1 tile = 1 unit, workers 0.36 tile tall, ~143 px per tile at 1080p (as sheet_scale)."""
    reset()
    eevee(16)
    nframes = round(seconds * SCENE_FPS)
    s = bpy.context.scene
    s.frame_start, s.frame_end = 1, nframes
    tiles(0, 0, 14, 9, 1.0, seed=12)
    furnace(Vector((7.0, 4.0, 0)), 1.0)
    floor()
    cache = {}
    for k, (role, loop, x, y, yaw, lvl, ph) in enumerate(BUSY_PLAN):
        st = (styles or {}).get(k, style)
        o = outfit(role, lvl, k)
        key = (st, role, lvl, loop, k % 4)
        if key not in cache:
            cache[key] = bake_loop(st, o, loop, f"B{k}")[0]
        mv = None
        if loop in ("walk", "carry", "carry_crate"):
            mv = walk_speed(CARRY if loop.startswith("carry") else WALK) * WORKER_TILE_SCALE
        actor(f"W{k}", st, o, loop, (x, y, 0), math.radians(yaw), WORKER_TILE_SCALE, nframes, ph, mv, cache[key])
        if loop in ("miner", "forger", "smelter", "operator", "loader", "builder"):
            set_props(loop, (x, y, 0), math.radians(yaw), WORKER_TILE_SCALE)
    lights((7, 4, 0), 14)
    camera((7.0, 3.6, 0), 1920 / 143, (1920, 1080))
    frames_out("busy_game_scale", nframes, rng)
    return "busy_game_scale", nframes


# ================================================================ budget / memory
def budget(styles=("A+", "A", "A-")):
    """Tris and GPU vertices per frame for every loop, and flipbook memory for the variant schemes."""
    rows = {}
    for st in styles:
        for loop, (fn, N, fps, role, _) in LOOPS.items():
            roles = [role] if loop not in ("idle", "walk", "confused") else list(ROLE)
            if loop == "walk":
                roles = list(ROLE)
            tri = vert = 0
            for r in roles[:7]:
                meshes, counts = bake_loop(st, outfit(r, 5, 0), loop, "tmp")
                assert len(counts) == 1, (st, loop, r, counts)
                me = meshes[0]
                me.calc_loop_triangles()
                tri = max(tri, len(me.loop_triangles))
                vert = max(vert, gpu_verts(me))
                for m in meshes:
                    bpy.data.meshes.remove(m)
            rows[(st, loop)] = (tri, vert, N)
            print(f"{st:3} {loop:12} N={N:2} tris={tri:5} gpu_verts={vert:5}")
    return rows


# ================================================================ LOD chain
# LOD0 = A+ (~2.2-2.5k tris), LOD1 = A (~0.45-0.75k), LOD2 = A- (~170-240). Same builder, same poses, same loops:
# every LOD bakes the same flipbooks. The metric is the worker's on-screen height in px (feet to head top along
# the standing axis, about 30 px at the default landscape zoom). Thresholds carry +-HYST hysteresis and a
# per-worker JITTER so a zoom ripples through the crowd instead of 200 workers popping on the same frame.
LOD_STYLES = ("A+", "A", "A-")
LOD_PX = (90.0, 24.0)               # LOD0 >= 90 px > LOD1 >= 24 px > LOD2 (A+ and A look the same below ~90 px)
HYST = 0.12                         # finer only above T * 1.12, coarser only below T * 0.88
JITTER = 0.06                       # per-worker threshold scale 0.94 .. 1.06

# the game camera (CameraController + GridRenderer in GameScene): perspective, vertical FOV 60 (pinch 30-80),
# orbit radius 10 at pitch atan(8 / 6) = 53.1 deg, 1.5 m tiles; a worker is 0.36 tile = 0.54 m tall.
GAME = dict(radius=10.0, pitch=math.degrees(math.atan2(8, 6)), fov=60.0, fov_range=(30.0, 80.0), tile=1.5,
            worker=0.36 * 1.5)


def lod_step(px, prev, jit=1.0):
    """Next LOD for a worker of px height that showed LOD prev (hysteresis band around each threshold)."""
    lod = prev
    while lod > 0 and px > LOD_PX[lod - 1] * jit * (1 + HYST):
        lod -= 1
    while lod < 2 and px < LOD_PX[lod] * jit * (1 - HYST):
        lod += 1
    return lod


def lod_plain(px):
    return 0 if px >= LOD_PX[0] else (1 if px >= LOD_PX[1] else 2)


def _game_cam(fov, pitch=None, radius=None, pivot=(0.0, 0.0, 0.0)):
    pitch = math.radians(pitch if pitch is not None else GAME["pitch"])
    radius = radius or GAME["radius"]
    eye = Vector(pivot) + Vector((0, -math.cos(pitch), math.sin(pitch))) * radius
    fwd = (Vector(pivot) - eye).normalized()
    right = fwd.cross(Vector((0, 0, 1))).normalized()
    up = right.cross(fwd)
    return eye, fwd, right, up, math.tan(math.radians(fov) / 2)


def worker_px(p, cam, screen_h):
    """On-screen height (px) of a standing worker with feet at ground point p (pinhole, vertical FOV)."""
    eye, fwd, right, up, tn = cam
    h = GAME["worker"]
    ys = []
    for q in (Vector(p), Vector(p) + Vector((0, 0, h))):
        v = q - eye
        ys.append((v.dot(up) / v.dot(fwd)) / tn)
    return abs(ys[1] - ys[0]) / 2 * screen_h


def lod_mix(fov, screen=(1920, 1080), n=40):
    """Share of the visible ground (workers spread evenly) at each LOD, plus the px range, for one zoom."""
    eye, fwd, right, up, tn = cam = _game_cam(fov)
    asp = screen[0] / screen[1]
    counts, pxs = [0, 0, 0], []
    for i in range(n):
        for j in range(n):
            sx, sy = (i + 0.5) / n * 2 - 1, (j + 0.5) / n * 2 - 1
            d = (fwd + right * sx * tn * asp + up * sy * tn).normalized()
            if d.z >= -1e-4:
                continue
            p = eye + d * (-eye.z / d.z)
            px = worker_px(p, cam, screen[1])
            pxs.append(px)
            counts[lod_plain(px)] += 1
    tot = sum(counts) or 1
    return [c / tot for c in counts], (min(pxs), sorted(pxs)[len(pxs) // 2], max(pxs))


def visible_tiles(fov, screen, n=60, far=60.0):
    """Ground area (in 1.5 m tiles) inside the game camera's view at this zoom."""
    eye, fwd, right, up, tn = _game_cam(fov)
    asp = screen[0] / screen[1]

    def gp(a, b):
        d = (fwd + right * a * tn * asp + up * b * tn).normalized()
        return None if d.z >= -1e-4 else eye + d * (-eye.z / d.z)
    A = 0.0
    for i in range(n):
        for j in range(n):
            sx, sy = (i + 0.5) / n * 2 - 1, (j + 0.5) / n * 2 - 1
            p, px, py = gp(sx, sy), gp(sx + 2 / n, sy), gp(sx, sy + 2 / n)
            if p and px and py and (p - eye).length < far:
                A += (px - p).cross(py - p).length
    return A / GAME["tile"] ** 2


def tri_estimate(tris=None, workers=200):
    """Triangles per frame for the crew at the game's zoom levels, landscape and portrait: worst case (all 200
    on screen) and realistic (200 spread over the 22 x 22 map, only those in view are drawn).
    tris = per-LOD triangles (LOD_TRIS: measured means from budget())."""
    tris = tris or LOD_TRIS
    out = {}
    for name, scr in (("landscape 1920x1080", (1920, 1080)), ("portrait 1080x2340", (1080, 2340))):
        for fov in (30.0, 45.0, 60.0, 80.0):
            mix, (lo, med, hi) = lod_mix(fov, scr)
            per = sum(m * tr for m, tr in zip(mix, tris))
            vis = min(workers, workers * min(visible_tiles(fov, scr), MAP_TILES) / MAP_TILES)
            out[(name, fov)] = (mix, (lo, med, hi), workers * per, vis * per)
            print(f"{name:20} fov {fov:4.0f}: worker {lo:5.1f}-{hi:5.1f} px (median {med:5.1f})  "
                  f"LOD0/1/2 = {mix[0]:.0%}/{mix[1]:.0%}/{mix[2]:.0%}  200 on screen {workers * per / 1000:6.1f}k tris "
                  f"(all LOD0 {workers * tris[0] / 1000:.0f}k);  ~{vis:3.0f} in view -> {vis * per / 1000:5.1f}k")
    return out


LOD_TRIS = (2350, 640, 215)          # A+ / A / A- mean over all loops incl. prop (budget(), level 5)
MAP_TILES = 22 * 22                  # GameScene GridRenderer 22 x 22


def lod_sheet(roles=("miner", "smelter", "loader"), sizes=(90, 30, 24, 18)):
    """Close-up of 3 roles at LOD0/1/2, then the same row rendered so the worker is exactly px tall
    (the switch thresholds, the default landscape zoom and the farthest zoom), zoomed x2-x4 nearest-neighbour."""
    out = []
    for pass_ in ["close"] + list(sizes):
        reset()
        eevee(16)
        gap = 1.15
        k = 0
        n = len(roles) * 3
        for r, role in enumerate(roles):
            for li, st in enumerate(LOD_STYLES):
                x = (k - (n - 1) / 2) * gap + (r - 1) * 0.35
                B, info = build_worker(st, outfit(role, 3, r), loop_pose("idle", 0, st) | {"style": st})
                B.finish(math.radians(-25), (x, 0, 0))
                ob = to_object(f"L_{role}_{st}", B, False, sharp=STYLES[st].get("sharp", 40))
                me = ob.data
                me.calc_loop_triangles()
                if pass_ == "close":
                    label(f"LOD{li} {st}  {len(me.loop_triangles)}", (x, -0.72, 0), 0.11)
                k += 1
        width = n * gap + 1.2
        tiles(-width / 2 - 0.6, -1.0, int(width / 0.62) + 3, 4, 0.62, seed=9, gap=0.04)
        floor()
        lights((0, 0, 0.5), 7)
        if pass_ == "close":
            label("LOD chain: A+ (LOD0)  A (LOD1)  A- (LOD2)", (0, -1.0, 0), 0.15)
            camera((0, -0.2, 0.35), width, (2200, 700))
            fn = "lod_sheet_close"
        else:
            # ortho: a 1 m worker's standing axis projects to cos(elevation) m; pick res so it is pass_ px
            elev = math.atan2(CAM_DIR.z, -CAM_DIR.y)
            res_x = int(round(pass_ / math.cos(elev) * width))
            camera((0, -0.2, 0.4), width, (res_x, max(8, int(res_x * 0.2))))
            fn = f"lod_sheet_{pass_}px"
        s = bpy.context.scene
        s.render.image_settings.media_type = "IMAGE"
        s.render.image_settings.file_format = "PNG"
        s.render.filepath = os.path.join(RA, fn + ".png")
        bpy.ops.render.render(write_still=True)
        out.append((s.render.filepath, s.render.resolution_x))
    ff = shutil.which("ffmpeg")
    if ff:   # stack the px rows (x4 nearest) under the close-up, as one sheet
        args = [ff, "-y", "-loglevel", "error", "-i", out[0][0]]
        flt = []
        for k2, (fp, rx) in enumerate(out[1:], 1):
            z = max(1, min(4, 2200 // rx))          # nearest-neighbour zoom so the pixels stay visible
            args += ["-i", fp]
            flt.append(f"[{k2}:v]scale=iw*{z}:ih*{z}:flags=neighbor,pad=2200:ih:(ow-iw)/2:0[r{k2}]")
        flt.append("[0:v]" + "".join(f"[r{k2}]" for k2 in range(1, len(out))) + f"vstack=inputs={len(out)}")
        args += ["-filter_complex", ";".join(flt), os.path.join(RA, "lod_sheet.png")]
        subprocess.run(args, check=True)
        print("wrote", os.path.join(RA, "lod_sheet.png"))
    return out


POP_PLAN = [("miner", 0.0, 0.3, 200), ("smelter", 0.9, -0.5, 160), ("loader", -1.0, 0.6, 20),
            ("forger", -0.4, -1.1, 70), ("operator", 1.6, 0.9, 250), ("builder", -1.7, -0.3, 110),
            ("transporter", 0.4, 1.4, 300), ("miner", 2.0, -1.0, 140), ("smelter", -2.2, 1.2, 330),
            ("loader", 1.1, -1.9, 45), ("transporter", -1.3, -1.8, 95), ("builder", 2.6, 0.2, 230)]


def pop_clip(rng=None, seconds=8.0, debug=False, screen=(1920, 1080)):
    """Game camera (perspective, pitch 53, radius 10) zooming out FOV 30 -> 80 over walkers on 1.5 m tiles.
    Each worker swaps A+ / A / A- by its own px height with hysteresis + jitter. debug tints by LOD."""
    reset()
    eevee(16)
    nframes = round(seconds * SCENE_FPS)
    s = bpy.context.scene
    s.frame_start, s.frame_end = 1, nframes
    T = GAME["tile"]
    tiles(-6 * T, -5 * T, 12, 10, T, seed=14)
    floor(-0.15)

    def fov_at(f):          # 1 s hold, eased zoom-out, 1 s hold
        u = min(1.0, max(0.0, ((f - 1) / SCENE_FPS - 1.0) / (seconds - 2.0)))
        return GAME["fov_range"][0] + (GAME["fov_range"][1] - GAME["fov_range"][0]) * ease(u)
    cam_obj = bpy.data.objects.new("CAM_Game", bpy.data.cameras.new("CAM_Game"))
    s.collection.objects.link(cam_obj)
    eye, fwd, right, up, _ = _game_cam(60)
    cam_obj.location = eye
    cam_obj.rotation_euler = (-fwd).to_track_quat("Z", "Y").to_euler()
    cam_obj.data.sensor_fit = "VERTICAL"
    cam_obj.data.clip_end = 100
    for f in range(1, nframes + 1):
        cam_obj.data.lens = cam_obj.data.sensor_height / 2 / math.tan(math.radians(fov_at(f)) / 2)
        cam_obj.data.keyframe_insert("lens", frame=f)
    s.camera = cam_obj
    s.render.resolution_x, s.render.resolution_y = screen
    v = walk_speed(WALK) * GAME["worker"]
    cache, log = {}, []
    import random as _r
    rnd = _r.Random(5)
    for k, (role, x, y, yaw) in enumerate(POP_PLAN):
        x, y = x * T, y * T
        yw = math.radians(yaw)
        fwdv = Matrix.Rotation(yw, 3, "Z") @ Vector((0, -1, 0))
        jit = 1 + rnd.uniform(-JITTER, JITTER)
        lods, prev = {}, None
        for f in range(1, nframes + 1):
            p = Vector((x, y, 0)) + fwdv * v * (f - 1) / SCENE_FPS
            px = worker_px(p, _game_cam(fov_at(f)), screen[1])
            cur = lod_plain(px * (1 / jit)) if prev is None else lod_step(px, prev, jit)
            if prev is not None and cur != prev:
                log.append((f, k, role, prev, cur, round(px, 1)))
            lods[f], prev = cur, cur
        for li, st in enumerate(LOD_STYLES):
            frames = {f for f, l in lods.items() if l == li}
            if not frames:
                continue
            o = outfit(role, 3, k)
            if debug:
                o = dict(o, top=((0.9, 0.1, 0.1), (0.1, 0.8, 0.1), (0.1, 0.3, 1.0))[li])
            key = (st, role, debug and li)
            if key not in cache:
                cache[key] = bake_loop(st, o, "walk", f"P{k}{st}")[0]
            actor(f"W{k}_{st}", st, o, "walk", (x, y, 0), yw, GAME["worker"], nframes, k * 0.13, v, cache[key],
                  only=frames)
    lights((0, 0, 0), 12)
    for e in log:
        print("switch frame %d worker %d (%s) LOD%d -> LOD%d at %.1f px" % e)
    name = ("pop_check_debug" if debug else "pop_check") + ("_portrait" if screen[1] > screen[0] else "_landscape")
    frames_out(name, nframes, rng)
    return name, nframes


JOBS = {name: (lambda n=name: clip_close(n, globals().get("STYLE_A", "A+"), globals().get("FRAMES")))
        for name in LOOPS}
JOBS["busy"] = lambda: clip_busy(globals().get("STYLE_A", "A+"), globals().get("FRAMES"))
JOBS["budget"] = budget
JOBS["lod_sheet"] = lod_sheet
JOBS["pop"] = lambda: pop_clip(globals().get("FRAMES"))                                   # LOD1 <-> LOD2
JOBS["pop_portrait"] = lambda: pop_clip(globals().get("FRAMES"), screen=(1080, 1920))     # LOD0 <-> LOD1
JOBS["pop_debug"] = lambda: pop_clip(globals().get("FRAMES"), debug=True)
JOBS["tris"] = tri_estimate
for _j in globals().get("ARUN", []):
    _r = JOBS[_j]()
    if globals().get("ENCODE") and isinstance(_r, tuple):
        encode(_r[0])
