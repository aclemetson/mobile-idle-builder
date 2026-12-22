# Feature: Seasons (live events with a free and a premium track)

Issue #642. Launch schedule: l4a (this design, pulled forward to 2026-12-22), l4b (first season, free track only, in
the closed beta), l4 (premium pass, open beta), g21 (12-week live-ops calendar), g32 (pass price). Status: **design
agreed 2026-12-22** (owner decisions at the bottom); build starts with phase 2.

## Goal

Something time-limited in every session, all game long, that can be designed and launched **without a new build**.
Players finish tasks for **season points**; points move them along a **reward track**. Everyone has the free track; the
**premium pass** (bought once per season) adds a second, richer row of rewards on the same track.

What it fixes: the content runway (g20) still has quiet stretches, and every player sees them at different times. A
season gives every player, at any point in the game, a goal this week and a reason to come back tomorrow. The
milestone lines (g20) cover each player's own progress walls; seasons cover the calendar.

## The full-game picture

| Phase | Seasons | Pass | Environments on |
|---|---|---|---|
| Closed beta (from 2027-01-19) | Season 0: free track only | off | development, qa |
| Open beta (2027-02-22) | Seasons run back to back | on, test price (g32 experiments) | development, qa, production for beta testers |
| Content lock (2027-03-26) | Every task type, reward kind and cosmetic kind must be in the build by now | | |
| Soft launch, global (04-05, 05-27) | 12-week calendar (6 seasons) written ahead (g21); after that, seasons authored a month ahead | on | all |

**After content lock nothing about seasons needs a build.** A new season is data: its dates, tasks, points, track and
rewards. The only things that need a build are new task types, new reward kinds and new cosmetic art, so the build
before content lock has to carry enough of each for a year (see Cosmetics).

## Structure

```
Season (2 weeks)
 ├─ Theme: a world or a science topic, its look (colour, banner, cosmetics)
 ├─ Chapters: one per week (2), each with its own tasks; chapter 1 stays open until the season ends
 │   └─ Tasks: each with up to 3 stages (like the milestone lines), every stage pays points
 ├─ Daily tasks: 3 a day, small, reset at 00:00 UTC
 └─ Track: 20 tiers, a fixed number of points each
     ├─ Free row: a reward on most tiers
     └─ Premium row: a reward on every tier (pass owners)
```

- **Dates** are UTC and come from the server clock only (`ServerClock` on the client, Cloud Code's clock on the
  server), like tournaments and achievements. A season starts Monday 00:00 UTC so its weeks line up with the weekly
  achievements; the tournament's Friday window falls inside every week.
- **Points** are tuned so an engaged player (90 active minutes a day, the runway model) finishes the free track with a
  few days to spare, and a casual player (30 minutes) gets about two thirds of the way. Daily tasks give about 40% of
  the points, chapters 50%, a season-long task 10%.

## Tasks

A task is a template plus a target. The templates reuse the achievement triggers (`AchievementService.Notify*`), so
most counting already exists:

| Template | Counts | Exists today |
|---|---|---|
| Make N of an item (or any item of a world or tier) | `CraftItem` | yes |
| Place N buildings (of a kind) | `PlaceBuilding` | yes |
| Finish N research | `CompleteResearch` | yes |
| Prestige N times | `Prestige` | yes |
| Spend N entropy (scaled to the last run) | `SpendEntropy` + `lastRunShare` | yes |
| Log in on N days | `Login` | yes |
| Watch N rewarded ads | ad grant | new hook (in `AdService.GrantReward`) |
| Join the weekly tournament; finish in the top X | tournament join / claim | new hook |
| Deliver a world-task stage | `WorldTasks` | new hook |
| Claim N milestone stages | achievement claim | new hook |
| Play N active minutes | session time | new hook |

**Fair at every point in the game.** Players in the same season can be on day 3 or day 300. Two ways keep a task fair:

1. **Scaled targets**: "spend 10% of your last run's entropy", "make items from your newest world".
2. **Bands**: a task has one target per progress band (Physics, Chemistry, Biology, Engineering, post-Dyson). The
   server fixes the player's band when they first open the season, so it can't be gamed by staying low.

