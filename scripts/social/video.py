#!/usr/bin/env python3
"""Builds a short promo video from a timeline (scripts/social/local/trailer.json): gameplay shots, text layers in the
studio type, the studio logo video, an end card and a music bed that changes with each world.

    python scripts/social/video.py                       # both formats (v = 9:16, h = 16:9)
    python scripts/social/video.py --format v            # one format
    python scripts/social/video.py --timeline other.json

Footage: scripts/social/out/footage/<shot>_<v|h>.mp4 (or <shot>.mp4 for both, cropped to fill). A shot with no
footage yet becomes a labelled placeholder slate, so the cut, the text timing and the music can be reviewed before
anything is recorded. Output: scripts/social/out/video/<name>-<v|h>.mp4.

Needs ffmpeg (winget install Gyan.FFmpeg; FFMPEG may point at the binary) and Microsoft Edge (text layers).
Music comes from scripts/music/out (python scripts/music/compose.py makes it).
"""
import argparse
import html
import json
import os
import shutil
import subprocess
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from render import EDGE, HERE, ROOT, uri  # noqa: E402

OUT = HERE / "out" / "video"
FOOTAGE = HERE / "out" / "footage"
ORIENT = {"v": "portrait", "h": "landscape"}


def ffmpeg_bin(name="ffmpeg"):
    env = os.environ.get("FFMPEG")   # path to ffmpeg(.exe); ffprobe sits next to it
    if env:
        return str(Path(env).with_name(Path(env).name.replace("ffmpeg", name)))
    found = shutil.which(name)
    if found:
        return found
    winget = Path(os.environ.get("LOCALAPPDATA", "")) / "Microsoft/WinGet/Packages"
    for p in winget.glob(f"Gyan.FFmpeg*/**/bin/{name}.exe"):
        return str(p)
    sys.exit(f"{name} not found: winget install Gyan.FFmpeg, or set FFMPEG")


def run(args):
    r = subprocess.run(args, capture_output=True, text=True, encoding="utf-8", errors="replace")
    if r.returncode != 0:
        sys.exit(f"command failed:\n{' '.join(map(str, args))}\n{r.stderr[-3000:]}")
    return r


def snapshot(page_html, w, h, png, transparent=True):
    """Renders HTML to a PNG at exactly w x h with headless Edge (transparent background by default)."""
    png.parent.mkdir(parents=True, exist_ok=True)
    page = png.with_suffix(".html")
    page.write_text(page_html, encoding="utf-8")
    args = [EDGE, "--headless=new", "--disable-gpu", "--hide-scrollbars", "--allow-file-access-from-files",
            "--force-device-scale-factor=1", f"--window-size={w},{h}", f"--screenshot={png}"]
    if transparent:
        args.append("--default-background-color=00000000")
    run(args + [page.as_uri()])
    return png


# ── Text layers ──────────────────────────────────────────────────────────────────────────────────────────

FONT_URL = "https://raw.githubusercontent.com/google/fonts/main/ofl/rajdhani/{}"
FONT_FILES = {"FONT_SEMIBOLD": "Rajdhani-SemiBold.ttf", "FONT_BOLD": "Rajdhani-Bold.ttf"}


def trailer_fonts():
    """Rajdhani (SIL OFL), the video text font: kept in local/fonts like other content, fetched once when missing."""
    paths = {}
    for key, name in FONT_FILES.items():
        path = HERE / "local" / "fonts" / name
        if not path.exists():
            import urllib.request
            path.parent.mkdir(parents=True, exist_ok=True)
            print(f"  fetching {name} -> {path}")
            urllib.request.urlretrieve(FONT_URL.format(name), path)
        paths[key] = uri(path)
    return paths


def overlay_page(fmt, w, h, body, size, maxw=900, glyph=0, gap=0, offset=0):
    t = (HERE / "templates" / "overlay.html").read_text(encoding="utf-8")
    values = {**trailer_fonts(), "W": w, "H": h, "FMT": fmt, "BODY": body,
              "SIZE": size, "MAXW": maxw, "GLYPH": glyph, "GAP": gap, "OFFSET": offset}
    for k, v in values.items():
        t = t.replace("{{" + k + "}}", str(v))
    return t


def text_layer(fmt, w, h, text, png):
    if text["kind"] == "statement":
        size, maxw = (94, 820) if fmt == "v" else (88, 1400)
        body = f'<div class="zone"><div class="statement">{text["copy"]}</div></div>'
        return snapshot(overlay_page(fmt, w, h, body, size, maxw), w, h, png)
    # label (e.g. "Game debut" under the studio logo)
    size = 44 if fmt == "v" else 38
    where = " at-bottom" if text.get("at") == "bottom" else ""
    offset = 330 if fmt == "v" else 80
    body = f'<div class="zone{where}"><div class="label">{html.escape(text["copy"])}</div></div>'
    return snapshot(overlay_page(fmt, w, h, body, size, offset=offset), w, h, png)


