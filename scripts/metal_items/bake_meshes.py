"""Bakes the approved Metallurgy "Forge glow" models (owner pick 2026-12-07: the 16 items, Forge A, Harvester A and
the seam rocks; owner picks 2026-12-09: the crew world's 15 buildings, `crew_<key>_<piece>`) into Assets/Resources/MetalBodies.bytes, which the game loads (MetalBodies.cs) and draws with the
MetalForge shader.

Run inside Blender 5.x (MCP execute_blender_code), Cycles is used for the colour bakes:
    p = r"<repo>/scripts/metal_items/bake_meshes.py"; exec(compile(open(p).read(), p, "exec"), {"__file__": p})

The shapes are the mockup's own (mockup_metallurgy.py, built with RUN = []). Each piece is joined into one mesh and
its materials are baked into face-corner colours with Cycles (base colour, emission, roughness); metallic, the
shader part and the heat mask come from the material names below.

File format (little endian), read by MetalBodies.cs:
    int32 count, then per mesh:
      byte nameLen, ascii name, float32 x3 pivot (game units, where the piece hangs in its parent)
      int32 vertexCount, int32 indexCount, byte index32
      int16 x3 position (/ 16000)       game units: x right, y up, z forward (buildings: z = north, front = south;
                                         items: the mockup camera's frame, +z away from the camera)
      sbyte x3 normal (/ 127)
      byte x4 base rgb + metallic
      int16 x3 emission rgb (/ 4000, HDR)
      byte x4 roughness, heat mask, part, spare
      uint16 or int32 indices (clockwise, Unity's front faces)
Parts (MetalForge.shader): 0 solid, 1 molten crust, 2 crystal in the field's colour, 3 flickering glow,
4 floating (superconductor magnet), 5 seam ground (unused here: built in code), 6 molten in the field's colour,
7 iridescent (thin-film tarnish and anodising).
"""
import math
import os
import struct

import bpy
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
OUT = os.path.join(REPO, "Assets", "Resources", "MetalBodies.bytes")

M = {"__file__": os.path.join(HERE, "mockup_metallurgy.py"), "__name__": "metal_mockup", "RUN": []}
exec(compile(open(M["__file__"], encoding="utf-8").read(), M["__file__"], "exec"), M)

ITEM_SCALE = 0.27        # mockup items fit a radius of ~0.75; on the belt that is ~0.2 of a tile
BUILD_SCALE = 0.25       # a mockup tile is 4 x 4, a game cell is 1
SEAM_COLOUR = (1.0, 1.0, 1.0)   # tinted parts are baked white; the game multiplies in the field's colour

HOT = ("MAT_Steel", "MAT_Alu", "MAT_Copper", "MAT_Titanium", "MAT_FeO_Pellet", "MAT_MouldIngot", "MAT_PigIron")
PARTS = [("MAT_Pool", 1), ("MAT_CruMelt", 1), ("MAT_HoleGlow", 6), ("MAT_ChunkCr", 2), ("MAT_SeamCr", 2),
         ("MAT_Ember", 3), ("MAT_Spark", 3), ("MAT_Pour", 3), ("MAT_DoorGlow", 3), ("MAT_FlueGlow", 3),
         ("MAT_MetaCore", 3), ("MAT_Field", 4), ("MAT_Magnet", 4), ("MAT_ChalcoCr", 3),
         ("MAT_Titanium", 7), ("MAT_Wafer", 7), ("MAT_Chalco", 7), ("MAT_Meta", 7),
         # crew buildings (mockup_crew_buildings.py): melts crust and breathe, fire and arcs flicker
         ("MAT_Throat", 1), ("MAT_Runner", 1), ("MAT_LadleMelt", 1), ("MAT_BogieLoad", 1), ("MAT_Billet", 1),
         ("MAT_Firebox", 1), ("MAT_Assay", 1), ("MAT_Coals", 1), ("MAT_NodeSeam", 1), ("MAT_PartBand", 1),
         ("MAT_Tuyere", 3), ("MAT_Tap", 3), ("MAT_HearthDoor", 3), ("MAT_Stream", 3), ("MAT_Rod", 3), ("MAT_HoodSlot", 3),
         ("MAT_TubeCore", 3), ("MAT_ChimGlow", 3), ("MAT_Rivet", 3), ("MAT_Torch", 3), ("MAT_Bunch", 3), ("MAT_Star", 3),
         ("MAT_PlantArc", 3), ("MAT_PoleArc", 3)]


