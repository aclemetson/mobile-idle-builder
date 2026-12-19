# Visual Design — Structure Art Direction & Procedural Meshes

> Verified against: `feature/field-wire-mesh`, 2026-06-25; currency icons (Higgs Bosons glyph) 2026-12-13 on `release/0.7`.
> Port holes + Atom Generator structure + per-building drafts added 2026-06-27.
> Element tile icons added 2026-07-02.
> Power Relay "broadcast pylon" structure + placement radius ring/highlight added 2026-07-03.
> Belt Splitter structure + selection-only tile highlight added 2026-11-08; tutorial buildings redesigned ("the physics made visible") 2026-11-08.
> World sky backdrops (Physics space sky) added 2026-11-29. Maxwell's Demon reworked into a sorting gate 2026-12-06 (was a whirlpool).
> Physics particles and atoms reworked into energy constructs (EnergyGlow) 2026-11-29.
> The eleven Physics buildings reworked into energy constructs (EnergyConstructStructure) 2026-11-29.
> Chemistry storm sky (ChemSky), energy molecules and molecule icons rendered from them 2026-11-29.
> Chemistry buildings became growing crystals (CrystalStructure) 2026-12-04.
> App icon (red/green/blue quark triplet) and Android adaptive layers added 2026-12-05.

How buildings and field structures are rendered, and the art direction they should follow.
Read this when touching structure visuals, procedural geometry, or shaders.

## Art direction

**A building's shape shows the process it performs** ("the physics made visible"): a Fusion Reactor is a star
in a magnetic bottle, Maxwell's Demon is a gate that sorts hot from cold. Structures should feel **fluid and woven into the fabric of the universe — not alien, not
mechanical boxes**. The visual language is **round bodies that taper to sharp points
(singularities)**. Geometry is organic and continuous rather than faceted or hard-edged;
motion is slow and alive (drifting, breathing, glowing) rather than mechanical.

Concretely:
- Prefer **surfaces of revolution** (a 2D silhouette curve revolved around the vertical
  axis) for primary structures — they give naturally round forms that can ease to a fine point.
- A glowing apex/tip reads as the "singularity" and is the focal accent.
- Reserve hard cubes/primitives for placeholders only.

## Rendering model (how the game draws things)

All world geometry is **built in code at runtime** — there are no authored `.fbx` models or
building prefabs. Two patterns:

1. **Primitive composition** — `GameObject.CreatePrimitive` cubes/quads/spheres, scaled and
   colored. Used by grid tiles (`GridRenderer`), placeholder building cubes
   (`BuildingVisualizer`), conveyor item icon tiles and fallback spheres (`ConveyorVisualizer`).
2. **Procedural mesh builders** — pure static classes that emit a `Mesh` from generated
   vertices/indices, paired with a thin MonoBehaviour and a custom URP shader. This is the
   house pattern for distinctive structures.

### Materials & Android safety
- Custom in-code materials are created from `Shader.Find("MobileIdleBuilder/<Name>")`.
- Every custom shader MUST be added to `ProjectSettings/GraphicsSettings.asset`
  `m_AlwaysIncludedShaders`, or variant stripping renders it **magenta on Android**.
- Shared URP materials for primitives come from `RenderingMaterials.Instance.Opaque/.Transparent`
  (`Assets/Scripts/Bootstrap/RenderingMaterials.cs`).
- Per-instance color goes through a `MaterialPropertyBlock` on `_BaseColor` (never
  `enableInstancing = true` on a material — it caused magenta stripping; see
  `fix-mobile-particle-magenta.md`).

## Item tile icons (2D menu sprites)

Every `ItemSO` has a menu sprite used in the HUD menus (not the 3D scene). Items with a belt
visual (particles, molecules, feedstocks and, since 2026-12-01, every element and isotope) use a
render of it (`ParticleIconRenderer`, below); the rest get a **periodic-table tile sprite**. These are 2D UI Toolkit sprites — no custom shader, so the Android magenta rules
above do not apply.

- **Generator:** `MobileIdleBuilder/Generate Element Icons` (`Assets/Scripts/Editor/ElementIconGenerator.cs`)
  renders one 256x256 PNG per item to `Assets/Art/Icons/Elements/{id}.png` and imports it as
  a Sprite. It renders TMP 3D text (`LiberationSans SDF`) over a procedurally-drawn rounded-rect
  backdrop via a temp orthographic camera + `RenderPipeline.SubmitRenderRequest` (the URP-correct
  on-demand render path in Unity 6).
- **Assignment:** `GameDataImporter` assigns the sprite to `ItemSO.icon` via a **convention
  fallback** — when an item's `icon_path` is still `"TODO"` it loads
  `Assets/Art/Icons/Elements/{id}.png` if present. So the JSON stays untouched and the icon
  survives re-imports. Run `MobileIdleBuilder/Import Game Data` after generating.
- **Layout:** atomic number (top-left, small) · symbol (centre, large bold) · atomic mass
  (below, small). Mass/number are shown only for elements/isotopes (`atomicNumber > 0`); a mass
  line distinguishes isotopes from their parent element. Particles/molecules/alloys/components
  show the symbol only.
- **Colour = nuclear creation regime**, mirroring `docs/gameplay_loop_data.js` `nuclear.regimes`
  so tiles match the docs periodic table. The border is the full regime colour; the interior is a
  muted tint (`Lerp(#0d1117, regime, 0.35)`) with white text for contrast:
  genesis `#d2a8ff` (Z1) · fusion `#3fb950` (Z2-26) · fission `#f0883e` (Z27-80) ·
  field `#58a6ff` (Z81-92) · breeding `#db61a2` (Z93-100) · synthesis `#e3b341` (Z101-118) ·
  non-element `#6e7681`.
- **Where they surface:** the Assembler recipe picker (`HUDBuildingInspectorSubController`), the
  manual recipe list + ingredient chips and the codex (`HUDController`). Bind via
  `HudText.MakeItemIcon(sprite, ussClass)`; USS classes `.item-icon` / `.recipe-input-icon`
  / `.codex-icon` live in `Assets/UI/components.uss`. A null icon is skipped, never fatal.

### Molecule and feedstock icons (renders of the belt visuals)
Since 2026-11-29 every item drawn as an energy molecule or a Chemistry feedstock (47 ids: molecules, glucose,
graphite, the three gases, native sulfur, red phosphorus, the three minerals) has a menu icon rendered from its belt
visual: **MobileIdleBuilder/Generate Molecule Icons** (`ParticleIconRenderer.GenerateMolecules`, same black-to-alpha
recipe as the particle icons), which also adds the ids to `Assets/Art/Icons/rendered_icons.txt`. Run Import Game Data
afterwards. Re-run it whenever the molecule look changes.

#### Older Blender ball-and-stick pipeline (superseded)
The eight H/C/N/O icons used to be Blender renders; `scripts/molecule_icons/` still holds the pipeline (and
`structures.json` still feeds the belt structures):
1. `fetch_structures.py` downloads PubChem 3D structures into `structures.json` and checks each formula.
2. `render_blender.py` runs inside Blender (5.2 tested) and writes `renders/<id>.png` (gitignored). It
   replaces all meshes in the open scene. It picks the camera angle with the least atom overlap.
3. `compose_icons.py` installs `Assets/Art/Icons/Elements/<id>.png`, lists the id in
   `Assets/Art/Icons/rendered_icons.txt`, and writes `renders/contact_sheet.png`. **Check the sheet at
   the UI sizes** (48/28/18): things that look fine at 256 can fail there.

- **`ElementIconGenerator` skips ids in `rendered_icons.txt`**, so regenerating can't overwrite them.
  `ItemIconTests` checks each listed id is a real item with a PNG.
- **Atom colours** match the element tiles: H `#d2a8ff` (genesis), C `#3fb950` (fusion). N `#2dd4bf` and
  O `#d9e45c` are deliberate departures, because fusion green covers all three of C, N and O.
- **Large molecules** set `hide_h` with thicker `chunk`/`bond_chunk`; long chains also set `diagonal`.
- **Representative structures** for generic items: `amino_acid` = glycine (the recipe's exact atoms),
  `polymer_precursor` = ethylene, `fatty_acid` = octanoic acid (C8; the recipe implies C16, which is a
  hairline at icon size).

## App icon

Since 2026-12-05: three quarks carrying red, green and blue colour charge (`#FF4D4D`, `#4DFF88`, `#4D8BFF`, the
colour-charge palette of `scripts/physics_energy/mockup_physics_energy.py`) spiral into a white, colour-neutral
proton; each gluon thread blends between the two colours it joins. It shows colour charge, not flavour, so the
quarks are not the belt's orange up / blue down. Source: `scripts/app_icon/mockup_icons.py` (concept
`B3_rgb_bold`, `export_final`). Unity uses `Assets/Art/Icons/quantum_foundry_icon_1024.png` as the default icon
(every iOS size and the App Store 1024) and the Android adaptive pair `quantum_foundry_icon_adaptive_bg.png` /
`_fg.png` (foreground = the whole icon shrunk into the 66/108 dp safe circle; both opaque, because transparent
renders wash the glow colours out). Store copies: `docs/store/` (see `docs/store/store-listing.md`).

