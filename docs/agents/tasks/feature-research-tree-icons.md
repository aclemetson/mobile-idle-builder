# Research tree: same-size icon tiles + details panel (p15)

**Required reading:** `../README.md`, `../architecture.md`, `../ui-toolkit.md` ("Landscape and panel docking", research tree bullets; "Player-facing text"), `../data-pipeline.md` (research, importer, icon conventions), `../../launch-schedule.html` row `p15`.

**Status:** step 1 built 2026-12-17 on `feat/research-tree-icons` (tiles, details card, import rule, interim icons, tests). Step 2 (new art) waits for the owner's pick of one of three Transportation styles.

**Size:** 1 wk (launch row p15, 2026-12-18 to 12-24; moves nothing).

## Owner's ask (2026-12-17)

"Come up with images that represent the research, so every node is the same size. Then, when the node is tapped on, we can have a description menu open underneath that has the name, description, price and time." Owner chose image-only tiles: no name on the tile; the name lives in the details panel.

## Decisions

- **Tiles:** `ResearchTreeView.NodeSize` 100 (square; `NodeW = NodeH`), `ColW` 170, `RowH` 136 (gutters 70 / 36 so routed lines still run between tiles). No research has editor positions (`tree_x`/`tree_y` all -1), so the auto layout is all that moved. `ResearchTreeView.MakeTile`: the picture fills the tile; state = border colour + a corner badge (tick done, padlock locked (`GlyphIcon.Kind.Lock`, new), clock running, none when it can start); improvement lines show their level as a Roman numeral bottom left (`ResearchIcons.LineLevel`); selected = thick white ring.
- **Details card:** the selected tile's card under the tree (right of it in landscape): picture (64px), name, "World · Phase", description, effects, "Unlocks: ...", price and time (also while locked, with the lock or delivery lines on their own line below), and the existing Start / Finish free / Skip buttons (same `BuildCard`, `details: true`; no logic duplicated). List cards get the 40px picture too.
- **Picture rule** (`GameDataImporter.PickResearchIcon`, pure part `ResearchIcons.DefaultSource`): `icon_path`; else research `icon` (item id, building id, `Assets/...` path, or a file name in `Assets/Art/Icons/Research/`); else `Assets/Art/Icons/Research/{id}.png`; else the LAST unlocked item with a real render (`rendered_icons.txt` + the particle renders; escaping byproducts such as the gamma photon never count); else the FIRST unlocked building with an icon. Covers 84 of 91 main nodes.
- **Interim `icon` fields** (40 research in `game_data.json`, until the new art): surplus_containment -> storage, appraisal -> maxwells_demon, fusion/spallation/decay stacking -> fusion_reactor / neutron_capture / radioactive_containment, atp_reserves -> atp, gas_compression -> hydrogen_gas, field_synthesis -> harvester, nitrogen_cycle -> ammonia, methanol_cycle -> methanol, deuterium_extraction -> deuterium, containment / structures / gravitics -> their items' placeholder letter tiles.
- **Glyph lines** (no sprite yet; `ResearchIcons.FallbackGlyph`): transportation, overpasses, belt_filters -> Belt glyph; grid_expansion (all worlds) -> Build glyph; preventive_maintenance -> gear. `ResearchIconTests.GlyphLines` lists them; remove a line there when its art lands.
- **plasma_containment_ring, orbital_frame, graviton_lens** have no in-game 3D look (`BeltItemVisuals` / `MetalItemVisuals` return nothing), so the Unity icon renderers cannot draw them: they need Blender art with the rest.

## Steps

1. Done: data field + importer rule + `ResearchSO.icon`, tiles, details card, list-card pictures, tests (`ResearchIconTests`, `ResearchTreeFocusTests`), launch row p15.
2. Owner picks a style from three Transportation renders (kept local, not in git).
3. In that style, about 22 icons (256x256, transparent, like `Assets/Art/Icons/Elements`): one per improvement line (15, the 4 grid expansions may share one) plus field_synthesis, nitrogen_cycle, methanol_cycle, deuterium_extraction, containment, structures, gravitics. Save as `Assets/Art/Icons/Research/{research id or line name}.png` (sprite import), point the line's research at it with `"icon": "<file name>"` (or name the file after the research id), drop the interim fields, Import Game Data, shrink `GlyphLines`.
4. Check on a phone: tiles equal, badges readable at the default zoom, details card not clipped in portrait (`.rt-detail` max-height 45%).

## Acceptance

- Every tile is the same size and shows only a picture (plus the level on improvement lines).
- Tapping a tile fills the card below with name, world and phase, description, unlocks, price and time, and the Start / Finish free / Skip buttons work as before.
- `ResearchIconTests` pass; every main research has a sprite.
