"""Bakes the crew workers (owner pick 2026-12-07: concept A+, the smooth chunky toy) into
Assets/Resources/CrewBodies.bytes for the game (CrewBodies.cs, drawn by CrewAgentRenderer).

Run inside Blender (MCP execute_blender_code):
    PATH = ".../scripts/crew_workers/bake_workers.py"
    exec(compile(open(PATH, encoding="utf-8").read(), PATH, "exec"), {"__file__": PATH})

Flipbooks, no armature (animate_workers.py): every loop is N frozen meshes; the game picks frame
floor(phase * N). Per role (level-2 outfit, the role colour on hat and top): `walk`, the role's `work` loop at its
post (a transporter's is `idle`, a miner's is `drill`: it shovels the ore the drill brings up), `confused`; transporters also `carry`. Mesh names: `worker_<role>_<loop>_<i>`.
Work loops keep their native frame count (their keys sit on exact frames: strikes, sparks); walk and confused are
resampled to fewer frames (the poses are functions of the phase).

File format: the same as MetalBodies.bytes (scripts/metal_items/bake_meshes.py `pack`): positions in cells (the worker
is HEIGHT cells tall, feet at y = 0, facing +Z), base colour + emission per vertex (the Col / Emit corner colours).
"""
import os
import struct
import time

import bpy

HERE = os.path.dirname(os.path.abspath(globals().get("__file__", "bake_workers.py")))
ROOT = os.path.normpath(os.path.join(HERE, "..", ".."))
OUT = os.path.join(ROOT, "Assets", "Resources", "CrewBodies.bytes")
AW = os.path.join(HERE, "animate_workers.py")
G = {"__file__": AW, "ARUN": []}
exec(compile(open(AW, encoding="utf-8").read(), AW, "exec"), G)

STYLE = "A+"
HEIGHT = 0.45                 # cells: a worker beside a one-cell building (the concept sheets' scale)
LEVEL = 2                     # role colour on the body (promotion uniforms: later)
# CrewSpots.RoleIds order (the game's role index)
ROLES = ["miner", "smelter", "forger", "operator", "transporter", "loader", "builder"]
WORK = {"miner": "drill", "smelter": "smelter", "forger": "forger", "operator": "operator",
        "transporter": "idle", "loader": "loader", "builder": "builder"}
FRAMES = {"walk": 8, "carry": 8, "confused": 6}   # resampled loops; the rest keep LOOPS' N
# In game a miner tends the screw drill (owner 2026-12-09): it carries and works with a shovel, not the concept's pickaxe.
PROP = {"miner": "shovel"}
# Loops baked with empty hands: the game draws the carried item's own model in them (CrewAgentRenderer.LoadModel, owner
# 2026-12-09), so the concept's ingot stack would show under it like a tray.
NO_PROP = {("transporter", "carry")}

_concept_prop = G["_prop"]


def _prop(B, o, *rest):
    if o.get("prop") is None:
        return
    _concept_prop(B, o, *rest)


G["_prop"] = _prop   # build_worker looks it up by name


def frames_of(loop):
    return FRAMES.get(loop, G["LOOPS"][loop][1])


def clamp(x, lo, hi):
    return lo if x < lo else hi if x > hi else x


def extract(me):
    """Blender (x right, -y front, z up; 1 m) -> game (x, y up, +z front; cells): (-x, z, -y) * HEIGHT."""
    me.calc_loop_triangles()
    nrm = me.corner_normals
    col = me.color_attributes["Col"].data
    emi = me.color_attributes["Emit"].data
    verts, index, tris = [], {}, []
    for lt in me.loop_triangles:
        tri = []
        for li in lt.loops:
            v = me.vertices[me.loops[li].vertex_index].co
            n = nrm[li].vector
            p = (-v.x * HEIGHT, v.z * HEIGHT, -v.y * HEIGHT)
            nn = (-n.x, n.z, -n.y)
            b = tuple(col[li].color)[:3]
            e = tuple(emi[li].color)[:3]
            key = tuple(round(c, 4) for c in p) + tuple(round(c, 2) for c in nn) + tuple(round(c, 3) for c in b + e)
            k = index.get(key)
            if k is None:
                k = index[key] = len(verts)
                verts.append((p, nn, b, e))
            tri.append(k)
        if len(set(tri)) == 3:
            tris.append((tri[0], tri[2], tri[1]))   # the axis map mirrors: reverse, so Unity's front faces stay out
    return verts, tris


def pack(name, verts, tris):
    out = bytearray()
    nb = name.encode("ascii")
    out += struct.pack("<B", len(nb)) + nb
    out += struct.pack("<3f", 0.0, 0.0, 0.0)
    big = len(verts) > 65535
    out += struct.pack("<iiB", len(verts), len(tris) * 3, 1 if big else 0)
    for p, *_ in verts:
        out += struct.pack("<3h", *(clamp(round(c * 16000), -32767, 32767) for c in p))
    for _, n, *_ in verts:
        out += struct.pack("<3b", *(clamp(round(c * 127), -127, 127) for c in n))
    for _, _, b, _ in verts:
        out += struct.pack("<4B", *(clamp(round(c * 255), 0, 255) for c in (*b, 0.0)))
    for *_, e in verts:
        out += struct.pack("<3h", *(clamp(round(c * 4000), -32767, 32767) for c in e))
    for _ in verts:
        out += struct.pack("<4B", 0, 0, 0, 0)
    fmt = "<3i" if big else "<3H"
    for t in tris:
        out += struct.pack(fmt, *t)
    return bytes(out)


def bake():
    t0 = time.time()
    blobs, report, total_v = [], [], 0
    for ri, role in enumerate(ROLES):
        o = G["outfit"](role, LEVEL, skin=ri)
        if role in PROP:
            o["prop"] = PROP[role]
        loops = {"walk": "walk", "work": WORK[role], "confused": "confused"}
        if role == "transporter":
            loops["carry"] = "carry"
        for key, loop in loops.items():
            ok = dict(o, prop=None) if (role, key) in NO_PROP else o
            fn = G["LOOPS"][loop][0]
            S = G["STYLES"][STYLE]
            n = frames_of(loop)
            for i in range(n):
                P = fn(i / n, S)
                P["style"] = STYLE
                B, info = G["build_worker"](STYLE, ok, P)
                B.finish()
                me = G["bm_to_mesh"](f"bake_{role}_{key}_{i}", B, S["flat"], S.get("sharp", 40))
                verts, tris = extract(me)
                bpy.data.meshes.remove(me)
                name = f"worker_{role}_{key}_{i}"
                blobs.append(pack(name, verts, tris))
                total_v += len(verts)
            report.append(f"{role} {key} ({loop}): {n} frames, {len(verts)} verts, {len(tris)} tris")
    with open(OUT, "wb") as f:
        f.write(struct.pack("<i", len(blobs)))
        for b in blobs:
            f.write(b)
    print("wrote", OUT, os.path.getsize(OUT) // 1024, "KiB,", len(blobs), "meshes,", total_v, "verts,",
          round(time.time() - t0), "s")
    print("\n".join(report))


bake()
