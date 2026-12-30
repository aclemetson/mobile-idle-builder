"""Builds Assets/Fonts/CurrencyIcons.ttf: the currency symbols, and the other symbols the HUD types, as our own drawn glyphs.

  python -m pip install fonttools
  python scripts/currency_icons/build_font.py
  (or: uv run --no-project --with fonttools python scripts/currency_icons/build_font.py)

Then run MobileIdleBuilder > Build Currency Icon Font in Unity. See docs/agents/visual-design.md.

Shapes live on a 24x24 grid with y pointing down. Each icon is a list of closed contours; solid() and
hole() set the winding, so a hole cuts out of the solid around it.

A symbol only shows from this font if the HUD's default font (NotInter) lacks it, which is why crystals
are U+2666 and not the U+25C6 NotInter already has.
"""
import math
from pathlib import Path

from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen

OUT = Path(__file__).resolve().parents[2] / "Assets" / "Fonts" / "CurrencyIcons.ttf"
UNITS_PER_EM = 1000
ASCENT, DESCENT = 800, -200
ICON_SCALE = 38.33      # the 24-unit grid fills 92% of the em
CENTER_Y = 360          # about the middle of NotInter's capitals, so icons sit level with digits
SIDE_BEARING = 40


def circle(cx, cy, r, n=48):
    return [(cx + r * math.cos(2 * math.pi * i / n), cy + r * math.sin(2 * math.pi * i / n)) for i in range(n)]


def area(contour):
    return sum(contour[i][0] * contour[(i + 1) % len(contour)][1] - contour[(i + 1) % len(contour)][0] * contour[i][1]
               for i in range(len(contour))) / 2


def solid(contour):
    return contour if area(contour) > 0 else contour[::-1]


def hole(contour):
    return contour if area(contour) < 0 else contour[::-1]


def stroke(points, width):
    """A polyline drawn with a round pen: a quad per segment and a disc per point, all solid. Overlapping solids
    merge (non-zero fill), so tight bends never fold the outline over the way a single offset band would."""
    half, pieces = width / 2, []
    for (x0, y0), (x1, y1) in zip(points, points[1:]):
        length = math.hypot(x1 - x0, y1 - y0)
        nx, ny = -(y1 - y0) / length * half, (x1 - x0) / length * half
        pieces.append(solid([(x0 + nx, y0 + ny), (x1 + nx, y1 + ny), (x1 - nx, y1 - ny), (x0 - nx, y0 - ny)]))
    return pieces + [solid(circle(x, y, half, 16)) for x, y in points]


def higgs_potential(cx=12, floor=17.4, spread=7.0, depth=5.0, reach=1.5, n=60):
    """The Mexican-hat curve y = floor - depth * (u^2 - 1)^2: a hump in the middle, a trough each side, then the rims."""
    return [(cx + spread * u, floor - depth * (u * u - 1) ** 2)
            for u in (reach * (2 * i / n - 1) for i in range(n + 1))]


def bolt(scale):
    base = [(13.8, 1.5), (4.5, 13.4), (11, 13.4), (9.2, 22.5), (19.5, 9.8), (12.8, 9.8)]
    return [(12 + (x - 12) * scale, 12 + (y - 12) * scale) for x, y in base]


def closed(points, width):
    """stroke() around a closed shape."""
    return stroke(points + points[:1], width)


def ellipse(cx, cy, rx, ry, deg, n=40):
    a = math.radians(deg)
    pts = [(rx * math.cos(2 * math.pi * i / n), ry * math.sin(2 * math.pi * i / n)) for i in range(n)]
    return [(cx + x * math.cos(a) - y * math.sin(a), cy + x * math.sin(a) + y * math.cos(a)) for x, y in pts]


def arc(cx, cy, r, start, end, n=20):
    return [(cx + r * math.cos(math.radians(start + (end - start) * i / n)),
             cy + r * math.sin(math.radians(start + (end - start) * i / n))) for i in range(n + 1)]


def box(x0, y0, x1, y1):
    return [(x0, y0), (x1, y0), (x1, y1), (x0, y1)]


def drop(cx=12, cy=15, r=6.6, tip=2):
    """A water drop: the tip, then the round belly from one tangent point to the other."""
    a = math.degrees(math.asin(r / (cy - tip)))
    return [(cx, tip)] + arc(cx, cy, r, -a, 180 + a, 40)


