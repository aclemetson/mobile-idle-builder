# Store Listing — Quantum Foundry

Source of truth for the store text and graphics. Edit here first, then paste into the consoles, so the
listing has history. Privacy and Data safety answers live in `docs/runbooks/store-privacy-declarations.md`.

## When to review this file

Every PR **into `develop`** (the release -> develop promotion) runs the "Store listing" check in
`.github/pull_request_template.md`. Update this file, and then the consoles, when the release:

- adds or removes a headline feature, world, mode or currency named in the descriptions
- changes what is free vs paid, ads, or the ad-free offer
- changes the app name, icon or the look of the screens in the screenshots
- adds an SDK or data type (also update the privacy declarations and `docs/privacy-policy.html`)
- adds a language to the game (add a store translation for it)

## Google Play — Main store listing

### App name (29/30)
```
Quantum Foundry: Idle Factory
```

### Short description (78/80)
```
Build matter itself: an idle factory from quarks to atoms, molecules and life.
```
Alternative (80/80): `Idle physics factory: build atoms from quarks, then molecules and a Dyson Sphere`

### Full description (about 2,000/4,000)
```
Start with a handful of quarks and electrons. End with a Dyson Sphere.

Quantum Foundry is an idle factory game where you build matter itself. Harvest particles from glowing quantum fields, lay belts, and wire up machines that turn quarks into protons and neutrons, fuse them into atoms, and bond atoms into molecules. Every building shows the physics it performs, so your factory is a working picture of how the universe is put together.

BUILD A FACTORY OUT OF PHYSICS
- Place harvesters on quantum fields and route belts of particles between machines
- Split, filter and power your production lines
- Watch fusion, decay chains and chemical reactions happen on the belts

DISCOVER THE PERIODIC TABLE
- Research your way from hydrogen to heavier elements, then on to molecules
- Unlock five worlds: Particle Physics, Chemistry, Biology, Metallurgy and Engineering, each with its own maps and rules
- Real science drives the tech tree. Learn how atoms are made just by playing

IDLE AND OFFLINE PROGRESS
- Your factory keeps producing while the app is closed
- Come back to collect, upgrade and expand
- Hire managers and upgrade them to boost your buildings

PRESTIGE AND THE ENDGAME
- Reset a run for permanent upgrades that make every next run faster
- Build the Dyson Sphere, a megastructure that powers your whole empire

COMPETE EVERY WEEK
- Join weekly tournament leagues and race other players' factories
- Climb the leagues, earn Strings and spend them on upgrades, name colours, titles and belt themes

ALWAYS SOMETHING TO DO
- Daily challenges, a login calendar and achievements
- The Cyclotron Kick minigame: time your taps as a particle crosses the accelerator gap for a big entropy boost
- A guided tutorial takes you from your first quark to your first Carbon atom

Your progress is saved to the cloud, so you can pick up on a new device. Ads are optional: watch one only when you want its reward.

Quantum Foundry is in active development. Tell us what you think with Send Feedback in the game's settings, or join the community on Discord: https://discord.gg/aVt8Z9ntkC
```

Check before each release: the tournament Strings shop line needs the build that ships it (in
`docs/whats-new.md` as of 2026-11-25); the five-world list (from the 5-world restructure on
`integration/2026-11-23`) must be in the build the listing describes.

