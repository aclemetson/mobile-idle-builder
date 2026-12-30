# Feature: Seasons (live events with a free and a premium track)

Issue #642. Launch schedule: l4a (this design, pulled forward to 2026-12-22), l4b (first season, free track only, in
the closed beta), l4 (premium pass, open beta), g21 (12-week live-ops calendar), g32 (pass price). Status: **design
agreed 2026-12-22** (owner decisions at the bottom). **Version 1 built 2026-12-22** (owner: build a first version to
test now): free track, behind `season.enabled`; see "Version 1" below. **Phase 2 built 2026-12-23**: the server keeps points
and claims (`SeasonStatus` / `SeasonReport` / `SeasonClaim`), with bands and the results card; see "Server points and
claims". Next: Season 1 in the closed beta (l4b), then the pass (l4).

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
| Custom item `season_<id>` (per environment) | `def` | the season definition: dates, theme, chapters, tasks with band targets, track tiers, rewards. Written with Remote Config `season.def` by the **Publish Season** workflow from `live-ops/seasons/<id>.json` (live-ops/README.md) |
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

## Version 1 (built 2026-12-22, free track, client-side)

What exists, so testers can play Season 0 before the server work:

| Part | Where |
|---|---|
| Definition (dates, 20 tiers, weekly and season tasks, daily pool) | `SeasonDefinition` (JSON), `Assets/Resources/Seasons/season_0.json`; Remote Config `season.def` (whole JSON) wins over the build's copy, `season.id` picks another build file |
| Rules: dates, weeks, the 3 dailies of a UTC day, counting, tiers, claims, validation | `SeasonRules` (pure, `SeasonRulesTests`) |
| Counting | `SeasonService` listens to `AchievementService.Triggered`, so tasks count exactly what achievements count (craft, place, research, prestige, login days) |
| Payouts | as the login calendar: crystals via `CrystalWallet.Credit` (source `season`, id `<season>:<tier>`), entropy as minutes of full production, ✦ via `ECSLoadBridge.AddPrestigeCurrency` |
| Save | `SaveData.season` (`SeasonSaveData`: points, progress, stages done, claimed tiers, today's dailies, login day, dev start). Account-wide; a new season id starts it over |
| Screen | its own panel from the drawer's Season button (owner 2026-12-23; `SeasonPanelSubController` + `SeasonPanelView`): header with tier, points and time left, today's tasks, week 1 and 2 chapters, season-long tasks, the track with Claim buttons; Claim All and the red dots work for it |
| Gate | `season.enabled` (default off). The dev console's `season on` forces it for a session |
| Dev console | `season`, `season on/off`, `season start`, `season day <n>`, `season points <n>`, `season reset [all]`, `season reload` |

Not in version 1 (later phases): progress bands, the premium row and pass, relics, cosmetics, notifications, the results card, analytics events, translations
of task text (task text is English data; `Loc.Data` falls back to it).

### Server points and claims (phase 2, built 2026-12-23)

The server keeps the points and pays the track; the client still counts (it is what sees the factory).
- **Shared rules:** `SeasonServerRules` (+ `SeasonDefinition.cs`), compiled into the game and the Cloud Code module.
  A report is one finished stage (`task`, `stage`, `day` for a daily). Accepted when the task exists, its chapter's week
  has started, a daily is one of that day's picks for today or yesterday, a "play on N days" stage not before day N,
  and the season is running (reports up to 24 h after the end). Each stage pays its points once; repeats are fine.
  Claims: a reached tier with a free reward, once, until 7 days after the end. Tests: `SeasonServerRulesTests`.
- **Module:** `CloudCode/PveModule/PveModule/Seasons.cs`: `SeasonStatus`, `SeasonReport`, `SeasonClaim` (crystals into
  the ledger when economy is on; `record` marks a tier a version 1 save already paid). Storage and settings:
  `docs/runbooks/pve-backend-setup.md`.
- **Client:** `SeasonService` queues every finished stage (`SeasonSaveData.pendingReports`, saved), sends the queue every
  30 s (2 s after a new stage, and before a claim) through `SeasonApi`, and once the queue is empty takes the server's
  points and claimed tiers. The first sync of a season sends what the save already had (`serverSeeded`). Claims go to
  the server; a refusal or no connection shows a HUD message and pays nothing. A dev-console start (`season start`,
  `season day`) stays local, since the server uses the definition's dates. Console: `season` shows the queue and the
  last server error; `season sync` sends now.
- **Bands:** a task may list `bands` (`{band, stages}`, same stage count) for players further in: 0 Physics, 1 Chemistry,
  2 Biology, 3 Engineering, 4 after the Dyson Sphere (`SeasonService.BandOf`: open worlds, `megastructureStage` 5). The
  client proposes its band; the server keeps the first one it hears for the season (`FixBand`) and returns it, so
  staying low later changes nothing. Both sides read targets through `SeasonServerRules.StagesFor`. Season 0's deliver
  tasks have targets for bands 1-4 from `scripts/season_pacing.py` (about 70% of a band's expected deliveries).
- **Settle and results:** tiers stay claimable for 28 days after the end (`ClaimGraceDays`). At the first look after a
  season ends (it had points, `resultsShown` false) the results card says where the player finished and offers Claim
  All for what is waiting; no scheduled server job.
- **Notifications:** `SeasonStart`, `SeasonLastDay` and `SeasonReward` on their own Android channel (`qf_season`, the
  switch); see `docs/agents/notifications.md`.
- **Not yet:** per-task rate ceilings beyond the time checks.

### Deliveries, idle time and other worlds

Owner 2026-12-23: the season's item tasks ("Deliver N items", trigger `DeliverItem`, season only) count **deliveries**:
items that reach a sink (Maxwell's Demon, the Calorimeter) or ship on a truck (Engineering), never the steps on the way
and not items left in the inventory. Achievements still count every craft ("Craft N items", `CraftItem`); world tasks
already counted deliveries.
- The world on screen counts live: the sinks' `DemonDelivery` log (`WorldTaskService.DrainDeliveries`) and shipped truck
  orders (`CrewTruckStep.Shipped` in `CrewService`), both through `SeasonService.CreditDelivered` (counted about once a second).
- The other worlds deliver at **100%** while you play: `OtherWorldsIncome.Pay` runs each site's idle snapshot and hands its
  Demon deliveries to `SeasonService.CreditOtherWorlds`.
- Time away delivers every world's snapshot at the **idle collection rate** (Higgs Boson Idle Efficiency raises it; Idle
  Capacity raises the cap; ad and speed boosts included): `OfflineCollectionService` pays, `SeasonService.CreditIdle`
  (cold start in `ECSLoadBridge`, return in `SaveManager`) counts its `DemonDelivered`.
- Not counted yet: Engineering while it's off screen or idle (its snapshot is money a second, no item rate).
`season_opened` sends `item_rate` (every snapshot's deliveries a second at 100%) to our own store only; the `season`
console status shows it.

Targets come from `scripts/season_pacing.py`: the sim's days (90 min active, 5 sessions, the retier planner's Idle cap
and Idle rate levels) with assumed rates: crafts on screen (Physics 2/s, Chemistry 4, Biology 6, Engineering 8),
deliveries a third of that (`END_SHARE`), earlier worlds in the background at half (`BACKGROUND_SHARE`). A new player
(closed beta) delivers about 4,800 items a day in the first Physics days, 151,000 in week 1, 412,000 in week 2 and
563,000 in the season. Season 0: dailies 750 and 2,500 (`craft_day_s` / `craft_day_l`), week 1 10,000 / 40,000 /
100,000, week 2 40,000 / 120,000 / 350,000, the season 75,000 / 225,000 / 450,000. Players further in finish sooner;
replace the assumed rates with real item_rate and retune through `season.def` without a build.

## Telemetry

Five Unity + studio events (2026-12-23): `season_opened`, `season_task_done`, `season_tier_claimed`, `season_daily_done`, `season_ended`. Params in `docs/agents/analytics.md`; each needs its schema in the Unity Analytics dashboard (Event Manager) or Unity drops it (our store keeps it either way). The site shows them on KPIs > Seasons (`src/adminseason.js`).

## Season 0 ("First Light", 2026-12-21 to 2027-01-03)

- **Points:** 100 a tier, 2,000 for the whole track. On offer: 2,600 (12 chapter and season tasks with 3 stages, 1,550;
  3 dailies a day at 25, 1,050), so the track needs about 77% of everything.
- **Tasks:** each week: make items (500 / 2,500 / 10,000; week 2 doubled), place buildings, finish research,
  prestige, play on 2 / 4 / 6 days; all season: make 5,000 / 25,000 / 100,000 items, prestige 2 / 5 / 10 times.
  Daily pool (3 a day, rotating): make 300 or 1,500 items, place 5 or 15 buildings, finish 1 research, prestige once.
- For the closed beta, publish a copy with new dates (a Monday start) through `season.def`, or ship `season_1.json`
  and point `season.id` at it.

## Prizes

Value anchor (economy-balance.md): 150◆ = one skip-hour; the free crystal income of a completionist is about
3,500◆ a month (about 1,750◆ a season). The free row adds about a third to that; the premium row is worth several
times the $4.99 price in shop terms without being a crystal pack in disguise.

**Free row, Season 0 (in the build):** 625◆, 190✦ and six entropy packs (30 min to 8 h of production).

| Tier | Free | Tier | Free |
|---|---|---|---|
| 1 | 25◆ | 11 | entropy 2 h |
| 2 | entropy 30 min | 12 | 25✦ |
| 3 | 10✦ | 13 | 75◆ |
| 4 | 50◆ | 14 | entropy 3 h |
| 5 | entropy 1 h | 15 | 30✦ |
| 6 | 15✦ | 16 | 100◆ |
| 7 | 50◆ | 17 | entropy 4 h |
| 8 | entropy 2 h | 18 | 40✦ |
| 9 | 20✦ | 19 | 100◆ |
| 10 | 75◆ | 20 | 150◆ + 50✦ + entropy 8 h |

**Premium row (plan for l4, a reward on every tier):**

| Kind | Season total | Notes |
|---|---|---|
| Crystals | 1,500◆ | half a $4.99 crystal pack (3,200◆), so the pass is never the cheapest way to buy crystals |
| Prestige currency | 400✦, the per-season cap | about 4,000◆ at the shop's best rate (10◆ each) |
| Entropy packs | 6 packs, 1 h to 12 h | double the free row's |
| Stored speed bursts | 3 x 30 min, used when the player chooses | new "stored boost" reward kind |
| Item stars | +1 star on 3 items of the season's world | the tournament reward |
| Relic | one, tier 20: e.g. +2% craft speed in the theme world | lifetime cap per bonus kind (+25%) |
| Cosmetics | the season's set: a building palette, a belt colour, a field skin tint, a title and badge | needs the cosmetics system (before content lock) |
| Free-row relic | tier 18 on the free row from Season 1 on | the "free relic, late on the track" decision |

Tier layout: crystals every 4th tier, ✦ every 4th, entropy and boosts between, stars at 6 / 12 / 16, cosmetics at
5 / 10 / 15 / 19, relic at 20. `seasons.py --check` (phase 2) keeps every season inside these totals.

## Store setup (the pass, phase 5)

One consumable product, `season_pass`, sold every season (the server turns a purchase into "pass owned for the current
season"). Same id on both stores, like `crystals_tier1`-`crystals_tier4`.

**App Store Connect** (Apps > Quantum Foundry > Monetization > In-App Purchases):
1. Check the Paid Apps agreement, tax and banking are active (Business; already needed for crystal packs).
2. "+" > **Consumable**. Reference name "Season Pass"; Product ID `season_pass` (permanent, can't be reused).
3. Price: $4.99 (USD base; let Apple set the other countries, or set them by hand).
4. Localizations: English "Season Pass" / "Unlocks this season's premium rewards, including any tiers you have
   already reached."; Spanish "Pase de temporada" / "Desbloquea las recompensas premium de esta temporada, también
   las de los niveles que ya has alcanzado."
5. Review information: a screenshot of the Pass tab and a note ("a consumable that unlocks the premium reward row of
   the current two-week season; each season is bought again").
6. The first in-app purchase has to be submitted with an app version: add it to the version under review.
7. Testing: TestFlight builds buy for free in the sandbox; sandbox testers (Users and Access > Sandbox) for local
   builds.

**Google Play Console** (Quantum Foundry > Monetize with Play > Products > In-app products):
1. Payments profile and merchant account active (already needed for crystal packs).
2. "Create product": Product ID `season_pass`, name "Season Pass", the same description (and Spanish).
3. Price: $4.99, "Set price" converts the other countries.
4. Activate. Play has no consumable flag: the app consumes it (Unity IAP `ProductType.Consumable`), which lets the
   same product be bought again next season.
5. Testing: add testers under Setup > License testing; their purchases on the internal track are free test orders.

**Code (phase 5):** add `season_pass` as `ProductType.Consumable` in `IAPService`; a `season_pass` Cloud Code function
redeems it (Google receipt checked like crystal packs, Apple deduplicated by transaction id until the App Store Server
API checks land); `season.pass_enabled` gates the buy card; `iap.mode` simulated lets dev and QA "buy" it free.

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