## Currency icons

Entropy, Higgs Bosons (the prestige currency), crystals and power are single-colour glyphs in a small custom font, so they work inside any text string and take the label's colour. Entropy is Maxwell's Demon's chamber, Higgs Bosons the Higgs potential (the "Mexican hat") with the ball balanced on its hump, crystals a cut gem, power a bolt in a ring. Higgs Bosons keep the U+2726 (✦) code point the prestige star had, so strings and saves didn't change; the Prestige Shop's menu icon (`GlyphIcon.DrawUpgrades`) draws the same hat. A ball sitting in a trough merged with the rim below 24px, which is why it sits on the hump.

To change a shape, edit `ICONS` in `scripts/currency_icons/build_font.py` (24x24 grid, y down; `solid()` / `hole()` set the winding), run it (needs `pip install fonttools`), then run **MobileIdleBuilder > Build Currency Icon Font**. That bakes a static SDF asset, `Assets/Fonts/CurrencyIcons SDF.asset`, and wires it into `gamePanelSettings`. A symbol for HUD text that isn't a currency goes at the end of `ICONS` and in `CurrencyIconFontBuilder.HudSymbols` (emoji work too: the font stores them under a 16-bit code and the builder registers the real one). The menu command also rewrites `CurrencyIcons TMP SDF.asset` (the popups); commit that only when a currency symbol changed. A new symbol must be one the default font lacks (check `FontAsset.HasCharacter`), or it never reaches the fallback. Check the result at 13px in the running game.

## Floating popups (world text)

The "+N" labels that rise over the map (`InventoryPopupController`: entropy from the Demon, sales and refunds, items collected by hand, field taps) use **Exo 2 Bold** (SIL OFL, `Assets/Fonts/Exo2-Bold.ttf` + `Exo2-OFL.txt`), baked as a dynamic TMP asset `Assets/Resources/Fonts/Exo2-Bold SDF.asset` (loaded by path, no scene wiring) with `CurrencyIcons TMP SDF` as its fallback for the currency glyphs. Entropy reads "◈ +12.3K" in entropy cyan `#00E5FF` (`NotifyEntropy`), items in light cyan `#E0F7FA`, field taps in their field colour (lightened). Each colour gets one shared material: a thin `--color-background` outline plus a soft glow in the label's colour. The mobile SDF shader has no glow pass, so the glow is a centred underlay (dilate 0.45, softness 0.7, alpha 0.6). The HUD itself still uses the default font.

## Reference implementations

