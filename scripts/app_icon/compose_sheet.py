"""Size-check sheet for the app icon concepts.

    uv run --with pillow python scripts/app_icon/compose_sheet.py

For each render in renders/<concept>.png: the full icon, the Android squircle, a circle avatar, and the
small sizes it must read at (96 store list, 48 home screen, 28 notification-ish). Writes renders/sheet.png.
"""
import pathlib
import sys

from PIL import Image, ImageDraw, ImageFont

HERE = pathlib.Path(__file__).resolve().parent
OUT = HERE / "renders"
CONCEPTS = sys.argv[1:] or ["A_belt", "B_fusion", "C_demon", "D_lattice"]
BG = (22, 27, 34)
CELL = 300


def mask(img, kind):
    s = img.size[0]
    m = Image.new("L", (s * 4, s * 4), 0)
    d = ImageDraw.Draw(m)
    if kind == "circle":
        d.ellipse((0, 0, s * 4 - 1, s * 4 - 1), fill=255)
    else:
        d.rounded_rectangle((0, 0, s * 4 - 1, s * 4 - 1), radius=int(s * 4 * 0.22), fill=255)
    m = m.resize((s, s), Image.LANCZOS)
    out = Image.new("RGBA", (s, s), BG + (255,))
    out.paste(img, (0, 0), m)
    return out


def main():
    rows = [c for c in CONCEPTS if (OUT / f"{c}.png").exists()]
    W = CELL * 3 + 96 + 48 + 28 + 40 * 4 + 140
    H = (CELL + 40) * len(rows) + 20
    sheet = Image.new("RGB", (W, H), BG)
    d = ImageDraw.Draw(sheet)
    try:
        font = ImageFont.truetype("arial.ttf", 22)
    except OSError:
        font = ImageFont.load_default()
    for r, c in enumerate(rows):
        src = Image.open(OUT / f"{c}.png").convert("RGBA")
        y = 20 + r * (CELL + 40)
        x = 20
        for kind in (None, "squircle", "circle"):
            im = src.resize((CELL, CELL), Image.LANCZOS)
            if kind:
                im = mask(im, kind)
            sheet.paste(im, (x, y))
            x += CELL + 20
        for s in (96, 48, 28):
            im = mask(src.resize((s, s), Image.LANCZOS), "squircle")
            sheet.paste(im, (x, y + CELL - s))
            x += s + 20
        d.text((x + 10, y + 10), c, fill=(200, 205, 215), font=font)
    sheet.save(OUT / "sheet.png")
    print(OUT / "sheet.png")


if __name__ == "__main__":
    main()
