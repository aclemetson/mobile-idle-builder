"""Bakes the Biology buildings' soft bodies for the game: Assets/Resources/BioBodies.bytes, read by BioBodies.cs.
It also bakes the 19 Biology items (scripts/bio_items/items.py) as item_<id> / item_<id>_skin, and writes how each moves
and faces to Assets/Resources/BioItems.json (read by BioItemVisuals.cs).

    uv run --with numpy python scripts/bio_buildings/build_meshes.py

The approved look is mockup_bio_buildings.py; these are the same bodies at phone detail, split into the pieces that move
(BioOrganismStructure.cs) and carrying what SoftBody.shader needs to move them. Blender axes (Z up) go in, Unity's come out.
"""
import json
import math
import pathlib
import struct
import sys

import numpy as np
from soft_body import ball, join, limb, mesh, sphere, tube

OUT = pathlib.Path(__file__).resolve().parents[2] / "Assets" / "Resources" / "BioBodies.bytes"
ITEMS_OUT = OUT.with_name("BioItems.json")
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1] / "bio_items"))
import items as bio_items  # noqa: E402
TAU = 2 * math.pi
MESHES = {}


def lerp(a, b, t):
    return a + (b - a) * t


def pol(r, a, z):
    return np.array([r * math.cos(a), r * math.sin(a), z])


def feet(n, inner, mid, outer, radii, c1, c2, turn=0.0, off=0.25):
    out = []
    for i in range(n):
        a = i / n * TAU + off
        out.append(limb([pol(inner[0], a, inner[1]), pol(mid[0], a, mid[1]), pol(outer[0], a + turn, outer[1])], radii, c1, c2,
                        sway=(0, 0.25), phase=i / n))
    return out


def shared():
    MESHES["bubble"] = sphere(ball((0, 0, 0), 0.5, "#FFFFFF"), 18, 32)
    n, rings = 24, 5   # contact shadow: dark in the middle, gone at the edge
    v = np.array([[0, 0, 0]] + [list(pol(0.5 * r / rings, k / n * TAU, 0)) for r in range(1, rings + 1) for k in range(n)], float)
    q = [(0, 1 + k, 1 + (k + 1) % n, 1 + (k + 1) % n) for k in range(n)]
    q += [(1 + (r - 1) * n + k, 1 + r * n + k, 1 + r * n + (k + 1) % n, 1 + (r - 1) * n + (k + 1) % n) for r in range(1, rings) for k in range(n)]
    d = np.linalg.norm(v, axis=1) * 2
    col = np.concatenate([np.zeros((len(v), 3)), ((1 - d * d).clip(0) ** 2)[:, None]], 1)
    MESHES["shadow"] = (v, np.array(q), np.tile([0.0, 0, 1], (len(v), 1)), col, np.zeros((len(v), 7)))


def anemone():
    deep, skin, pale = "#0F5A50", "#2FA37A", "#8FE07A"
    trunk = [limb([(0, 0, 0.0), (0, 0, 0.12), (0, 0, 0.3), (0, 0, 0.4)], (0.21, 0.13, 0.11, 0.17), deep, skin)]
    trunk += feet(8, (0.1, 0.07), (0.19, 0.045), (0.28, 0.03), (0.07, 0.05, 0.036), deep, skin, off=0.2)
    arms, tips = [], []
    for i in range(9):
        a = i / 9 * TAU + 0.17
        lift = 0.16 + 0.08 * ((i * 0.618) % 1)
        pts = []
        for j in range(30):
            s = j / 29
            r = 0.1 + 0.36 * s - 1.6 * max(0, s - 0.75) ** 2
            pts.append(pol(r, a + 0.45 * s, 0.41 + lift * math.sin(math.pi * min(1, s * 1.15)) - 0.33 * s * s))
        arms.append(limb(pts, (0.055, 0.04, 0.032, 0.026, 0.026), skin, pale, k=0.04, sway=(0, 1), phase=i / 9))
        tips.append(ball(pts[-1], 0.044, "#FFFFFF", sway=1, phase=i / 9, accent=1, s=1))
    every = trunk + arms
    MESHES["anemone_body"] = join(mesh(trunk, 0.06, 0.034), *[tube(a, every, 0.05, 7, 16) for a in arms], *[sphere(t, 8, 12) for t in tips])
    MESHES["anemone_nectar"] = mesh([ball((0, 0, 0), (0.14, 0.14, 0.11), "#FFFFFF", accent=1), ball((0.03, 0.02, 0.05), (0.08, 0.08, 0.07), "#FFFFFF", accent=0.75)],
                                    0.06, 0.032, floor=False)


