"""Shrinks the item close-ups to the HUD icon sizes (48 / 28 / 18 px) so each item can be judged where it is small.

    uv run --with pillow python scripts/bio_items/contact_sheet.py

Reads renders/item_<id>.png from mockup_bio_items.py and writes renders/ui_sizes.png (five items a row).
"""
import pathlib
import sys

from PIL import Image

HERE = pathlib.Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
R = HERE / "renders"
IDS = ["protein", "carbohydrate", "lipid_membrane", "nucleic_acid", "glycoprotein", "ribosome", "mitochondria", "cell_membrane",
       "prokaryotic_cell", "eukaryotic_cell", "tissue", "organ", "organism", "fish", "amphibian", "reptile", "mammal", "ecosystem",
       "early_humans"]
SIZES = [96, 48, 28, 18]
BG = (13, 17, 23)   # the HUD panel colour
COLS = 5

cell = sum(SIZES) + 8 * len(SIZES) + 16
rows = (len(IDS) + COLS - 1) // COLS
sheet = Image.new("RGB", (16 + cell * COLS, 16 + 110 * rows), BG)
for k, iid in enumerate(IDS):
    src = Image.open(R / f"item_{iid}.png").convert("RGB")
    w = src.width
    src = src.crop((int(w * 0.12), int(w * 0.1), int(w * 0.88), int(w * 0.86)))   # the item, not the floor
    x, y0 = 16 + (k % COLS) * cell, 16 + (k // COLS) * 110
    for s in SIZES:
        sheet.paste(src.resize((s, s), Image.LANCZOS), (x, y0 + (96 - s) // 2))
        x += s + 8
sheet.save(R / "ui_sizes.png")
print("wrote", R / "ui_sizes.png")