### Conveyor "quantum field" lattice (belts)
Belts are a **field lattice** drawn straight over the floor tile (no bed, no rails): warm-white grid lines whose
**wave packets** roll downstream, bending the lines and glowing as they pass. The packets are what push the
particles, so direction reads from them, not an arrow. Chosen 2026-11-14 over water, virtual pairs, |psi|^2 and
vacuum foam; warm white contrasts with every world's dark, cool tiles (`#1e2233` / `#123039` / `#17301c`).
- `Assets/Scripts/Grid/ConveyorFlowMeshBuilder.cs` — pure static ribbon builder in cell-local XZ.
  `uv.y` runs 0 (inbound edge) → 1 (outbound edge) along the flow; `uv.x` runs 0→1 across the belt.
  Shapes from one primitive: **straight** (quad strip), **bend** (a quarter circle about the cell corner the
  two edges share, radius ½ cell, 12 segments — `CenterlinePoint`), and **merge** (each inbound is drawn as a
  *full* edge→exit ribbon with `uv.y` 0→1, all sharing the exit half). Bends were a quadratic Bézier through
  the cell centre until 2026-11-15: its radius at the apex (~0.35 cell) equalled the half-width, so the inner
  edge pinched to a point and the lattice lines crowded into a blur on device.
  - `uv1.x` = 1 on a merge's secondary (turning) arms; `uv1.y` = the arm's centreline length in cells
    (`PathLengthCells`: 1 straight, π/4 for a turn).
  - `uv2` (secondary arms, only when a straight main arm exists) = the main belt's sideways axis / half-width.
    The shader fades a secondary arm out wherever the main belt covers it (`|dot(pos.xz, uv2)| < 1`), matching
    the main belt's soft edge, so a junction shows ONE lattice. Without a straight main arm it falls back to
    fading along the arm (`uv.y`).
  - Items follow the same centreline: `ConveyorVisualizer` places them with `CenterlinePoint`, edge to edge
    (`BeltDrawT` = progress, no inset), so they ride round the arc instead of cutting the corner and leave one tile
    exactly where they enter the next (2026-12-11: a 5% inset each side skipped a tenth of a tile at every edge).
  - A visual stays on its item for the whole trip: `ConveyorSystem` logs every belt-to-belt hand-off
    (`BeltTick.Transfer`: from, to, index on the new tile) into `BeltTransferLog`, and
    `ConveyorVisualizer.ProcessTransfers` (after the intakes, before the outflows, the tick's own order) moves the
    leader's visual to its new tile (`TakeFront`) and the slots behind up one. Before, visuals stayed with slots, so at
    every tile edge items swapped visuals and anything a visual animates by itself snapped.
- `Assets/Shaders/ConveyorField.shader` — URP Unlit translucent (`Transparent+50`, above the transparent grid
  tiles). Cross lines and lengthwise lines (`_Lanes`); a main packet per cell plus a smaller one at 2×. Every
  `uv.y` pattern is a whole number of cycles per cell, so cells, bends and merges meet seamlessly. Soft
  (alpha-faded) edges.
  - Cross lines per piece = `round(_CrossLines * uv1.y)`: 8 on a straight, 6 on a corner, so spacing along the
    centreline is the same everywhere and line ends still meet at cell edges.
  - Lines are anti-aliased with `fwidth` (`GridLine`): never thinner than ~1.5 px, and they fade instead of
    shimmering where they'd be packed tighter than ~3 px (the inside of a corner, far zoom).
- **Speed sync:** the packets read a GLOBAL `_BeltPhase` (cells travelled). `ConveyorVisualizer.UpdateBeltPhase`
  advances it each frame by `dt * ResearchEffects.ConveyorSpeedMult` — the same rate `ConveyorSystem` advances
  `ConveyorItem.Progress` (every `TransportTime` is 1) — so a crest travels with the particles riding it and
  speeds up with conveyor research. Wrapped at 64 (whole number) by `AdvanceBeltPhase`.
- Registered in `GraphicsSettings.asset` `m_AlwaysIncludedShaders` (else magenta on Android). The old
  `ConveyorFlow` (water) and `ConveyorChannel` (bed) shaders were removed.
- `Assets/Scripts/Grid/ConveyorVisualizer.cs` — spawns one `Flow` child per segment sharing one material
  (`GetFlowMaterial`, falls back to the opaque primitive material if the shader is missing; the Belt Splitter
  uses it too). `RefreshAll()` rebuilds every belt after placement/removal (links and merge geometry can change
  across the whole graph). Inbound edges per cell come from neighbours whose `ExitDir` points back at the cell —
  the same geometry `ConveyorPlacer.RelinkAll` uses.
- Tests: `ConveyorFlowMeshBuilderTests.cs` (vertex counts, merge arms reaching each edge, monotonic flow UVs,
  flat low profile, bend inner radius, centreline arc, arm length / main-axis UVs) and `ConveyorBeltPhaseTests.cs` (phase advances at item speed, wraps, speed fallback).

### Belt item visuals (what rides the belts)
Particles, elements and isotopes are small animated energy constructs that show their physics; every other item is still
its menu icon tile on the belt (a camera-facing quad, `CreateItemTile`). Approved via Blender mockups
(`scripts/belt_particles/mockup_blender.py`, `scripts/belt_items/mockup_atoms.py`; renders gitignored), then built
in code like the buildings. Biology's 19 products have soft-body looks since 2026-12-06 (see "Biology items" below), and
the crew world's metal items have baked "Forge glow" models since 2026-12-07 (see "Metallurgy: Forge glow" below).

**Energy-construct look (2026-11-29, `scripts/physics_energy/mockup_particles.py`):** Physics particles and atoms
are drawn as light, not glossy beads, matching the Physics buildings. One additive shader, `EnergyGlow.shader`, and one
builder, `Assets/Scripts/Gameplay/EnergyMeshBuilder.cs` (`Path` / `Orb` / `Ring` / `Card`, ported from the mockup
helpers). Ribbons widen across the camera and cards billboard in the vertex shader, so meshes are built once (cached per
item) and read from any orbit. Material motion: spin about local Y (`_SpinSpeed`, + a per-item start angle only when
spinning), whole-object jitter, breathing, flicker, `_Pulse`; flow pulses along ribbons come from `uv1`. Spinning parts sit
under a child whose local Y points at the camera (`Toward`), so they turn in the view plane.

| id | look | motion |
|---|---|---|
| `up_quark` / `down_quark` | hot core with three whipping tendrils, orange `#FF6B35` curling one way / blue-violet `#6E7BFF`, smaller, curling the other | tendrils whirl, the quark shakes |
| `electron` | teal glow wrapped in three loose orbit loops around a bright core | loops spin, glow breathes |
| `proton` / `neutron` | a skin of light (rim + faint fill), lilac `#D2A8FF` / pale silver-blue `#C9D6E3` (was grey; grey read as dead), holding uud / udd sparks tied by yellow gluon threads | quarks circle inside |
| `alpha_particle` | four small bubbles (2 proton, 2 neutron) in a violet halo | shakes and breathes, never turns |
| `beta_particle` | bright core with a teal comet tail trailing upstream (AlongBelt) | pulses run along the tail |
| `neutrino` | three faint ghost rings around a pinpoint | swells and fades (~2.2 Hz) |
| `gamma_photon` | yellow helical wave packet in a warm glow (AlongBelt) | pulses along the wave |
| every element / isotope | **the periodic table in light** (`AtomStructure.Config`): nucleus glow in the element tile's regime colour (size grows with Z); **one ring per period**; **valence electrons** (1-8, outer s + p) as sparks on the outer ring; a **lit arc** on the (n-1) ring for how full the d subshell is (warm white `#FFE9C2`) or on the (n-2) ring for f (gluon yellow); noble gases close the outer ring into a halo (no sparks); radioactive items throw flickering lime decay sparks; **isotopes** show neutrons more / fewer than their element (`AtomStructure.IsotopeMarks`, table `StandardMass` from `game_data.json`) as up to 3 grey motes / hollow rings beside the nucleus | valence sparks orbit (`Orbit` child, local Y = ring normal), nucleus breathes |

| every molecule / organic compound (and the minerals halite, sylvite, limestone) | **energy molecule** (2026-11-29, user-approved "simplified bonded atoms", `BuildMolecule`): the real 3D structure (`BeltMoleculeData.Get`, tilted, fit in radius 0.17, max 0.13 tile/A), each atom a glowing nucleus in its **element colour** (the icon palette below) inside **one** electron-teal shell ring (`MoleculeShellRadius`: H 0.5 A, period 2 0.68 A, +0.1 per period, so covalent partners overlap a little), covalent bonds as the diatomic gases' teal sticks (one per shared pair, `AddBondSticks`), **ionic contacts** (bond order 0) as three faint dashes across the gap; big molecules (`hideH`) drop hydrogens; halos dim as atom count rises | nucleus breathes; camera-facing |
| Chemistry feedstocks (`Feedstocks`) | graphite, native sulfur, red phosphorus = the Physics C / S / P atom; H2 / O2 / N2 = two Physics atoms, shells overlapping, 1 / 2 / 3 teal sticks | as atoms |

- **Molecule data:** `Assets/Resources/BeltMolecules.json` is generated by `python scripts/belt_items/build_molecules.py`
  (`--offline` uses the cache only). It merges the icon structures (`scripts/molecule_icons/structures.json`, H/C/N/O)
  with `scripts/belt_items/molecules_extra.json` (PubChem names, or inline structures for ionic / inorganic items:
  silica, iron oxide, halite / sylvite as 2x2x2 lattice corners, limestone as carbonate + Ca2+; bond order 0 = ionic contact);
  PubChem downloads are cached in
  `structures_extra.json` and every formula is checked. To add a molecule: add it to `molecules_extra.json` (with a
  colour + radius for any new element), re-run the script, and the test `EveryMoleculeAndOrganicCompound_...` covers it.
  Any new element also needs its Z in `BeltItemVisuals.SymbolZ` (a test checks). `mockup_molecules.py` still shows
  the old ball-and-stick sizing. Extra element colours: Si `#f0b67f`, Fe `#e07a3f`, U `#58a6ff`,
  Na `#a371f7`, Cl `#7ee787`, S `#ff9e64`, F `#a5f3fc`, P `#ff7b72`, Ni `#aeb8c2`, K `#8957e5`, Ca `#e6edf3`.
- **Facing** (`BeltItemVisuals.Facing`, applied by `ConveyorVisualizer` each frame): `Fixed` (round particles,
  left alone), `Camera` (icon tiles, atoms and molecules; atom rings are built facing local -Z, up to 15 degrees of per-shell
  tilt, so they read as orbits from any camera orbit), `AlongBelt` (beta, gamma: local +Z along the centreline,
  round corners too).
- **`_PhaseSpin`** on `BeltParticle.shader`: the per-item random turn about local Y (from the position hash). 1 for
  round beads; 0 for anything whose orientation matters (rings, tails, waves, sparks) - with it on, rings went
  edge-on and the beta tail pointed off the belt.
- An atom is 3-5 renderers (nucleus, all rings in one mesh, orbiting electrons, optional glow / sparks); meshes are
  cached per element (`s_Meshes`) and shared by every pooled visual.

- `Assets/Scripts/Grid/BeltItemVisuals.cs` — registry: item id string -> factory. `TryCreate` returns null
  for unregistered ids or missing shaders, and the visualizer falls back to the icon tile. Meshes and
  materials are shared statics. To add a particle, register a factory here; keep colours matching the
  loose quarks so composites read as their parts.
- `Assets/Scripts/Grid/BeltParticleMeshes.cs` — pure mesh builders (unit sphere, nucleon core = 3 quarks
  + 6 gluon tube halves in one mesh, electron cloud). Every vertex has a colour and a jitter channel in
  `uv1` = (seedA, seedB, blend, -): a gluon tube blends between its two quarks' shake so it stays attached.
  Vertex colours are converted to linear by the caller (the project is linear; `SetColor` converts, mesh
  colours don't).
- `Assets/Shaders/BeltParticle.shader` — URP Unlit, fake top light + gloss. Vertex-shader jitter / squash /
  spin, and a periodic fade with a fresnel rim for shells. Blend/ZWrite/Cull are material properties, so one
  shader serves the opaque parts (`Geometry`) and the shells (`Transparent+100`, after the belt lattice).
- `Assets/Shaders/ElectronCloud.shader` — additive haze, alpha falls off toward each puff's silhouette.
- **No per-instance state:** each item's animation phase is a hash of its world position (moves smoothly
  with the item), not a property block. Visuals can therefore be pooled per item id and reused by any
  item; `ConveyorVisualizer` pools all item visuals (`AcquireItemVisual` / `ReleaseItemVisual`, max 64
  per id) and never billboards the 3D particles.
- All three shaders (BeltParticle, ElectronCloud, EnergyGlow) are in `m_AlwaysIncludedShaders`. Tests: `Assets/Scripts/Tests/BeltItemVisualsTests.cs`.
- `BeltParticle.shader` now serves molecules, diatomic bond sticks and the frost droplet; `ElectronCloud.shader` the stream-stack auras.
- **Particle menu icons** are renders of these visuals (`MobileIdleBuilder/Generate Particle Icons`, `ParticleIconRenderer`: drawn on black, glow becomes alpha, written over `Assets/Art/Icons/Elements/{id}.png`). Molecules and feedstocks use `Generate Molecule Icons`, and elements and isotopes use `Generate Atom Icons` (2026-12-01: the Recipes panel's Elements tab shows the atom the player sees on the belt). Every rendered id is listed in `Assets/Art/Icons/rendered_icons.txt`, and `ElementIconGenerator` skips them. Re-run the matching menu, then Import Game Data, after changing a belt visual or adding an item.
- **Chemistry feedstocks (2026-11-27):** the mined raw resources reuse the Physics atoms (`BeltItemVisuals.Feedstocks`, `BuildFeedstock`): `graphite` is the carbon atom; `hydrogen_gas`, `oxygen_gas` and `nitrogen_gas` are two atoms side by side, outer shells overlapping (nuclei `DiatomicSpacing` = 1.4 ring radii apart), the pair shrunk to `DiatomicWidth` 0.40 tiles, joined by electron-teal bond sticks, one per shared pair (H-H 1, O=O 2, N≡N 3, `BondMesh`, `BondGap` 0.03). Facing Camera, like atoms. Other Chemistry minerals (sulfur, phosphorus, salts) keep their icon tiles.
- **Items going into buildings (2026-12-07):** an item never vanishes on the belt. `ConveyorSystem` logs each item a
  building takes (`BeltTick.Intake`: segment, buffer index at removal, building, cell, direction, kind Deliver / Sold /
  SoldAtMouth) into `BeltIntakeLog`; `ConveyorVisualizer.ProcessIntakes` (before the slot pass) detaches that slot's
  visual and shifts the later slots' keys down (`ShiftSlotsDown`) so the items behind keep their visuals, then hands it to
  `ItemIntakeAnimator` (self-creating): 0.5 s slide to the footprint centre (`BuildingCentre`), shrinking (`Travel` /
  `Shrink`), a pooled fading `TrailRenderer`, an EnergyGlow ring at the port edge, and a spark burst in the item's
  colour (most vivid vertex colour of its glow mesh) from one shared ParticleSystem. Sparks and trails use
  `Assets/Shaders/IntakeFx.shader` (additive, vertex colour, soft falloff, no texture; in `m_AlwaysIncludedShaders`):
  the field particle template is plain URP Unlit, which ignores vertex colour and drew them white. Only intakes in view animate: the
  path from belt to centre, padded by a cell, is tested against the camera frustum (planes computed once per frame,
  `PathVisible`); off-screen items vanish as before and take no flight slot, trail, ring or sparks. Caps: 96 flights
  (past that the item vanishes as before, sparks only), 24 rings, sparks/rings throttled per building/port, no trails or rings past
  60 units from the camera. Stream-bank pickups (Chemistry) log the slot the item left, so the right item slides into
  the bank building. Biology has no belts (`FeedingVisualizer`). Tests: `ItemIntakeTests`.
- **Items coming out of buildings (2026-12-07):** the intake run backwards. `ConveyorSystem` logs each item a building
  puts on a belt or stream (`BeltTick.Emission`: segment, buffer index after the add, building, cell, direction toward
  the building; pass-4 pulls and stream-bank drops) into `BeltOutflowLog`. `ConveyorVisualizer.ProcessOutflows` (after
  intakes, before the slot pass) shifts the slot keys up (`ShiftSlotsUp`, mirroring a mid-buffer Insert), gives the new
  item its visual and calls `ItemIntakeAnimator.LaunchOut`: sparks at the building, a port ring, a trail. The belt pass
  still places the item each frame and asks `Emerging` for the blend: from the footprint centre to its belt place over
  0.5 s (`EmergeTravel` = 1 - Travel(1 - t)), growing from nothing (`Grow` = Shrink(1 - t)). Outgoing items share the
  96 cap with intakes (`InFlight`); off screen or over the cap they just appear on the belt.
- **Water through Storage (2026-12-07):** in stream worlds `ConveyorVisualizer.SpawnStorageWater` draws a water fork
  under each Storage tile (input edge to the straight-on exit, plus the side outlet once a stream leaves it), so the
  river runs through the building. Rebuilt with the belts in `RefreshAll`.
- **Stream stacks (2026-11-27):** a stack carrying n > 1 units glows (`SetStackAura`, an ElectronCloud halo of radius `StackAuraRadius` 0.21, kept the same size around every kind of item) in `StreamStackRules.StackColor(n)`: green 2, blue 3, purple 4, gold 5 (loot-rarity order), and draws x`VisualScale` (+8% per extra unit). The inspector's stack buttons use the same colour (outline, filled when chosen), so the colour is one source.

### Metallurgy: Forge glow (items, Materials Forge, Metal Harvester, ore seams; 2026-12-07)
Owner picks from the Blender concepts in `scripts/metal_items/mockup_metallurgy.py` (renders gitignored): the "Forge glow"
look, Forge A (crucible pour) and Harvester A (screw drill). Everything is baked, not built procedurally:
`scripts/metal_items/bake_meshes.py` (run in Blender over the MCP) execs the mockup with `RUN=[]`, joins each piece,
Cycles-bakes base colour, emission and roughness into face-corner colours, reads metallic, part and heat mask from the
material names, and writes `Assets/Resources/MetalBodies.bytes` (51 meshes, about 5.4 MB). Re-run it after any mockup change;
the bake reverses triangle winding because the Blender-to-Unity axis swap mirrors.

- **Shader** `Assets/Shaders/MetalForge.shader` (in `m_AlwaysIncludedShaders`): its own warm key, cool rim and room
  reflection (no URP lights), Fresnel by roughness/metallic. Parts in uv1.z: 0 solid, 1 molten crust (Voronoi), 2 crystal
  tinted `_Tint`, 3 flicker, 4 floating bob, 5 seam ground (world-space cracks along a vein band in `_Tint`), 6 molten in
  `_Tint`, 7 iridescent thin film (titanium, wafer, chalcopyrite, metamaterial). The fragment rounds the interpolated part
  id: exact compares on it flickered into stripes. Final colour is multiplied by `_BaseColor`, so `PresenceReceiver`
  tints still work (these kinds' base colour is white).
- **Cooling on belts:** hot products (steel, aluminium, copper wire, titanium, iron-oxide pellets) glow by distance to the
  nearest Materials Forge: `MetalLook.AddForge/RemoveForge/PushForges` fill the globals `_ForgePos[16]`/`_ForgeCount`, and
  the shader fades the blackbody glow over `_CoolDistance` (3.5 units). No per-item state, since belt visuals are re-used
  per segment slot. `_Heat >= 0` on a property block overrides it (the forge's own mould ingots).
- **Items** `MetalItemVisuals` (`item_<id>` meshes, one shared material, `Facing.Camera`: baked in the mockup camera's
  frame). `BeltItemVisuals` routes them after Biology and before the molecule look, so silica and iron oxide lost their
  molecule look. Menu icons: **MobileIdleBuilder > Generate Metallurgy Item Icons** (solid framing like Biology's).
- **Materials Forge** `MaterialsForgeStructure`: octagonal furnace with a crusted pool and flue; the crucible tips toward
  the moulds over craft progress 0.72 to 0.88 (`CraftWatch`), the pour stream is moved and stretched to hang from the
  spout, each finish fills mould 0 white-hot and shifts the others down, cooling. Front (moulds, local -Z) faces the
  output port: `YawFor(dir) = (dir*90+180) % 360`.
- **Metal Harvester** `MetalDrillStructure`, structure kind `ScrewDrill` (`metal_harvester` in game_data.json): yellow
  derrick, the auger spins while harvesting and bores down with progress, lifts and flares on each ore; the hole and
  chunks glow in the seam's colour (`MetalLook.SeamGlow`, per ore field id).
- **Ore seams** `OreSeam` replaces the wire grid on `fieldType == "Ore"` fields (`FieldGenerator`): dark ground quad with
  glowing cracks (joined across cells, world space) and a hashed `seam_rock_0..2`, hidden while a building stands on
  the cell. A tap flares it (`TriggerBounce`, from `ManualFieldCollector`).
- Showroom: `Assets/Scenes/Dev/MetallurgyPreview.unity` (`MetallurgyPreviewDriver`): Play shows the forge crafting, the
  drill, all six seams, steel cooling along a belt and all 18 items (the 16 Metallurgy items plus the crew world's pig
  iron and alumina, added 2026-12-09 so transporters carry a real model; pig iron is heat-masked like steel).
- Tests: `MetallurgyLookTests`.

### Field wire-mesh (tappable resource fields)
- `Assets/Scripts/Gameplay/FieldWireMeshBuilder.cs` — line-topology grid mesh.
- `Assets/Scripts/Gameplay/FieldWireMesh.cs` — MonoBehaviour; tap bounce.
- `Assets/Scripts/Gameplay/WireBounce.cs` — pure exponential-decay envelope (reusable).
- `Assets/Shaders/FieldWireMesh.shader` — URP Unlit, `_Time`-driven noise + radial bounce.
- **"Flowing energy" concepts (in evaluation, 2026-11-29):** `FieldVisualStyle` (Vortex, Fountain, Updraft, Crackle Sea,
  Flow Lattice) replaces the wire grid when picked in the dev menu **MobileIdleBuilder > Field Style** (PlayerPrefs
  `dev.field_visual_style`, default Wire Grid so players are unaffected; "Mixed" spreads the five over the map by cell,
  "Pop All Fields" fires every pop). `FieldEnergyMeshBuilder` builds one static unit-tile mesh per style (soft ribbons +
  glow cards, per-vertex kind/phase/params) shared by all fields; `FieldEnergy.shader` (premultiplied blend, in
  `m_AlwaysIncludedShaders`) does all motion from `_FlowTime` (idle clock, sped up during a pop) and `_Pulse`/`_PulseAge`
  (pop envelope), both written by `FieldWireMesh`. The pop fires on the same `TriggerBounce()` as the wire bounce
  (manual taps). Blender mockups: `scripts/field_concepts/mockup_fields.py`. Tests: `FieldEnergyMeshBuilderTests`.

### Field-collector "field drawn to a point" structure (Organic Harvester; the Physics Harvester is an energy construct, the Metal Harvester a screw drill)
A low cone with a long concave taper to a sharp tip. Rings on the ground contract towards it, a particle condenses at
the tip as the harvest timer fills, and each harvest flares it and fires a burst from a black doorway on the cone's flat
front. Used by **any building carrying `CollectorData`** (data-driven, no hardcoded id).

- `Assets/Scripts/Gameplay/CollectorMeshBuilder.cs`: surface-of-revolution builder, called with `CollectorStructure.ConeProfile`.
  The top collapses to one shared apex vertex; the **front (+Z) is sliced flat** at `FrontFlatZ(p)`.
- `Assets/Scripts/Gameplay/ApertureMeshBuilder.cs`: `BuildArchDoor(width, height, segs)`, the black doorway on the flat front.
- `Assets/Scripts/Gameplay/CollectorStructure.cs`: builds the cone, door, particle jet, `GroundRipples` and bead, tints them
  to the field colour, and orients the front to `OutputDirectionData.Direction` (enum x 90 degrees on Y; defaults to South).
  `CollectorSystem` subtracts the interval on each deposit, so a frame-over-frame **drop** in `CollectorData.Timer` means an
  item was produced. Pulse motion is on the host transform, not the shader, so the door and particles stay on the surface.
- `Assets/Shaders/CollectorStructure.shader`: URP Unlit, shading only (body emission + tip glow by `uv.y`, `_PulseAmp` flare).
- `Assets/Scripts/Tests/CollectorMeshBuilderTests.cs`: EditMode invariants.

Wiring: `BuildingVisualizer.Refresh()` Pass 2 detects collectors via `em.HasComponent<CollectorData>(entity)`. The base colour is
the field colour (`FieldGenerator.GetFieldAt(x,y).fieldColor`), tracked per cell in `_baseColors` so tints restore to it. On
**load** a collector can be created before its field has spawned, so such cells wait in `_pendingFieldColor` until
`ResolvePendingFieldColors()` (from `Update`) applies the colour, giving up after 10s.

### Entropy-sink "sorting gate" structure (Maxwell's Demon)
The thought experiment drawn as light (2026-12-06, owner pick from `scripts/demon_concepts/mockup_demon.py`; replaced
the 2026-11-29 whirlpool): a gold gate ring on the floor at the centre, a membrane of ice light standing over it, and
two floating dishes either side, hot (orange, fast particles) and cold (blue, slow). Used by **any building carrying
`DemonTag`**.

- `Assets/Scripts/Gameplay/EntropySinkStructure.cs`, all `EnergyGlow` like the other Physics buildings. The host mesh
  is the footprint sigil + ground glow, so it keeps the hover/power tint (`_BaseColor` = `EntropySinkStructure.Ice`,
  `BuildingVisualizer.EntropySinkFoam`). Geometry is authored in cells and divided by 3 (the host is scaled to the
  footprint, one local unit spans it).
- **Feeds (belts flow in seamlessly; `SinkFeeds`, shared with the Calorimeter):** every input port a belt delivers into gets a ribbon. Checked every 0.5 s, but
  the belts are read again only when `ConveyorVisualizer.BeltsVersion` changed, or after `IdleChecks` = 10 checks (5 s) without a change (`SinkFeeds.CheckDue`):
  `FedMask` reads the belt in the feed cell and shows the feed only for a tail drawn exiting into that port
  (`FeedShows` + `ConveyorVisualizer.DrawnExit`, the rule ConveyorSystem delivers by; #814), so a belt that only runs
  past the Demon draws none. The ribbon is drawn with the belt's own material (`ConveyorVisualizer.GetFlowMaterial()`, passed
  in by BuildingVisualizer). The lattice is world-aligned, so it continues across the footprint edge; uv.y counts cells
  from the edge, so the wave packets stay in phase. Path = `FeedPath`: a cubic that leaves the edge on the belt's
  heading and meets the gate ring radially (works from all 12 edge cells, corners included); width `FeedWidth` goes
  from the belt's 0.7 to 0.25.
- **Riders (2026-12-07):** the real belt item rides the feed of the belt it came from (`ItemIntakeAnimator` via
  `TryGetFeed` / `FeedPointWorld`) at belt speed (the change in global `_BeltPhase`), shrinking to nothing at the gate;
  `ItemArrived` flashes the gate core and an orb (pool of 10) rises and fades into the hot or cold dish (alternating).
  Burns no item rode in for (hand deposits, intakes over the animator's cap) raise an orb straight from the gate
  (`MatchBurns` holds burns one frame so a carried item's burn never raises a second orb). Only the dev preview
  (`PreviewBurn`) still sends an orb down a random feed. `EntropySinkStructure.ForEntity` finds a Demon by entity.
- **Chamber gas:** 7 free particles per dish moved on the CPU by `StepGas` (random swerve, occasional knock, speed
  eased to the chamber's, bounce off the dish rim). Hot: fast, streaked along their motion; cold: slow drift.

Wiring: `BuildingVisualizer.Refresh()` Pass 2 detects sinks via `em.HasComponent<DemonTag>(entity)`. **No port
arrows:** Pass 3 skips them for the sink (the feeds show where items enter). Preview: the dev scene
`Assets/Scenes/Dev/ChemBuildingPreview.unity`, press **3** during Play (feeds shown on a corner, middle and opposite
corner). The Fusion Reactor still uses `EntropySinkTorus.shader` for its plasma.

### Belt Splitter "river meeting a rock" structure
The belt's field lattice forks around a teardrop rock with its point upstream; a 3-way uses two smaller rocks with a
channel between them. Selected by `BuildingStructureKind.BeltSplitter`. The lattice shows the flow, so Pass 3
draws no holes for it, though unconnected ports still get ground arrows.

- `Assets/Scripts/Grid/ConveyorFlowMeshBuilder.cs` `BuildFork`: each exit takes its own slice of the inbound
  edge and widens to a full belt by its exit, so branches never overlap. Overlapping full ribbons, like a merge,
  looked wrong here: the translucent ribbons doubled up and their lines crossed. Both ends match the neighbouring
  belts' width and `uv.x`.
- `Assets/Scripts/Gameplay/TeardropMeshBuilder.cs`: rock(s) as one mesh, `uv.y` = 1 at the tip and high along the crown.
- `Assets/Scripts/Gameplay/SplitterStructure.cs`: reuses the registered `CollectorStructure` shader and the belts'
  own materials (`ConveyorVisualizer.GetFlowMaterial` / `GetChannelMaterial`), so no new always-included shader. The
  tip flares when `SplitterState.NextFacing` changes. Host rotation points the tip upstream; the `River` child
  undoes it, because belt meshes are built in world directions and units.
- `Assets/Scripts/Tests/TeardropMeshBuilderTests.cs`: rock shape and fork coverage, slices, and side order.

## World sky backdrops

Each world's sky comes from `WorldTheme.backdrop` (JSON `worlds[].theme.backdrop`). `""` (or an unknown id) clears
the camera to the theme's solid `background_color`; a known id shows an animated procedural skybox from
`SpaceBackdrop.Skies`:

| backdrop | world | shader | look |
|---|---|---|---|
| `space` | Physics | `SpaceSky` | stars, nebulae, galaxies, lensing black hole, shooting stars |
| `chemistry` | Chemistry | `ChemSky` | primordial-Earth storm (chosen 2026-11-29): amber-lit cloud sea on a plane far below (the usual downward camera sees it through the 70% tiles), in-cloud lightning (hashed cells, 4-14 s periods, double flicker), magma glow through rare gaps, amber haze above the horizon |
| `biology` | Biology | `BioSky` | deep water: light shafts, caustic threads on the floor, rising bubbles (wired 2026-12-04) |
| `quarry` | Engineering | `QuarrySky` | red iron-ore pit floor (gravel, pebbles, truck ruts) under the see-through tiles, a turquoise water ring, then drawn hills and mountains under a blue sky (owner pick 2026-12-10; see below) |

To add a sky: write the shader (view direction only, `_SkyTime` for motion), add it to `Skies` and to Always Included
Shaders (`SpaceBackdropTests.EverySky_ShaderExistsAndIsAlwaysIncluded` checks), and set the world's `backdrop`. One
runtime material per id is cached; only the space sky gets meteors.

- **Wiring:** `GridRenderer.ApplyWorldTheme` calls `SpaceBackdrop.Apply(Camera.main, theme)`, which adds the
  `SpaceBackdrop` component to the camera on first use (no scene wiring), sets `RenderSettings.skybox` to the id's
  runtime material and `clearFlags = Skybox`; no or an unknown backdrop disables it and restores the solid colour.
  If the shader is missing from the build it logs a warning and falls back to the solid colour.
- **Shader:** `Assets/Shaders/SpaceSky.shader` (`MobileIdleBuilder/SpaceSky`, in Always Included Shaders), fully
  procedural from the view direction, so the sky sits at infinity: panning leaves it still, orbiting turns it.
  Layers: nebula (fbm, slow drift) + galactic band with dust lanes, three twinkling star layers (one star
  per lattice cell, faded before the cell wall), three slowly turning spiral galaxies, a black hole that
  lenses everything behind it (shadow, photon ring, swirling Doppler-beamed accretion disk, lensed far-side
  halo, polar jets), and shooting stars. Directions/colours are material properties (`_BHDir`, `_Galaxy0-2`, ...).
- **Clock + shooting stars:** `SpaceBackdrop.Update` writes `_SkyTime` and every 2.5-7 s (12% chance of a quick
  follow-up) spawns a meteor in one of two slots (`_Meteor0/1` = start dir + t0, `_Meteor0V/1V` = arc + duration),
  aimed inside the camera's current view by the pure `MakeMeteor` (unit-tested in `SpaceBackdropTests`).
- **Quarry sky (Engineering) is not at infinity:** it traces rays from `_WorldSpaceCameraPos` against the grid's
  bounds, which `GridRenderer.ApplyWorldTheme` publishes through `SpaceBackdrop.SetPit` (globals `_PitCenter` /
  `_PitHalf`, the floor reaching `PitMargin` past the grid). The land is four drawn "curtains" on rounded-rectangle
  rings at 7 / 26 / 90 / 200 units past the floor edge (rust hills, tan hills, snowy blue-violet mountains, pale far
  range): flat fills, hard lit/shadow faces on the mountains, smooth slope shading on the hills, an ink ridge line
  of constant screen width, mist at each foot. Ridge heights use whole-number waves around the ring so they wrap.
  Owner history: three 3D pit concepts (limestone / granite dusk / red iron) on 2026-12-10; the red iron floor was
  kept and the 3D terraced walls replaced by the drawn landscape. Engineering tiles are `#2a160e70` (44%) so the
  floor reads through.
- **See-through ground:** tiles use the transparent `TileMaterial`, so a theme's `tile_color` alpha (`#RRGGBBAA`)
  lets the sky show through. Physics uses `#1e2233b3`, Chemistry `#123039b3` and Biology `#17301cb3` (70%), Engineering `#2a160e70` (44%); field tiles lerp toward an opaque colour, so they
  stay a little more solid.
- **Preview:** the dev showroom (`ChemBuildingPreview`, press **4** during Play) shows the Chemistry sky behind every
  energy molecule. Without Play mode: render a temp camera with `cullingMask = 0` and the material as
  `RenderSettings.skybox` via `RenderPipeline.SubmitRenderRequest`, setting `_SkyTime` by hand.
- **Cost:** full-screen procedural noise, but it only shades pixels the map does not cover. If device frame
  time suffers, bake the static layers (nebula, band, stars) to a cubemap and keep only the moving parts live.

## Port arrows (on the ground)

`Assets/Scripts/Grid/PortGroundArrow.cs`: two flat chevrons on the tile in front of a port, gold pointing away for an output, blue
pointing in for an input, with the far chevron larger and dimmer so an input reads as a funnel and an output as a spray. Built in code
(`ChevronMeshBuilder`) with meshes shared across arrows, drawn just above the belt lattice, with a dark outline for contrast on any
tile. The placement ghost uses the same arrows.

An arrow means **"this port still needs a belt"**. `PortArrowRules.ShouldShow` mirrors `ConveyorSystem`: an output feeds a belt that
**starts** on the front tile, an input is fed by a belt that **ends** there, and a belt only passing by connects nothing, so its
arrow stays on top of it. An arrow also hides when the tile is off the grid or holds a building. `BuildingVisualizer.RefreshPortArrows`
re-evaluates after every `ConveyorVisualizer.BeltsChanged` and `Refresh`, so deleting a belt brings its arrow back.
Maxwell's Demon has no arrows (Pass 3 skips it).

## Port holes (building input/output apertures)

Buildings show their I/O as physical holes placed at their **port edges**, so item flow reads at a
glance. Two distinct shapes (the grammar):

- **Output hole** = a lit, convex emission aperture — `ApertureMeshBuilder.BuildArchDoor` (the arched
  doorway the harvester already uses), tinted bright/warm so it reads as glowing.
- **Input hole** = a recessed, concave intake mouth — `ApertureMeshBuilder.BuildIntakeMouth` (a funnel
  receding to a dark throat), tinted dark/cool so it reads as a hole items are fed INTO.

**Where a hole sits (must match the conveyor contract in `ConveyorSystem.HasMatchingPort`):**
- **Output port:** hole on the `Facing` edge, opening outward (`Facing` = the direction it ejects).
- **Input port:** hole on the edge **opposite** `Facing`, opening outward toward the belt. `Input.Facing`
  is the *travel direction of incoming items*, so a south-facing input is fed from the building's north
  edge. (When authoring `ports` in `game_data.json`, to put an intake on the **East** edge use
  `local_facing: "West"`, etc. See the `_note_ports` on `atomic_assembler`.) The Atom Generator is 2x1 since #275 (four intakes, one output); `BuildingVisualizer` centres the nucleus on the footprint and grows it 25% per extra tile, since a round body can't stretch.

**Mechanism:** `BuildingVisualizer.Refresh()` Pass 3 already iterates `PlacedPortData` per building to
draw the ground arrows; for any building carrying `BuildingVisualStyle` it also spawns a hole fixture per
port (`CreateHoleFixture`) at the resolved edge, rotated so the fixture's local +Z faces outward. The
arch-door / intake meshes and their materials are **shared singletons** built once at the cell size
(`EnsureHoleAssets`) so holes are allocation-free; they're tracked in `_spawnedPortArrows` for cleanup.

**Future polish (not yet done):** holes are tinted by a generic output-warm / input-cool scheme.
`PlacedPortData` does not carry which input *slot* (item) a port feeds, so per-item tinting (proton =
gold, neutron = grey, electron = blue, as in the drafts below) needs a port→slot mapping first.

## Selection highlight

A building tints its grid tiles teal (`GridRenderer.occupiedColor`) **only while selected**: `BuildingVisualizer.SelectBuilding` / `DeselectBuilding`, driven by `BuildingInspectorController`. `GridRenderer.RestoreCell` paints teal from its selected set, not from `GridOccupancy`, so ghosts and power previews can't bring it back. The inspector's `Hidden` event (X button, back navigation, building gone) reaches the controller through `HUDController.BuildingInspectorHidden`, so the highlight can't stick.

## Choosing a structure (data-driven, no hardcoded ids)

`BuildingSO.structureKind` (enum `BuildingStructureKind`, sourced from `structure_kind` in
`game_data.json`) declares a building's bespoke form. `BuildingPlacer` copies it onto the entity as
`BuildingVisualStyle` at placement — and therefore on **load**, which re-runs `PlaceBuilding`.
`BuildingVisualizer` Pass 2 switches on it. Collectors and entropy sinks keep being detected by their
gameplay components (`CollectorData` / `EntropySinkTag`); `structureKind` covers the producer forms.
To add a new building form: write its mesh builder + shader + MonoBehaviour, add an enum case, set
`structure_kind` in the JSON, and add a Pass 2 branch.

## Per-building structures (all implemented)

Every building now has a bespoke procedural structure (file = `Assets/Scripts/Gameplay/<Name>Structure.cs`,
selected via `structureKind`). All follow the house language (solid rounded bodies with volume; slow,
alive motion; mobile-safe unlit shaders) and — except the two non-conveyor cases — carry the port-hole
door fixtures and a flare on the production tick (DROP in `RecipeProcessData.Progress`).

- **Physics energy constructs (2026-11-29)** (`EnergyConstructStructure`, one class switching on kind; Blender mockups
  `scripts/physics_energy/mockup_physics_energy.py`): the eleven Physics buildings are no longer solid bodies but small
  collections of light in the colours of the particles they handle, on the shared `EnergyGlow` kit (see Belt item visuals).
  The host mesh is a faint footprint outline + ground glow, tinted by `_BaseColor` (PresenceReceiver), so hover / unpowered
  tints still land; `EnergyConstructStructure.SigilColor` is the base colour (`BuildingVisualizer.BaseColorFor` defers to it).
  Ports get ground arrows, never door holes (Pass 3 skips holes for these kinds). Meshes are cached statics; a few children
  move on the CPU; a finished craft / harvest pulses every part (`_Pulse`). 2-long builds are authored along X and turned 90
  degrees when the footprint runs along Z. Spallation Chamber, Fission Reactor and Harvester got their own
  `structure_kind` (enum values appended). The retired solid structures (Tesla coil, broadcast pylon, confinement housing,
  orbital nucleus, breathing nucleus, star in a bottle, lead shell, two wells) were deleted with this change.

  | building | construct | motion |
  |---|---|---|
  | Harvester (`Harvester`, collector) | the field spirals up out of the ground into one particle, in the field's colour | vortex turns, pulses climb the streams, apex breathes |
  | Nucleon Harvester | up-quark (orange) and down-quark (blue) wells arc into a lilac nucleon | wells turn opposite ways, pulses along the bridges |
  | Strong Force Combiner | R/G/B colour charges tied by twisting gluon flux tubes; quarks drawn in from both ends | spins faster and pulls tighter with craft progress |
  | Basic Generator | cyan double coil to a charged point, arcs to the ground, ground rings | ~1.5 s lightning heartbeat, bolts turn so each strike lands elsewhere |
  | Power Relay (1x2) | two amber masts, a bridging arc, broadcast rings | rings expand and fade every 3 s |
  | Atom Generator | proton/neutron nucleus, three shell rings with electrons; nucleons in one side, electrons the other | electrons orbit their rings |
  | Isotopic Manipulator | nucleus in a green field cage, neutron pulses sliding in / out along six rails | slow heavy breathing, cage turns |
  | Fusion Reactor | pink plasma ring inside blue field coils, two nuclei and a star at the heart | nuclei close in with progress, star swells and flares |
  | Spallation Chamber (`SpallationChamber`) | neutron beam into a heavy gold nucleus, impact crackle, proton breaking off | proton flies out with progress |
  | Decay Chamber (2x2) | faint field dome, unstable nucleus, bubble-chamber tracks (beta curls, alpha stubs, gamma wave) | random decay flashes (and on each craft) re-aim the tracks |
  | Fission Reactor (`FissionReactor`) | uranium core, neutron chain branching outward, Cherenkov-blue pool and vessel rings | pulses run out along the chain |

  Preview: `Assets/Scenes/Dev/ChemBuildingPreview.unity`, press **2** during Play (each
  construct runs a fake craft cycle). Building icons come from `MobileIdleBuilder/Generate Building Icons`, which turns the
  additive glow into alpha (`GlowIntoAlpha`) and frames energy constructs by their footprint.
- **Molecular Synthesizer — "bonded molecule"** (`MolecularSynthesizerStructure`, 1×1): a solid teal
  central bulb (`AtomNucleusMeshBuilder` + AtomGenerator shader) with two smaller satellite lobes fused
  to it; the cluster tumbles slowly; a bond flare on each synthesis. Central bulb on the host so it keeps
  power/hover tints.
- **Alloy Forge — "crucible pour"** (`MaterialsForgeStructure`, structure kind `MaterialsForge`, 1×1, since 2026-12-07;
  the old Materials Forge, which C3 split into six buildings, and the Alloy Forge is its successor): a baked octagonal
  furnace whose crucible tips and pours into three moulds; see "Metallurgy: Forge glow" above.
- **The crew world's other 15 buildings — Forge glow** (`CrewBuildingStructure`, kinds `HearthRoaster`..`MegaSite`,
  owner picks 2026-12-09: option B for every production building, Forge B for the Blast Furnace, one design per base
  building; concepts in `scripts/metal_items/mockup_crew_buildings.py`, baked by `bake_meshes.py` as
  `crew_<key>_body` plus at most one moving piece, `_spin` or `_slide`). Roaster = brick hearth tower with a turning
  rabble shaft; Blast Furnace = banded brick furnace, tuyeres, torpedo ladle; Rolling Mill = rod stand throwing glowing
  loops; Electrolysis Cell = hooded cell, copper bus; Fab = diffusion furnace tubes; Assembly Line = yellow gantry
  sliding a riveted frame; Clean Room = ribbed pressure dome, roof fan; Antimatter Lab = magnet ring, a violet bunch
  circling; plus Truck Dock (no baked truck: `CrewAgentRenderer` draws the real ones), Coal Power Plant, Research Lab,
  Crew Quarters, Storage Pile, Power Pole and Megastructure Site. Production buildings follow their craft (glow 1
  working, 0.4 stopped, a flare per craft); a construction site rises out of the ground as it is built. Glass and haze
  are left out of the bake (vertex colours cannot show through them). No Engineering building uses the placeholder cube
  (`CrewLookTests`).
- **Crew power lines — "service pole"** (`Crew/CrewPowerLines.cs`, owner pick 2026-12-10, concept B of
  `scripts/metal_items/mockup_power_lines.py`; A was a roof mast): code-built, drawn instanced with `CrewInstanced`. The
  Coal Power Plant carries a main H-frame (two iron poles, yellow double crossarm, three transformer drums with arc-blue
  tips while it makes power) at its front-right corner, 1.5 cells tall; every building that draws power has a 0.9-cell
  iron service pole with a yellow arm, green insulators and a meter box at its back-right corner, the meter lamp warm
  while its network makes power, dark otherwise. Sagging wires (pooled `LineRenderer`s, Sprites/Default) run from the
  nearest covering node to each building and node to node back to the plant; live wires carry arc-blue beads toward the
  building. A building out of range keeps its pole and gets no wire. The Power Pole building keeps its baked look and
  takes wires at its crossarm.
- **Metal Harvester — "screw drill"** (`MetalDrillStructure`, kind `ScrewDrill`, since 2026-12-07): see "Metallurgy:
  Forge glow" above. (The Organic Harvester keeps the field-collector cone.)
- **Component Fabricator — "precision core"** (`ComponentFabricatorStructure`, 1×1; the building was retired in C11c and split into the Assembly Line, Clean Room and Antimatter Lab, which have their own Forge glow looks, so this look is currently unused): a sleek
  tall violet rounded body crowned by a slowly rotating halo ring (`TorusMeshBuilder`); a charging glow
  builds with progress, then a crystalline component assembles at the apex and rises with the strongest
  flare of the chain.

- **Spring — "rock pool"** (`SpringStructure`, 1×1, Chemistry, no arrows or holes): a ring of rough low-poly stones (the
  host mesh, so it keeps hover/selection tints) around a pool of water welling up, open on the output side where a spill lip
  runs to the cell edge; a small dome of water bobs in the middle. Pool, spill and dome use the channels' water material, with
  uv.y as the distance from the centre, so the light ripples move outward. Concepts (A rock pool, B wellhead, C geyser,
  D crystal) were built in Blender 2026-11-22; the player chose A.
- **Stream joins (2026-11-29)**: a Spring's spill flares to exactly the channel's width (`WaterWidthFrac`) at the cell edge; a Spring or Storage output pouring into a stream tile that already has a way in is drawn as a junction arm (`ConveyorVisualizer.CollectSourceSides`); every ribbon's end cross-sections use the exact travel direction, so bends meet the next tile along the edge (they used to tilt a few degrees, leaving a wedge gap); and `StreamWater` is fully opaque (`_Alpha` 1), since at 0.95 the bright gaps between grid tiles showed through where water pieces meet.
- **Belts beside a building (2026-12-04)**: a belt running past a building's output takes its items (#206), so its tile is drawn as a junction with an arm reaching the building (`ConveyorVisualizer.TakesFromBuildingsAlongside`, the same rule as `ConveyorSystem`'s merge cells). A belt's first and last tiles, and belt splits, get no such arm.
- **Chemistry art direction (2026-11-29, replaced by the crystals below on 2026-12-04; the game no longer builds the Calorimeter,
  real-equipment and cycle models described here, but their code is still in the project)**: Chemistry is macroscopic, so its buildings are **real equipment** (steel, brass,
  copper, glass, ceramic) and the energy of each process is drawn in the field-skin language (`FieldEnergy` shader).
  Concepts: `scripts/calorimeter_concepts/` and `scripts/chem_buildings/` (renders gitignored). `FieldEnergyAccent`
  (in `ChemEquipmentStructure.cs`) puts a shared field-concept mesh (`FieldEnergyMeshBuilder.GetShared`) on a building
  under its own material, with its own flow clock and pop.
- **Calorimeter — "furnace stack"** (`CalorimeterStructure`, 2x2 placed sink, `structure_kind` Calorimeter): iron firebox on a
  brick course, grated coal mouth facing the camera, east-side pressure gauge, chimney with brass bands; a chimney plume
  (`FieldEnergyMeshBuilder.BuildChimneyVortex`, Vortex style, t = 0 at the outer tip so light leaves the chimney). Reacts to
  `SinkActivity.Burned` (added to every placed sink by `BuildingPlacer`, counted by `EntropySinkSystem`): burn rate -> heat
  (`HeatFromRate`) drives vortex speed/brightness, coal glow and the needle; each burn flares. Concepts A bomb calorimeter,
  C steam engine, D dial drum are kept as future unlockable skins.
- **Real-equipment buildings** (`ChemEquipmentStructure`, one class switching on kind; host = main body for tints): **ReactionFlask**
  (Molecular Synthesizer, Chemistry only; Biology keeps `MolecularSynthesizer`) flask on a ring stand with two gas lines,
  teal Vortex inside; **Extractor** (`element_harvester`, a collector: the visualizer checks equipment before collectors, the
  body keeps its colour and only the sparks take the field colour) yellow derrick, turning gearbox, drill bobbing with the
  harvest, Fountain sparks at the bit; **Electrolyzer** Hofmann apparatus, gas columns fill with the craft (H2 twice O2,
  `ElectrolysisFill`), bubbles, teal Fountain at the electrodes; **Combustor** red burner, blue porthole flame, Updraft off the
  flue; **Sabatier Reactor** horizontal copper vessel, coolant coils lit in a running wave, methane Updraft at the outlet.
  Glass uses `RenderingMaterials.Transparent`; every flat part falls back to the structure shader when the URP materials are
  missing (editor icon renderer), so nothing renders magenta. `BuildingIconRenderer` builds these and the Calorimeter.
- **Chemistry cycle placeholders** (`ChemCycleStructure`, `CollectorStructure` shader): **Storage** a domed holding tank with a
  turning status ring, green while its loop runs a complete cycle on its list, amber otherwise; **Photobioreactor** a low base
  with three green algae tubes that brighten with craft progress. Real-equipment concepts for both (Horton sphere, tubular
  rack) plus the Compound Synthesizer (acid kettle), Catalytic Reactor (packed column) and Organic Synthesizer (distillation
  rig) are on the `scripts/chem_buildings/` sheet, not built yet.
- **Channels (stream worlds)**: `MobileIdleBuilder/StreamWater` (concept F2, always included in GraphicsSettings) on the
  belt ribbon: a static world-space pebble bed under clear water, deeper in the middle, with soft caustics laid along the
  ribbon (uv.y, repeating a whole number of times per cell) that scroll with `_BeltPhase`, so the light moves with the items
  and bends never shear it. `ConveyorVisualizer.GetStreamMaterial` falls back to the blue-recoloured lattice if the shader is
  missing. Fallback look if F2 doesn't work out: concept F1 (rippled current, foam streaks along the flow).
- **Chemistry crystals (2026-12-04, all 12 Chemistry buildings)**: each building is a different growing
  mineral doing its own reaction (`CrystalStructure`, one class switching on kind). Approved mockups:
  `scripts/chem_matter/mockup_chem_crystal.py`. On a real building the crystal shows what its recipe makes (`RecipeOutputSlot`),
  Storage fills with light as its loop fills (ring green while the loop runs a complete cycle, amber otherwise) and the
  Calorimeter heats up with its burn rate. Streams run on into the Calorimeter's fire (#907): `SinkFeeds` with the streams'
  water, ending under the fire ring, and the dark crystals standing in that water are left out of the mesh
  (`PartForStreams`), closing again when the stream goes. Crystals get ground arrows, no port holes. `CrystalMeshBuilder` makes
  the meshes in code and the `Crystal` shader (always included) lights and moves them: light climbs with craft progress, and
  highlights take the stone's own colour (white turns grey on dark stone). `CraftWatch` reads the craft for both this and Biology.
  Preview: `Assets/Scenes/Dev/ChemBuildingPreview.unity`, then Play (1 crystals, 2 Physics, 3 Demon, 4 molecules; same
  `Showroom` camera as the Biology scene).
- **Biology art direction (2026-12-04)**: Biology's buildings are **soft, wet living things that show what they make**
  (`BioOrganismStructure`, one class switching on kind): **Anemone** (Organic Harvester), **Ribosome** (Biosynthesizer),
  **LivingCell** (Cell Assembler), **TissueMound** (Tissue Culture), **LifeEgg** (Bioreactor). Approved mockups:
  `scripts/bio_buildings/mockup_bio_buildings.py`. In the game since 2026-12-04; they follow the real craft, and the Anemone takes its pool's colour.
  Meshes are baked to `Resources/BioBodies.bytes` (loaded by `BioBodies`); after changing a shape in
  `scripts/bio_buildings/build_meshes.py` run `uv run --with numpy python scripts/bio_buildings/build_meshes.py`.
  The `SoftBody` shader (always included) draws tissue, clear skins and contact shadows and does the swaying, gulping and
  wobbling. Clear skins are drawn depth first (queue 3140), then colour (3150), so a skin never shows its own far side.
  Preview: `MobileIdleBuilder/Dev/Biology Building Preview Scene`, then Play (drag turns, scroll zooms, click a building for
  a closer look, Space rests them).
- **Biology items (2026-12-06, schedule c10)**: the 19 products (Protein to Early Humans) are small soft, wet living
  things in the buildings' look (concept A of three; the owner asked for organic movement). Shapes, facing and motion are
  defined once in `scripts/bio_items/items.py`; `build_meshes.py` bakes them into `BioBodies.bytes` (`item_<id>`, plus
  `item_<id>_skin` for a clear skin) and writes `Resources/BioItems.json` (facing, motion, skin colours, glows).
  `BioItemVisuals` builds them and `BeltItemVisuals` routes those ids there. Animals (worm, bacterium, fish, frog,
  turtle, mammal) face `AlongBelt`, head first, also when flying between buildings (`FeedingVisualizer` keeps each
  flight's facing); the rest face the camera. Motion is all in `SoftBody`: item-only properties `_Spin`, `_Breathe`,
  `_Beat`/`_BeatSpeed` (the heart's lub-dub), `_SwayShape` (sway weighted per axis), `_RippleScale` (2.6, a tighter wobble)
  and `_Roam` + a per-copy `_Seed` (property block): the building clock hashes the tile, which would jump on a moving
  item. Gotcha: `_Bands` swells every part at s=0, so only strand-only items (DNA) use it. `scripts/bio_items/motion.py`
  is a numpy copy of the shader's vertex motion for the Blender review (`mockup_bio_items.py`, GIFs via `make_gif.py`):
  keep it in step with `SoftBody.shader`. Menu icons: **MobileIdleBuilder/Generate Biology Item Icons** (solid, rest
  pose, framed to the model; animals seen from the game camera's height), then Import Game Data. 840 to 4,500 triangles
  each. Review page: https://claude.ai/artifact/BgZ35FCDJQyVreBuXirxA5.
- **Maxwell's Demon in Biology = Phagocyte (2026-12-06)**: in a living world `BuildingVisualizer` draws the Demon as a
  giant clear cell (`BioOrganismStructure.InitializeSink`, kind `Phagocyte`, never in data) that engulfs the spare items:
  pad with seven swaying feet, nucleus, mitochondria and four item-coloured vacuoles under a clear wall. Each item the sink
  takes (`SinkActivity.Burned`) gives a soft squash/flash and swells the next vacuole. Concepts (A Phagocyte, B Reef
  Heart, C Tree of Life): `scripts/bio_demon_concepts/mockup_bio_center.py`. Its `phago_*` meshes are in **footprint
  units** (1 = the whole footprint) and the host is scaled by the footprint, unlike the per-cell organisms. Gotchas: no
  `_Gulp` on a body merged from many parts (the joins spike); clear sacs inside a clear skin use queues 3120/3130 so the
  wall's depth pass (3140) doesn't hide them. The Demon is one fixture across worlds, so `WorldRules.Apply` redraws it
  when the living-world flag changes (the visual is otherwise built once). Physics keeps its own Demon look.

`RoundedBoxMeshBuilder` (superellipsoid dome) is the reusable form for footprint-filling solid bodies;
`CollectorMeshBuilder` (with FrontFlattenFrac=1) gives round spindles; `AtomNucleusMeshBuilder` gives the
nucleus bulb; `RevolveMeshBuilder` turns any profile into a revolved part, or makes a flat sector. Pick/compose
these for any future building rather than adding one-off builders. `StructureParts` adds child parts (no colliders,
shadows or probes) and owns their meshes and materials; its `Shaded` material makes a sphere primitive read as lit from
above using an already registered shader. `GroundRipples` draws travelling rings on the ground.

## Placement power-radius preview

While a power building (generator or relay) is being positioned, the influence radius is shown as a flat
circular **ring** on the ground plus **lighting up the placed buildings inside it** (reverting those
outside) live as the ghost moves — replacing the old square blue tile wash. Two pieces:
- `Assets/Scripts/Grid/PlacementRadiusIndicator.cs` — a looped `LineRenderer` circle laid flat in XZ,
  created at runtime by `BuildingPlacementController` (no scene wiring, like the ghost arrow). `Show`/`Hide`.
- `BuildingVisualizer.HighlightBuildingsInRange` / `ClearRangeHighlight` — tint the in-range cubes'
  `PresenceReceiver` to a teal-green preview colour (reusing the `SetHover`/`RefreshPowerTint` colour path)
  and restore on placement/cancel. `RefreshPowerTint` stands down while the preview is active.
The set of lit buildings uses the shared `PowerCoverageMath.FootprintWithinRadius` (a building lights up
if any part of its footprint square overlaps the circular power area), so it equals what `PowerGridSystem`
will actually power and matches the drawn ring. `GridRenderer.ShowPowerCoverage` (the tile wash, still used
by the building inspector when a placed generator is selected) also routes through the same helper.