def ribosome():
    lo1, lo2, hi1, hi2 = "#4B2E83", "#8F5FD0", "#C4452F", "#FF9A5C"
    small = [ball((0, 0, 0.17), (0.3, 0.24, 0.13), lo2), ball((-0.2, -0.04, 0.2), 0.11, lo2), ball((0.2, 0.03, 0.18), 0.13, lo2)]
    small += feet(7, (0.16, 0.1), (0.33, 0.035), (0.41, 0.03), (0.08, 0.05, 0.036), lo2, lo1, 0.2, 0.3)
    MESHES["ribosome_small"] = mesh(small, 0.06, 0.036)
    big = [ball((0, 0.05, 0), (0.27, 0.23, 0.19), hi1)]
    for i, (x, y, z, r) in enumerate([(-0.22, -0.02, -0.04, 0.12), (0.22, 0.0, -0.03, 0.13), (-0.12, -0.12, 0.04, 0.12), (0.11, -0.13, 0.02, 0.125),
                                      (0.0, 0.17, 0.08, 0.14), (-0.17, 0.12, 0.1, 0.12), (0.18, 0.12, 0.1, 0.115), (0.0, -0.15, -0.08, 0.11)]):
        big.append(ball((x, y, z), r, (hi2, hi1, "#FF7A4A")[i % 3], k=0.035))
    MESHES["ribosome_big"] = mesh(big, 0.035, 0.035, floor=False)
    strand = limb([(lerp(-0.47, 0.47, s), -0.2 - 0.06 * math.cos((s - 0.5) * 7), 0.3 + 0.035 * math.sin(s * 13)) for s in np.linspace(0, 1, 60)],
                  (0.014, 0.02, 0.02, 0.014), "#39D7E6", "#8CF5FF")
    MESHES["ribosome_strand"] = tube(strand, None, 0.01, 5, 64, floor=False)
    pts = []
    for i in range(20):
        s = i / 19
        pts.append(pol(0.02 + 0.15 * math.sin(math.pi * min(1, s * 0.85 + 0.05)), s * TAU * 2.2 - 0.6, 0.34 * s))
    fine = [[np.interp(u, range(20), [p[i] for p in pts]) for i in range(3)] for u in np.linspace(0, 19, 58)]
    cols = ["#FFD65C", "#FF6F91", "#8BE36B", "#5CC8FF"]
    MESHES["ribosome_chain"] = join(tube(limb(fine, (0.016, 0.016), "#FFE9CF"), None, 0.01, 4, 40, floor=False),
                                    *[sphere(ball(p, 0.041, cols[(i * 7) % 4], s=i / 19), 6, 8) for i, p in enumerate(pts)])


