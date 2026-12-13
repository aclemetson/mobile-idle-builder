#!/usr/bin/env python3
"""Renders social post cards (Clemtek Softworks / Quantum Foundry) from local/posts.json to PNG.

    python scripts/social/render.py                 # every post in local/posts.json
    python scripts/social/render.py devlog-forge    # only posts whose id contains this text
    python scripts/social/render.py --posts my.json

Each post: {"id", "template": screenshot|devlog|milestone, "look": forge|cosmos, "size": feed|story, "fields": {...}}.
Image paths in fields are relative to the repo root. Output: scripts/social/out/<id>.png (and the .html it came from).
Rendering uses headless Microsoft Edge (installed with Windows); set EDGE to another Chromium binary if needed.
Fields may hold simple HTML, e.g. <span class="hl">accent</span>, <br>.
"""
import argparse
import json
import os
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
OUT = HERE / "out"
LOCAL = HERE / "local"   # content: posts.json, assets/ (studio logo) -- never committed
SIZES = {"feed": (1080, 1350), "story": (1080, 1920), "banner": (2560, 1440)}
EDGE = os.environ.get("EDGE", r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe")

# Title size per template and size: the one knob that most often needs a nudge, so posts can override it.
TITLE_SIZE = {"screenshot": {"feed": 62, "story": 70}, "devlog": {"feed": 84, "story": 96}, "milestone": {"feed": 150, "story": 170},
              "banner": {"banner": 120}}
GLYPH = {"feed": 380, "story": 460, "banner": 360}


def uri(path):
    return Path(path).resolve().as_uri()


def asset(rel):
    p = (ROOT / rel) if not Path(rel).is_absolute() else Path(rel)
    if not p.exists():
        sys.exit(f"missing image: {p}")
    return uri(p)


def foot(fields):
    tag = fields.get("tag", "#QuantumFoundry")
    return (f'<div class="foot"><div class="studio"><img src="{uri(LOCAL / "assets/clemtek-logo.png")}" alt="">'
            f'@clemteksoftworks</div><div class="tag">{tag}</div></div>')


def items_html(items):
    out = []
    for i, it in enumerate(items, 1):
        thumb = f'<div class="thumb"><img src="{asset(it["image"])}" style="object-position:{it.get("focus", "50% 50%")}" alt=""></div>' if it.get("image") else '<div></div>'
        out.append(f'<div class="item">{thumb}<div><div class="num">{i:02d}</div><h3>{it["title"]}</h3><p>{it["text"]}</p></div></div>')
    return "".join(out)


def build(post):
    t, size, f = post["template"], post["size"], post["fields"]
    html = (HERE / "templates" / f"{t}.html").read_text(encoding="utf-8")
    css = (HERE / "templates" / "base.css").read_text(encoding="utf-8").replace("{{FONT_EXO}}", uri(ROOT / "Assets/Fonts/Exo2-Bold.ttf"))
    values = {
        "CSS": css, "LOOK": post["look"], "SIZE": size, "FOOT": foot(f),
        "TITLE_SIZE": str(f.get("title_size", TITLE_SIZE[t][size])), "GLYPH": str(GLYPH[size]),
        "EYEBROW": f.get("eyebrow", ""), "TITLE": f.get("title", ""), "SUB": f.get("sub", ""),
        "KICKER": f.get("kicker", ""), "LOGO": uri(LOCAL / "assets/clemtek-logo.png"), "CTA": f.get("cta", ""), "FOCUS": f.get("focus", "50% 50%"),
        "IMAGE": asset(f["image"]) if f.get("image") else "", "ITEMS": items_html(f.get("items", [])),
        # Vertical backdrop: the post's own image, or its first item's, unless it names one.
        "BACKDROP": asset(f.get("backdrop") or f.get("image") or (f.get("items") or [{}])[0].get("image") or "docs/store/icon-512.png"),
    }
    for k, v in values.items():
        html = html.replace("{{" + k + "}}", v)
    return html


def render(post):
    OUT.mkdir(exist_ok=True)
    w, h = SIZES[post["size"]]
    page = OUT / f"{post['id']}.html"
    png = OUT / f"{post['id']}.png"
    page.write_text(build(post), encoding="utf-8")
    # Headless Edge sometimes leaves an existing PNG in place without an error, so start from no file and check.
    png.unlink(missing_ok=True)
    subprocess.run([EDGE, "--headless=new", "--disable-gpu", "--hide-scrollbars", "--allow-file-access-from-files",
                    "--force-device-scale-factor=1", f"--window-size={w},{h}", f"--screenshot={png}", page.as_uri()],
                   check=True, capture_output=True, timeout=60)
    if not png.exists():
        raise SystemExit(f"Edge wrote no screenshot for {post['id']}; close any window showing it and run again.")
    return png


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("match", nargs="?", default="")
    ap.add_argument("--posts", default=str(LOCAL / "posts.json"))
    args = ap.parse_args()
    posts = [p for p in json.loads(Path(args.posts).read_text(encoding="utf-8")) if args.match in p["id"]]
    for p in posts:
        print(render(p).relative_to(ROOT))


if __name__ == "__main__":
    main()