Every season mixes both. A task can never ask for something the player cannot reach: a band only gets tasks for worlds
it has open.

## Rewards

| Kind | What | Free row | Premium row | Exists today |
|---|---|---|---|---|
| Crystals | ◆ | small amounts | more | yes (server-paid) |
| Boosts | a timed speed burst or idle boost, used when the player chooses | yes | yes | shop boosts exist; "stored boost" is new |
| Entropy pack | a lump of entropy scaled to the last run | yes | yes | shop formula exists |
| Prestige currency | ✦ | small | more | yes |
| Item stars | +1 star on an item (tournament reward) | yes | yes | yes |
| Cosmetics | season looks, see below | basic | the season's set | **new system** |
| Permanent upgrade (relic) | a small bonus that lasts all game, capped per kind | one per season, late | one per season | new |
| Titles and badges | shown next to the nickname on tournament boards | yes | premium-only variants | new, small |

**Season relics (the permanent upgrades).** Two relics per season, one on each row (owner, 2026-12-22): a small
permanent bonus with a theme (for example +2% craft speed in Chemistry), the free one late on the track so it rewards
playing. Relics stack, but **every bonus kind has a lifetime cap** (for example +25% for a craft-speed kind), because
26 seasons a year make about 52 relics; a relic of a kind already at its cap pays crystals instead. Payers reach the
caps about twice as fast; the caps are what keeps tournaments fair in the long run. Relics are an input to the
prestige plan model, like the shop tracks, and `seasons.py --check` refuses a season that would pass a cap early.

**Prestige currency** on the premium row is capped per season (owner, 2026-12-22), set against the crystal shop's ✦
prices.

**Unclaimed rewards** earned before a season ends are delivered automatically at the next login, with a "season
results" card. Unfinished tasks just expire. Missing a reward you earned feels unfair; missing a task you didn't do
doesn't.

## Cosmetics

`CosmeticSO` exists as data but nothing applies a cosmetic yet. A small system has to land before content lock:

- **Kinds that need no new art after content lock (data only):** colour palettes for buildings, belts and items;
  colour variants of the five field energy skins; HUD accent colours; title and badge text with a colour. A new
  season can ship a new set of these as data.
- **Kinds that need art in the build:** banner images, building skins, particle effects. Ship a year's worth in the
  last build before content lock (themed sets, switched on by season data); after that, new art waits for a store
  release, or for asset bundles over Cloud Content Delivery (post-launch).
- **Equip screen:** Settings > Looks, one slot per kind, "default" always available.

## Premium pass

- One purchase per season, through the existing IAP code. **One consumable store product** (`season_pass`) that the
  server turns into "pass owned for the current season", so a new season never needs a new store product. Google
  Play receipts are checked in Cloud Code like crystal packs; App Store paid unverified and deduplicated until the
  App Store Server API checks land (same as crystals today).
- Buying late unlocks every premium reward already passed on the track, straight away.
- Price: **$4.99** to start in the open beta (owner, 2026-12-22); a store setting, tested in the payer experiments (g32).
- QA and closed beta use the existing `iap.mode` (simulated budget), so testers can "buy" it without paying.

## Server (Cloud Code, the `PveModule` pattern)

The client counts task progress (as achievements do); the **server keeps points and pays rewards**, so the save can't
be edited for rewards.

| Store | Key | Contents |
|---|---|---|
| Custom item `season_<id>` (per environment) | `def` | the season definition: dates, theme, chapters, tasks with band targets, track tiers, rewards |
| Custom item `season_settings` (per environment) | `settings` | the server-side gates (below) |
| Player protected data | `season_<id>` | band, points, completed task stages, claimed tiers, pass owned, delivered at end |