def card_layers(fmt, w, h, seg, folder):
    """End card: one PNG per layer, each drawn in the full layout with the other parts hidden, so they line up."""
    parts = {l["part"]: l["copy"] for l in seg["layers"]}
    glyph, title, small, date, gap = (420, 148, 48, 56, 70) if fmt == "v" else (300, 136, 46, 58, 44)
    pngs = []
    framed = footage_for(seg["shot"], fmt) is not None   # over footage: title on top, details at the bottom
    for layer in seg["layers"]:
        show = lambda p: "" if p == layer["part"] else " hidden"  # noqa: E731
        title_block = (f'<div class="stack{show("title")}">'
                       + ("" if framed else f'<img class="glyph" src="{uri(ROOT / "docs/store/icon-512.png")}" alt="">')
                       + f'<div class="title" style="font-size:{title}px">{html.escape(parts.get("title", ""))}</div><div class="rule"></div></div>')
        details = (f'<div class="platforms{show("platforms")}" style="font-size:{small}px">{html.escape(parts.get("platforms", ""))}</div>'
                   f'<div class="spacer" style="height:{gap // 2}px"></div><div class="date{show("date")}" style="font-size:{date}px">{html.escape(parts.get("date", ""))}</div>')
        if framed:
            body = (f'<div class="zone" style="justify-content:space-between">{title_block}'
                    f'<div class="stack">{details}</div></div>')
        else:
            body = f'<div class="zone"><div class="stack">{title_block}<div class="spacer"></div>{details}</div></div>'
        pngs.append(snapshot(overlay_page(fmt, w, h, body, title, glyph=glyph, gap=gap), w, h, folder / f"card_{layer['part']}.png"))
    return pngs


def backdrop(w, h, png):
    """The end card's sky: the game's navy starfield (same as the Cosmos post look)."""
    stars = "".join(f"radial-gradient({s}px {s}px at {x}% {y}%, #fff9, transparent)," for s, x, y in [
        (2, 12, 18), (1.6, 78, 9), (2, 63, 41), (1.4, 31, 72), (2.2, 88, 66), (1.4, 45, 90), (1.8, 6, 52), (1.5, 94, 33),
        (1.3, 22, 35), (1.7, 55, 12), (1.2, 70, 80), (1.6, 38, 55)])
    page = (f'<html><body style="margin:0;width:{w}px;height:{h}px;background:{stars}'
            'radial-gradient(60% 45% at 50% 42%, rgba(120,140,255,.16), transparent 70%),'
            'linear-gradient(180deg,#1a1f36,#0b0d1a)"></body></html>')
    return snapshot(page, w, h, png, transparent=False)


def slate(shot, brief, w, h, png):
    """Placeholder for a shot not recorded yet: names the shot and what it should show."""
    page = (f'<html><body style="margin:0;width:{w}px;height:{h}px;display:flex;flex-direction:column;justify-content:flex-start;padding-top:{int(h * .14)}px;box-sizing:border-box;'
            f'align-items:center;text-align:center;font-family:Consolas,monospace;color:#7d8aa3;'
            f'background:repeating-linear-gradient(135deg,#121726 0 40px,#0f1320 40px 80px)">'
            f'<div style="font-size:{34 if w < h else 30}px;letter-spacing:.3em;color:#3fe0d0">PLACEHOLDER</div>'
            f'<div style="font-size:{64 if w < h else 56}px;color:#c9d6e3;margin:24px 0">{html.escape(shot)}</div>'
            f'<div style="font-size:{34 if w < h else 30}px;max-width:{int(w * .75)}px;line-height:1.4">{html.escape(brief)}</div>'
            f'</body></html>')
    return snapshot(page, w, h, png, transparent=False)


# ── Video ────────────────────────────────────────────────────────────────────────────────────────────────

def footage_for(shot, fmt):
    for name in (f"{shot}_{fmt}.mp4", f"{shot}.mp4"):
        if (FOOTAGE / name).exists():
            return FOOTAGE / name
    return None


