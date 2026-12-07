"""The 19 Biology products as small soft bodies (approved look A, 2026-12-06), numpy only.

One source for both sides: mockup_bio_items.py renders these exact meshes in Blender for review, and
scripts/bio_buildings/build_meshes.py bakes them into Resources/BioBodies.bytes (as item_<id> and item_<id>_skin) and
writes Resources/BioItems.json (how each one moves and faces). Shapes are authored in unit space (they fit in a radius of
about 1, Blender axes: X right, Y away from the camera, Z up) and scaled by SCALE to tiles.

Every item moves. All of it is SoftBody.shader working from what the vertices carry (soft_body.ATTRS):
  sway   - a wave running along each part (from its root, s = 0, to its tip, s = 1), weighted per axis by `shape`
  wobble - the surface ripples
  drift  - parts float about, each on its own phase
  bands  - colour beads sliding along the parts (a strand being read)
  spin   - the item turns slowly about its up axis
  breathe / beat - it swells and settles; `beat` is a lub-dub heartbeat
Animals swim head first: `facing` "along" turns their +X (the head) to the direction they travel. Everything else faces
the camera, so its -Y side (the front) is what the player sees.
"""
import math
import pathlib
import sys

import numpy as np

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1] / "bio_buildings"))
from soft_body import ball, join, limb, mesh, sphere, tube  # noqa: E402

TAU = 2 * math.pi
SCALE = 0.19          # unit space -> tiles (an item is about 0.38 tiles across, the belt items are 0.36)
CELL = 0.085          # surface-nets step in unit space: about 1.5k triangles for a blob the size of an item

IDS = ["protein", "carbohydrate", "lipid_membrane", "nucleic_acid",
       "glycoprotein", "ribosome", "mitochondria", "cell_membrane", "prokaryotic_cell", "eukaryotic_cell",
       "tissue", "organ", "organism", "fish", "amphibian", "reptile", "mammal", "ecosystem", "early_humans"]


def lerp(a, b, t):
    return a + (b - a) * t


class Item:
    """What one item is made of. Meshes are built by `bake`."""

    def __init__(self, facing="camera", tilt=0.0, **motion):
        self.tilt = tilt                                     # degrees about X, leaning the top towards the camera
        self.blobs, self.tubes, self.spheres = [], [], []   # (parts, k) / (limb, k, sides, rings) / (ball, rings, seg)
        self.skin = None                                     # (parts, k, edge, body, clear, rim)
        self.glows = []                                      # (centre, size, hex, alpha)
        self.facing = facing
        self.motion = dict(sway=0.0, swaySpeed=1.4, shape=(1, 1, 1), wobble=0.0, drift=0.0, bands=0.0, spin=0.0,
                           breathe=0.0, beat=0.0, beatSpeed=1.1)
        self.motion.update(motion)

    def blob(self, parts, k=0.12):
        self.blobs.append((parts, k))

    def tube(self, part, k=0.06, sides=6, rings=12):
        self.tubes.append((part, k, sides, rings))

    def sphere(self, part, rings=6, seg=10):
        self.spheres.append((part, rings, seg))


def path(f, n):
    return [f(i / (n - 1)) for i in range(n)]