| Function | Does |
|---|---|
| `season_status` | server now, the active season's definition and the player's state; fixes the band on first call |
| `season_progress` | the client reports task progress; the server checks it is plausible (no stage before its start, a rate ceiling per template, the dev console flag as for tournaments) and adds the points |
| `season_claim` | pays a tier's reward (crystals into the ledger, the rest returned for the client to apply, as `pve_claim`) |
| `season_pass` | redeems a `season_pass` purchase for the current season |
| `season_settle` | the Scheduler at season end (every second Monday 00:00 UTC): works out unclaimed rewards for delivery at next login |

Season definitions live in the repo (`live-ops/seasons/<id>.json`), are checked by a script (`scripts/seasons.py
--check`: every task template exists, every reward kind exists, points add up to the target pace, every band can reach
every task) and are published to an environment by a workflow with a dry-run option, like the live-ops data packs.

## Remote Config gates (per environment, owner requirement)

Client flags (`FeatureFlags`, read at launch like the others):

| Key | Type | Default | Gates |
|---|---|---|---|
| `season.enabled` | bool | `false` | The whole feature: HUD entry, screen, task counting, notifications |
| `season.pass_enabled` | bool | `false` | The premium row and the buy card; off shows the free row only |
| `season.id` | string | `""` | The season to show; empty = the server's active season for this environment |
| `season.reward_kinds` | string | `crystals,boosts,entropy,stars` | Reward kinds the client applies; others show "coming soon" |
| `season.min_app_version` | string | `""` | Builds older than this hide the feature (a season using a new task type) |

The server enforces the same gates from `season_settings` (enabled, pass enabled, allowed reward kinds, which season
is live, the dev bracket for testers), so a client with stale flags cannot claim what the environment has switched
off. Each environment (development, qa, production) has its own Remote Config values and its own `season_settings`,
so a season can run in qa for testers while production stays off.

## Client

- **HUD:** a season button with the time left and a dot when a reward or task is ready (the drawer style the
  tournament button uses).
- **Season screen:** a tab bar of Track, Tasks and Pass.
  - **Track:** a horizontal scroll of 20 tiers, the free row and the premium row, with claim buttons.
  - **Tasks:** this week's chapter on top, then the earlier chapters and the daily tasks.
  - **Pass:** what it adds, and the buy button.
- **Notifications:** season start, the last day, a reward waiting. Each one has a switch in the notification settings.
- **Results card** at the first login after a season ends.
- **Analytics (studio-only events):**
  - `season_task` (template, stage, band)
  - `season_tier` (tier, track)
  - `season_pass` (bought, price)
  - `season_end` (tier reached, pass)
- **The KPIs tab gets three tiles:** pass conversion, the share of players finishing the free track, and points per
  daily player.

## Phases

| Phase | When | What |
|---|---|---|
| 1. Design | now (l4a, was Jan 5-9) | this doc, the owner's decisions |
| 2. Server + data | Jan 5-16, around p6 | season definition schema and `seasons.py`, Cloud Code functions with tests, `season_settings`, flags |
| 3. Client, free track | Jan 19-30 (l4b) | HUD entry, screen, task counting and the new hooks, claims, results card, analytics |
| 4. Season 0 in the closed beta | from about Feb 2, 2 weeks | free track only, qa + development; read the KPIs and tester notes |
| 5. Pass + cosmetics | Feb 15 - Mar 5 (l4) | `season_pass` product on both stores, cosmetic system and equip screen, relics |
| 6. Calendar | before Mar 26 (g21) | the first 6 seasons (12 weeks) of themes, art sets for about a year in the last build before content lock |

## Decisions (owner, 2026-12-22)

| Question | Decision |
|---|---|
| Season length | **2 weeks** (g21's pass every 2 weeks); 2 weekly chapters, 20 tiers |
| Relics | **Both rows**: one free (late on the track), one premium; every bonus kind has a lifetime cap |
| Prestige currency on the premium row | **Yes, capped per season** |
| Pass price to start | **$4.99** in the open beta, tested in g32 |
| Gates | Every part switchable per environment in Remote Config, and enforced by the server |

Twice the seasons means twice the authoring: `seasons.py` should generate most of a season from a theme (world,
item set, relic kinds) so writing one is a short review, not a day of work.
