# Telemetry Data Dictionary

What every collected metric is, where it comes from, and **which balancing decision it informs**. This is
the "why" behind each field — read it before re-tuning the economy so you change the right lever.

All events also carry `player_id` (UGS player id) and `collection_phase` (the `analytics.phase` flag value,
so data from different collection windows stays separable).

## ⚠ This data is a sample, not a census

Analytics events post to `collect.analytics.unity3d.com`. **Any player running a DNS-level tracker blocker —
a VPN that filters trackers, Pi-hole, AdGuard, NextDNS, ISP filtering — sends us nothing, and we cannot
detect that they exist.** We can't report "I can't report" over the channel that's blocked. Every
client-side analytics system has this hole; it is not a bug and there is no fix.

Two consequences for anyone drawing conclusions from these numbers:

- **The population is self-selected.** It under-represents privacy-conscious players. For tuning economy
  curves this bias is almost certainly negligible — the blocked cohort has no reason to play differently —
  but do not treat counts here as *how many players did X*, only as *how many reporting players did X*.
- **Blocking is often intermittent, and those events arrive late.** The SDK persists its buffer and uploads
  when a network finally resolves the host, so a player who toggles a VPN can dump hours-old events from
  several sessions at once. Timestamps are correct, but **a spike in received volume is not necessarily a
  spike in activity** — check before reading one as a behavioural signal.

If a *device under test* reports nothing, that's not this: run `analytics status` in the dev console and read
the `collect endpoint:` line. See `docs/agents/analytics.md`.

## Metric → decision map

