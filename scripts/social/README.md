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

## Recording gameplay shots

`Assets/Scripts/Capture/Editor/TrailerCapture.cs` (Editor only, Unity Recorder) records a shot in Play mode. Give the
shot's segment in `local/trailer.json` a `capture` block, a camera orbit eased between keys:

```json
"capture": { "preroll": 0.5, "h_fov_scale": 0.62, "keys": [
  { "t": 0,   "at": [7, 5.5],  "yaw": -30, "pitch": 30, "dist": 11, "fov": 52 },
  { "t": 4.3, "at": [10.5, 6.5], "yaw": 12, "pitch": 34, "dist": 10, "fov": 50 } ] }
```

`at` is a grid cell on the active site, `yaw` 0 looks north, `dist` is in world units, and `fov` is the portrait vertical
FOV (landscape uses `fov * h_fov_scale`). Then, in Play mode (for example through the MCP `execute_code`):

```
TrailerCapture.Pose("bio_buildings", 2f, "v")   // hold a frame of the move to check framing; Release() hands the camera back
TrailerCapture.Record("bio_buildings", "vh")    // both formats, one take each; poll TrailerCapture.Status
```

Only the camera is recorded, so the HUD never shows; building progress bars, port arrows and in-world text (the "+N" popups, item labels) are hidden for the take, so a clip is the game alone. Clips
land in `out/footage/<shot>_<v|h>.mp4`; `video.py` skips the preroll. Film on the world the save already has open
(or a fixture), and switch worlds only through the in-game Worlds menu.

### Staged worlds

A world that the dev save doesn't have built is filmed on a fixture, through a dev-console visit so the real game
comes back afterwards:

1. Copy the fixture into the save's `snapshots/` folder, then in Play: `visit <name>` (saves a return point first).
   Check `visit status` beforehand: an old return point is kept across visits, so rename a stale `visit_return.json`.
2. Pose, record, then `visit return`.

`Playtests/fixtures/trailer_physics.json` is the Physics factory for the trailer: the `first_helium` layout with a
deuterium fusion line, as the tutorial teaches it (quark and electron harvesters, proton and neutron combiners, an
assembler making deuterium, a Fusion Reactor fusing it to helium-4 on the belt into the Demon).

`Playtests/fixtures/trailer_chemistry.json` is the Chemistry stage, the tutorial's layout: Springs feeding a stream past a
Hydrogen Seep and Oxygen Vent into a Molecular Synthesizer making water for the Calorimeter, with the Water Cycle
loop (Storage, Synthesizer, Electrolyzer) beside it. Chemistry's storm is a cloud sea under the platform, so its
shots look down through the tiles rather than at the horizon.

### Screen shots (the Cyclotron, the research tree)

Some shots are a screen of the game rather than the world, so they record the Game view with its UI:
`TrailerCapture.RecordScreen(shot, seconds)` (portrait 1080x1920, saved as `<shot>.mp4`, used for both formats).
Drive the screen from `execute_code` while it records, and hide the rest of the HUD (set `display: none` on every
sibling along the panel's path to the root, then restore it), so only the panel shows over the game. In the timeline,
`"fit": "blur"` sets the portrait clip over a blurred copy in 16:9, and `"start"` picks the part of a longer take to use.
Film these on a copy of a real save (`snapshot save <name>`, `visit <name>`, `visit return`), so a Cyclotron run or a
research start never touches the real game.

### Camera motion and quality

The camera never stops: it moves at a constant rate between keys and carries on past them, so every crossfade joins
two moving shots (keep consecutive moves gentle so a cut never jolts). A capture block's `"aim": "black_hole"` makes
yaw and pitch offsets from the Physics sky's black hole, which drifts as the sky turns. Takes record at 80 Mbps H.264
High (the Recorder's own "High" preset is a 9 Mbps Baseline that blocks up on stars and grids); video.py keeps the
segments near-lossless and encodes the cut at CRF 13 with a faint grain and x264 aq-mode 3 (dark sky gradients band
otherwise). An end card with recorded footage (`endcard_<v|h>.mp4`) uses it as the background, with the title at the
top and the details at the bottom. The closing shot sets `"settle": true`: its last move eases to a stop on the last
key and holds, and the card's layers come in after that (the debut trailer pushes in on the black hole for 5 s).

Every building must sit on drawn tiles: a fixture whose layout reaches outside the 14x14 starting area (x/y 3 to 16)
needs that world's Grid Expansion research (`grid_expansion_1`..`4`, `grid_expansion_chemistry_1`..`4`, ...), or the
tiles under it are not drawn.

Video text is Rajdhani (SIL OFL), SemiBold and Bold. video.py downloads it into `local/fonts/` on first use, like other content.