def part_of(name):
    return next((p for prefix, p in PARTS if name.startswith(prefix)), 0)


def heat_of(name):
    return 1 if name.startswith(HOT) else 0


# ---------------------------------------------------------------- joining
def objects_of(piece=None):
    out = []
    for o in bpy.context.scene.objects:
        if o.type not in ("MESH", "CURVE", "META"):
            continue
        if piece is not None and o.get("piece") != piece:
            continue
        if o.name.startswith("lbl") or o.name.startswith("SM_Floor"):
            continue
        out.append(o)
    return out


def join(objs, name):
    """Real meshes with modifiers and parents applied, joined into one object in world space."""
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.hide_set(False)
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.parent_clear(type="CLEAR_KEEP_TRANSFORM")
    bpy.ops.object.convert(target="MESH")
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    if len(objs) > 1:
        bpy.ops.object.join()
    o = bpy.context.view_layer.objects.active
    o.name = name
    return o


# ---------------------------------------------------------------- baking
def principled(m):
    return next((n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None) if m and m.use_nodes else None


def bake_colours(o):
    """Face-corner colour attributes base / emit / rough, baked by Cycles."""
    s = bpy.context.scene
    s.render.engine = "CYCLES"
    s.cycles.samples = 4
    s.render.bake.target = "VERTEX_COLORS"
    me = o.data
    saved = []
    for m in me.materials:
        p = principled(m)
        if p is None:
            continue
        for k in ("Metallic", "Transmission Weight", "Coat Weight"):
            if k in p.inputs and not p.inputs[k].is_linked:
                saved.append((p.inputs[k], p.inputs[k].default_value))
                p.inputs[k].default_value = 0.0
    bpy.ops.object.select_all(action="DESELECT")
    o.select_set(True)
    bpy.context.view_layer.objects.active = o
    for attr, kind, args in (("base", "BYTE_COLOR", dict(type="DIFFUSE", pass_filter={"COLOR"})),
                             ("emit", "FLOAT_COLOR", dict(type="EMIT")),
                             ("rough", "BYTE_COLOR", dict(type="ROUGHNESS"))):
        if attr in me.color_attributes:
            me.color_attributes.remove(me.color_attributes[attr])
        me.color_attributes.new(attr, kind, "CORNER")
        me.color_attributes.active_color_name = attr
        bpy.ops.object.bake(target="VERTEX_COLORS", **args)
    for inp, v in saved:
        inp.default_value = v


def metallic_of(m):
    p = principled(m)
    if p is None or "Metallic" not in p.inputs:
        return 0.0
    return float(p.inputs["Metallic"].default_value)


# ---------------------------------------------------------------- export
def to_game(v, frame):
    """Blender world (z up) -> game axes. frame None = building (x, z, y); else (right, up, forward) vectors."""
    if frame is None:
        return Vector((v.x, v.z, v.y))
    r, u, f = frame
    return Vector((v.dot(r), v.dot(u), v.dot(f)))


def extract(o, pivot, scale, frame, override=None):
    me = o.data
    me.calc_loop_triangles()
    nrm = me.corner_normals
    base = me.color_attributes["base"].data
    emit = me.color_attributes["emit"].data
    rough = me.color_attributes["rough"].data
    mats = [(m.name if m else "", metallic_of(m), part_of(m.name if m else ""), heat_of(m.name if m else ""))
            for m in me.materials] or [("", 0.0, 0, 0)]
    verts, index, tris = [], {}, []
    for lt in me.loop_triangles:
        mname, metal, part, heat = mats[min(lt.material_index, len(mats) - 1)]
        tri = []
        for li in lt.loops:
            p = to_game((me.vertices[me.loops[li].vertex_index].co - pivot) * scale, frame)
            n = to_game(nrm[li].vector, frame).normalized()
            b = list(base[li].color)[:3]
            e = list(emit[li].color)[:3]
            if override and mname.startswith(override[0]):
                b, e = list(override[1]), list(override[2])
            key = (round(p.x, 4), round(p.y, 4), round(p.z, 4), round(n.x, 2), round(n.y, 2), round(n.z, 2),
                   round(b[0], 2), round(b[1], 2), round(b[2], 2), part)
            k = index.get(key)
            if k is None:
                k = index[key] = len(verts)
                verts.append((p, n, b, metal, e, rough[li].color[0], heat, part))
            tri.append(k)
        if len(set(tri)) == 3:
            tris.append((tri[0], tri[2], tri[1]))   # the axis swap mirrors: reverse, so Unity's front faces stay out
    return verts, tris


def clamp(x, lo, hi):
    return lo if x < lo else hi if x > hi else x


def pack(name, pivot_game, verts, tris):
    out = bytearray()
    nb = name.encode("ascii")
    out += struct.pack("<B", len(nb)) + nb
    out += struct.pack("<3f", *pivot_game)
    big = len(verts) > 65535
    out += struct.pack("<iiB", len(verts), len(tris) * 3, 1 if big else 0)
    for p, *_ in verts:
        out += struct.pack("<3h", *(clamp(round(c * 16000), -32767, 32767) for c in p))
    for _, n, *_ in verts:
        out += struct.pack("<3b", *(clamp(round(c * 127), -127, 127) for c in n))
    for _, _, b, metal, *_ in verts:
        out += struct.pack("<4B", *(clamp(round(c * 255), 0, 255) for c in (*b, metal)))
    for *_, e, _, _, _ in verts:
        out += struct.pack("<3h", *(clamp(round(c * 4000), -32767, 32767) for c in e))
    for *_, r, heat, part in verts:
        out += struct.pack("<4B", clamp(round(r * 255), 0, 255), 255 if heat else 0, part, 0)
    fmt = "<3i" if big else "<3H"
    for t in tris:
        out += struct.pack(fmt, *t)
    return bytes(out)


MESHES = []
REPORT = []


def add(name, o, pivot, scale, frame=None, override=None):
    bake_colours(o)
    verts, tris = extract(o, pivot, scale, frame, override)
    MESHES.append((name, verts, tris))
    REPORT.append(f"{name}: {len(verts)} verts, {len(tris)} tris")


# ---------------------------------------------------------------- pieces
def camera_frame():
    back = M["CAM_DIR"].normalized()           # from the item towards the mockup camera
    fwd = -back
    right = Vector((1, 0, 0))
    up = back.cross(right).normalized()         # camera up: tilted back, (right, up, fwd) is the game's frame
    return right, up, fwd


def bake_items():
    frame = camera_frame()
    for title, fn in M["ITEMS"]:
        M["reset"]()
        M["PIECE"] = "item"
        fn((0, 0, 0))
        objs = objects_of()
        o = join(objs, "bake")
        lo = Vector([min(v.co[i] for v in o.data.vertices) for i in range(3)])
        hi = Vector([max(v.co[i] for v in o.data.vertices) for i in range(3)])
        iid = title.lower().replace(" ", "_")
        override = ("MAT_Aerogel", (0.62, 0.78, 0.95), (0.08, 0.16, 0.3)) if iid == "aerogel" else None
        add("item_" + iid, o, (lo + hi) / 2, ITEM_SCALE, frame, override)


def bake_forge():
    M["reset"]()
    M["CRUCIBLE_TILT"] = 0.0
    M["forge_crucible"]((0, 0, 0))
    axle = Vector((1.15, -0.65, 1.75))
    for piece, pivot in (("body", Vector()), ("crucible", axle), ("pour", Vector()),
                         ("ingot0", Vector((0.85, -1.6, 0.25))), ("ingot1", Vector((0.2, -1.6, 0.25))),
                         ("ingot2", Vector((-0.45, -1.6, 0.25)))):
        objs = objects_of(piece)
        add("forge_" + piece, join(objs, "bake_" + piece), pivot, BUILD_SCALE)
        PIVOTS["forge_" + piece] = pivot
    M["CRUCIBLE_TILT"] = -60.0


def bake_drill():
    M["reset"]()
    M["harvester_drill"]((0, 0, 0), SEAM_COLOUR)
    for piece in ("body", "auger", "hole", "chunks"):
        add("drill_" + piece, join(objects_of(piece), "bake_" + piece), Vector(), BUILD_SCALE)
        PIVOTS["drill_" + piece] = Vector()


def bake_seam_rocks():
    for k in range(3):
        M["reset"]()
        M["seam_rock"]((0, 0, 0), k, SEAM_COLOUR)
        o = join(objects_of(), "bake")
        lo_z = min(v.co.z for v in o.data.vertices)
        add(f"seam_rock_{k}", o, Vector((0, 0, lo_z + 0.05)), BUILD_SCALE)
        PIVOTS[f"seam_rock_{k}"] = Vector((0, 0, lo_z + 0.05))


PIVOTS = {}

# ---------------------------------------------------------------- crew buildings (owner picks 2026-12-09)
C = {"__file__": os.path.join(HERE, "mockup_crew_buildings.py"), "__name__": "crew_mockup", "RUN": []}
exec(compile(open(C["__file__"], encoding="utf-8").read(), C["__file__"], "exec"), C)

# mesh key -> the mockup function that builds it (the B options; Forge B is the Blast Furnace). Keys match
# CrewBuildingStructure.Key in the game.
CREW = [("roaster", "roaster_hearth"), ("blast", "forge_blast"), ("rodmill", "mill_rod"), ("cell", "cell_hooded"),
        ("diffusion", "fab_furnace"), ("gantry", "assembly_gantry"), ("dome", "clean_dome"), ("ring", "anti_ring"),
        ("dock", "truck_dock"), ("plant", "coal_plant"), ("lab", "research_lab"), ("quarters", "crew_quarters"),
        ("pile", "storage_pile"), ("pole", "power_pole"), ("site", "mega_site")]


def see_through(o):
    """Glass, quartz and haze: vertex colours cannot show through them, so they are left out (the glow inside shows)."""
    for m in getattr(o.data, "materials", []) or []:
        p = principled(m)
        if p is None:
            continue
        if "Transmission Weight" in p.inputs and p.inputs["Transmission Weight"].default_value > 0.5:
            return True
        if "Alpha" in p.inputs and p.inputs["Alpha"].default_value < 0.99:
            return True
    return False


def bake_crew():
    for key, fn in CREW:
        C["reset"]()
        C["piece"]("body")
        C[fn]((0, 0, 0))
        for o in [o for o in bpy.context.scene.objects if o.type in ("MESH", "CURVE", "META") and see_through(o)]:
            bpy.data.objects.remove(o, do_unlink=True)
        pieces = sorted({o.get("piece") for o in objects_of() if o.get("piece") not in (None, "tile", "concept")})
        moving = C["MOVING"].get(key, {})
        for pc in pieces:
            pivot = Vector(moving.get(pc, (0, 0, 0)))
            name = f"crew_{key}_{pc}"
            add(name, join(objects_of(pc), "bake_" + name), pivot, BUILD_SCALE)
            PIVOTS[name] = pivot
        if key == "dock":
            # the concept's flatbed: the game parks one at each occupied bay (CrewAgentRenderer), centred on its bed
            add("crew_truck", join(objects_of("concept"), "bake_crew_truck"), Vector((0, -1.0, 0)), BUILD_SCALE)


def write():
    out = bytearray(struct.pack("<i", len(MESHES)))
    for name, verts, tris in MESHES:
        pv = PIVOTS.get(name, Vector())
        out += pack(name, tuple(to_game(pv * BUILD_SCALE, None)), verts, tris)
    with open(OUT, "wb") as f:
        f.write(out)
    print("wrote", OUT, len(out) // 1024, "KiB")
    print("\n".join(REPORT))


bake_items()
bake_forge()
bake_drill()
bake_seam_rocks()
bake_crew()
write()
