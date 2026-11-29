"""Stitch renders/frames/f####.png into looping renders/field_concepts.webp and .gif (needs Pillow).

    python scripts/field_concepts/make_anim.py [fps]
"""
import pathlib
import sys

from PIL import Image

HERE = pathlib.Path(__file__).resolve().parent
FRAMES = sorted((HERE / "renders" / "frames").glob("f*.png"))
fps = int(sys.argv[1]) if len(sys.argv) > 1 else 20
ms = round(1000 / fps)

imgs = [Image.open(p).convert("RGB") for p in FRAMES]
if not imgs:
    sys.exit("no frames in renders/frames")
webp = HERE / "renders" / "field_concepts.webp"
imgs[0].save(webp, save_all=True, append_images=imgs[1:], duration=ms, loop=0, quality=85)
gif = HERE / "renders" / "field_concepts.gif"
small = [i.resize((i.width // 2 * 2 * 3 // 4, i.height * 3 // 4)) for i in imgs]
small[0].save(gif, save_all=True, append_images=small[1:], duration=ms, loop=0, optimize=True)
print(f"{len(imgs)} frames -> {webp} ({webp.stat().st_size // 1024} KB), {gif} ({gif.stat().st_size // 1024} KB)")
