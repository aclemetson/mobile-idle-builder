# Social assets

Tools that make social post cards and short promo videos for the studio and its games. Only the tools live in
the repo; everything they work on or make stays on your machine (media outside `Assets/` is never committed).

| Path | In git | What |
|---|---|---|
| `render.py`, `video.py`, `templates/` | yes | the tools |
| `local/posts.json` | no | post cards to render (template, look, size, text, image) |
| `local/trailer.json` | no | a video timeline: shots, durations, text layers, music cues, end card |
| `local/assets/` | no | studio logo and other inputs |
| `out/` | no | renders: `out/<id>.png`, `out/video/<name>-<v\|h>.mp4`; recorded gameplay in `out/footage/<shot>_<v\|h>.mp4` |

```
python scripts/social/render.py               # every post in local/posts.json -> out/
python scripts/social/video.py --format v     # 9:16 (or h for 16:9; both when omitted)
```

Needs Microsoft Edge (headless renders) and ffmpeg (`winget install Gyan.FFmpeg`, or set `FFMPEG`).
A shot with no recorded footage renders as a labelled placeholder slate, so a timeline can be reviewed early.
Vertical formats keep text inside the TikTok / Reels / Shorts safe zone (`templates/overlay.html`, `base.css`).