# New symbols go at the end: the popups' TMP copy of this font keeps glyph numbers.
ICONS = {
    # Entropy: Maxwell's Demon's chamber, big slow particles one side of the wall, small fast ones the other.
    0x25C8: ("entropy", [
        solid(circle(12, 12, 11.3)), hole(circle(12, 12, 8.9)),
        solid([(11.05, 3.7), (12.95, 3.7), (12.95, 20.3), (11.05, 20.3)]),
        solid(circle(7.2, 9.3, 1.7)), solid(circle(7.8, 14.9, 1.7)),
        solid(circle(16.6, 8.2, 1.05)), solid(circle(15.8, 12.3, 1.05)), solid(circle(17.5, 15.9, 1.05))]),
    # Higgs Bosons (the prestige currency): the Higgs potential, the "Mexican hat", with the ball balanced on the
    # hump just before it rolls into a trough. On the hump the ball keeps a clear gap down to 16px; in a trough it
    # merged with the rim. Still U+2726, so every string that shows the currency keeps working.
    0x2726: ("prestige", stroke(higgs_potential(), 2.8) + [solid(circle(12, 7.75, 2.5))]),
    # Crystals: a brilliant-cut gem with its facets as gaps.
    0x2666: ("crystal", [solid(p) for p in (
        [(7, 3.5), (8.8, 3.5), (7.7, 8.6), (2.8, 8.6)], [(10, 3.5), (14, 3.5), (15.1, 8.6), (8.9, 8.6)],
        [(15.2, 3.5), (17, 3.5), (21.2, 8.6), (16.3, 8.6)], [(2.8, 9.9), (7.6, 9.9), (11.3, 20.2)],
        [(8.9, 9.9), (15.1, 9.9), (12, 20.9)], [(16.4, 9.9), (21.2, 9.9), (12.7, 20.2)])]),
    # Power: a bolt in a ring.
    0x26A1: ("power", [solid(circle(12, 12, 11.4)), hole(circle(12, 12, 9.3)), solid(bolt(.68))]),

    # Symbols the HUD types that the default font lacks. They used to come from the phone's own fonts; since Unity
    # 6000.3.30f1 they came out blank on every device.
    # Play / watch.
    0x25B6: ("play", [solid([(5.5, 3), (20.5, 12), (5.5, 21)])]),
    # Timer: an hourglass.
    0x23F3: ("hourglass", stroke([(5, 2.8), (19, 2.8)], 2.2) + stroke([(5, 21.2), (19, 21.2)], 2.2)
             + closed([(7, 3.5), (17, 3.5), (17, 6.5), (13, 12), (17, 17.5), (17, 20.5), (7, 20.5), (7, 17.5), (11, 12),
                       (7, 6.5)], 1.7)
             + [solid([(9.2, 7.2), (14.8, 7.2), (12, 11)]), solid([(8.2, 20), (12, 15.4), (15.8, 20)])]),
    # Ascension: a ring around a dot.
    0x25C9: ("ascension", [solid(circle(12, 12, 10.5)), hole(circle(12, 12, 8.2)), solid(circle(12, 12, 5))]),
    # Crafting and world tasks: a flask with liquid.
    0x2697: ("flask", stroke([(7.8, 2.8), (16.2, 2.8)], 2.1)
             + closed([(9.8, 3.2), (14.2, 3.2), (14.2, 9), (20, 19.4), (19, 21.2), (5, 21.2), (4, 19.4), (9.8, 9)], 2)
             + [solid([(7.4, 15), (16.6, 15), (19, 20.2), (5, 20.2)])]),
    # Atom: three orbits and a nucleus.
    0x269B: ("atom", sum((closed(ellipse(12, 12, 10.4, 4, d), 1.5) for d in (0, 60, 120)), [])
             + [solid(circle(12, 12, 2.2))]),
    # Message: an envelope.
    0x2709: ("envelope", closed(box(2.6, 5, 21.4, 19), 2) + stroke([(3.2, 6), (12, 13.4), (20.8, 6)], 2)),
    # Gift: a box with a lid, a ribbon and a bow.
    0x1F381: ("gift", [solid(box(2.5, 8, 11, 11.8)), solid(box(13, 8, 21.5, 11.8)),
                       solid(box(4, 13.2, 11, 21.8)), solid(box(13, 13.2, 20, 21.8))]
              + closed(ellipse(8.6, 4.8, 3.3, 1.9, 25, 24), 1.6) + closed(ellipse(15.4, 4.8, 3.3, 1.9, -25, 24), 1.6)),
    # Ad reward: a clapperboard.
    0x1F3AC: ("clapper", [solid(box(2.5, 10.6, 21.5, 21.5)),
                          solid([(2.5, 5.6), (6.2, 4.9), (8.6, 8.2), (2.9, 9.2)]),
                          solid([(8.3, 4.5), (12.3, 3.8), (14.7, 7.1), (10.7, 7.8)]),
                          solid([(14.4, 3.4), (18.4, 2.7), (20.8, 6), (16.8, 6.7)])]),
    # Tournament and achievements: a cup with two handles on a foot.
    0x1F3C6: ("trophy", [solid([(6.8, 2.5), (17.2, 2.5), (17.2, 8)] + arc(12, 8.8, 5.2, 0, 180) + [(6.8, 8)]),
                         solid(box(10.9, 13, 13.1, 18.5)), solid(box(7, 18.2, 17, 21.5))]
              + stroke([(6.8, 4.6), (3, 4.6), (3.2, 7.4), (4.8, 9.6), (7.4, 10.6)], 1.7)
              + stroke([(17.2, 4.6), (21, 4.6), (20.8, 7.4), (19.2, 9.6), (16.6, 10.6)], 1.7)),
    # Water.
    0x1F4A7: ("drop", [solid(drop())]),
    # Into the inventory: an arrow down into a tray.
    0x1F4E5: ("inbox", stroke([(12, 2.8), (12, 12.5)], 2.4) + stroke([(7.6, 8.8), (12, 13.2), (16.4, 8.8)], 2.4)
              + stroke([(3, 13.5), (3, 20.8), (21, 20.8), (21, 13.5)], 2.4)),
    # Storage: a box with a lid and a label.
    0x1F4E6: ("package", [solid(box(2.5, 3.5, 21.5, 8.8)), solid(box(4, 10.2, 20, 21)), hole(box(8.8, 12.6, 15.2, 15))]),
    # Research: a microscope.
    0x1F52C: ("microscope", stroke([(9, 3.8), (12.6, 12.2)], 4.2) + stroke([(6.6, 15.6), (14.6, 15.6)], 1.9)
              + stroke([(14, 6.6), (17, 8.2), (18.6, 11.4), (18.4, 15), (16.4, 18.4), (13.8, 20.6)], 2)
              + stroke([(4.5, 21), (19.5, 21)], 2.2)),
    # Test tube (dev builds' ad test button).
    0x1F9EA: ("testtube", stroke([(7, 2.8), (17, 2.8)], 2.1)
              + stroke([(8.6, 3.2)] + arc(12, 17.8, 3.4, 180, 0) + [(15.4, 3.2)], 1.9)
              + [solid([(8.6, 11.5), (15.4, 11.5), (15.4, 17.8)] + arc(12, 17.8, 3.2, 0, 180))]),
}