def cell():
    teal, pale = "#0E6C78", "#5FE0D0"
    MESHES["cell_feet"] = mesh(feet(7, (0.2, 0.07), (0.36, 0.045), (0.45, 0.035), (0.09, 0.058, 0.038), teal, pale, 0.15)
                               + [ball((0, 0, 0.07), (0.28, 0.28, 0.06), teal)], 0.07, 0.036)
    c = np.array([0.03, 0.06, 0.0])
    folds = []
    for j, (r, z) in enumerate(((0.185, 0.08), (0.225, 0.04), (0.265, 0.0))):
        pts = [(c[0] + r * math.cos(t), c[1] + r * math.sin(t), z + 0.018 * math.sin(5 * t)) for t in np.linspace(-0.75 + 0.2 * j, 2.3 - 0.25 * j, 30)]
        folds.append(tube(limb(pts, (0.016, 0.026, 0.016), "#FF8FB8", "#FFC2D6", phase=0.5), None, 0.01, 6, 14, floor=False))
    MESHES["cell_core"] = join(mesh([ball(c, 0.145, "#7B5BE0", phase=0.5), ball(c + [-0.03, -0.1, 0.06], 0.06, "#D9B8FF", k=0.02, phase=0.5)], 0.02, 0.034, floor=False), *folds)
    mito = []
    for i, (x, y, z, a) in enumerate(((-0.23, 0.03, 0.05, 1.2), (0.17, -0.2, 0.0, 0.5), (-0.13, 0.22, 0.1, 0.5), (-0.09, -0.24, -0.02, -0.3), (-0.19, -0.13, 0.1, 2.0))):
        d = np.array([math.cos(a), math.sin(a), 0]) * 0.05
        p = np.array([x, y, z])
        mito.append(tube(limb([p - d, p + [0, 0, 0.012], p + d], (0.036, 0.044, 0.036), "#FF7A3C", "#FFB45C", phase=0.1 + 0.17 * i), None, 0.01, 8, 5, floor=False))
    MESHES["cell_mito"] = join(*mito)
    wall = [ball((0, 0, 0), (0.375, 0.375, 0.335), pale)]
    for i in range(9):
        wall.append(ball(pol(0.27, i * 2.4, -0.12 + 0.3 * ((i * 0.618 + 0.3) % 1)), 0.125, pale))
    MESHES["cell_wall"] = mesh(wall, 0.14, 0.05, floor=False)


def tissue():
    wine = "#7A1F4B"
    spots = [(pol(0.29, i / 7 * TAU + 0.22, 0.17), 0.145) for i in range(7)] + [(pol(0.165, i / 4 * TAU + 0.78, 0.345), 0.135) for i in range(4)]
    base = [ball((0, 0, 0.05), (0.42, 0.42, 0.07), wine), ball((0, 0.02, 0.2), (0.2, 0.2, 0.24), "#8E2453")]
    base += feet(9, (0.3, 0.05), (0.38, 0.04), (0.45, 0.035), (0.07, 0.05, 0.036), wine, "#C9406F", 0.1, 0.0)
    MESHES["tissue_base"] = mesh(base, 0.06, 0.04)
    MESHES["tissue_cores"] = join(*[sphere(ball(c + np.array([0, -0.01, 0.015]), s * 0.4, "#D12F74", phase=(i * 0.618) % 1), 7, 10) for i, (c, s) in enumerate(spots)])
    MESHES["tissue_skin"] = mesh([ball(c, s, "#FF86AE", phase=(i * 0.618) % 1) for i, (c, s) in enumerate(spots)], 0.03, 0.036, floor=False)
    MESHES["tissue_thread"] = tube(limb([(-0.05, 0, 0), (0, 0, 0), (0.05, 0, 0)], (0.02, 0.028, 0.02), "#FFC04D"), None, 0.01, 7, 4, floor=False)


