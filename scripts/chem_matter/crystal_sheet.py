"""uv run --with pillow python scripts/chem_matter/crystal_sheet.py : the whole crystal line on one sheet."""
import pathlib
from PIL import Image, ImageDraw, ImageFont

R = pathlib.Path(__file__).resolve().parent / "renders"
S = 480
LINE = [("Spring", "spring"), ("Extractor", "extractor"), ("Molecular Synthesizer", "synth"), ("Electrolyzer", "electro"), ("Combustor", "combust"),
        ("Sabatier Reactor", "sabatier"), ("Photobioreactor", "photo"), ("Compound Synthesizer", "compound"), ("Catalytic Reactor", "catalytic"),
        ("Organic Synthesizer", "organic"), ("Storage", "storage"), ("Calorimeter (2x2)", "calorimeter")]
font = ImageFont.truetype("arial.ttf", 26)
out = Image.new("RGB", (4 * S, 3 * S))
d = ImageDraw.Draw(out)
for i, (label, f) in enumerate(LINE):
    x, y = i % 4 * S, i // 4 * S
    out.paste(Image.open(R / f"x_{f}.png").convert("RGB").resize((S, S)), (x, y))
    d.text((x + S // 2, y + S - 30), label, font=font, fill="#dfe8ea", anchor="mm")
out.save(R / "chem_crystal_sheet.png")