| Metric | Source event/field | Question it answers | Scale lever it informs |
|---|---|---|---|
| Net worth per prestige (curve over run #) | `prestige_completed.networth_before` vs `run_count` | Is per-run power growing too fast / too slow across prestiges? | prestige threshold / `prestige_base`, output multipliers |
| Prestige currency earned per run | `prestige_completed.prestige_currency_earned` | Is the reward formula `floor(log10(netWorth/prestige_base) × prestige_scale)` paying out at the right rate? | `prestige_base`, `prestige_scale` constants |
| Run length | `prestige_completed.playtime_run_sec` (histogram; across sessions since #767) | How long is a run? Early runs a grind or trivial? | early-game cost curves, research-gate costs |
| Income scaling within a run | `player_snapshot.entropy_per_sec` over `playtime_total_sec` | How steep is income growth mid-run? Does it stall? | building production speeds, recipe sell values |
| Build size / saturation | `building_placed.building_count_after`, `player_snapshot.building_count` | Are builds plateauing (grid full) or under-using space? | grid size, building costs, conveyor limits |
| Building mix | `building_placed.building_id` frequency | Which buildings are over/under-used? | per-building cost/output balance |
| Tier progression | `tier_reached.tier`, `player_snapshot.highest_tier` + time-to-tier | Where do players stall in tier progression? | tier unlock costs, research gating |
| Research path / bottleneck | `research_completed.research_id` sequence + `entropy_spent_total`, `playtime_run_sec` | Which research is a bottleneck or skipped, and how far into a run is it reached? | research costs & prerequisites |
| Time at a wall | `wall_reached` (research_id, run_count, time) to the next `prestige_completed` with the same `run_count` (computed by `scripts/pacing_report.py`) | How long do players sit at each wall before prestiging, and on which run do they reach it? | wall shop levels, prestige reward, pre-wall costs |
| World unlock timing | `world_unlocked.world_id` with `playtime_total_sec` / `run_count` | When (lifetime play time, run number) do players open Chemistry and Biology? | world unlock costs, delivery stages |
| Endgame reach | `megastructure_stage.stage`, `player_snapshot.megastructure_stage` | How far into the Dyson Sphere endgame do players get, and how fast? | megastructure contribution requirements |
| Prestige re-engagement | `player_snapshot.prestige_count` distribution | Do players re-enter the prestige loop or stop after run 1? | prestige reward attractiveness, early-loop pacing |
| Paid currency balance | `player_snapshot.paid_currency` | How much Crystals (◆) do players accumulate / hold unspent? | crystal sink pricing, achievement/IAP grant rates |
| Balance-update rollout reach | `game_update_notice.data_version` | How many players actually saw a published game-data change (and at which `gamedata.version`)? | confirms a remote balance bump propagated before reading post-change metrics |
| Spendable vs banked | `player_snapshot.base_currency` vs `entropy_per_sec` | Is currency piling up unspent (nothing to buy) or always starved? | sink pacing, cost ramps |
| Manual-collection engagement | `player_snapshot.field_collections` over `playtime_total_sec` | Are players actively tapping fields, or ignoring manual collection once idle income kicks in? | field tap cooldown, drop value, early-game idle pacing |
| Field cooldown reached | `player_snapshot.field_cooldown_sec` | How far have players driven the tap cooldown down via research + Quick Hands? Is the floor too easy/hard to hit? | `FieldSO.tapCooldownSeconds`, research `field_cooldown_mult`, Quick Hands per-level reduction |
| Power grid connectivity | `player_snapshot.power_nodes_total` vs `power_nodes_linked` | What fraction of placed power buildings are stranded (not chained to a generator)? A large gap means link ranges are too tight or relays are hard to wire in. | `link_radius_tiles` per power building (generator / relay) + per-upgrade-level scaling |
| Tutorial funnel | `tutorial_step.step_id` / `step_index` count per step (Data Explorer funnel) | Where do new players drop out of the tutorial? | step hints, dialogue length, the early cost curve |
| Time to first Carbon | `tutorial_step.playtime_total_sec` where `step_id = complete` (lifetime play time, CSV) | Does the tutorial land in its 45-60 min target? | quark-to-Carbon craft times, research gate costs |
| Ad use by placement | `ad_reward.placement` x `granted` (Ad-Free owners show as `ad_free = true`) | Which rewarded placements do players actually use, and how often do they skip? | placement rewards, caps, cooldowns |
| Purchases vs progress | `iap_purchase.product_id` joined by `player_id` to the latest `player_snapshot` | At what point in progression do players buy, and what? | crystal pack sizes, shop pricing |
| League participation | `pve_league.action` (joined vs finished) by `league_tier`; `rank` distribution (CSV) | How many players enter and finish a league week, and in which leagues? | league bracket sizes, reward bands, run length |
| Feedback reach | `feedback_opened.source` count vs players | Do testers find the feedback link? | where the feedback entry point lives |
| Seasons (#642) | `season_opened` players vs `season_task_done` players; highest `season_tier` per player; `season_daily_done.dailies_done / dailies_total`; `season_ended.season_tier` (site: KPIs > Seasons) | Do players find the Season panel, how far up the track do they get, which tasks do they do, do the daily tasks bring them back? | tier points, task targets and points, prize sizes, the pass price |

## Beta questions and KPIs -> events

Checked 2026-12-12 by playing the game (fresh install, tutorial jump, first prestige, Chemistry) and reading `analytics log`.
"Studio" events go only to our own store (`docs/agents/analytics.md`, "Studio events").

### Questions in `docs/testing/beta-plan.md`

| Question | Answered by |
|---|---|
| Does it crash? | Cloud Diagnostics, Play vitals (not telemetry) |
| Do players finish the tutorial, and where do they drop out? | `tutorial_step`; `session_end.last_tutorial_step` for the step they quit on |
| Is the opening pacing right? | `tutorial_step` with `step_id = complete`, `playtime_total_sec` |
| Do they come back? | `session_start` by player and day; Unity's own retention as a cross-check |
| Does the first prestige land when planned? | `prestige_completed` with `run_count = 1`, `playtime_run_sec` |
| Is anything confusing? | survey and bug reports; `player_snapshot.buildings_*` shows jammed factories |
| Do leagues fill and feel fair? | `pve_league`, Cloud Code data |
| Do players engage with the season? | `season_opened`, `season_task_done`, `season_tier_claimed`, `season_daily_done`, `season_ended` |
| Does the mid/late economy hold? | `player_snapshot`, `prestige_completed`, `wall_reached`, `research_started`, `shop_upgrade_bought` |
| Do players use ads? | `ad_reward` |
| Does anyone pay? | `iap_purchase`, `shop_opened`, `crystals_changed`; store reports for real money |
| Does the backend hold? | UGS dashboard (not telemetry) |

### Questions for tuning

| Question | Answered by |
|---|---|
| Is time away too strong or weak? | `offline_return` (earned, paid time against time away) |
| Are players waiting on entropy or on the timer? | `research_started`: long `affordable_sec` = on the timer; long `lab_free_sec` with short `affordable_sec` = on entropy |
| Where do factories jam? | `player_snapshot.buildings_blocked` / `_starved` / `_unpowered` / `_no_recipe`, `surplus_share` |
| Which recipes, upgrades and fields are ignored? | `recipe_set` (leave out `auto`), `building_upgraded`, `field_bought`, `building_placed` |
| Where do Crystals come from and go? | `crystals_changed` by `source` and `item` |
| Do side goals get used? | `daily_claimed`, `achievement_claimed`, `cyclotron_result`, `world_task_stage` |

### The 14 forecast KPIs (schedule row g1)

| KPI | Source | Event in place? |
|---|---|---|
| D1 / D7 / D30 retention | `session_start` per player and day | yes |
| Tutorial completion | `tutorial_step` | yes |
| Daily payer % | players with `iap_purchase` / players with `session_start`, per day | yes |
| Net ARPDAU | store sales and LevelPlay reports / daily players | outside the game (a3) |
| Ads per DAU | `ad_reward` with `granted` and not `ad_free` / daily players | yes |
| Playtime | last `session_end.length_sec` per session, summed per player and day | yes |
| Sessions | `session_start` per player and day | yes |
| Crash-free users | Cloud Diagnostics, Play vitals | outside the game |
| ANR rate | Play vitals | outside the game |
| Rating | store reviews | outside the game (a3) |
| Installs by source | Play Install Referrer, App Store Connect | outside the game (a3) |
| Pre-registrations | Play Console | outside the game |

D1, D7 and D30 count as three, which makes 14. Only players who allowed analytics are counted, so compare rates, not totals.

### Not covered on purpose

- Crew world (Engineering) events: wait until that world is switched on for players.
- Belts placed or removed one by one: too many events for what they'd tell us; the jam counts show the result.

## Excluding dev-console sessions

Alpha builds include the dev console. Before reading any balance metric, drop every `player_id` that has a
`dev_console_used` event (param `command`) or a `player_snapshot` where `dev_console_used = true`. The snapshot
flag is sticky per save, so one cheated session marks that player for good.

## Where to view each metric

UGS Data Explorer v2 can only **count events** broken down by a **dimension**; it **cannot aggregate a
parameter value** (no avg/sum of a number). So:

- **Data-Explorer-native** (count of an event by a low-cardinality parameter): building usage (`building_id`),
  research path (`research_id`), endgame reach (`stage`), prestige depth (`run_count`), tier/prestige-count
  distribution from `player_snapshot`, balance-update reach (`data_version`), power-grid connectivity
  (`power_nodes_total` / `power_nodes_linked` are small counts, so they bucket cleanly). Segment any of these by `collection_phase`.
- **CSV-only** (value curves — export CSV → `dashboard.html`): everything whose signal is a numeric *value* or
  trend — net worth per run, prestige currency per run, `entropy_per_sec` over playtime, run length,
  `base_currency` / `paid_currency` balances, and `field_cooldown_sec`. These are continuous, so Data Explorer
  can neither aggregate nor meaningfully group by them. `field_collections` is a count, so it trends as a curve
  in CSV but can also be coarsely bucketed in Data Explorer.

## Notes on derived fields

- **`entropy_per_sec`** is *NetWorth growth per second* over the snapshot interval, not a raw production
  counter. It's the cleanest income-rate proxy available without per-frame instrumentation: spending entropy
  converts BaseCurrency into TotalEntropySpent without changing NetWorth, so only real production moves it.
  First snapshot of a session reports `0` (no prior baseline). Snapshots come at 1, 3, 5 and 10 minutes, then every 5.
- **`player_snapshot.playtime_total_sec`** is this *session's* time. Use `playtime_lifetime_sec` (our store) for the
  lifetime total. On `tutorial_step` and `world_unlocked`, `playtime_total_sec` is lifetime. `playtime_run_sec` counts
  the whole run across sessions (#767).
- **`building_count`** excludes the permanent Entropy Sink fixture (matches how PrestigeSystem treats it).
- **`tier_reached` / `highest_tier`** are driven by `TierProgress.NotifyItemProduced`, called from both
  production paths (manual crafts in `ManualCraftService`, automated recipe output in
  `ProductionAchievementBridge`). "Tier reached" means *produced*: the highest `ItemSO.tier` the player has
  actually made this run. Collectors are not a source — they only yield tier-1 items, which is the floor.
  Tier resets to 1 on prestige (`PrestigeSystem`), so `tier_reached` re-fires as a run climbs back up;
  count it per `run_count` rather than per player.

  Data before this hook existed is unusable for tier analysis: nothing advanced `CurrentTier`, so
  `tier_reached` never fired and `highest_tier` was a constant `1` on every snapshot and prestige event.
  Segment tier funnels by `collection_phase` to exclude those older windows.