def egg():
    wine, coral, gold = "#7A2340", "#E8594F", "#FFC46B"
    petals = [ball((0, 0, 0.1), (0.27, 0.27, 0.1), wine)]
    for ring, (n, rad, z, tall) in enumerate(((7, 0.33, 0.2, 0.17), (7, 0.37, 0.11, 0.12))):
        for i in range(n):
            a = (i + 0.5 * ring) / n * TAU + 0.22
            back = 0.05 * max(0, math.sin(a))
            petals.append(ball(pol(rad, a, z + back), (0.055, 0.15, tall + back), (coral, gold)[ring], a, k=0.018, phase=(i + 0.5 * ring) / n))
    m = mesh(petals, 0.018, 0.034)
    v, an = m[0], m[4]
    an[:, 0:3] = np.stack([0 * v[:, 0], 0 * v[:, 0], v[:, 2]], 1)     # petals open and close about the middle
    an[:, 4] = (v[:, 2] / 0.4).clip(0, 1) ** 2
    MESHES["egg_petals"] = m
    U, W, LOOK = np.array([1, 0, 0.0]), np.array([0, 0.451, 0.893]), np.array([0, -0.6, 0.8])

    def at(r, a, out=0.0):
        return U * (r * math.cos(a)) + W * (r * math.sin(a)) + LOOK * out

    spine = limb([at(0.145 - 0.035 * s, lerp(1.9, -3.3, s)) for s in np.linspace(0, 1, 41)], (0.06, 0.06, 0.068, 0.06, 0.042, 0.026, 0.016),
                 "#FFA07A", "#FF5F6B", sway=(0, 0.7), phase=0.2)
    young = [spine, ball(at(0.155, 2.25, 0.02), 0.1, "#FFB491", k=0.03, phase=0.2), ball(at(0.125, 2.75, 0.02), 0.06, "#FFC7A8", k=0.03, phase=0.2)]
    legs = [limb([at(0.1, 0.75, 0.05), at(0.045, 0.9, 0.085)], (0.028, 0.03), "#FF9C78", "#FFD0B5", k=0.02, sway=(0, 0.9), phase=0.6),
            limb([at(0.1, -0.9, 0.04), at(0.045, -1.0, 0.07)], (0.028, 0.03), "#FF8A6E", "#FFD0B5", k=0.02, sway=(0, 0.9), phase=0.85)]
    MESHES["egg_young"] = join(mesh(young, 0.02, 0.027, floor=False, ao=0.06), *[tube(x, young + legs, 0.02, 7, 5, floor=False) for x in legs],
                               sphere(ball(at(0.15, 2.42, 0.108), 0.026, "#1B1030", phase=0.2), 6, 8))


def phagocyte():
    """Maxwell's Demon in Biology (scripts/bio_demon_concepts, concept A). Unlike the others it is drawn in FOOTPRINT units
    (1 = the whole footprint, any size) and scaled by the footprint in BioOrganismStructure."""
    deep, pale = "#1E8C7E", "#3FC4AE"
    pods = []
    for i in range(7):
        a = i / 7 * TAU + 0.4
        ln = 0.4 + 0.07 * ((i * 0.618) % 1)
        pods.append(limb([pol(0.25, a, 0.045), pol(0.34, a + 0.06, 0.04), pol(ln, a + 0.12, 0.032)], (0.065, 0.048, 0.034), deep, pale,
                         k=0.04, sway=(0, 1), phase=i / 7))
    MESHES["phago_pad"] = mesh([ball((0, 0, 0.03), (0.38, 0.355, 0.042), deep)] + pods, 0.045, 0.014)
    nuc = np.array([-0.09, 0.075, 0.0])
    MESHES["phago_core"] = mesh([ball(nuc, (0.105, 0.095, 0.09), "#7B5BE0", phase=0.5),
                                 ball(nuc + [-0.02, -0.06, 0.045], 0.038, "#D9B8FF", k=0.01, phase=0.5)], 0.01, 0.012, floor=False)
    mito = []
    for i, (r, a, z) in enumerate(((0.2, 0.3, 0.0), (0.24, 1.4, 0.03), (0.16, 2.6, -0.02), (0.26, 3.5, 0.02), (0.19, 4.4, 0.04),
                                   (0.25, 5.3, -0.01), (0.13, 5.9, 0.05))):
        p = pol(r, a, z)
        d = np.array([math.cos(a + 1.3), math.sin(a + 1.3), 0.2]) * 0.028
        mito.append(tube(limb([p - d, p + [0, 0, 0.008], p + d], (0.018, 0.022, 0.018), "#FF7A3C", "#FFB45C", phase=(i * 0.618) % 1),
                         None, 0.004, 8, 5, floor=False))
    MESHES["phago_mito"] = join(*mito)
    wall = [ball((0, 0, 0), (0.4, 0.375, 0.24), pale)]
    for i in range(8):
        wall.append(ball(pol(0.26, i * 2.35, -0.05 + 0.11 * ((i * 0.618 + 0.3) % 1)), 0.14, pale))
    MESHES["phago_wall"] = mesh(wall, 0.075, 0.021, floor=False)


