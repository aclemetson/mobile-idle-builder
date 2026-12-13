"""Biology items: the 19 products as small soft bodies (look A, picked 2026-12-06). Runs INSIDE Blender.

    blender -b --factory-startup -P scripts/bio_items/mockup_bio_items.py
    BIO_ITEMS_FRAMES=36 blender -b ...      # also render a motion loop to renders/frames/ (make_gif.py joins it)

Renders exactly what the game bakes: the meshes come from items.py (the same code build_meshes.py calls), drawn with the
bio_buildings materials, and the motion loop moves them with motion.py, a port of SoftBody.shader's vertex code.
Camera items are turned so their front faces the camera, as the game turns them; animals swim to the right.
Renders go to renders/ (gitignored). Of the first three looks (A soft-body, B droplet, C living light) the owner chose A.
"""
import math
import os
import pathlib
import random
import sys

import bpy
import numpy as np

HERE = pathlib.Path(__file__).resolve().parent
BIO = HERE.parent / "bio_buildings"
sys.path.insert(0, str(BIO))
sys.path.insert(0, str(HERE))
import items  # noqa: E402
import motion  # noqa: E402

bio = {"__name__": "bio_buildings", "__file__": str(BIO / "mockup_bio_buildings.py")}
exec(open(bio["__file__"]).read(), bio)
g = bio["g"]
g["SCENE"] = "BioItemConcepts"
g["OUT"] = g["_fc"]["OUT"] = HERE / "renders"
shell, Glows, glow, flesh = bio["shell"], bio["Glows"], bio["glow"], bio["flesh"]
MATS = bio["MATS"]
LOOK = bio["LOOK"]

COLS = 5
PITCH = 1.0
ROWP = 1.15
HOVER = 0.32
FACE = -math.atan2(LOOK.z, -LOOK.y)   # turn about X so a camera item's -Y side looks at the camera
NAMES = {"protein": "Protein", "carbohydrate": "Carbohydrate", "lipid_membrane": "Lipid Membrane", "nucleic_acid": "Nucleic Acid",
         "glycoprotein": "Glycoprotein", "ribosome": "Ribosome", "mitochondria": "Mitochondria", "cell_membrane": "Cell Membrane",
         "prokaryotic_cell": "Bacterium", "eukaryotic_cell": "Complex Cell", "tissue": "Tissue", "organ": "Organ", "organism": "Worm",
         "fish": "Fish", "amphibian": "Amphibian", "reptile": "Reptile", "mammal": "Mammal", "ecosystem": "Ecosystem",
         "early_humans": "Early Humans"}
LIVE = []   # (object, mesh tuple, Item, seed) for the motion loop


def make_obj(root, name, m, mat):
    v, q, n, col, _ = m
    me = bpy.data.meshes.new(name)
    me.from_pydata(v.tolist(), [], q.tolist())
    me.color_attributes.new("Col", "FLOAT_COLOR", "POINT").data.foreach_set("color", col.astype(np.float32).ravel())
    me.polygons.foreach_set("use_smooth", [True] * len(me.polygons))
    me.normals_split_custom_set_from_vertices(n.tolist())
    ob = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(ob)
    me.materials.append(mat)
    ob.parent = root
    return ob


