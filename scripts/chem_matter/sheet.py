"""uv run --with pillow python scripts/chem_matter/sheet.py : the concepts between Physics and Biology."""
import pathlib
import sys
from PIL import Image, ImageDraw, ImageFont

R = pathlib.Path(__file__).resolve().parent / "renders"
S, P = 440, 250
names = [("A  Liquid", "a"), ("B  Crystal", "b"), ("C  Blown glass", "c"), ("D  Both", "d")]
font = ImageFont.truetype("arial.ttf", 30)
out = Image.new("RGB", (P + 3 * S, 6 * S), "#0c1216")
d = ImageDraw.Draw(out)
worlds = Image.open(R.parents[2] / "Playtests/reports/screenshots/three_worlds.png")   # from the game: Physics, Chemistry, Biology
def game(row, cols, y, label):
    for i, c in enumerate(cols):
        out.paste(worlds.crop((c * 400, row * 400, c * 400 + 400, row * 400 + 400)).resize((S, S)), (P + i * S, y))
    d.text((20, y + S // 2 - 30), label, font=font, fill="#cfd8dc")
game(0, (2, 3, 4), 0, "Physics\n(in game)")
for r, (label, k) in enumerate(names):
    for i, b in enumerate(("synth", "electro", "combust")):
        out.paste(Image.open(R / f"{k}_{b}.png").convert("RGB").resize((S, S)), (P + i * S, (r + 1) * S))
    d.text((20, (r + 1) * S + S // 2 - 30), label, font=font, fill="#ffffff")
game(2, (0, 2, 4), 5 * S, "Biology\n(in game)")
out.save(R / "chem_matter_sheet.png")