def beads(it, pts, r, cols, every=1, sway=0.0, rings=5, seg=8, phase=0.0):
    """Balls along a path (part of a chain): each carries its place along the chain, so the wave runs through them."""
    n = len(pts)
    for i in range(0, n, every):
        it.sphere(ball(pts[i], r, cols[(i // every) % len(cols)], sway=sway, phase=phase, s=i / max(1, n - 1)), rings, seg)


# ---------------------------------------------------------------- biomolecules
def protein():
    """A folded chain of amino acids that keeps curling."""
    it = Item(sway=0.07, swaySpeed=1.1, wobble=0.015, spin=0.35)
    pts = path(lambda s: (lerp(0.62, 0.87, 0.5 + 0.5 * math.sin(s * TAU * 3.1)) * math.cos(s * TAU * 2.6),
                          0.44 * math.sin(s * TAU * 2.6 * 1.4),
                          0.5 * math.sin(s * TAU * 2.6) + 0.33 * math.cos(s * TAU * 2)), 70)
    it.tube(limb(pts, (0.13, 0.13), "#FF9A5C", "#FF6F91", sway=(0.4, 1)), sides=7, rings=60)
    beads(it, pts, 0.17, ["#FF9A5C", "#FFD65C", "#FF6F91", "#FFB07A"], every=7, sway=0.7)
    return it


def carbohydrate():
    """Sugar rings (flat hexagons) strung in a branching chain, as glycogen stores them."""
    it = Item(sway=0.06, swaySpeed=0.9, spin=0.3)
    cols = ["#A6E83C", "#D8FF8A", "#7FCB2C"]
    trunk = path(lambda s: (lerp(-0.85, 0.8, s), 0.1 * math.sin(s * 5), lerp(-0.35, 0.15, s) + 0.18 * math.sin(s * 4)), 7)
    branches = [path(lambda s, a=a: (trunk[i][0] + 0.12 * s, trunk[i][1], trunk[i][2] + a * lerp(0.0, 0.75, s)), 4)
                for i, a in ((2, 1), (4, -1), (5, 1))]
    for chain, sway in [(trunk, (0.3, 0.8))] + [(b, (0.6, 1)) for b in branches]:
        it.tube(limb(chain, (0.075, 0.075), "#E9FFB0", sway=sway), sides=5, rings=3 * len(chain))
        for i, p in enumerate(chain):
            it.sphere(ball(p, (0.25, 0.25, 0.11), cols[i % 3], rot=0.3 * i, sway=lerp(*sway, i / (len(chain) - 1)), s=i / (len(chain) - 1)), 4, 6)
    return it


def lipid_membrane():
    """A patch of the double layer: water-loving heads on both faces, the oily tails packed between. Waves run across it."""
    it = Item(tilt=58, sway=0.08, swaySpeed=1.6, shape=(0.15, 0.55, 0.85), wobble=0.01)
    bend = lambda x, y: -0.16 * (x * x + y * y)
    slab = []
    for i in range(5):
        x = lerp(-0.72, 0.72, i / 4)
        slab.append(ball((x, 0, bend(x, 0)), (0.3, 0.72, 0.2), "#FFE9A8", sway=1, phase=i / 5))
    it.blob(slab, 0.18)
    for face in (1, -1):
        for i in range(6):
            for j in range(5):
                x, y = lerp(-0.78, 0.78, i / 5), lerp(-0.66, 0.66, j / 4) + 0.08 * (i % 2)
                if x * x / 0.8 + y * y / 0.55 > 1.05:
                    continue
                it.sphere(ball((x, y, bend(x, y) + 0.22 * face), 0.13, "#FFB84D" if face > 0 else "#F29A3B",
                               sway=1, phase=(x + 0.78) / 1.56 * 0.6), 3, 6)
    return it


def nucleic_acid():
    """The double helix, turning, with its letters sliding along the strands as they are read."""
    it = Item(spin=0.6, bands=4.0, sway=0.02)
    helix = lambda ph: path(lambda s: (0.42 * math.cos(ph + s * TAU * 1.6), 0.42 * math.sin(ph + s * TAU * 1.6), -0.92 + 1.84 * s), 40)
    a, b = helix(0.0), helix(math.pi)
    it.tube(limb(a, (0.11, 0.11), "#2E7DD8", "#5CC8FF", sway=(0, 1)), sides=7, rings=48)
    it.tube(limb(b, (0.11, 0.11), "#2E7DD8", "#5CC8FF", sway=(0, 1), phase=0.5), sides=7, rings=48)
    rung = ["#FFE066", "#FF6FA5", "#8BE36B", "#B98CFF"]
    for n, i in enumerate(range(2, 38, 4)):
        it.tube(limb([a[i], b[i]], (0.06, 0.06), rung[n % 4], rung[(n + 1) % 4], phase=i / 40), sides=5, rings=3)
    return it


# ---------------------------------------------------------------- cell parts
def glycoprotein():
    """A protein with sugar chains branching off it like antennae, which sway."""
    it = Item(sway=0.1, swaySpeed=1.0, wobble=0.012, spin=0.25)
    it.blob([ball((0, 0, -0.25), (0.55, 0.45, 0.42), "#FF9A5C"), ball((-0.3, -0.1, -0.05), 0.3, "#FF6F91"),
             ball((0.3, 0.05, -0.1), 0.32, "#FFB07A"), ball((0.05, -0.2, -0.5), 0.3, "#FF8A6E")], 0.15)
    for a, lean in ((-0.45, -0.35), (0.05, 0.1), (0.45, 0.4)):
        stem = path(lambda s, a=a, lean=lean: (a + lean * s, 0.05 * s, 0.1 + 0.85 * s), 5)
        it.tube(limb(stem, (0.05, 0.04), "#CFF29A", sway=(0, 1), phase=a), sides=5, rings=8)
        beads(it, stem[1:], 0.12, ["#A6E83C", "#D8FF8A"], sway=0.8, rings=4, seg=6, phase=a)
        tip = stem[-1]
        for side in (-1, 1):
            twig = [tip, (tip[0] + 0.22 * side, tip[1], tip[2] + 0.16)]
            it.tube(limb(twig, (0.04, 0.035), "#CFF29A", sway=(1, 1), phase=a), sides=5, rings=3)
            it.sphere(ball(twig[1], 0.1, "#E9FFB0", sway=1, phase=a, s=1), 4, 6)
    return it


def ribosome():
    """The building's ribosome in miniature: two lobes on a strand, a new chain growing out of the top."""
    it = Item(wobble=0.015, sway=0.05, swaySpeed=1.2)
    it.blob([ball((0, 0, -0.3), (0.62, 0.48, 0.3), "#8F5FD0"), ball((-0.42, -0.05, -0.26), 0.24, "#8F5FD0"),
             ball((0.42, 0.05, -0.3), 0.26, "#4B2E83")], 0.14)
    it.blob([ball((0, 0.05, 0.22), (0.55, 0.46, 0.38), "#C4452F"), ball((-0.3, -0.18, 0.25), 0.26, "#FF9A5C"),
             ball((0.32, -0.12, 0.3), 0.27, "#FF7A4A"), ball((0.0, 0.25, 0.45), 0.28, "#FF9A5C")], 0.1)
    strand = path(lambda s: (lerp(-1.0, 1.0, s), -0.42 - 0.1 * math.cos((s - 0.5) * 6), -0.05 + 0.06 * math.sin(s * 11)), 20)
    it.tube(limb(strand, (0.05, 0.05), "#39D7E6", "#8CF5FF", sway=(1, 0.2)), sides=6, rings=24)
    chain = path(lambda s: (0.25 * math.sin(s * 7), -0.1 + 0.2 * math.cos(s * 7), 0.55 + 0.45 * s), 7)
    beads(it, chain, 0.09, ["#FFD65C", "#FF6F91", "#8BE36B", "#5CC8FF"], sway=1, rings=4, seg=6)
    return it


def mitochondria():
    """The cell's power plant: a bean with its folded inner membrane showing as ridges. It breathes."""
    it = Item(tilt=15, wobble=0.02, breathe=0.05, spin=0.2)
    d = np.array([1, 0.15, 0.25]) / np.linalg.norm([1, 0.15, 0.25])
    it.blob([limb([-d * 0.66, (0, 0, 0), d * 0.66], (0.44, 0.52, 0.44), "#E8592C", "#FF8A3C")], 0.1)
    for j in range(5):   # the folds of the inner membrane, wrapped round the front
        x = -0.48 + j * 0.24
        it.tube(limb([(x, -0.2, 0.42), (x + 0.07, -0.5, 0.12), (x - 0.03, -0.5, -0.16), (x + 0.04, -0.22, -0.42)],
                     (0.06, 0.08, 0.08, 0.06), "#FFD08A", "#FFB45C"), sides=6, rings=8)
    return it


def cell_membrane():
    """A piece of the cell's skin: a soft curved sheet with channel proteins through it and sugar tags on top."""
    it = Item(tilt=55, sway=0.07, swaySpeed=1.3, shape=(0.15, 0.55, 0.85), wobble=0.012)
    bend = lambda x, y: -0.22 * (x * x + y * y)
    sheet = [ball((x, 0, bend(x, 0)), (0.32, 0.75, 0.16), "#5FE0D0", sway=1, phase=i / 5) for i, x in enumerate(np.linspace(-0.7, 0.7, 5))]
    it.blob(sheet, 0.16)
    for x, y, col in ((-0.4, -0.15, "#7B5BE0"), (0.3, 0.25, "#B98CFF"), (0.2, -0.4, "#7B5BE0")):
        z = bend(x, y)
        it.tube(limb([(x, y, z - 0.3), (x, y, z + 0.3)], (0.16, 0.16), col, "#D9B8FF", sway=(1, 1), phase=(x + 0.7) / 1.4), sides=8, rings=4)
    for x, y in ((0.45, -0.2), (-0.1, 0.35), (-0.55, 0.3)):
        z = bend(x, y)
        stalk = [(x, y, z + 0.1), (x + 0.05, y, z + 0.4)]
        it.tube(limb(stalk, (0.04, 0.035), "#CFF29A", sway=(0.6, 1), phase=(x + 0.7) / 1.4), sides=5, rings=4)
        it.sphere(ball(stalk[1], 0.09, "#A6E83C", sway=1, phase=(x + 0.7) / 1.4, s=1), 4, 6)
    return it


def prokaryotic_cell():
    """A bacterium: a capsule in a slimy clear coat, its loop of DNA inside, swimming by whipping its tail."""
    it = Item(facing="along", sway=0.16, swaySpeed=2.6, shape=(1, 0.8, 0.15), wobble=0.012)
    it.blob([limb([(-0.5, 0, 0), (0.5, 0, 0)], (0.3, 0.3), "#2FA37A", "#5FE0D0")], 0.1)
    loop = path(lambda s: (0.38 * math.cos(s * TAU), 0.12 * math.sin(s * TAU * 2), 0.14 * math.sin(s * TAU) + 0.12), 16)
    it.tube(limb(loop, (0.035, 0.035), "#FFE066"), sides=4, rings=16)
    tail = path(lambda s: (-0.75 - 0.9 * s, 0.14 * math.sin(s * TAU * 1.5), 0.1 * math.cos(s * TAU * 1.5)), 14)
    it.tube(limb(tail, (0.05, 0.025), "#2FA37A", "#8CFFF0", sway=(0, 1)), sides=5, rings=16)
    for a in (0.6, 1.9, 3.3, 4.5):
        root = np.array([0.2 * math.cos(a * 1.3), 0.4 * math.cos(a), 0.4 * math.sin(a)])
        it.tube(limb([root, root * 1.45], (0.025, 0.018), "#8CFFF0", sway=(0, 0.3), phase=a / 6), sides=4, rings=3)
    it.skin = ([limb([(-0.55, 0, 0), (0.55, 0, 0)], (0.42, 0.42), "#5FE0D0")], 0.1, "#B8FFF4", "#2FA37A", 0.06, 0.8)
    return it


def eukaryotic_cell():
    """A complex cell: nucleus and power plants floating inside a clear skin that wobbles."""
    it = Item(drift=0.04, wobble=0.02, breathe=0.03)
    c = np.array([0.05, 0.05, 0.05])
    it.blob([ball(c, 0.38, "#7B5BE0", phase=0.5), ball(c + [-0.08, -0.25, 0.15], 0.15, "#D9B8FF", k=0.05, phase=0.5)], 0.05)
    for i, (x, y, z, a) in enumerate(((-0.55, 0.05, 0.1, 1.2), (0.45, -0.45, -0.05, 0.5), (-0.3, 0.5, 0.2, 0.5), (0.5, 0.35, 0.25, -0.4), (0.0, -0.55, -0.35, 2.0))):
        d = np.array([math.cos(a), math.sin(a), 0]) * 0.13
        p = np.array([x, y, z])
        it.tube(limb([p - d, p + [0, 0, 0.03], p + d], (0.09, 0.11, 0.09), "#FF7A3C", "#FFB45C", phase=0.1 + 0.17 * i), sides=7, rings=5)
    for j, (r, z) in enumerate(((0.5, 0.05), (0.6, -0.05))):   # folded membranes round the nucleus
        fold = [(c[0] + r * math.cos(t), c[1] + r * math.sin(t), z + 0.05 * math.sin(5 * t)) for t in np.linspace(-0.6 + 0.3 * j, 2.0 - 0.3 * j, 12)]
        it.tube(limb(fold, (0.04, 0.06, 0.04), "#FF8FB8", "#FFC2D6", phase=0.3), sides=5, rings=12)
    wall = [ball((0, 0, 0), 0.92, "#5FE0D0")]
    for i in range(7):
        a, z = i * 2.4, -0.3 + 0.6 * ((i * 0.618 + 0.3) % 1)
        wall.append(ball((0.62 * math.cos(a), 0.62 * math.sin(a), z), 0.34, "#5FE0D0"))
    it.skin = (wall, 0.3, "#8CFFF0", "#23A79E", 0.07, 0.85)
    return it


# ---------------------------------------------------------------- organisms
def tissue():
    """Cells packed together under one skin, each with its nucleus, breathing slowly as one."""
    it = Item(tilt=70, breathe=0.04, wobble=0.02, drift=0.015)
    spots = [((0, 0, 0.05), 0.42)] + [((0.62 * math.cos(a), 0.45 * math.sin(a), 0.05 * math.sin(3 * a)), 0.36)
                                     for a in (i / 6 * TAU + 0.3 for i in range(6))]
    for i, (c, r) in enumerate(spots):
        it.sphere(ball(np.array(c) + [0, -0.06, 0.04], r * 0.38, "#D12F74", phase=(i * 0.618) % 1), 6, 10)
    it.skin = ([ball(c, r, "#FF86AE", phase=(i * 0.618) % 1) for i, (c, r) in enumerate(spots)], 0.06, "#FFC4D8", "#FF5C94", 0.2, 0.95)
    return it


def organ():
    """A heart, beating, its great vessels curling out of the top."""
    it = Item(beat=0.09, beatSpeed=1.15, wobble=0.008)
    it.blob([ball((-0.28, 0, 0.18), (0.42, 0.38, 0.42), "#C9304F"), ball((0.26, 0.04, 0.14), (0.4, 0.37, 0.4), "#B0233F"),
             limb([(0.0, 0, 0.1), (0.06, 0, -0.42), (0.14, 0, -0.78)], (0.46, 0.3, 0.06), "#C9304F", "#8E1E38")], 0.18)
    arch = path(lambda s: (lerp(-0.05, 0.5, s), 0.05, 0.5 + 0.45 * math.sin(math.pi * min(1, s * 1.3))), 9)
    it.tube(limb(arch, (0.14, 0.12), "#E8594F", "#FF8A6E", sway=(0, 0.4)), sides=7, rings=10)
    vein = path(lambda s: (lerp(-0.35, -0.55, s), -0.05, lerp(0.5, 0.95, s)), 4)
    it.tube(limb(vein, (0.12, 0.1), "#4B6BD8", "#7B9BFF", sway=(0, 0.4), phase=0.3), sides=7, rings=5)
    for i, (x, z) in enumerate(((-0.35, 0.25), (0.15, -0.2), (0.32, 0.3))):   # the vessels feeding its own muscle
        it.tube(limb([(x, -0.36, z), (x + 0.12, -0.38, z - 0.22), (x + 0.08, -0.34, z - 0.42)], (0.03, 0.02), "#FFB07A"), sides=4, rings=4)
    return it


def organism():
    """A segmented worm, wriggling head first."""
    it = Item(facing="along", sway=0.14, swaySpeed=2.0, shape=(1, 0.25, 0.1))
    pts = path(lambda s: (lerp(0.95, -0.95, s), 0.12 * math.sin(s * TAU), 0.05 * math.sin(s * 9)), 13)
    segs = [ball(p, lerp(0.2, 0.12, i / 12) * (1.06 if i % 2 else 1), "#FF86AE" if i % 2 else "#E8668F", sway=i / 12, s=i / 12)
            for i, p in enumerate(pts)]
    segs.append(ball((1.02, 0, 0.02), 0.2, "#FFA8C4", sway=0, s=0))
    it.blob(segs, 0.09)
    for y in (-0.08, 0.08):
        it.sphere(ball((1.12, y, 0.12), 0.035, "#2A1030", s=0), 4, 6)
    return it


def fish():
    """A small fish, its tail driving it along."""
    it = Item(facing="along", sway=0.14, swaySpeed=2.4, shape=(1, 0.2, 0.1))
    sp = path(lambda s: (lerp(0.75, -0.85, s), 0.06 * math.sin(s * 5), 0.05 * math.sin(s * 3.2)), 16)
    body = [limb(sp, (0.1, 0.2, 0.3, 0.34, 0.3, 0.2, 0.1, 0.05), "#5CC8FF", "#2E7DD8", sway=(0, 1)),
            ball((-0.98, 0.0, 0.0), (0.12, 0.05, 0.32), "#5CC8FF", sway=1, s=1),
            ball((0.0, 0.0, 0.38), (0.22, 0.04, 0.14), "#8CDFFF", sway=0.4, s=0.45),
            ball((0.2, -0.05, -0.12), (0.45, 0.22, 0.15), "#D8F4FF", sway=0.25, s=0.35)]
    it.blob(body, 0.08)
    for y in (-0.2, 0.2):
        it.tube(limb([(0.15, y, -0.12), (-0.05, y * 1.5, -0.2)], (0.06, 0.02), "#8CDFFF", sway=(0.3, 0.6), phase=0.25), sides=5, rings=3)
        it.sphere(ball((0.5, y, 0.08), 0.07, "#1B1030", s=0.1), 5, 8)
    return it


def amphibian():
    """A frog, swimming: big eyes up top, kicking with its long back legs."""
    it = Item(facing="along", sway=0.13, swaySpeed=1.7, shape=(0.35, 0.2, 1), breathe=0.025)
    it.blob([ball((0, 0, 0), (0.6, 0.48, 0.3), "#5DBE4A"), ball((0.05, 0, -0.1), (0.5, 0.4, 0.2), "#D8F0A8"),
             ball((0.42, 0, 0.05), (0.3, 0.36, 0.22), "#6FCF58")], 0.14)
    for y in (-0.22, 0.22):
        it.blob([ball((0.38, y, 0.28), 0.14, "#8BE36B")], 0.05)
        it.sphere(ball((0.43, y * 1.08, 0.33), 0.08, "#1B1030"), 5, 8)
        leg = [(-0.4, y * 1.6, -0.05), (-0.75, y * 3.0, 0.0), (-1.05, y * 2.0, -0.05), (-1.25, y * 2.6, -0.05)]
        it.tube(limb(leg, (0.13, 0.11, 0.07, 0.05), "#5DBE4A", "#8BE36B", sway=(0, 1)), sides=6, rings=10)
        it.sphere(ball(leg[-1], (0.12, 0.1, 0.03), "#8BE36B", sway=1, s=1), 4, 6)
        arm = [(0.35, y * 1.6, -0.12), (0.62, y * 2.4, -0.2)]
        it.tube(limb(arm, (0.06, 0.045), "#5DBE4A", "#8BE36B", sway=(0, 0.4), phase=0.5), sides=5, rings=4)
    return it


def reptile():
    """A sea turtle rowing with its flippers."""
    it = Item(facing="along", sway=0.11, swaySpeed=1.2, shape=(0.2, 1, 0.5))
    it.blob([ball((0, 0, 0.05), (0.72, 0.6, 0.32), "#8A6A2E"), ball((0, 0, -0.12), (0.68, 0.56, 0.12), "#F2D9A0")], 0.1)
    for i, (x, y) in enumerate(((0, 0), (0.32, 0.25), (0.32, -0.25), (-0.32, 0.25), (-0.32, -0.25), (0.0, 0.42), (0.0, -0.42))):
        it.sphere(ball((x, y, 0.27 - 0.25 * (x * x + y * y)), (0.17, 0.15, 0.06), "#B48A3C" if i else "#C99A48"), 4, 8)
    it.blob([limb([(0.6, 0, 0.0), (0.95, 0, 0.06)], (0.16, 0.18), "#B88A4A", "#C9A060"), ball((1.0, 0, 0.08), 0.19, "#C9A060")], 0.08)
    for y in (-0.12, 0.12):
        it.sphere(ball((1.12, y, 0.14), 0.04, "#1B1030"), 4, 6)
    for side in (-1, 1):
        front = [(0.35, side * 0.45, 0.0), (0.5, side * 0.95, -0.05), (0.2, side * 1.25, -0.08)]
        it.tube(limb(front, (0.12, 0.1, 0.04), "#B88A4A", "#C9A060", sway=(0, 1), phase=0.0), sides=6, rings=8)
        back = [(-0.5, side * 0.35, -0.02), (-0.8, side * 0.6, -0.05)]
        it.tube(limb(back, (0.1, 0.05), "#B88A4A", "#C9A060", sway=(0, 0.6), phase=0.5), sides=5, rings=4)
    return it


def mammal():
    """A small early mammal: round ears, whiskers, a long tail, legs scurrying."""
    it = Item(facing="along", sway=0.09, swaySpeed=3.2, shape=(0.6, 0.5, 1), breathe=0.03)
    it.blob([ball((-0.1, 0, 0.05), (0.62, 0.38, 0.36), "#C98B5A"), ball((-0.05, 0, -0.1), (0.5, 0.3, 0.22), "#F2D2B0"),
             ball((0.55, 0, 0.15), (0.3, 0.26, 0.26), "#D59A68"), ball((0.82, 0, 0.1), (0.16, 0.13, 0.12), "#E8B48A"),
             ball((0.97, 0, 0.12), 0.06, "#FF8FA0")], 0.12)
    for y in (-0.16, 0.16):
        it.blob([ball((0.5, y * 1.2, 0.42), (0.1, 0.13, 0.13), "#C98B5A"), ball((0.49, y * 1.25, 0.42), (0.06, 0.09, 0.09), "#FFB4B4")], 0.03)
        it.sphere(ball((0.72, y, 0.24), 0.045, "#1B1030"), 4, 6)
    for x, ph in ((0.3, 0.0), (-0.42, 0.5)):
        for y in (-0.22, 0.22):
            it.tube(limb([(x, y, -0.15), (x + 0.05, y * 1.1, -0.38)], (0.08, 0.06), "#C98B5A", "#E8B48A", sway=(0, 1),
                         phase=ph + (0.25 if y > 0 else 0)), sides=5, rings=4)
    tail = path(lambda s: (lerp(-0.68, -1.45, s), 0.1 * math.sin(s * 4), lerp(0.05, 0.35, s * s)), 8)
    it.tube(limb(tail, (0.06, 0.025), "#C98B5A", "#E8B48A", sway=(0, 1), phase=0.2), sides=5, rings=10)
    return it


def ecosystem():
    """A small reef: kelp swaying over coral and an anemone on a rock."""
    it = Item(sway=0.1, swaySpeed=0.9, shape=(1, 0.2, 0.6))
    it.blob([ball((0, 0, -0.55), (0.95, 0.6, 0.3), "#4A3F6B"), ball((-0.35, 0.1, -0.35), 0.32, "#5C4F80"),
             ball((0.4, -0.05, -0.4), 0.28, "#3E355C")], 0.15)
    for i, (x, y, h) in enumerate(((-0.55, 0.1, 1.3), (-0.3, -0.05, 1.05), (0.65, 0.15, 1.2))):
        frond = path(lambda s, x=x, h=h: (x + 0.12 * math.sin(s * 4 + x), y, -0.4 + h * s), 8)
        it.tube(limb(frond, (0.09, 0.035), "#2F8F4E", "#8BE36B", sway=(0, 1), phase=i / 3), sides=5, rings=10)
        for k in (3, 5):
            it.sphere(ball(frond[k], (0.12, 0.03, 0.06), "#6FCF58", rot=0.6, sway=k / 7, phase=i / 3, s=k / 7), 4, 6)
    root = np.array([0.15, -0.1, -0.3])
    for a in (-0.7, 0.0, 0.7):   # coral fan
        tip = root + [0.45 * math.sin(a), 0, 0.6 * math.cos(a)]
        it.tube(limb([root, (root + tip) / 2 + [0, -0.05, 0.05], tip], (0.08, 0.06, 0.04), "#FF6F91", "#FFB07A", sway=(0, 0.25), phase=0.6), sides=5, rings=5)
        it.sphere(ball(tip, 0.07, "#FFD0B5", sway=0.25, phase=0.6, s=1), 4, 6)
    for k in range(6):   # an anemone
        a = k / 6 * TAU
        it.tube(limb([(-0.05, -0.35, -0.3), (-0.05 + 0.2 * math.cos(a), -0.35 + 0.12 * math.sin(a), -0.05)], (0.04, 0.025), "#E4FF6B", "#FFFFFF",
                     sway=(0, 0.5), phase=k / 6), sides=4, rings=3)
    return it


def early_humans():
    """A person crouched over the first fire, the flame flickering in their hands."""
    it = Item(sway=0.07, swaySpeed=3.5, shape=(1, 0.6, 0.4), breathe=0.015)
    skin, hide, hair = "#C98258", "#7A4A2E", "#3A2418"
    it.blob([limb([(0, 0.05, -0.15), (0, 0.02, 0.35)], (0.28, 0.24), hide, skin), ball((0.02, -0.02, 0.72), 0.24, skin, k=0.06),
             ball((0.02, 0.08, 0.82), (0.24, 0.22, 0.16), hair, k=0.06),
             limb([(-0.18, 0, -0.2), (-0.32, -0.25, -0.55), (-0.25, -0.1, -0.85)], (0.12, 0.1, 0.08), hide, skin),
             limb([(0.18, 0, -0.2), (0.34, -0.3, -0.5), (0.28, -0.12, -0.85)], (0.12, 0.1, 0.08), hide, skin)], 0.1)
    for side in (-1, 1):
        it.tube(limb([(0.22 * side, 0, 0.3), (0.42 * side, -0.25, 0.08), (0.2 * side, -0.45, 0.1)], (0.09, 0.075, 0.07), skin), sides=6, rings=7)
    flame = [(0.0, -0.55, 0.02), (0.02, -0.56, 0.22), (-0.03, -0.56, 0.42)]
    it.tube(limb(flame, (0.1, 0.07, 0.01), "#FFB84D", "#FF6A2A", sway=(0.2, 1)), sides=6, rings=6)
    it.sphere(ball((0.0, -0.58, 0.1), 0.07, "#FFF2B0", sway=0.2, s=0.2), 4, 6)
    it.glows += [((0.0, -0.62, 0.15), 0.45, "#FFB84D", 0.9), ((0.0, -0.62, 0.15), 1.3, "#FF8A3C", 0.3)]
    return it


MAKERS = {name: globals()[name] for name in IDS}


# ---------------------------------------------------------------- baking
def tilted(m, deg):
    """Leans a flat item (a membrane patch) so its face, not its edge, is towards the camera (-Y)."""
    if not deg:
        return m
    a = math.radians(deg)
    r = np.array([[1, 0, 0], [0, math.cos(a), -math.sin(a)], [0, math.sin(a), math.cos(a)]])
    v, q, n, col, an = m
    an = an.copy()
    an[:, 0:3] = an[:, 0:3] @ r.T
    return v @ r.T, q, n @ r.T, col, an


def scaled(m, s):
    v, q, n, col, an = m
    an = an.copy()
    an[:, 0:3] *= s
    return v * s, q, n, col, an


def bake(item_id, coarse=1.0):
    """The item's meshes in tiles (Blender axes): {'body': mesh, 'skin': mesh or None}, plus the Item."""
    it = MAKERS[item_id]()
    every = [p for parts, _ in it.blobs for p in parts] + [t[0] for t in it.tubes]
    pieces = [mesh(parts, k, CELL * coarse, floor=False) for parts, k in it.blobs]
    pieces += [tube(part, every or None, k, sides, rings, floor=False) for part, k, sides, rings in it.tubes]
    pieces += [sphere(part, rings, seg) for part, rings, seg in it.spheres]
    out = {"body": scaled(tilted(join(*pieces), it.tilt), SCALE), "skin": None}
    if it.skin:
        parts, k = it.skin[:2]
        out["skin"] = scaled(tilted(mesh(parts, k, CELL * 1.3 * coarse, floor=False), it.tilt), SCALE)
    return out, it


def point(it, p):
    """A point given in unit space (a glow's centre) where the baked meshes put it: tilted, then scaled to tiles."""
    a = math.radians(it.tilt)
    x, y, z = p
    return (x * SCALE, (y * math.cos(a) - z * math.sin(a)) * SCALE, (y * math.sin(a) + z * math.cos(a)) * SCALE)


def triangles(m):
    return 0 if m is None else 2 * len(m[1])


if __name__ == "__main__":
    for i in IDS:
        out, it = bake(i)
        print(f"{i:<18} body {triangles(out['body']):>5}  skin {triangles(out['skin']):>5}  {it.facing}")