def build_segment(seg, i, fmt, w, h, fps, work):
    ff = ffmpeg_bin()
    d = seg["dur"]
    out = work / f"seg{i:02d}_{seg['shot']}.mp4"
    inputs, filters = [], []
    src = seg.get("source", "").replace("{orient}", ORIENT[fmt])
    if src:                                   # a finished video (the studio logo): fit inside, black bars
        # Picture only: the source's own sound is never used. "hold" keeps its last frame on screen that much longer.
        inputs += ["-i", str(ROOT / src)]
        hold = f"tpad=stop_mode=clone:stop_duration={seg['hold']}," if seg.get("hold") else ""
        filters.append(f"[0:v]{hold}scale={w}:{h}:force_original_aspect_ratio=decrease,pad={w}:{h}:(ow-iw)/2:(oh-ih)/2:black,setsar=1,fps={fps},trim=duration={d},setpts=PTS-STARTPTS[b]")
    elif seg.get("card") and not footage_for(seg["shot"], fmt):
        inputs += ["-loop", "1", "-t", str(d), "-i", str(backdrop(w, h, work / "card_bg.png"))]
        filters.append(f"[0:v]fps={fps},setsar=1[b]")
    elif (clip := footage_for(seg["shot"], fmt)):   # a shot, or an end card's recorded background
        # TrailerCapture holds the first frame for the shot's preroll before the move starts: skip it.
        # A segment's "start" (seconds) picks a later part of a longer take, such as a screen recording.
        skip = float(seg.get("start", seg.get("capture", {}).get("preroll", 0)))
        inputs += (["-ss", f"{skip:.3f}"] if skip else []) + ["-i", str(clip)]
        if seg.get("fit") == "blur":
            # a screen recording (TrailerCapture.RecordScreen, portrait): whole, over a blurred copy filling the frame
            filters.append(f"[0:v]fps={fps},trim=duration={d},setpts=PTS-STARTPTS,split[bg][fg]")
            filters.append(f"[bg]scale={w}:{h}:force_original_aspect_ratio=increase,crop={w}:{h},boxblur=40:2,eq=brightness=-0.12[bgb]")
            filters.append(f"[fg]scale={w}:{h}:force_original_aspect_ratio=decrease[fgs]")
            filters.append("[bgb][fgs]overlay=(W-w)/2:(H-h)/2,setsar=1[b]")
        else:
            filters.append(f"[0:v]scale={w}:{h}:force_original_aspect_ratio=increase,crop={w}:{h},setsar=1,fps={fps},trim=duration={d},setpts=PTS-STARTPTS[b]")
    else:
        inputs += ["-loop", "1", "-t", str(d), "-i", str(slate(seg["shot"], seg.get("brief", ""), w, h, work / f"slate_{seg['shot']}.png"))]
        filters.append(f"[0:v]fps={fps},setsar=1[b]")
    last = "b"
    if seg.get("dim"):
        filters.append(f"[{last}]drawbox=x=0:y=0:w=iw:h=ih:color=black@{seg['dim']}:t=fill[d]")
        last = "d"

    layers = []
    if seg.get("text"):
        layers.append((text_layer(fmt, w, h, seg["text"], work / f"text{i:02d}.png"), seg["text"]["in"], seg["text"].get("out")))
    if seg.get("layers"):
        for png, layer in zip(card_layers(fmt, w, h, seg, work), seg["layers"]):
            layers.append((png, layer["in"], layer.get("out")))
    for n, (png, t_in, t_out) in enumerate(layers, 1):
        inputs += ["-loop", "1", "-t", str(d), "-i", str(png)]
        fade = f"[{n}:v]format=rgba,fade=t=in:st={t_in}:d=0.7:alpha=1"
        if t_out is not None and t_out < d:
            fade += f",fade=t=out:st={t_out - 0.6}:d=0.6:alpha=1"
        filters.append(f"{fade}[t{n}]")
        filters.append(f"[{last}][t{n}]overlay=0:0:format=auto[o{n}]")
        last = f"o{n}"
    filters.append(f"[{last}]format=yuv420p[v]")
    run([ff, "-y", *inputs, "-filter_complex", ";".join(filters), "-map", "[v]", "-t", str(d), "-r", str(fps),
         "-c:v", "libx264", "-preset", "medium", "-crf", "8", "-an", str(out)])
    return out


def timeline(segments, default_fade):
    """Start time of each segment in the final cut, and the total length (crossfades overlap the joins)."""
    starts, length = [], 0.0
    for i, seg in enumerate(segments):
        if i == 0:
            starts.append(0.0)
            length = seg["dur"]
        else:
            f = seg.get("join_dur", 0.6 if seg.get("join") == "fadeblack" else default_fade)
            starts.append(length - f)
            length = starts[-1] + seg["dur"]
    return starts, length