### Category and tags (Store settings)
- Category: **Simulation**
- Tags (up to 5, from Google's list; pick the closest names): Idle, Tycoon/Management,
  Building/Factory/Automation, Science (or Educational), Offline/Casual

### Graphics
| Asset | Spec | File |
|---|---|---|
| App icon | 512x512 PNG | press kit `https://clemteksoftworks.com/assets/games/quantum-foundry/icon-512.png` (made by `scripts/store/feature_graphic.py` from `Assets/Art/Icons/quantum_foundry_icon_1024.png`) |
| Feature graphic | 1024x500 PNG, no alpha | press kit `https://clemteksoftworks.com/assets/games/quantum-foundry/feature-graphic.png` |
| Phone screenshots | 2-8, 9:16, >= 1080 px short side | press kit `https://clemteksoftworks.com/assets/games/quantum-foundry/01-factory.png` .. `03-worlds.png` |

Store and marketing images are not in this repo (owner rule 2026-12-06: media outside `Assets/` stays local).
`scripts/store/` writes them to `docs/store/` on your machine (ignored by git); publish them to the studio site's
press kit (`clemteksoftworks-site/assets/games/quantum-foundry/`), which is where the listing workflow fetches them.
| Tablet screenshots | optional (7" and 10") | not yet |

The app icon (2026-12-05) is three quarks in red, green and blue colour charge spiralling into a white,
colour-neutral proton, drawn in the game's energy look. It is rendered in Blender by
`scripts/app_icon/mockup_icons.py` (`export_final`), which writes the 1024 icon, the Android adaptive layers and
the bare backdrop to `scripts/app_icon/renders/final/` (gitignored); `compose_sheet.py` checks it at 96/48/28 px
and in circle and squircle masks. Copy the renders over the `Assets/Art/Icons/quantum_foundry_icon_*` files.

Regenerate the 512 icon and feature graphic with
`python scripts/store/feature_graphic.py --icon scripts/app_icon/renders/final/icon_1024.png` (Pillow; Inter
font from the Unity Editor install). Then put them on the Play listing with the **Play Store Listing Graphics**
workflow (`gh workflow run "Play Store Listing Graphics" -f dry_run=false`, after the change reaches main;
needs the service account's "Manage store presence" permission). The App Store icon comes from the build.

Screenshots so far (Editor, 1080x2340 captures cropped to 1080x1920 because Play rejects ratios over 2:1):
`01-factory.png` (first_helium fixture, camera FOV 75), `02-research.png` (list view; the tree view is too
cramped in portrait), `03-worlds.png` (all five worlds). Still wanted: a busy late-game factory in
Chemistry or Metallurgy, and the tournament board with real names. The fixtures are early-game and
`block load` stages start on empty maps, so these need a real late save (device) or a hand-built layout.
Back up the Editor save before capturing: Play mode overwrites the cloud save on stop.

### Translations
English (en-US) is the default language; other languages use Play Console's machine translation
(**Grow users -> Translations**, or **Main store listing -> Manage translations**). Machine translations are
not reviewed by a person, so re-run them after every English change and spot-check the big languages.
"Import translations" is for uploading translations you already have; it does not translate.

## App Store Connect

Apple rejects listings that mention other platforms, beta status or competitor names, so keep those out of the
App Store text (the TestFlight text may say "test build").

### TestFlight (external testers)

"What to Test" is filled in by CI for each build (`scripts/ios/testflight_distribute.py`).

Beta App Description:
```
Quantum Foundry is an idle factory game where you build matter itself: harvest quarks, make protons and neutrons, fuse them into atoms, then move on to molecules and life.

This is a test build. Your progress is kept separate from the released game and may be reset. We most want to hear about bugs, confusing moments, and places where progress feels too slow or too fast. To report a bug, open Settings > Support > Report a bug, or send feedback through TestFlight.
```

Review notes (Beta App Review, and App Review at launch):
```
No account is needed. On first launch, choose "Play as guest".

A tutorial starts automatically and shows the core loop: harvest particles, connect machines with belts, and make new items. Later worlds (Chemistry, Biology, Metallurgy, Engineering) unlock through long-term progress.

Ads are optional rewarded videos. In-app purchases are optional.
To delete an account: Settings > Delete account.
```

- Feedback email: support@clemteksoftworks.com
- Privacy Policy URL: https://clemteksoftworks.com/privacy/
- Sign-in required: no

### App Store listing

- Name (29/30): `Quantum Foundry: Idle Factory`
- Subtitle (23/30): `Build atoms from quarks`
- Keywords (99/100, no words already in the name or subtitle): `physics,science,particle,tycoon,incremental,automation,conveyor,chemistry,offline,element,simulator`
- Primary category: Games (Simulation, Strategy)
- Support URL: https://clemteksoftworks.com/quantum-foundry/ (lists support@clemteksoftworks.com). Privacy Policy URL: https://clemteksoftworks.com/privacy/

Promotional text (142/170):
```
Start with a handful of quarks. Build protons, atoms, molecules and life in an idle factory where every machine shows the physics it performs.
```

Description (1314/4,000):
```
Start with a handful of quarks and electrons. End with a Dyson Sphere.

Quantum Foundry is an idle factory game where you build matter itself. Harvest particles from glowing quantum fields, lay belts, and run machines that turn quarks into protons and neutrons, then fuse them into atoms.

BUILD A FACTORY OUT OF PHYSICS
- Place harvesters on quantum fields and route particles between machines
- Split, filter and power your production lines
- Watch each building perform the physics it is named for

GO FROM PARTICLES TO LIFE
- Research your way from hydrogen to heavier elements
- Bond atoms into molecules in Chemistry
- Evolve life in Biology, from the first bacterium to early humans
- Carry on to Metallurgy and Engineering

PROGRESS WHILE YOU ARE AWAY
- Your factory keeps producing while the app is closed
- Hire managers and upgrade them to boost your buildings
- Prestige for permanent upgrades that make every next run faster

COMPETE IN TOURNAMENTS
- Join league tournaments and race other players' factories

PLAY YOUR WAY
- A guided tutorial takes you from your first quark to your first Carbon atom
- Play as a guest, or sign in to carry your progress to a new device
- Ads are optional: watch one only when you want its reward

Quantum Foundry is free to play and offers optional in-app purchases.
```

Before submitting: drop the tournaments section if `pve.enabled` is off in production (the game then shows
"Coming Soon" there).