def to_font(x, y):
    # Flipping y keeps the outline visually clockwise, which is what TrueType wants for a solid.
    return round(SIDE_BEARING + x * ICON_SCALE), round(CENTER_Y + (12 - y) * ICON_SCALE)


def draw(contours):
    pen = TTGlyphPen(None)
    for contour in contours:
        pen.moveTo(to_font(*contour[0]))
        for point in contour[1:]:
            pen.lineTo(to_font(*point))
        pen.closePath()
    return pen.glyph()


def main():
    advance = round(2 * SIDE_BEARING + 24 * ICON_SCALE)
    order = [".notdef", "space"] + [name for name, _ in ICONS.values()]
    glyphs = {".notdef": TTGlyphPen(None).glyph(), "space": TTGlyphPen(None).glyph()}
    glyphs.update({name: draw(contours) for name, contours in ICONS.values()})

    fb = FontBuilder(UNITS_PER_EM, isTTF=True)
    fb.setupGlyphOrder(order)
    # An emoji goes in under its code point cut to 16 bits (private use): Unity's baking cuts it the same way, and the
    # table real emoji codes need (cmap format 12) crashed the Editor on a rebake. The Unity builder registers the real
    # code point in the baked asset.
    codes = {code & 0xFFFF: name for code, (name, _) in ICONS.items()}
    assert len(codes) == len(ICONS), "two symbols share a 16-bit code"
    fb.setupCharacterMap({0x20: "space", **codes})
    fb.setupGlyf(glyphs)
    fb.setupHorizontalMetrics({name: (advance if name != ".notdef" else 500, 0) for name in order})
    fb.setupHorizontalHeader(ascent=ASCENT, descent=DESCENT)
    fb.setupNameTable({"familyName": "Currency Icons", "styleName": "Regular"})
    fb.setupOS2(sTypoAscender=ASCENT, sTypoDescender=DESCENT, usWinAscent=ASCENT, usWinDescent=-DESCENT)
    fb.setupPost()
    OUT.parent.mkdir(parents=True, exist_ok=True)
    fb.save(OUT)
    print(f"Wrote {OUT} ({OUT.stat().st_size} bytes)")


if __name__ == "__main__":
    main()
