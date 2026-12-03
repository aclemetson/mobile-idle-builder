"""Draws the language-picker flags (3:2, 4x supersampled) for Settings > Language.

    python scripts/localization/draw_flags.py Assets/Resources/Localization/Flags

Owner's picks (2026-12-02): United States for English, Spain (civil flag, no arms) for Spanish; qps is the
striped test-language placeholder. Add a function per new language, named by its Loc code.
"""
import math, sys
from PIL import Image, ImageDraw

W, H, SS = 144, 96, 4
OUT = sys.argv[1]

def canvas():
    im = Image.new("RGBA", (W * SS, H * SS), (0, 0, 0, 0))
    return im, ImageDraw.Draw(im)

def finish(im, name):
    im = im.resize((W, H), Image.LANCZOS)
    im.save(f"{OUT}/{name}.png")

def star(d, cx, cy, r, fill):
    pts = []
    for i in range(10):
        a = -math.pi / 2 + i * math.pi / 5
        rr = r if i % 2 == 0 else r * 0.382
        pts.append((cx + rr * math.cos(a), cy + rr * math.sin(a)))
    d.polygon(pts, fill=fill)

def us():
    im, d = canvas(); w, h = W * SS, H * SS
    red, white, blue = (178, 34, 52), (255, 255, 255), (60, 59, 110)
    sh = h / 13
    for i in range(13):
        d.rectangle([0, i * sh, w, (i + 1) * sh], fill=red if i % 2 == 0 else white)
    cw, ch = w * 0.4, sh * 7
    d.rectangle([0, 0, cw, ch], fill=blue)
    for row in range(9):
        n = 6 if row % 2 == 0 else 5
        for col in range(n):
            x = cw * ((col * 2 + (1 if row % 2 == 0 else 2)) / 12)
            y = ch * ((row + 1) / 10)
            star(d, x, y, ch * 0.055, white)
    finish(im, "en")

def es():
    im, d = canvas(); w, h = W * SS, H * SS
    red, yellow = (170, 21, 27), (241, 191, 0)
    d.rectangle([0, 0, w, h], fill=red)
    d.rectangle([0, h / 4, w, h * 3 / 4], fill=yellow)
    finish(im, "es")

def pseudo():
    im, d = canvas(); w, h = W * SS, H * SS
    d.rectangle([0, 0, w, h], fill=(70, 74, 84))
    step = w / 8
    for i in range(-8, 16):
        x = i * step
        d.polygon([(x, 0), (x + step / 2, 0), (x + step / 2 + h, h), (x + h, h)], fill=(232, 170, 40))
    finish(im, "qps")

us(); es(); pseudo()
print("drew en, es, qps")