def join(parts, segments, starts, fps, out_video):
    ff = ffmpeg_bin()
    inputs = []
    for p in parts:
        inputs += ["-i", str(p)]
    filters = [f"[{i}:v]settb=AVTB,fps={fps}[s{i}]" for i in range(len(parts))]
    last = "s0"
    for i in range(1, len(parts)):
        seg = segments[i]
        kind = seg.get("join", "fade")
        f = seg.get("join_dur", 0.6 if kind == "fadeblack" else 0.5)
        filters.append(f"[{last}][s{i}]xfade=transition={kind}:duration={f}:offset={starts[i]:.3f}[x{i}]")
        last = f"x{i}"
    # Dark smooth gradients (the space sky, dimmed under text) band and block in 8-bit H.264: a faint temporal
    # grain dithers them, and aq-mode 3 gives dark flat areas their share of the bits.
    filters.append(f"[{last}]noise=alls=2:allf=t,format=yuv420p[out]")
    run([ff, "-y", *inputs, "-filter_complex", ";".join(filters), "-map", "[out]", "-c:v", "libx264",
         "-preset", "slow", "-crf", "13", "-profile:v", "high", "-x264-params", "aq-mode=3:aq-strength=1.0",
         "-pix_fmt", "yuv420p", "-an", str(out_video)])


def music_bed(spec, segments, starts, length, fmt, out_audio):
    """One cue per music change: each starts where its segment starts, overlaps the next by a second, fades both ends."""
    ff = ffmpeg_bin()
    cues = [(starts[i], seg["music"]) for i, seg in enumerate(segments) if seg.get("music")]
    inputs, filters, labels = [], [], []
    for k, (start, name) in enumerate(cues):
        m = spec["music"][name]
        end = cues[k + 1][0] + 1.0 if k + 1 < len(cues) else length
        dur = end - start
        fin = 0.3 if k == 0 else 1.0
        fout = 1.0 if k + 1 < len(cues) else 1.8
        inputs += ["-i", str(ROOT / m["file"].replace("{orient}", ORIENT[fmt]))]
        filters.append(f"[{k}:a]atrim=start={m.get('from', 0)}:duration={dur:.3f},asetpts=PTS-STARTPTS,"
                       f"aformat=sample_rates=48000:channel_layouts=stereo,volume={m.get('volume', 0.9)},"
                       f"afade=t=in:d={fin},afade=t=out:st={dur - fout:.3f}:d={fout},adelay={int(start * 1000)}:all=1[a{k}]")
        labels.append(f"[a{k}]")
    filters.append(f"{''.join(labels)}amix=inputs={len(labels)}:normalize=0:dropout_transition=0,"
                   f"atrim=duration={length:.3f},loudnorm=I={spec.get('loudness', -14)}:TP=-1.5:LRA=11[m]")
    run([ff, "-y", *inputs, "-filter_complex", ";".join(filters), "-map", "[m]", "-ar", "48000", "-c:a", "aac",
         "-b:a", "192k", str(out_audio)])


def build(spec, fmt):
    w, h = spec["formats"][fmt]
    fps = spec.get("fps", 30)
    work = OUT / f"work-{fmt}"
    work.mkdir(parents=True, exist_ok=True)
    segs = spec["segments"]
    starts, length = timeline(segs, spec.get("fade", 0.5))
    parts = []
    for i, seg in enumerate(segs):
        print(f"  [{fmt}] {i + 1}/{len(segs)} {seg['shot']}" + ("" if footage_for(seg["shot"], fmt) or seg.get("source") or seg.get("card") else " (placeholder)"))
        parts.append(build_segment(seg, i, fmt, w, h, fps, work))
    picture, sound = work / "picture.mp4", work / "music.m4a"
    join(parts, segs, starts, fps, picture)
    music_bed(spec, segs, starts, length, fmt, sound)
    final = OUT / f"{spec['name']}-{fmt}.mp4"
    run([ffmpeg_bin(), "-y", "-i", str(picture), "-i", str(sound), "-map", "0:v", "-map", "1:a", "-c:v", "copy",
         "-c:a", "copy", "-shortest", "-movflags", "+faststart", str(final)])
    print(f"  -> {final.relative_to(ROOT)} ({length:.1f} s)")
    return final


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--timeline", default=str(HERE / "local" / "trailer.json"))
    ap.add_argument("--format", choices=["v", "h"], action="append")
    args = ap.parse_args()
    spec = json.loads(Path(args.timeline).read_text(encoding="utf-8"))
    for fmt in args.format or list(spec["formats"]):
        build(spec, fmt)


if __name__ == "__main__":
    main()
