# Research tree: same-size icon tiles + details panel (p15)

**Required reading:** `../README.md`, `../architecture.md`, `../ui-toolkit.md` ("Landscape and panel docking", research tree bullets; "Player-facing text"), `../data-pipeline.md` (research, importer, icon conventions), `../../launch-schedule.html` row `p15`.

**Status:** steps 1-3 done 2026-12-17 on `feat/research-tree-icons`: tiles, details card, import rule, tests, and 15 icons in style A (owner's pick of three Transportation styles). Step 4 (phone and landscape check) open.

**Size:** 1 wk (launch row p15, 2026-12-18 to 12-24; moves nothing).

## Owner's ask (2026-12-17)

"Come up with images that represent the research, so every node is the same size. Then, when the node is tapped on, we can have a description menu open underneath that has the name, description, price and time." Owner chose image-only tiles: no name on the tile; the name lives in the details panel.

## Decisions

- **Tiles:** `ResearchTreeView.NodeSize` 100 (square; `NodeW = NodeH`), `ColW` 170, `RowH` 136 (gutters 70 / 36 so routed lines still run between tiles). No research has editor positions (`tree_x`/`tree_y` all -1), so the auto layout is all that moved. `ResearchTreeView.MakeTile`: the picture fills the tile; state = border colour + a corner badge (tick done, padlock locked (`GlyphIcon.Kind.Lock`, new), clock running, none when it can start); improvement lines show their level as a Roman numeral bottom left (`ResearchIcons.LineLevel`); selected = thick white ring.
- **Details card:** the selected tile's card under the tree (right of it in landscape): picture (64px), name, "World · Phase", description, effects, "Unlocks: ...", price and time (also while locked, with the lock or delivery lines on their own line below), and the existing Start / Finish free / Skip buttons (same `BuildCard`, `details: true`; no logic duplicated). List cards get the 40px picture too.
- **Picture rule** (`GameDataImporter.PickResearchIcon`, pure part `ResearchIcons.DefaultSource`): `icon_path`; else research `icon` (item id, building id, `Assets/...` path, or a file name in `Assets/Art/Icons/Research/`); else `Assets/Art/Icons/Research/{id}.png`; else the LAST unlocked item with a real render (`rendered_icons.txt` + the particle renders; escaping byproducts such as the gamma photon never count); else the FIRST unlocked building with an icon. Covers 84 of 91 main nodes.
- **Style A** (owner, 2026-12-17): machined dark steel with bevels, dark glass decks, glowing edge strips and chevrons, one accent colour per subject (cyan default; orange fusion, violet spallation, green decay, amber ATP, magenta plasma). Built by `scripts/research_icons/build_icons.py` (run inside Blender; one function per icon) and `post.py` (glow, 256px, `--install` copies to `Assets/Art/Icons/Research/`, `renders/_sheet.png` shows 256/100/48). Renders stay local.
- **Icons made (15):** transportation, overpasses, belt_filters, grid_expansion (all four worlds), preventive_maintenance, surplus_containment, appraisal, atp_reserves, fusion_stacking, spallation_stacking, decay_stacking, field_synthesis, containment, structures, gravitics. A line's first research is named like the file, the rest carry `"icon": "<line>"`.
- **Kept on item renders:** gas_compression (hydrogen_gas), nitrogen_cycle (ammonia), methanol_cycle (methanol), deuterium_extraction (deuterium): the molecule is the subject and already a real render.
- **Glyphs:** `ResearchIcons.FallbackGlyph` stays as the safety net, but no research uses it now; `ResearchIconTests.GlyphLines` is empty, so every research must have a sprite.
- **plasma_containment_ring, orbital_frame, graviton_lens** have no in-game 3D look (`BeltItemVisuals` / `MetalItemVisuals` return nothing), so the Unity icon renderers cannot draw them: they need Blender art with the rest.

## Steps

1. Done: data field + importer rule + `ResearchSO.icon`, tiles, details card, list-card pictures, tests (`ResearchIconTests`, `ResearchTreeFocusTests`), launch row p15.
2. Done: owner picked style A.
3. Done (15 icons; the four molecule nodes kept their item renders). In that style, about 22 icons (256x256, transparent, like `Assets/Art/Icons/Elements`): one per improvement line (15, the 4 grid expansions may share one) plus field_synthesis, nitrogen_cycle, methanol_cycle, deuterium_extraction, containment, structures, gravitics. Save as `Assets/Art/Icons/Research/{research id or line name}.png` (sprite import), point the line's research at it with `"icon": "<file name>"` (or name the file after the research id), drop the interim fields, Import Game Data, shrink `GlyphLines`.
4. Check on a phone: tiles equal, badges readable at the default zoom, details card not clipped in portrait (`.rt-detail` max-height 45%).

## Acceptance

- Every tile is the same size and shows only a picture (plus the level on improvement lines).
- Tapping a tile fills the card below with name, world and phase, description, unlocks, price and time, and the Start / Finish free / Skip buttons work as before.
- `ResearchIconTests` pass; every main research has a sprite.