def head_first(m):
    """An animal's head (+X) turned to +Y, which write() makes Unity +Z: the way it travels."""
    v, q, n, col, an = m
    turn = lambda a: np.stack([-a[:, 1], a[:, 0], a[:, 2]], 1)
    an = an.copy()
    an[:, 0:3] = turn(an[:, 0:3])
    return turn(v), q, turn(n), col, an


def items():
    """The 19 Biology products (approved look A, 2026-12-06): the meshes here, the rest in BioItems.json."""
    hexc = lambda h: [int(h[i:i + 2], 16) / 255 for i in (1, 3, 5)]
    entries = []
    for iid in bio_items.IDS:
        out, it = bio_items.bake(iid)
        along = it.facing == "along"
        fix = head_first if along else (lambda m: m)
        MESHES[f"item_{iid}"] = fix(out["body"])
        if out["skin"] is not None:
            MESHES[f"item_{iid}_skin"] = fix(out["skin"])
        m, s = it.motion, bio_items.SCALE
        e = {"id": iid, "facing": it.facing,
             "sway": m["sway"] * s, "swaySpeed": m["swaySpeed"], "shape": list(m["shape"]), "wobble": m["wobble"] * s,
             "drift": m["drift"] * s, "bands": m["bands"], "spin": m["spin"], "breathe": m["breathe"], "beat": m["beat"],
             "beatSpeed": m["beatSpeed"], "glows": []}
        if it.skin:
            _, _, edge, body, clear, rim = it.skin
            e["skin"] = {"edge": hexc(edge), "body": hexc(body), "clear": clear, "rim": rim}
        for c, size, col, alpha in it.glows:
            x, y, z = bio_items.point(it, c)
            if along:
                x, y = -y, x
            e["glows"].append({"at": [x, z, y], "size": size * s, "color": hexc(col), "alpha": alpha})   # Unity axes
        entries.append(e)
    ITEMS_OUT.write_text(json.dumps({"scale": bio_items.SCALE, "items": entries}, indent=1) + chr(10))
    print(ITEMS_OUT, len(entries), "items")


def write():
    b = bytearray(struct.pack("<i", len(MESHES)))
    srgb = lambda c: np.where(c <= 0.0031308, c * 12.92, 1.055 * np.maximum(c, 1e-9) ** (1 / 2.4) - 0.055)
    u8 = lambda a: np.round(a.clip(0, 1) * 255).astype("u1")
    swap = lambda a: a[:, [0, 2, 1]]
    for name, (v, q, n, col, an) in MESHES.items():
        tri = np.concatenate([q[:, [0, 2, 1]], q[:, [0, 3, 2]]])     # mirrored axes: turn the triangles round
        tri = tri[(tri[:, 0] != tri[:, 1]) & (tri[:, 1] != tri[:, 2]) & (tri[:, 0] != tri[:, 2])]
        assert len(v) < 65536
        b += struct.pack("<B", len(name)) + name.encode() + struct.pack("<ii", len(v), tri.size)
        b += np.round(swap(v) * 16000).astype("<i2").tobytes() + np.round(swap(n) * 127).astype("i1").tobytes()
        b += np.concatenate([u8(srgb(col[:, :3])), u8(col[:, 3:])], 1).tobytes()
        b += np.round(swap(an[:, :3]) * 16000).astype("<i2").tobytes() + u8(an[:, 3:7]).tobytes()
        b += tri.astype("<u2").tobytes()
    OUT.write_bytes(b)
    for prefix in sorted({k.split("_")[0] for k in MESHES}):
        print(f"{prefix:<10} {sum(len(m[1]) * 2 for k, m in MESHES.items() if k.startswith(prefix)):>6} triangles")
    print(OUT, len(b) // 1024, "KB")


for make in (shared, anemone, ribosome, cell, tissue, egg, phagocyte, items):
    make()
write()
