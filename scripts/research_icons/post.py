"""Research icons step 2: add a soft glow to the Blender renders, shrink to 256 and (with --install) copy
them to Assets/Art/Icons/Research/. Also writes renders/_sheet.png (every icon at 256/100/48 on the
game's dark panel colour) for review.

    uv run --with pillow python scripts/research_icons/post.py [--install] [names...]
"""
import pathlib
import sys

from PIL import Image, ImageChops, ImageDraw, ImageFilter

HERE = pathlib.Path(__file__).resolve().parent
RENDERS = HERE / "renders"
REPO = HERE.parents[1]
DEST = REPO / "Assets" / "Art" / "Icons" / "Research"
SIZE = 256


def bloom(img: Image.Image) -> Image.Image:
    img = img.convert("RGBA")
    rgb = img.convert("RGB")
    # bright, saturated pixels are the emissive parts (steel and glass stay dark)
    hsv = rgb.convert("HSV")
    _, s, v = hsv.split()
    mask = v.point(lambda x: 255 if x > 150 else int(x * 0.2))
    bright = Image.composite(rgb, Image.new("RGB", rgb.size), mask)
    halo = Image.new("RGB", rgb.size)
    for radius, gain in ((4, 0.9), (12, 0.7), (26, 0.45)):
        b = bright.filter(ImageFilter.GaussianBlur(radius))
        halo = ImageChops.add(halo, b.point(lambda x, g=gain: int(x * g)))
    out_rgb = ImageChops.screen(rgb, halo)
    # the halo also needs alpha where the background was transparent
    halo_a = halo.convert("L").point(lambda x: min(255, int(x * 1.6)))
    alpha = ImageChops.lighter(img.getchannel("A"), halo_a)
    # un-premultiply-ish: where alpha came only from halo, colour is the halo itself
    base = Image.composite(out_rgb, halo, img.getchannel("A"))
    res = base.convert("RGBA")
    res.putalpha(alpha)
    return res


def main(args):
    install = "--install" in args
    names = [a for a in args if not a.startswith("--")]
    raws = sorted(RENDERS.glob("*_raw.png"))
    if names:
        raws = [r for r in raws if r.name[:-8] in names]
    icons = []
    for r in raws:
        name = r.name[:-8]
        out = bloom(Image.open(r)).resize((SIZE, SIZE), Image.LANCZOS)
        out.save(RENDERS / f"{name}.png")
        icons.append((name, out))
        if install:
            DEST.mkdir(parents=True, exist_ok=True)
            out.save(DEST / f"{name}.png")
    # review sheet: each icon at 256 / 100 (tile) / 48
    cols = 3
    cell_w, cell_h = 256 + 100 + 48 + 40, 290
    rows = (len(icons) + cols - 1) // cols
    sheet = Image.new("RGBA", (cols * cell_w, max(1, rows) * cell_h), (18, 24, 32, 255))
    d = ImageDraw.Draw(sheet)
    for i, (name, im) in enumerate(icons):
        x, y = (i % cols) * cell_w + 10, (i // cols) * cell_h + 8
        tile = Image.new("RGBA", (256, 256), (30, 40, 52, 255))
        tile.alpha_composite(im)
        sheet.alpha_composite(tile, (x, y))
        sheet.alpha_composite(tile.resize((100, 100), Image.LANCZOS), (x + 266, y))
        sheet.alpha_composite(tile.resize((48, 48), Image.LANCZOS), (x + 376, y))
        d.text((x, y + 262), name, fill=(220, 230, 240, 255))
    sheet.save(RENDERS / "_sheet.png")
    print(f"{len(icons)} icons" + (f", installed to {DEST}" if install else ""))


if __name__ == "__main__":
    main(sys.argv[1:])
