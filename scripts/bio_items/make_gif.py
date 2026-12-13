"""Joins renders/frames/ (from mockup_bio_items.py with BIO_ITEMS_FRAMES set) into two loops:
renders/bio_items_motion.gif (every item) and renders/bio_items_animals.gif (the bottom rows, closer).

    uv run --with pillow python scripts/bio_items/make_gif.py
"""
import pathlib

from PIL import Image

R = pathlib.Path(__file__).resolve().parent / "renders"
frames = [Image.open(p).convert("RGB") for p in sorted((R / "frames").glob("f*.png"))]
W, H = frames[0].size


def save(name, box, width):
    out = []
    for f in frames:
        c = f.crop(box)
        c = c.resize((width, round(c.height * width / c.width)), Image.LANCZOS)
        out.append(c.quantize(colors=220, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.NONE))
    out[0].save(R / name, save_all=True, append_images=out[1:], duration=83, loop=0, optimize=True)
    print(R / name, (R / name).stat().st_size // 1024, "KB")


save("bio_items_motion.gif", (0, int(H * 0.17), W, H), 860)
save("bio_items_animals.gif", (0, int(H * 0.5), W, int(H * 0.88)), 1000)