def place(sc, idx, iid):
    out, it = items.bake(iid)
    col, row = idx % COLS, idx // COLS
    root = bpy.data.objects.new(iid, None)
    sc.collection.objects.link(root)
    root.location = (col * PITCH, -row * ROWP, HOVER)
    if it.facing == "camera":
        root.rotation_euler = (FACE, 0, 0)
    seed = random.Random(idx).uniform(0, 20)
    ob = make_obj(root, iid + "_body", out["body"], flesh())
    LIVE.append((ob, out["body"], it, seed))
    if out["skin"] is not None:
        _, _, edge, body, clear, rim = it.skin
        sk = make_obj(root, iid + "_skin", out["skin"], shell("skin_" + iid, edge, body, clear, rim))
        LIVE.append((sk, out["skin"], it, seed))
    if it.glows:
        b = Glows()
        for c, size, hexc, a in it.glows:
            glow(b, tuple(np.array(c) * items.SCALE), size * items.SCALE, hexc, 0.3, a)
        b.build(iid + "_glow", MATS["glow"], root)
    sh = Glows()   # contact shadow on the tile under the floating item
    sh.card((col * PITCH + 0.02, -row * ROWP + 0.02, 0.006), 0.42, [0.0, 0.015, 0.02, 0.55], side=(1, 0, 0), up=(0, 1, 0))
    sh.build(iid + "_shadow", MATS["shadow"], None)
    g["label"](NAMES[iid], (col * PITCH, -row * ROWP - 0.36, 0.01))
    return root


def build():
    g["MATS"].clear()
    MATS.clear()
    LIVE.clear()
    sc = g["fresh_scene"]()
    g["setup_render"](sc)
    g["_fc"]["GROUND"] = "#17301c"
    rows = (len(items.IDS) + COLS - 1) // COLS
    g["ground"](sc, (-0.9, COLS * PITCH - 0.1), (-rows * ROWP - 0.2, 0.9))
    MATS["shadow"] = g["glow_mat"]("bio_shadow", 1.0)
    MATS["glow"] = g["glow_mat"]("bio_glow", 1.5)
    roots = {iid: place(sc, i, iid) for i, iid in enumerate(items.IDS)}
    for ob in sc.objects:
        if ob.type == "FONT":
            ob.data.size = 0.11
            ob.rotation_euler = (math.radians(45), 0, 0)
            ob.data.materials[0] = g["emissive"]("lbl", "#DDE8DF", 1)
    sc.eevee.taa_render_samples = 48
    return sc, roots


def pose(t, seeded=True):
    """Moves every item to time t (seconds), as SoftBody.shader would. Unseeded, every item is front on (stills, icons)."""
    for ob, (v, _, n, _, an), it, seed in LIVE:
        seed = seed if seeded else 0.0
        along = it.facing == "along"
        p, nn = motion.move(motion.to_unity(v, along), motion.to_unity(n, along), motion.to_unity(an[:, 0:3], along), an[:, 3],
                            an[:, 4:7], it.motion, t + seed, items.SCALE)
        ob.data.vertices.foreach_set("co", motion.from_unity(p, along).astype(np.float32).ravel())
        ob.data.normals_split_custom_set_from_vertices(motion.from_unity(nn, along).tolist())
        ob.data.update()


def sheet_camera():
    rows = (len(items.IDS) + COLS - 1) // COLS
    mid = ((COLS - 1) * PITCH / 2, -(rows - 1) * ROWP / 2 - 0.05, 0.15)
    return g["camera"]("sheet", mid, LOOK * 7.4, 46)


def render_all(sc, roots):
    sc.render.resolution_x, sc.render.resolution_y = 2000, 1700
    pose(0.0, seeded=False)
    g["render"](sc, sheet_camera(), "bio_items_sheet.png")
    sc.render.resolution_x = sc.render.resolution_y = 512
    for iid, r in roots.items():
        cam = g["camera"]("c_" + iid, tuple(r.location), LOOK * 1.45, 24)
        g["render"](sc, cam, f"item_{iid}.png")


def render_frames(sc, n, fps=12):
    sc.render.resolution_x, sc.render.resolution_y = 1600, 1360
    sc.eevee.taa_render_samples = 16
    cam = sheet_camera()
    for i in range(n):
        pose(i / fps)
        g["render"](sc, cam, f"frames/f{i:03d}.png")


if __name__ == "__main__":
    SC, ROOTS = build()
    if bpy.app.background:
        render_all(SC, ROOTS)
        frames = int(os.environ.get("BIO_ITEMS_FRAMES", "0"))
        if frames:
            render_frames(SC, frames)
