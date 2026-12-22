# Economy & Balance

**Scope:** Currencies, formulas, progression gates, and where authoritative numbers live. Use these numbers; do NOT derive your own. For specific item / recipe / building / cost values not listed, look up `Assets/Data/game_data.json` — the single source of truth that the editor importer turns into ScriptableObjects. Never duplicate that dataset here. (`docs/gameplay_loop_data.js` / `docs/gameplay-loop.html` are a human-only visual reference and may lag behind `game_data.json` — do not treat them as authoritative.)

> Verified against: `b3defb5`, 2026-06-28; prestige multipliers live + research discounts + Entropy Surge 2026-11-11; net worth at list price + stored items 2026-11-19; speed burst as factory clock + one boost at a time 2026-11-19 (surge exempt 2026-11-24); item stars 2026-11-23; research tracks + timers 2026-12-01; prestige plan to ATP 2026-12-02. If code contradicts this doc, trust the code and update this doc. Managers removed (C1), 2026-12-08; crew world money (C2b) 2026-12-08; crew sections reconciled with the code 2026-12-09 (C10d; one-page reference `crew-world.md`); whole-game re-tier sim (`retier_sim.py`) 2026-12-11 on `release/0.6` `257d0b7d`; prestige currency named Higgs Bosons 2026-12-13 (`release/0.7`); Biology gates spread 2026-12-17 (0.7.11).

> Item pacing across worlds (as built and the proposed restructure, with calendar days): `docs/item-timeline.html` / `scripts/item_timeline.py` (see `chemistry-biology.md`).

## Currencies

| Currency | Earned | Spent | Storage |
|---|---|---|---|
| **Entropy (e)** — base | Entropy sink consumes items; starting 250/run (`game_config.starting_entropy`) | research, building placement | `PlayerProgressData.BaseCurrency` |
| **Strings** (tournament currency, #500) | PvE tournament rewards: every band of every league (`game_config.pve.leagues[].rewards[].strings`; Bronze 5 for finishing up to Champion 300 for 1st) | **tournament track** (`TournamentTrack`, Shop tab of the tournament panel, levels in `SaveData.pveTrack`): Star Resonance +2% value per star per level (5 lv, 20 → 320; `ItemStars.BonusPerStar` = 0.2 + it), Lucky Draw +1 star per reward (3 lv, 50/150/400), Surge Luck +5% surge crystal chance (3 lv, 30/90/270; `AdRewardCalculator.SurgeCrystalChance`), Harmonics +10% Strings per reward (3 lv, 40/120/360); **cosmetics** (`PveCosmetics`, shared with the module): 6 leaderboard name colours (25 each), 6 titles (40 each), 3 belt themes (100 each) | `SaveData.pveStrings` (survives prestige and Ascension) |
| **Higgs Bosons (✦)**, the prestige currency | on prestige: `floor(max(0, log10(netWorth / 5000) × 50))` (`PrestigeMath.Earned`, used by both the payout and the HUD preview; base/scale from `game_config`: `prestige_base_value` 5000, `prestige_currency_scale` 50), modified by Entropy Echo (+5%/lvl) and Stellar Engine megastructure (×2); also achievements, login calendar, and crystal conversion | 24 prestige-shop upgrades (17 core + 7 world tracks; `PersistentUpgradeService.cs`, 5→48,000✦) | `PrestigeData.PrestigeCurrency` |
| **Crystals (◆)** — premium | achievements (2–200◆), Daily achievements/login calendar, Crystal Drop ad (25◆/day), IAP packs | premium shop: speed boosts, entropy, prestige currency, time warp, research skip | `SaveData.paidCurrency`; with `economy.enabled` the balance is the Cloud Save `crystal_ledger.balance` and the field is a display cache (`docs/agents/tasks/feature-economy-crystals.md`) |

**Server-held Crystals (`economy.enabled`, 2026-11-28; Cloud Save, not UGS Economy, which closed to new projects):** grants and spends go through Cloud Code (`CloudCode/PveModule/PveModule/Crystals.cs`), which prices spends from the same `PremiumShopCalculator` tables and pays grants by `CrystalRules.DecideGrant`: achievements once per period, the login calendar once per UTC day, Cyclotron bonus 5◆ up to 6/day, Crystal Drop 25◆ 1/day, Entropy Surge crystal roll 10◆ up to 24/day. Changing a price, reward or cap means changing it in `CrystalRules`/the tables AND redeploying the module (a test keeps the client constants equal).

IAP packs (`IAPService.CrystalAmounts`): 600◆ ($0.99), 3,200◆ ($4.99), 7,500◆ ($9.99), 20,000◆ ($19.99) — consumables via Unity IAP / Google Play.

**Crystal value anchor:** $1 ≈ 4 hours of progress at the player's current stage ⇒ **150◆ = 1 "skip-hour"**. Crystals buy *time*, not raw power; the non-time sinks (entropy, prestige currency) grant a **% of the current build** so their dollar value self-scales with progress. Premium-shop sink tiers (`PremiumShopCalculator.cs`):
- **Speed burst** (2× factory clock, online and offline): 30 min 75◆ / 2 h 270◆ / 8 h 950◆ / 24 h 2,500◆.
- **One boost at a time** (`BoostLock`, 2026-11-19): while any timed boost runs (speed burst, +50% Idle, Cyclotron Kick), every other shop bonus and ad reward is locked. Crystal packs, the research skip, Double Offline and the Entropy Surge stay available (the surge pays a share of net worth, so it stacks with any boost, 2026-11-24).
- **Entropy** (% of net worth, floored): 10% 300◆ / 25% 650◆ / 50% 1,200◆ / 100% 2,000◆.
- **Prestige currency** (flat ✦ grant — it persists across runs, so it is permanent power, not a time-skip): 50✦ 600◆ / 150✦ 1,700◆ / 500✦ 5,300◆ / 1,500✦ 15,000◆ (2026-12-17, was 500/900/1,900/3,600◆). Best rate 10◆ each. An active hour earns about 23✦ in every world, so 150◆ a skip-hour is about 6.4◆ each; the rest pays for passing research gates early. At $150/month the simulation finishes the Sphere on day 27 with ✦ only and day 25 with Time Warps only (it was day 11 with ✦ at 2.4◆). `PremiumShopCalculatorTests` keeps every tier above 6.5◆ each.
- **Time Warp** (instant offline collection, no wait): 2 h 350◆ / 8 h 1,300◆ / 24 h 3,500◆. Reuses `OfflineCollectionService.ComputeForDuration` (refresh snapshot via `SaveLocal`, pay out FULL production for the window, not the idle collection rate or idle boost (2026-11-20), apply to live ECS via `ECSLoadBridge.AddEntropy`/`AddInventoryItems`). Items reaching the Demon in that window count toward the Chemistry world tasks.

**Crystal faucet (free income):** 28-day login calendar (~750◆/cycle), 8 Daily achievements worth 45◆/day together (login 3, craft 300 4, craft 1,500 6, place 10 5, research 10 6, spend entropy 5, prestige 8, Day Well Spent 8), weekly/monthly achievements, one-time progression. The separate 3-a-day challenges (15◆ each) were merged into the Daily achievements on 2026-11-20; the Daily tab keeps their ~45◆/day. Daily achievements count from the start; Weekly/Monthly/Progress unlock with the first prestige. Tuned (Balanced stance) so a completionist earned ~3,500◆/mo (~23 skip-hr); ~3,200◆ without the tournament achievements. **Targets fit their period since 2026-12-17** (ids keep their old numbers, they are save keys): weekly craft 10,000 / prestige 4 / research 100; monthly craft 50,000 / prestige 10 and 20; lifetime craft 5k/50k/300k, buildings 50/500, research 100, codex 50/150, bosons 10,000. Only live production counts, 0.4 to 2.3 crafts a second in the late-world test factories without shop upgrades. The daily entropy goal is 10% of the entropy spent in the last run (`lastRunShare`, minimum 100,000), fixed at the daily reset; not of net worth, which is mostly dollars in Engineering. The daily prestige is `optionalForBonus`: Day Well Spent doesn't need it, since an engaged player has no prestige on about 1 day in 4. Tournament achievements are out until tournaments settle (owner, 2026-12-17): the four removed ones paid 40◆ a week, 150◆ a month and 100◆ once, about 320◆/month of the faucet; the `WinPVP` trigger is still sent. **PvE tournaments (weekly, 2026-11-23):** reward bands in `game_config.pve` pay crystals + item stars per rank: Bronze 150/100/60/30/10◆ (1st / top 3 / top 10 / top 25% / everyone), scaled x1.5 Silver, x2 Gold, x2.5 Platinum, x3 Diamond, x4 Champion (Champion 1st = 600◆ + 20★). A Bronze player winning every week adds ~600◆/month (~17% on top of the completionist faucet); first-pass values, watch them against the ~23 skip-hour target below.

**Rewarded ads (free, opt-in — `AdRewardCalculator.Placements`):** watch a short video for a balance-safe boost, with per-placement daily caps. Rewards are deliberately smaller than the equivalent crystal-shop tier (ads are free). Gated by `ads.enabled`; ships on a mock provider until LevelPlay is wired (`docs/runbooks/levelplay-ads-setup.md`).

| Placement | Reward | Daily cap |
|---|---|---|
| Double Offline | re-grants the just-collected idle run (offered on the idle-return modal) | 3 |
| +50% Idle (2h) / (4h) | offline collection rate ×1.5 for 2h or 4h, the player picks by time away (2026-11-20; `IdleRateBoostShort` / `IdleRateBoost`, both set `adsIdleBoostExpiryUtc`; offline it counts only for the part of the absence it covered, `OfflineCollectionService.BoostWeightedSeconds`) | 2 each |
| Production Surge | 2× factory clock for 30 min (reuses `speedBoostExpiryUtc`) | 2 |
| Time Warp | instantly bank 1h of production (`ComputeForDuration`) | 2 |
| Crystal Drop | +25◆ | 1 |
| Entropy Surge | **a roll** (#489, 2026-11-24): 80% pays 10% of live net worth in entropy (`AdRewardCalculator.CalcEntropyReward`, floor 500e, quoted before the ad plays), 20% pays 10◆ (`SurgeRollsCrystals`); **15 min cooldown** (`SaveData.adLastWatch`). Replaced Entropy Boost (retired; its enum id stays for old save counters) and the old "10 min of automation income" payout | none |

**Ad-free purchase** (#503, `AdFree.cs`, product `ad_free`, ~$9.99 non-consumable, `SaveData.adFree`):
- Every placement grants its reward without the ad (`AdService.SkipsAds`; it ignores the ads flag and ad availability). Cooldowns and caps still apply, and the buttons read "Claim". The Entropy Surge stays.
- **+20% entropy income** forever: live, as a factor in the `EntropyIncomeBoost` singleton (`AdFree.CombinedIncomeMultiplier` = Cyclotron boost × 1.2, written by `CyclotronController.SyncBoost`), and offline (`OfflineCollectionService` idle payout + Time Warp, `AdFree.ApplyIncome`).

Every placement except Entropy Surge has a **5 min cooldown** between watches (`AdRewardCalculator.StandardCooldownMinutes`, same `SaveData.adLastWatch` bookkeeping; the panel button shows "Ready in m:ss"). The surge has no daily cap (`AdRewardCalculator.Uncapped`, `HasDailyCap`), so only its cooldown paces it. `IncomeRateTracker.RewardPerSecond` (and `AutomationIncome.Unboosted`) fed the old income-minutes surge and are now unused by ads: a cleanup candidate. Other counters reset at 00:00 UTC (`SaveData.adWatchCounts` / `adWatchResetUtc`), same pattern as daily challenges.

> **Remote balance overrides:** any `game_config` scalar (and many per-entity values) can be overridden at runtime via the `GameDataOverrides` remote-config layer without a rebuild (see `feature-flags.md`). When debugging "the number in game ≠ the number in `game_data.json`", check for an active override before assuming the doc/code is wrong.

## Currency faucets & sinks (consolidated map)

Every source/sink for each currency, for balancing as new content is added. Amounts above are authoritative; this is the index.

**Higgs Bosons (✦), the prestige currency**
| Direction | Source/Sink | Amount | Owner |
|---|---|---|---|
| faucet | prestige run | `floor(log10(netWorth/5000)×50)` | `PrestigeMath.Earned` |
| faucet (mod) | Entropy Echo upgrade | +5%/lvl on the above | `PersistentUpgradeService.cs` |
| faucet (mod) | Stellar Engine (megastructure stage 5) | ×2 on the above | `MegastructureService.GetPrestigeGainBonus` |
| faucet | achievements / 28-day login calendar | per-reward (small) | `AchievementService.cs` / `DailyEventService.cs` |
| faucet (paid) | crystal → ✦ conversion (premium shop) | 50/150/500/1,500✦ for 600/1,700/5,300/15,000◆ | `PremiumShopCalculator.PrestigeCurrencyTiers` |
| sink | 24 prestige-shop upgrades (17 core + 7 world tracks) | 5 → 48,000✦ | `PersistentUpgradeService.cs` |

**Crystals (◆)**
| Direction | Source/Sink | Amount | Owner |
|---|---|---|---|
| faucet | achievements (daily/weekly/monthly/progression) | 2–200◆ | `AchievementService.cs` |
| faucet | 28-day login calendar | ~750◆/cycle | `DailyEventService.cs` |
| faucet | Daily achievements | 45◆/day for all 8 | `Assets/Data/achievements/daily_*.asset` |
| faucet | Crystal Drop rewarded ad | 25◆, cap 1/day | `AdRewardCalculator.cs` |
| faucet (paid) | IAP packs | 600 / 3,200 / 7,500 / 20,000◆ | `IAPService.cs` |
| sink | speed boost / entropy / time warp | see premium-shop tiers above | `PremiumShopCalculator.cs` |
| sink | prestige-currency conversion | 600–15,000◆ | `PremiumShopCalculator.PrestigeCurrencyTiers` |
| sink | research skip | `max(1, ceil(remaining/3600×150))◆` | `PremiumShopCalculator.CalcResearchSkipCost` |

**Entropy (e)** — faucets: entropy-sink buildings / collectors (core loop), Entropy Surge & Double/Idle ads, Entropy Headstart upgrade, premium-shop entropy grant. Sinks: research, building placement (flat `entropy_cost`), field purchases (×1.5 to ×3 each by field, `purchase_cost_multiplier`; see Core formulas), multi-grid site unlocks (250,000e+), **World unlocks** (each world's `unlock_cost` is 0 — the gate is a research node, see `chemistry-biology.md`). Research gate ladder (from `game_data.json`, 2026-12-18, after the round-2 re-tier): **Chemistry** `chemistry_lab` 192K → `molecular_synthesis` 377K → … → `energy_currency` 46M; **Biology** `biology_lab` 10.05M → `cell_biology` 195M → `multicellular_life` 305M → `ecosystems` 2.6B → `bio_early_humans` 9B.

**Belt speed tiers (2026-11-12, global research, DSP style):** a belt carries `belt_items_per_tile` (2) x belt speed items/s. Transportation I-X (`transportation_1` to `transportation_10`, an improvement line; I costs 81,600 and follows Automation I since 2026-11-24, then x1.6 a level to 5.61M) each add `ConveyorSpeed` +0.2 (+20% belt speed, x3 at X; see the improvement table). Lv3 needs 4/s and Lv4 needs 8/s, so the early levels leave the faster upgrades short of belt. Without them Lv3/Lv4 upgrades stay buyable, and the inspector's speed-upgrade row warns "Belts carry 2/s; Lv3 needs 4/s. Research Transportation I." (`BeltCapacity`, busiest input or output vs belt).

**Ignition production ratios (2026-11-11, Dyson Sphere Program style; editor: https://claude.ai/artifact/KMM9xMKKnGiCgY3WFwAoEs):** craft times up to Carbon are matched to their suppliers, so with belts at 2 items/s every line runs full and the ratios hold at every level (all four buildings double speed per level). Proton / Neutron **2 s** (one Lv1 Harvester feeds one Lv1 Combiner on its 2-quark input), Hydrogen 2 s (1 Combiner : 1 Atom Generator), Deuterium **2 s** (1 proton + 1 neutron Combiner : 1 Atom Generator), Helium-4 4 s, D + D fusion **4 s** (1 Deuterium Atom Generator : 1 reactor), 4H fusion **4 s** (2 Hydrogen Atom Generators : 1 reactor), triple-alpha Carbon 6 s (2 helium reactors : 1 Carbon reactor). Pinned in `IgnitionRebalanceTests` / `RecipeTimingTests`.

**5 s nucleons (#645, r1 option B, 2026-12-01; `scripts/nucleon_pacing.py`):** the whole chain above slowed x2.5 and its prices rose x2.5, so entropy per second, the tutorial's 45-60 min and every research and building cost keep their timing while fewer, more valuable items ride the belts. Times now: Proton / Neutron / Hydrogen / Deuterium **5 s**, both helium fusions **10 s**, assembled Helium-4 **20 s**, Carbon **15 s**. Owner rule (2026-12-02): hydrogen and deuterium take the same time, and two deuterium plus one D+D fusion (5 + 5 + 10 s) take as long as assembling a helium from nucleons. The D+D route then wins on entropy: its escaping gamma pays 5 a helium (+12%), and it makes helium twice as fast per Atom Generator because the reactor does the last step. Hydrogen spent 2026-12-01 at 10 s / 15 entropy before this rule replaced it. Hand crafting runs at `base_craft_time`; the runtime never reads `manual_craft_time`. Prices: quarks and electron **2.5**, proton / neutron **7.5**, hydrogen **12.5**, deuterium **10**, helium-4 **40** (37.5 until its assembly went to 20 s: inputs 35 + 0.25 e/s x 20 s; the p-p chain `fuse_helium` keeps 2 gammas and nets +6), carbon **400**. Field collectors run at the building's level rate divided by their recipe's `collector_seconds` (unset = 1 s): the quark, electron and neutron collects and the Nucleon Harvester's take **2.5 s**, so a Lv1 Harvester makes 0.4 quarks/s and still feeds one Lv1 Combiner exactly; Uranium and every other world's mines stay at 1 s. Field tap cooldowns: quark and lepton **2 s**, neutron **5 s**. They rose x2.5 to 3.75 s, 3.75 s and 5 s, then the owner set quark and lepton taps to 2 s on 2026-12-01 (`nucleon_pacing.py` `TUNED_FIELDS` / `TUNED_RECIPES` / `TUNED_ITEMS`; `--check` verifies them and the H = D and D-route = helium rule). Later items made from these (the fusion ladder, neutron capture, Spallation, the Atom Generator's heavy atoms) kept their craft time and value added: each rose by its inputs' rise (Oxygen 351 -> 614, Nitrogen 313 -> 561, Silicon 1,400 -> 1,730, Iron 333k -> 334k), so no recipe sells below its inputs. Research costs did not move. Do not run `rebalance_curve.py --apply` to "catch up": its earning-rate proxy reads Oxygen's higher price as income and would double Nucleon Harvesting (236k -> 492k). Byproduct particles (neutrino, gamma) kept their price, so the slower fusions shed a little byproduct entropy. Maxwell's Demon (and the Calorimeter) now carry fractions of entropy between frames (`EntropySinkSystem`), so a 2.5 item, or one raised by Appraisal, pays in full. The 14 recipes this changed are marked `"opening_chain": true` in game_data (`RecipeSO.openingChain`), and that flag is what the Ignition Drive prestige track speeds up.

## Core formulas

- **Net worth** (`NetWorthSystem`, 2026-11-19): entropy held + every purchase this run at its **list price** (buildings, upgrades, research, unlocks; discounts from the prestige cost reduction and Memory Resonance are added back through `TotalEntropyDiscounted`) + inventory at `baseSellValue` + items waiting inside buildings at the Demon price (no timed boosts). Prestige ✦, the prestige wall, the Entropy Surge ad and the entropy shop packs all read it.
- **Item stars** (PvE phase 2, 2026-11-23, `ItemStars`): tournament rewards put stars on random discovered items (inputs and outputs of known recipes); each star adds **+20%** of the item's base price, additively (5 stars = x2, 10 = x3). Permanent: they survive prestige and Ascension. Applied to every runtime price: Demon/Calorimeter payout, surplus sales and stored-item value (`SurplusSale.DemonPrice`), inventory net worth, offline chains and the Demon panel. Not to escaping byproduct entropy (baked into ECS). So stars raise income and net worth together, which means past stars count toward tournament scores (by design, like Idle Planet Miner).
- **Prestige wall** (when prestige unlocks): `netWorth ≥ prestige_base_value × prestige_wall_multiplier` = 5,000 × 10 = **50,000e net worth**.
- **Field purchase (Field Synthesis, 250e after Automation I)**: extra fields bought from the Build menu cost `purchase_cost_base × purchase_cost_multiplier^n`, n = purchases of that field this run (reset on prestige). Quark fields sell as a pair at 300e → 900e → 2,700e → 8,100e…; a lepton field 200e → 600e → 1,800e…. Both ×3, lowered from ×10 on 2026-11-11 so a second hydrogen line (quarks and its electrons) is reachable soon after a prestige. The growth is still exponential so fields never become a repeatable income lever. Prestige `CostReduction` does not apply. Owner: `FieldPurchaseService`.
- **Building placement**: every copy costs the same flat `entropy_cost` ($ `money_cost` in the crew world), less the prestige `CostReduction` (`BuildingPlacementController.NextCost`; free-harvester levels can make a harvester free). There is no per-copy growth: `game_config.building_purchase_multiplier_*` (1.5 / 1.4 / 1.3) is imported and can be overridden by a data pack, but nothing reads it at runtime, so tuning it does nothing.
- **Power (proximity grids; each linked network has its own eV pool, #831)**: Generator upgrades add eV only (100/200/400 at L2-4) and keep the base reach (influence 2, link 4); Power Relays still grow their reach per level, so they are how power goes further. A consumer runs only if within a live node's `InfluenceRadius`; each grid's `Draw` (Σ connected consumers' `DrawEV`) vs `Supply` (Σ that grid's generator eV) gives `ratio = min(1, Supply/Draw)` — connected buildings craft at `ratio` speed (brownout), disconnected at 0. Generator (Basic Generator) scales **50 → 100 → 200 → 400 eV**, reach fixed at the base (#831; it was 2 → 5 before). Per-building draw eV (L1, `base_power_cost_ev`, scales with speed level): SFC 10, Atom Generator 20, Isotopic Manipulator 25, Radioactive Containment 30, Molecular Synthesizer 50, Materials Forge 100 (gone since C3; the six buildings that replaced it draw no power in the crew world), Component Fabricator 200, Nucleon Harvester 10 (a Strong Force Combiner's job), Deuterium Extractor 40 (two Combiners and an Atom Generator; owner 2026-12-06: field buildings that do powered buildings' jobs are not free). Powered collectors run at the grid throttle in `CollectorSystem` like crafters. (v1 uses static per-level draw; the old `power_cost_is_dynamic` mass/neutron formulas are superseded and out of scope. the plain Harvester, Maxwell's Demon, Basic Generator draw nothing.)
- **Idle/offline**: collects `idleBaseCollectionRate = 20%` of active output, max `idleBaseMaxSeconds = 30 min` base (cut from 2h on 2026-11-16 to bring players back to collect), hard cap 12h (`GameConfigSO.cs`); both raisable by prestige-shop upgrades (`IdleCollectionRate`, `IdleTimeCap`).
- **Speed burst (premium / Production Surge ad)**: live, `FactoryClockSystem` runs production, harvesters and belts at 2× (`FactoryClock.Rate`). Offline, the idle snapshot is unboosted and `OfflineCollectionService` counts the part of the absence the burst covered twice (`BoostWeightedSeconds`): a 30 min burst over 8 h away pays 8.5 h, not 16 h.

## Progression phases & research gates (distilled from `game_data.json`)

Tutorial = phases ①–⑥ (steps 0–50, ends after first prestige). Post-tutorial roadmap:

| Phase | Gate (research → entropy cost) | Economy landmark |
|---|---|---|
| ⑦ Run 2 ramp | no repeat discounts (removed 2026-11-15): Recombination I 100e, Hydrogen Synth 50e, Automation I 25e | H loop ~4–8 e/sec |
| ⑧ Nucleosynthesis | `atomic_assembly` → 500e | Atom Generator makes He-4 (40e) only (Deuterium comes at ⑧b) |
| ⑧b Deuterium → Fusion | `deuterium_synthesis` 1,200e → `fusion_i` 4,000e (tutorial end) | D 10e; 2D→He (40e) + γ 5e escape bonus; 3He→C 400e. Everything below is **generated** (see "Derived economy"); these rows were last copied from `game_data.json` on 2026-12-18, so look a value up there before tuning on it |
| Chemistry gate (2026-11-19) | Physics before the gate: `light_elements` 256k, `fusion_ii` 331k, `mid_elements` 386k (H to Si, no molecules). Then five **Demon delivery stages** (`world_tasks`, one per run, survive prestige) open Chemistry: `chemistry_lab` 192k → `molecular_synthesis` 377k | O 614, Si 1.62k; water/ammonia now Chemistry molecules |
| Past the gate | `fusion_iii` 1.21M, `explosive_burning` 2.2B; `heavy_elements` 1.56M → `radioactive_isotopes` 1.77M (since the 2026-12-05 lattice, `fission_i` is Deep Physics at 17.5B; costs and ids move with the research blocks, so read `game_data.json`) | **Fe 279k**, U 2.31k |
| Actinide / capture branch (ids replaced by the Spallation and Decay research of the lattice, 2026-12-05) | `decay_branches` 2.18M, `spallation_1` 4.22M → `spallation_11` 2.0B; Deep Physics `transuranic_elements` 18B, `superheavy_synthesis` 54.6B | Sm 57.4k, Eu 54.3k, Re 20k, Ir 14.6k, Pt 12k, **Au 9.33k**, Hg 6.77k |
| Chemistry / Materials | costs per research: see `game_data.json` (`advanced_molecules` and `materials_science` no longer exist) | Water 445, Carbon Fiber 140M, Steel 82.9M, Ti Alloy 177M; world mines paced to the wage |
| ⑭ Engineering | `circuitry` 97.3B (`component_engineering` no longer exists) | Quantum Processor 8.19B, Antimatter Cell 13.7B, Plasma Containment Ring 5.97B |
| ⑮ Dyson Engineering / Biology | `dyson_engineering` 418B; `biology_lab` 10.05M → `ecosystems` 2.6B (`bio_early_humans` 9B is the last Biology node) | Dyson Node 94.4B, Orbital Frame 7.87B, Graviton Lens 33.6B; Ecosystem 1.03B |

Tiers: 1 Subatomic, 2 Atomic, 3 Molecular, 4 Materials, 5 Components (`game_data.json` `tiers`).

### Research timers & skip

Starting a research costs entropy up front and then runs a **real-time timer** in a research lab. Every run starts with one lab, busy until its research finishes, is skipped or is finished free. The Parallel Labs prestige upgrade adds up to 3 more (`ResearchService.LabCount`, labs 2+ in `currentRun.moreActiveResearch`, #641). Timers tick offline (`activeResearchCompleteUtc` ISO-UTC, same pattern as the speed boost) and complete on the next tick/load. Base time is authored per research as `duration_seconds` in `game_data.json`. Main research runs 10 s (tutorial) to 1 h (Deep Physics, Engineering); the planned blocks set it per phase (`apply_item_timeline.py` `PHASE_DURATION`). `duration_seconds = 0` ⇒ instant unlock (back-compat). Tutorial pins: `recombination_i` 10s, `hydrogen_synthesis` 15s, `automation_i` 20s, `atomic_assembly` 30s.

**Tracks (#641, 2026-12-01):** every research is Main (progression: items, buildings, worlds, Chemistry cycles) or Improvement (optional boosts), shown on separate Research panel tabs. The tutorial asks for no improvement (`ResearchTrackTests`).

**Improvement lines** (Physics, plus a Grid Expansion line in every world since P6; reset on prestige; generated by `scripts/research_tracks.py`, which also re-run after the tree editor writes durations). Level n costs first x growth^(n-1) and takes 15 min x 1.3^(n-1), capped at 4 h (level 10 about 2.7 h). Lines are `planned` + `advances_curve: false`, so `rebalance_curve.py` never reprices them. The top levels are meant to wait for prestige upgrades.

| Line | Levels | Per level | First price | Growth | Effect type, applied in |
|---|---|---|---|---|---|
| Transportation I-X | 10 | +20% belt speed (x3 at X) | 81.6k | x1.6 | `ConveyorSpeed`, ConveyorSystem |
| Surplus Containment I-V | 5 | opens building capacity level 2..6 | 139k | x2 | `CapacityLevel`, `CapacityRules` in the inspector |
| Overpasses I-V | 5 | span 4, then +2 (12 at V) | 600k | x2 | `OverpassSpan`, `OverpassRules.MaxSpan` |
| Appraisal I-X | 10 | +20% item value (x3 at X) | 81.6k | x1.6 | `ItemValue`, `ItemStars.Multiplier` (every price path) |
| Grid Expansion I-IV | 4 | buildable area 14x14 (x/y 3-16) -> 16, 18, 20, then the whole 22x22 map; per world | 1.5k | x4 | `BuildArea`, `BuildAreaRules` / `GridRenderer.IsBuildable` |
| Grid Expansion I-IV, other worlds (P6, 2026-12-02) | 4 each | same rings; ids `grid_expansion_<world>_<n>`, tagged with the world, after its entry research (Chemistry `chemistry_lab`, Biology `biology_lab`, Engineering `ore_prospecting`; one crew world since C2a, 2026-12-08) | 200k / 40M (170M until 2026-12-17) / 6B (just over the entry research, re-derived after P6 F's reprices; Engineering keeps the old Metallurgy line) | x4 / x2 / x2 | same |
| ATP Reserves I-V, Biology (c4, 2026-12-03) | 5 | +5 ATP floating on the map each (10 to 35); ids `atp_reserves_<n>`, after `biology_lab` | 36M (was 150M until 2026-12-17) | x1.6 | same |
| Fusion Stacking I-IV (lattice L3, 2026-12-05) | 4 | Fusion Reactor stacks 2..5 high; ids `fusion_stacking_<n>`, after `cno_cycle` | 400k | x3 | `FusionStack`, `StackRules.MaxHeight` (placement, inspector) |
| Spallation Stacking I-IV (L4) | 4 | Spallation Chamber stacks 2..5 high, after `spallation_1` | 5M | x3 | `SpallationStack`, same |
| Decay Stacking I-IV (L4) | 4 | Decay Chamber stacks 2..5 high (cap 5: the U chain is 5 decays), after `heavy_elements` | 2M | x3 | `DecayStack`, same |

**Mine pacing (P6, 2026-12-02):** a field collector makes one item per `collector_seconds` (1 s when unset). `scripts/mine_pacing.py` sets it to `base_craft_time` on every field mine in every world (Uranium 60 s; Chemistry H2/O2 4 s, graphite/N2 6 s, sulfur/phosphorus/salts 20 s; Biology organics 20-299 s; Engineering ores 45-120 s), so a collector earns what the model prices (value = wage x craft); before, they ran 4-299x fast. The opening particles already ran at their 2.5 s. The Engineering delivery stages (`more_world_tasks`, the Path to Engineering) had been sized for 1 s mines (minutes each); they are resized to about 3 h of five mines (protein/carbohydrate/lipid 55/55/40, prokaryotic cells 10, tissue/organ 2/1; the old steel and alloy stages went with C2a). The last stage is two Mammals (`metal_task_4`; stage progress survives prestige). `--check` (CI Balance Checks) exits 1 if a mine or a stage drifts.

Gas Compression (Chemistry, one node) is also an improvement at 15 min. So is **Belt Filters** (`belt_filters`, Physics, one node, 2026-12-08): after Neon Burning (`mid_elements`), 400k (just over `mid_elements`' 386k, like Gas Compression and Fusion Stacking I; 1.6M until 2026-12-18, left over from when `mid_elements` cost 1.48M), effect `BeltFilters` (`BeltFilterGate.Unlocked`); resets on prestige like every improvement. Both are in `SINGLE_IMPROVEMENTS` in `scripts/research_tracks.py`. Appraisal multiplies the starred price (stars add to the base price), so it reaches the Demon, Calorimeter, surplus sales, net worth, the idle snapshot and the ECS price table; escaping byproduct entropy stays unboosted. Its prestige effect is mild: ✦ = 50 x log10(net worth / 5000), so x2 value adds about 15 ✦ a run. Every world's map starts on the 14x14 and grows only with its own line (the Chemistry tutorial layout and its starting Calorimeter moved 3 tiles east into it, Calorimeter at (12,9), `scripts/chemistry_layout_shift.py`); buildings and belts already outside it keep working. Capacity levels 5 and 6 (output buffer x5, input x4, price x4 a level) were added to buildings that reach level 4, stopping where the price would pass 2^31 (`INT_MAX` in `research_tracks.py` `extend_capacity`). Upgrade prices are C# `long` since #922 (`UpgradeCostRangeTests`), so that stop is no longer needed; lifting it gives late Biology buildings levels 5-6 and is a balance call.

**Skip cost (crystals):** `max(1, ceil(remaining_seconds / 3600 × 150))◆` — the documented 150◆/skip-hour anchor against time remaining (`PremiumShopCalculator.CalcResearchSkipCost`). Early research skips cost only 1–2◆; the deepest 4h research costs ~600◆ at full timer. Spent against `SaveData.paidCurrency` in `ResearchService.SkipActive()`.

**Reduction:** the **Research Overdrive** prestige upgrade (`ResearchSpeed` effect) cuts timer length 5%/level up to −75% (15 levels since #641, `ResearchService.MaxTimerCut`); applied at research start via `ResearchService.EffectiveDurationSeconds` (a later purchase does not retroactively shorten an in-flight timer).

**Logistics gates (per-building capacity upgrades are research-gated).** Each building has three per-building upgrade tracks bought with entropy in the inspector: speed (`upgrade_levels`), output capacity (`storage_upgrade_levels`), and input capacity (`input_upgrade_levels`). Speed is always available; both capacity tracks appear once Surplus Containment is purchased (gate checked in `HUDBuildingInspectorSubController` via `ResearchService.IsUnlocked`):

| Logistics research | Branch | Prereq | Cost | Unlocks |
|---|---|---|---|---|
| `surplus_containment` | Engineering | `automation_i` | 139,000e (level I of the Surplus Containment I-V improvement line; II-V cost x2 a level) | Output **and** Input Capacity upgrades. Feedstock Buffers (input capacity) was merged in 2026-11-19; saves that owned or were researching it get Surplus Containment (`ResearchService.MergedResearch`). |

## Prestige shop (core permanent upgrades — `PersistentUpgradeService.cs`)

All bought with Higgs Bosons (✦, the prestige currency); costs roughly double per level early, then grow x1.25 to x1.45 a level (5 → 48,000✦ range, 24 upgrades in all: these 17 core plus 7 world tracks). The core upgrade ids (world tracks below) (no others exist — there is no "Decay Mastery"):

**Shop tiers (#645).** Every `UpgradeDef` has a `tier`. A tier's rows show locked, with what opens them, until the player first gets there: 1 at the start; 2 at the Oxygen wall (all of `cno_cycle`'s prerequisites researched); 3 when Chemistry unlocks; 4 when Biology unlocks; 5 when Engineering unlocks (both since woven worlds, 2026-12-17); 6 at the first Ascension (no upgrades yet, kept for post-launch tracks). `ShopTiers` works it out. The highest tier reached is kept in `SaveData.prestigeShopTier`, so prestige doesn't close it again. Older saves start at the highest tier of anything they already own. Tier 0 is hidden (nothing is in it since f4 wired Expanded Vault and Turnkey Builder into tier 1). Tier 2 holds Quantum Yield, Overdrive, Free Research, Parallel Labs, Salvage and Surplus Brokerage. Tier 3 holds Entropy Echo, Fission Yield, Neutron Economy, Spring Pressure and Catalysis. Tier 4 is Growth Media; tier 5 is Furnace Heat and Precision. Tier 1 holds everything else.

| id | Name | Effect | Levels |
|---|---|---|---|
| `ignition_drive` | Ignition Drive | +25% craft **and** harvest speed on the opening chain only (recipes with `opening_chain` in game_data: quarks to Carbon, the ones `nucleon_pacing.py` slowed x2.5). 5 / 10 / 20 / 40✦ (75✦ in all); the first prestige buys levels 1-2 (x1.5) and the next one finishes it (x2, nucleons at 2.5 s). `OpeningChainSpeed` is turned into a per-recipe `RecipeSpeedBonus` table by `RecipeSpeedTable`, which both production systems read by `RecipeID`; the idle snapshot, belt priming and the inspector use `RecipeSpeedTable.For` (#645) | 4 |
| `entropy_headstart` | Entropy Headstart | +250e starting entropy / run | per-lvl |
| `memory_resonance` | Memory Resonance | −5% research cost (live: `ResearchService.EffectiveCost`; −50% at max, under `ResearchCost.MaxDiscount` 90%) | 10 |
| `assembly_line` | Assembly Line | +12.5% craft speed (10% before C1's re-tune) | 20 |
| `expanded_vault` | Expanded Vault | +20% output **and** input buffer capacity on every building (max +100%; `CapacityRules.WithVault` inside `BuildingSO.OutputCapacityForLevel` / `InputCapacityForLevel`, so it reaches buildings placed or loaded after the purchase). Was "+20 inventory slots", which did nothing: the inventory has no cap (f4) | 5 |
| `field_cooldown` | Quick Hands | −5% field tap cooldown (max −50%) | per-lvl |
| `quantum_yield` | Quantum Yield | +12.5% recipe output (10% before C1's re-tune) | 20 |
| `efficient_layouts` | Efficient Layouts | −5% building cost (max −30%) | per-lvl |
| `turnkey_builder` | Turnkey Builder | The first harvester placed each run is free, +1 per level (any world's harvester; `FreeHarvesters`, `currentRun.freeHarvestersUsed`). Was "+1 pre-placed Harvester", never placed (f4) | 3 |
| `research_overdrive` | Research Overdrive | −5% research timer (max −75%; 15 levels since #641, levels 11-15 3,600→10,000✦; prereq Memory Resonance 2) | 15 |
| `free_research` | Free Research | +1 research per run the player may finish at once (entropy still paid). Since #641 nothing is automatic: a running research shows **Finish free (N)** and the player picks which timer to spend it on (`ResearchService.FinishFree`, `FreeResearchLeft`, counted in `CurrentRunData.freeResearchUsed`, reset by prestige); 25✦ → 1,800✦, prereq Research Overdrive 1 (#491) | 10 |
| `parallel_labs` | Parallel Labs | +1 research lab: one more research runs at the same time (`ResearchLabSlots`, `ResearchService.LabCount`; every run starts with one lab). 300 / 2,000 / 8,000✦, about the Silicon, Iron and Ecosystem walls; prereq Research Overdrive 2 (#641) | 3 |
| `entropy_echo` | Entropy Echo | +5% prestige currency earned / run | 10 |
| `idle_time_cap` | Dormant Resonance | +30 min idle runtime (base 30 min, max 12h; 23 levels, 5✦ → 700✦, no prereq) | 23 |
| `idle_collection_rate` | Idle Efficiency | +5% idle collection rate (base 20%, max 100%) | per-lvl |
| `salvage_protocols` | Salvage Protocols | +10% removal refund (base 50%, max 100%; prereq Efficient Layouts 1) | 5 |
| `surplus_resale` | Surplus Brokerage | +10% of the Demon price for auto-sold unused items (base 50%, max 100%) | 5 |

**Deep-game tails (#501, 2026-11-24):** a first pass to the Dyson Node earns about 24k✦ and the 4-year Ascension plan about 700k✦ (`scripts/item_timeline.py` `WALLS` / `ASCENSION`), while the shop held about 86k✦ and its cheap core upgrades maxed by the third wall. The uncapped, live tracks got longer tails, each extra level costing x1.25 (Quantum Yield), x1.3 (Assembly Line, Echo, world tracks) or x1.45 (Memory Resonance) the last: Memory Resonance 5→10, Assembly Line 5→20, Quantum Yield 10→20, Entropy Echo 4→10, Fission Yield 6→15, Neutron Economy 5→15, Spring Pressure 6→12, Catalysis / Growth Media / Furnace Heat / Precision 8→15. The shop now holds about 680k✦, and its priciest level is 48k✦ (Quantum Yield 20, about two loops). Not extended: capped effects (Research Overdrive until #641 took it to 15 levels, idle cap/rate, Salvage, Surplus, Quick Hands, Efficient Layouts), the flat Entropy Headstart, and Expanded Vault / Turnkey Builder, whose effects are not wired yet. `scripts/prestige_plan.py` now reads every cost from `PersistentUpgradeService.cs`. `UpgradeLevelDepthTests` guards this.

**Retired research (2026-11-24):** Rapid Extraction I/II (field tap cooldown -15% / -20%) left the tree, since nobody taps fields once Automation I's harvesters arrive. Transportation I now follows Automation I. Saves drop the nodes; a running timer on one is cancelled and refunded (`ResearchService.RetiredResearch`). The tap-cooldown machinery (`ResearchSO.fieldCooldownMult`, the Quick Hands prestige upgrade) is unchanged.

**Removal refunds** (`DemolishRefund`, applied by `DeconstructController`): removing a building returns `Fraction × spent`, where spent = placement cost after the prestige discount + every speed/storage/input upgrade bought. The building's whole spent amount leaves `TotalEntropySpent`, so net worth drops by the unrefunded part and place/remove loops can't farm prestige. Belts are free (no refund). The grid's only Maxwell's Demon can't be removed, and every removal asks to confirm (`ConfirmPrompt`).

**Surplus sales** (`SurplusSale`, #312): items a building can't use never pile up unseen. Sold at `Fraction × Demon price` (base 50%, +10% per level of the `surplus_resale` Surplus Brokerage prestige upgrade, max 100%): **an item the recipe uses that reaches a full input** (full-input autosell, 2026-11-11: the belt keeps moving instead of backing up and stalling its producers), a belt's front item jamming a needed item (`ConveyorSystem` overflow), and inputs a newly set recipe no longer uses (`HUDBuildingInspectorSubController.SetBuildingRecipe`). An item the recipe doesn't use still waits on the belt, and a building with no recipe never sells. A tail beside several inputs prefers one that takes the item (the Demon included, at full price) over selling. Fractions of entropy carry over between belt sales; the inspector's "Selling surplus" row shows the last 5 s per building (`SurplusSaleLog`). Offline, items stuck at a starved building and the excess an over-supplied building can't use at steady state sell at the same rate (`IdleGraphAnalyzer` `surplusSaleFraction`, `ExcessInto`).

**Live wiring:** `assembly_line` (craft speed) and `quantum_yield` (output) flow through `PrestigeData.SpeedMultiplier`/`OutputMultiplier`, which `ProductionSystem` and `CollectorSystem` read live (with the megastructure `GlobalProductionBonus`) and the idle snapshot folds in. Fractional output bonuses carry between crafts (`OutputCarry`). Research is priced by `ResearchCost.Effective`: Memory Resonance on every node. Research discounts come from upgrades only; the per-node "finished on an earlier run" discount (`prestige_memory_discount`) was removed 2026-11-15.


### Planned content: the Item Timeline economy (2026-11-23)

Content marked `"planned": true` in `game_data.json` (items, recipes, research, blocks) is priced by `scripts/economy_plan.py`, the model the Item Timeline page shows (https://claude.ai/artifact/68WpPYX6DBZiXku4sES1Dd), and `rebalance_curve.py` leaves it alone (it treats planned research as off-curve and planned items as already priced). Phase 1 covers Physics from `light_elements` to `iron_convergence`; phase 2 the life-chemistry chain from `chemistry_lab` to `energy_currency`; phase 3 Biology and the ores; phase 4 Engineering and Deep Physics. Only the utility nodes (belts, extraction, surplus containment, nucleon harvesting) are still priced by the derived curve above. The long game is Ascension: see `chemistry-biology.md` and `AscensionRules`.

- **Wage on time, not research count:** wage(H) = 20 x 2^((H - 1) / 10) entropy per building-second at active hour H (2 active hours a day). Value = (inputs + wage x craft) / output quantity, as before.
- **Research** = 5 buildings x wage x (1.15 ^ walls cleared) x the active seconds since the previous unlock in any world (one wallet). Walls (`walls` in the plan) are where the timeline makes the player prestige several times at one spot; the 1.15 per wall is what the prestige shop's tracks are assumed to add.
- **Plan and game stay in step (2026-12-02):** `python scripts/economy_plan.py --check` prices the plan and fails when any item differs from `game_data.json` by more than 2%; CI runs it with `nucleon_pacing.py --check` (PR Tests, Balance Checks). The opening rows (`p_ignition`) carry the game's hand-tuned values as `builtValue` and `craft`, so a change to the opening (like the x2.5 nucleons, Helium 20 s / 40) must also go into `docs/balance/item-timeline-plan.json`, or re-running `apply_item_timeline.py` would put the old prices back.
- **Physics lattice (2026-12-05):** `scripts/physics_lattice.py` changed the Physics rows of the plan and the game together (new recipes, parts, the descent moved before `explosive_burning`, new phase `p_explosive`); see `elements-and-isotopes.md` "Physics lattice". Research that moved in time was rescaled by its plan share; tuned walls (light nodes from r1, `iron_convergence` and `wall_gates.py`'s REPRICE list, where `decay_branches` became 2.92M; 2.18M since the round-2 re-tier) kept theirs. The model prices from inputs only and gives no credit for byproducts, so a recipe that returns a valued byproduct (D's Helium back from Li/Be/B) is paid twice in `progression_curve.py`: leave such byproducts out until the model handles them. Prestige plan after the change: runs 1-9 unchanged, 10-19 faster by 0.6-2 h (cheaper descent), 20+ about 0.2-0.6 h slower. L2 (`scripts/physics_lattice_l2.py`) added a Plasma row before Magnesium (Mg..Ar about +150 each) and the `deuterium_extraction` node (25K after `fusion_i` until 2026-12-06; then 370K / 5 min after `cno_cycle`, 324K since the round-2 re-tier, owner: runs 1-5 -0.03 h, 6-8 +0.3..0.4 h, later +0.1..0.2 h). A side unlock in the early blocks is bought by every run in `prestige_plan.py`, so price it small (at 300K it slowed runs 3-5 by ~45%); research may not cost less than its prerequisites (`ProgressionBalanceTests`). L3 stacked recipes (`stack_of`, `scripts/stack_recipes.py`) are left out of `progression_curve.analyse`: they need an improvement line the curve does not buy, so pacing is unchanged by them. L5 research packs (`deliveries`, `scripts/physics_lattice_l5.py`: Fusion II, Fusion III, Explosive Burning, Iron Convergence) are not modelled by `prestige_plan.py`; they are delivered once per save (they survive prestige), so they slow only the first run that reaches each node (sizes 150/60/40/100, about 10% of the curve's wait for the node; `scripts/lattice_balance.py` reports packs, stacking prices and stack power in minutes of income). Stack Efficiency costs the building's own speed-upgrade prices.
- **Smoothing:** costs along the planned chain are pooled (pool adjacent violators) so a node never costs less than its prerequisite; a wall becomes a stretch of dear research.
- `progression_curve.py --report` has no prestige-upgrade model, so planned blocks read about 1.15^walls slower than their `target_hours`; that is expected.
- **World tracks** in the prestige shop: `UpgradeEffectType.WorldCraftSpeed` / `WorldOutput` with `UpgradeDef.world` (Physics: Fission Yield +15% output, Neutron Economy +10% speed). `WorldRules` writes them onto the `ActiveWorldRules` singleton (`SpeedMult`, `OutputMult`) on every world load and after a purchase; `ProductionSystem`, `CollectorSystem`, the idle snapshot and the inspector apply them. Quantum Yield has 20 levels (top level 48,000✦).

## Crew world money (C2b, 2026-12-08)

The crew world (Engineering) runs on money ($), not entropy; the other worlds are unchanged. Numbers come from the C11a crew simulator's defaults. `scripts/crew_money.py` (`--apply` / `--check`, in the Balance Checks CI job) derives every value below into `game_data.json`; constants live in `game_config` (`crew_money_scale`, `crew_depth_bonus`, `crew_seed_grant`, `crew_prestige_conv`).

| Rule | Value |
|---|---|
| Wallet | `CrewMoney` (`Money`, `Lifetime`, `Spent`), run-scoped (a prestige resets it, `currentRun` fields) |
| Seed grant | $5,000 once per run (C10b opening; was $2,000), the first time the crew world is live; goes to `Money` only, not `Lifetime` |
| Item money value | `money_value = value_e / 100,000 x 1.3^depth`; depth 0 for an item no crew recipe with inputs makes (ores, silica, coal, ecosystem), else 1 + the deepest input. Hematite $34.80 (depth 0), iron oxide $209.30 (1), pig iron $1,154.52 (2), steel $1,821.31 (3), dyson node $5.92M (7) |
| Earning | truck orders and the dock's payday spot sale (C5a), and base-vein taps, pay `money_value` into `Money` and `Lifetime`. The Demon is off in the crew world |
| Research | `money_cost = cost_e / 100,000` for every crew research (tab or required world), except the opening: **Ore Prospecting is $0**, Base Metals $500 and Roasting $1,000 (C10b `OPENING` table in `crew_money.py`; their `cost_base_currency` still reads $58,300 / $58,300 for net worth, prestige and the Preventive Maintenance prices). The currency follows the research's world: other worlds' research stays entropy even while the crew world is live. Memory Resonance applies as for entropy |
| Buildings | `money_cost` from the sim's table: Metal Harvester $300, Roaster $1,500, Blast Furnace $3,000, Rolling Mill $4,000, Electrolysis Cell $6,000, Alloy Forge $15,000, Fab $20,000 (the six that replaced the Materials Forge in C3), Assembly Line $30,000, Clean Room $50,000, Antimatter Lab $80,000 (C11c split the Component Fabricator). Prestige `CostReduction` applies; demolish refunds money. There is no per-copy price growth in code (the `building_purchase_multiplier_*` config is unused) |
| Other spends | field purchases, building upgrades and the Nucleon merge fee made while the crew world is live are charged as `cost_e / 100,000` $ (at least $1); world and site unlocks stay entropy |
| Net worth | `+ Lifetime x 3,000` e per $ (held and spent not added again) |
| Idle / offline | the crew world's idle snapshot is money a second net of payroll (C9, "Crew offline" below); it never pays entropy. Lifetime money grows by the gross rate (C10b) |

## Crew payroll (C2c, 2026-12-08)

Workers staff the crew world's buildings from day one. Since C4a each worker is a figure on the map that walks from home to its post and **counts only once it stands there** (below); payroll and strikes matter immediately. Numbers are the sim's defaults, all in `game_config` as `crew_*` keys and the top-level `crew_roles` list in `game_data.json`; the rules are `CrewRules`.

| Rule | Value |
|---|---|
| Roles | miner, smelter, forger, operator, transporter, loader, builder. All seven are hireable (since C6b) |
| Salary per minute, level 1 | miner $15, smelter $25, forger $30, operator $15, transporter $10, loader $10, builder $12. Each promotion level multiplies it by 1.25 (`crew_salary_growth`) |
| Payday | every 60 s of factory time (`crew_payday_seconds`, `FactoryClock`). Pay = the sum of salaries of the whole crew, strikers included |
| Strike | money short of the payroll: the **newest** workers strike one by one until the rest can be paid, and the rest are paid exactly; strikers get nothing and work nothing. Worked out from the whole crew each payday, so strikers return (oldest first) as soon as the money covers them. Nobody quits |
| Hire | needs a free bed and money >= payroll + the new salary (the next payday must be covered) |
| Beds | 10 free (`crew_base_beds`) + 20 per crew quarters (`crew_beds_per_quarters`), capped at 100 (`crew_cap`) |
| Crew quarters | `crew_quarters`: 2x2, $1,500, no recipe, no power, available from the start, plain box look. Demolishing it is refused while the beds would drop below the crew size |
| Promotion | level 1-5 (`crew_max_level`). Fee = 10 paydays of the new salary (`crew_promo_paydays`), paid at once; the money left must still cover the next payday at the raised salary. Each level adds +100% work (`crew_promo_effect`): a level-L worker gives L units |
| Work rate (C10b) | `crew_work_rate` **2.0**: each work unit crafts and harvests twice as fast as one craft time (the sim's `workRate`). Only recipes and harvests; builders, hauling, loading, operators and the stage work are not scaled. Offline uses it too |
| Staffing | each crew building has 2 job slots (`crew_slots_per_building`). Its work multiplier (`CrewStaff.WorkMult`) = the sum of units of its non-striking workers of its role; 0 = it does not run, 1 = today's speed. A worker whose role no longer matches (recipe changed) counts 0 until reassigned or retrained |
| Building role | `RecipeSO.crewRole` (`crew_role` on each crew recipe): harvester recipes = miner; Roaster, Blast Furnace and Electrolysis Cell = smelter; Rolling Mill, Alloy Forge, Fab, Assembly Line, Clean Room and Antimatter Lab = forger; the dock (loader) and coal plant (operator) carry their own `crew_role` |
| Walking (C4a) | site workers walk **1.0 tiles/s** (`crew_walk_speed`; promotion does not change it); transporters haul at **0.6 tiles/s** at level 1 (`crew_haul_speed`, C4b) and walk x (1 + 0.25 per level above 1) when promoted. A worker counts only while its agent stands at its own building's work spot: walking, Confused (no path) and striking workers count 0. A building walled off from its workers does not run. Idle workers go to the nearest crew quarters, else the spawn cell `crew_spawn` (10, 3 on `site_foundry`). Crossing the 14x14 start area takes about 14 s |
| Retraining | free at any time (no fee in C2), keeps the level, drops the post; only into a hireable role |
| Fire | any time, frees the bed, no refund |
| Prestige | workers, posts, the payday timer and strikes live in `currentRun` and reset |
| Offline / other worlds | no payday and no live production while the crew world is not live; the snapshot pays its money instead, net of this payroll (C9, "Crew offline") |

Worked example: hire 2 miners and 1 smelter from the seed (now $5,000). Payroll = 15 + 15 + 25 = $55 a payday, so a payday leaves $4,945. If money is $40 at payday, the smelter (newest) strikes and the miners are paid $30, leaving $10. At $20 the smelter and the second miner strike and $15 is paid; at $10 all three strike and nothing is paid.

**C2 choices, owner can change:** (1) hiring uses a cash rule (money >= payroll + the new salary) instead of the spec's net-income gate, which deadlocks the first hire (no income without a worker); (2) 10 free beds per run, so the first workers need no quarters.

Opening (settled 2026-12-08, Opus review): Ore Prospecting is free, so the run opens mining the starting ores, selling them to trucks, at the dock's spot sale and by tapping veins, from the seed grant, and the first paid research is Base Metals. C10b re-tuned it (2026-12-09): the first Roaster comes about 20 minutes in (seed $5,000, Ore Prospecting 90 s, Base Metals $500 + 8 hematite + 150 s, Roasting $1,000 + 5 coal + 150 s; 3 chalcopyrite until the owner moved the tutorial's goods to the base veins, 2026-12-09). Before, the timers alone were 3 x 40 min and the money $116,600. The saved time goes back on the Steelmaking and Electrolysis timers (2,400 s -> 6,300 s each, money and goods unchanged; owner 2026-12-09), so a crew run stays within 2% of its pre-C10b length (sim, work rate 2: 3.93 / 5.98 / 10.09 / 11.00 / 11.88 h for runs 31 / 32 / 36 / 38 / 42, against 3.95 / 5.86 / 10.16 / 11.04 / 11.91 h before). See `crew-world.md` "The opening".

## Crew logistics (C4b, 2026-12-08)

In the crew world **transporters carry every item; there are no belts.** A harvester's ore waits in its output until a transporter walks over, loads its hand cart and wheels it to the building that needs it; whatever nobody needs goes to a storage pile, else the dock (spot sale on payday). Numbers are the crew sim's (`EngSim.JobBoard`, `crew_sim.py`); rules in `CrewJobBoard` / `CrewHauler`; constants in `game_config`.

| Rule | Value |
|---|---|
| Role | `transporter` is hireable ($10/min at L1, same salary table). It has no post: it lives at home (nearest crew quarters, else the spawn cell) and takes jobs |
| Speed | `crew_haul_speed` **0.6 tiles/s** at level 1; since C7 a promoted transporter walks faster: `crew_haul_speed` x (1 + `crew_walk_bonus_per_level` 0.25 per level above 1), so L2 1.25x, L3 1.5x (C10a; see "Crew heat") |
| Cart | `crew_cart_capacity` **3** at L1; capacity = round(3 x the worker's level units), so L2 6, L3 9, L5 15. Transporters walk `crew_haul_speed` **0.6** tiles/s, site workers `crew_walk_speed` 1.0 (owner 2026-12-09: walkers 0.4 -> 1.0, transporters 0.2 -> 0.6, cart 8 -> 3, heat 120 -> 40 s, so hauling and the hot range stay about the same) |
| Needs | for each building with at least one worker of its role posted, and each recipe input: `max(crew_buffer_units, 2 x recipe qty) - held - already incoming`, `crew_buffer_units` = **5** (the sim's `bufferUnits`). Harvesters have no needs. Held counts the input buffer and the creation buffer |
| Order | lab goods (`PrioLab` 0), sphere parts (`PrioSite` 1), coal (`PrioCoal` 2), inputs (`PrioInput` 3), truck orders (`PrioOrder` 4), then surplus (`PrioSurplus` 5) |
| Matching | per need: the nearest source with free stock (output minus outgoing reservations), then the nearest idle transporter to that source; qty = min(cart, need left, free stock). The board dispatches as soon as 1 item is free, as the sim does, so a slow harvester gets one-item trips until a stock builds |
| Surplus | an output nobody asked for, once free >= min(cart, half the output capacity), is hauled to the nearest pile with room, else the dock (sold on payday) |
| Trip | walk to the source's work spot, pick up, walk to the destination's work spot, drop (input buffer, or the Demon's intake). Reservations are derived from the hauls each tick |
| No path | Confused for 4 s: the job goes back to the board; the load goes to the destination if reachable, else back to the source |
| Belts | none: the build menu hides the belt tool, placement refuses ("Workers carry everything here"), and saves drop the Foundry's belts once (reset version 2, no refund) |

**Hauling priority (C4c, 2026-12-08).** Every crew building has a priority: **High**, **Normal** (default) or **Off**; the quarters, dock, lab and megastructure site are always Normal and can't be changed. Set in the inspector's Crew section; saved run-scoped in `currentRun.crewPriorities` (only non-Normal entries; a move carries it, a demolish or a prestige drops it).

| Priority | Effect |
|---|---|
| High | inside one job class the board plans High buildings' needs and surplus before Normal ones. Classes keep their order (inputs before any surplus); distance still picks the nearest source and transporter |
| Normal | the board's order, as in C4b |
| Off | transporters ignore the building: it posts no needs, is never a source for a need and never a surplus origin. Hauls already under way still finish. It keeps running on what it holds |

The Crew panel's **Jobs** tab (`CrewJobView`, checked once a second and rebuilt only when its `Key()`, the sub-tab or the width changed) lists the summary ("N transporters: X busy, Y idle. Z jobs waiting.", plus "Hire more transporters to keep up." when jobs wait and nobody is idle), the open needs in board order (building, priority badge, item, wanted, on the way; 20 rows then "+N more") and the hauls under way.

Worked example: a Metal Harvester on hematite with 1 miner (1 hematite a minute), a Roaster making iron oxide (2 hematite in, 15-item output) with 1 smelter, a Demon, and two transporters T1 and T2 at the spawn cell. The Roaster's need is `max(5, 2 x 2) - 0 = 5` hematite. When the harvester's first hematite is free the board sends the nearest transporter (T1) for it (qty = min(3, 5, 1) = 1); the next one, a minute later, goes with T2 (the first is still on the road, and its reservation counts, so the need is 4 then 3). Once 5 are booked or delivered the Roaster is stocked and the transporters go home. The Roaster crafts iron oxide into its output; when 3 sit there (min(3, 15 / 2)) a transporter carries them to the Demon for 3 x $209.30. T1 carries the first hematite and T2 the second; neither can carry more than 3 at level 1, and a transporter whose job is under way is never given a second one.

## Crew trucks (C5a, 2026-12-08)

The truck dock turns finished goods into money. Constants are `game_config` keys (`crew_*`), the item numbers `money_value` and `crew_depth` on items (`scripts/crew_money.py` derives both and `--check` guards them).

| Rule | Value |
|---|---|
| Dock | `truck_dock`, free, 3x2, base building on `site_foundry` at (14, 3); cannot be moved or demolished; site role loader, 2 slots per bay |
| Bays | `min(4, 1 + loaders / crew_loaders_per_bay)`, per-bay slots 2 (so 2 loaders = 2 bays) |
| Truck cycle | away `crew_truck_turnaround` 60 s, then arrives with one order: `crew_order_size` 20 of one item (first truck on a new bay after 10 s; no order possible = retry in 10 s) |
| Item picked | among unlocked crew products within `crew_order_span` 2 depths of the newest, prefer those being made (a crew building runs a recipe for them), else any order item; seeded saved RNG; sphere parts held (see below) are never ordered |
| Loading | one truck at a time, `crew_load_rate` 0.5 items/s x loader level, summed over the loaders at the dock that have arrived and are not on strike |
| Pay | `qty x money_value x (1 + crew_order_premium x crew_depth)`, premium 0.1 per depth |
| Hauling | the dock's order need (qty left to load - dock stock - on the way) is hauled at `PrioOrder` 4, between inputs (3) and surplus (5) |
| Surplus | goes to the nearest storage pile with room, else the dock; sphere parts are never sent as surplus |
| Spot sale | on each payday, dock stock no waiting truck wants (and the sphere does not hold) sells at `crew_vein_price` 0.8 x `money_value` |
| Storage pile | `storage_pile`, $500, 1x1, `crew_pile_capacity` 100 items of any mix; a source and a destination for transporters |
| Held for the sphere | every remaining stage's parts (less what the megastructure site holds) are never ordered, spot-sold or hauled as surplus; since C11d the current stage's are hauled to the megastructure site instead of waiting to be collected (see "Crew megastructure") |

Worked example: one Roaster making iron oxide (`money_value` 209.3, depth 1, 2 hematite -> 1 in 90 s), 2 loaders (level 1) on the dock, 3 transporters and a pile. Two loaders open 2 bays and load 1 item/s, so one 20-item truck loads in 20 s. Trucks order iron oxide x20 (the only product being made; hematite is within span but not made), and each pays 20 x 209.3 x 1.1 = $4,604.60. The Roaster is the limit: 20 oxide take 30 minutes at one worker, so trucks wait at the dock. Transporters bring the oxide to the dock first (order need), then surplus beyond the order goes to the pile. Unwanted hematite piles up at the pile, not at the dock. On payday any oxide at the dock that no waiting truck wants spot-sells at 0.8 x 209.3 = $167.44 each. The spot sale is a floor: a delivered order pays 1.1 x list, so the truck always beats spot.

## Base ore veins and net income (C2d, 2026-12-08)

The way out of a cash crunch, and the readout that says whether the crew pays for itself.

| Rule | Value |
|---|---|
| Base veins | `site_foundry.base_fields` in `game_data.json`: **hematite (6, 8), coal (9, 8), quartz sand (12, 8)**, inside the Grid Expansion level 0 area (x/y 3-16), always present from the start of a run. No harvester on them up front; a Metal Harvester can still go on one. They can't be moved or removed (`BaseFieldRules`) |
| Tap | the ordinary field tap sells one ore at once for `crew_vein_price` (0.8) x its `money_value` (vein cooldown below) into `Money` and `Lifetime`, with a "+$27.84" float: hematite $27.84, coal $34.00, silica $24.00. Other crew-world fields collect the item as before. Item stars and Appraisal are not applied |
| Rate | a base vein tapped for cash in the crew world waits `crew_vein_cooldown` **30 s** (not its field's 3 s, and tap-speed research doesn't shorten it), so the three veins give **6 taps a minute**, the sandbox rate: about $170 a minute, enough to cover a short payday (a 3-worker crew costs $55) but not an income that skips the crew (Opus review: at 3 s it was about $1,700 a minute, Base Metals in 35 min of tapping) |
| Net income | `CrewLedger` (in memory, run-scoped, resets on load): money earned in each payday window (the rise in `CrewMoney.Lifetime`; the seed grant and refunds don't count) minus the payroll paid at its end, **averaged over the last 5 paydays, shown per minute** in the Crew panel. A dash until the first payday |

## Managers (retired in C1, 2026-12)

The hireable managers (8 crew, hire + star tiers, a 20,925✦ sink at most) are gone: the `managers` block left `game_data.json`, and every ✦ a save had spent on them was refunded once on load (`ManagerRetirement.Migrate`, see `save-system.md`). The prestige shop is now the only ✦ sink. `scripts/prestige_plan.py` keeps an extra income multiplier column at 1.0 for every run; its pre-C1 values were 1.2-1.6x (runs 3-9) and 2.0x (run 10 on), so pacing from run 7 on is longer until the balance PR that follows C1.

## Megastructure (Dyson Sphere — meta layer above prestige, `MegastructureService.cs`)

Endgame project gated by `dyson_engineering` research (`megastructure.required_research`, phase ⑮). 5 stages, each consuming tier-5 components and granting a permanent stacking reward; completed stages + partial contributions survive prestige (`SaveData.megastructureStage`/`megastructureContrib*`). Reward wiring: Output/Speed bonuses push into the `GlobalProductionBonus` ECS singleton (read **live** by ProductionSystem/CollectorSystem + folded into idle); the prestige-gain bonus is read by `PrestigeMath.EarnedNow` via `GetPrestigeGainBonus()`. In every world but Engineering parts are contributed from the inventory; in the crew world the crew hauls them to a megastructure site and builds each stage ("Crew megastructure", C11d), which completes it through `CompleteStageFromCrew`.

| Stage | Cost (tier-5 items) | Reward |
|---|---|---|
| 1 Scaffold Ring | 10× dyson_node | +10% output |
| 2 Support Lattice | 25× dyson_node + 5× orbital_frame | +10% craft speed |
| 3 Inner Shell | 50× dyson_node + 20× orbital_frame + 2× graviton_lens | +25% output |
| 4 Stabilizer Array | 40× orbital_frame + 10× graviton_lens | +25% craft speed |
| 5 Stellar Engine | 100× dyson_node + 80× orbital_frame + 30× graviton_lens | ×2 prestige currency earned |

## Derived economy (2026-11-02): how values and research costs are set

Item values after the tutorial and every post-tutorial research cost are **generated**, not hand-tuned. Do not edit them one by one: change the curve and re-run.

- `python scripts/progression_curve.py` writes `docs/progression-curve.html` (payback per research, estimated playtime, best earning rate, every item value by unlock, flags). `--report` prints the same as a table. Re-run it after any balance change and check the flags.
- `python scripts/rebalance_curve.py` previews the derived values; `--apply` writes them (then run Import Game Data and sync the `ItemBalanceTests` pins).
- **Unlock order** = the cheapest research whose prerequisites are met, repeatedly. A recipe counts from when it is unlocked *and* its inputs can be made.
- **Anchor:** everything the Physics tutorial makes (up to `fusion_i`) keeps its value and cost. Particles keep fixed values (α 10, β 2, n 3, ν 3, γ 5).
- **Values:** a later recipe that makes a new item is priced `outputs = inputs + wage(n) × craft time`, wage(n) = the tutorial-end rate × **1.19** per research. So every craft gains and one building on the newest recipe earns about wage(n). Physics recipes price elements; Chemistry/Biology harvesters reuse those prices, and any raw collect recipe is slowed to `value ÷ wage` so a mine never out-earns its unlock (#332).
- **Back-pricing:** a recipe whose products were priced by a dearer route (Plutonium fission makes the same fragments as U-235 fission) would out-earn its wage; its harvested inputs are raised until it earns the wage, and their harvesters slow to match. Items the tutorial prices are never changed.
- **Off-curve research:** a research flagged `"advances_curve": false` (Transportation II) is a side upgrade: `rebalance_curve.py` does not count it as a wage-curve step, and it takes its position's cost share without shrinking the rest of its block. Adding one prices only itself (the block runs a little over its target); a normal node would reprice every later item and research (~19%).
- **Cost multiplier:** a research may set `"cost_multiplier"` (default 1) to cost that many times its curve position, for a node that unlocks more than its position assumes (Surplus Containment had 2 from 2026-11-19 until it became the I-V improvement line; no research in `game_data.json` sets it now, the scripts still read it). The extra sits on top of the block budget, like an off-curve node, and unlock order uses the cost before the multiplier (`progression_curve.py`), so the node stays where it is instead of being pushed later and priced again.
- **Research blocks (game phases):** `research_blocks` in `game_data.json`; every research names its `block`. Each block has `target_hours`, the time a player running 5 buildings should spend clearing it. Current plan (2026-11-19 Chemistry gate): Ignition (tutorial, 1h, costs kept), Foundations 1.4h (models 2.7h; lowered when molecular_synthesis and heavy_elements left it, so early prices stayed close), Stellar Forge 4h (fusion_ii, mid_elements: the end of Physics before the gate), First Chemistry 2h (chemistry_lab, molecular_synthesis), Deep Burning 8h (fusion_iii, explosive_burning, transition_metals), Actinide Frontier 20h (now with heavy_elements), Chemistry World 20h, Synthetic Frontier 30h, Biology World 40h. Unlock order runs block by block, cheapest first inside one.
- **Research costs:** each block's budget is spread over its research, each node 1.2× the one before (or the block's own `ramp`: Foundations uses 1.7 so the first nodes after `fusion_i` cost 6.4k, 11k, 18.6k, 31.6k instead of 52k+, 2026-11-14), and `cost = share (building-minutes) × 60 × best rate before the node`; a node never costs less than 1.05× its dearest prerequisite. Edit blocks and targets in the research tree editor (`docs/research-tree.html`, https://claude.ai/artifact/CF6rEtx6GunCJMeGqaRgg9), apply with `scripts/apply_research_tree.py`, then re-run the rebalance. `docs/progression-curve.html` shows target vs model per block.
- **Prestige pacing (Physics and Chemistry):** `docs/balance/prestige-pacing.xlsx`, generated by `python scripts/prestige_plan.py` from the same curve. The same run also writes the dev console's `prestige snapshot <n>` data (the plain command starts run n+1 with the plan's levels bought; `prestige snapshot <n> shop` leaves the currency unspent) (`Assets/Scripts/DevConsole/PrestigeSnapshotData.g.cs`: ✦ earned, reach, open worlds and plan levels after n prestiges; `PrestigeSnapshotTests` fail if it drifts from game data), so re-run it after any change to PLAN or the economy. 8 runs clear Physics (~36 active hours, the blocks' target) only if research discounts (Memory Resonance) and Assembly Line / Quantum Yield are applied live; as shipped neither is, so every run replays at full price (~84 active hours). Removing the per-node memory discount (2026-11-15) took the plan's 8 runs from ~41 to ~45 active hours (runs 2-8 each +0.1 to +0.9 h). It also models the proposed timed Entropy Surge ad (minutes of income, 15 min cooldown) against today's 10%-of-net-worth Entropy Boost. **Since r1 (2026-12-01)** the plan is 9 runs over the first three Item Timeline walls: Oxygen (prestige after `light_elements`, runs 1-3), Sodium (after `cno_cycle`, runs 4-6) and Silicon (after `fusion_ii`, runs 7-9, then Chemistry opens). It takes about 12.4 active hours and 2.6 days with ads (regenerated 2026-12-02 for Helium 20 s / 40 and Hydrogen 5 s / 12.5). It reads the curve through `progression_curve.analyse`, leaves out improvement-track research (optional, #641), and uses the current Physics block ids. It models Ignition Drive (Plan col AJ): +25% a level on nodes whose best earner is an `opening_chain` recipe (Research col L, nodes 1-10). Run 1 earns about 103 ✦ at the x2.5 prices, enough to max Ignition Drive at once. The owner kept those prices (5/10/20/40, P6, 2026-12-02): doubling or tripling them only moved the Silicon wall 0.04-0.12 days, and maxing it after the first prestige is the hook. That halves run 2 (2.2 to 1.1 active h), and without it the Silicon wall comes on day 3.6 instead of 2.6. The longest gap is Stellar Forge in run 7, at 70 min (GapTarget 60). **Since P6 (2026-12-02)** the plan runs past Silicon through the Chemistry walls to ATP (runs 10-32: Titanium, HCN, Lead, Phosphoric Acid, Copper, Palmitic Acid, Iron, ATP), about 174 active hours and 28 days with ads. Each node is tagged with the world of its best earner (Research cols M/N), so the world tracks (Fission Yield, Neutron Economy, Spring Pressure x `SpringEff`, Catalysis; Plan cols AK-AN) speed up only their own world's research; Plan col AO flags a run that reaches stage-gated research before run `GateRuns` (5). `python scripts/prestige_plan.py --report` prints the same model from Python (it matches the workbook and the page). **Upgrade-gated walls (P6 C, 2026-12-02):** the sim showed a straight run from Silicon to ATP (~60 active h) beat prestiging (~174 h), so the walls past Silicon now need prestige shop levels (research `required_upgrades`, `WallGate`, checked in `ResearchService.CanPurchase`; the panel says "Needs Catalysis V (prestige shop)"). `scripts/wall_gates.py` writes them: the Item Timeline's "breaks" levels at 0.6x (Titanium: Overdrive 2 + Echo 1 until 2026-12-05, dropped by the owner because the Physics lattice put it in the same run as Iron; HCN: Spring 2; Lead: Fission 2; Phosphoric: Catalysis 2; Copper: Neutron 2 + Quantum Yield 3; Palmitic: Catalysis 3 + Spring 3; Iron: Fission 3 + Neutron 3; ATP: Catalysis 5), because the full levels took 42 runs / ~48 days at today's currency. It also reprices three single grinds for ~45 min gaps (`energy_currency` 884M -> 74.5M, `spallation_11` 70.8M -> 25.5M, `decay_branches` 6.27M -> 4.54M). The plan is now 24 runs, ~161 active h, ~25.7 days with ads to ATP, every Chemistry-era gap under 55 min; runs from Copper on are 11-12 active h. Plan col AO shows LOCKED for a run that crosses a gate it hasn't bought. Oxygen/Sodium/Silicon stay economic (r1); Biology/Metallurgy/Engineering gates wait for their full test. **Past ATP (P6, 2026-12-02):** the plan runs on to Dyson Engineering (runs 25-34: Biology, Metallurgy and Engineering, with their tracks Growth Media / Furnace Heat / Precision in Plan cols AP-AR, Research cols P-R, and the Metallurgy/Engineering delivery stages as an EARLY check: a stage a run, counted with COUNTIF over runs that reached the delivering world). Deep Physics is an optional branch (no later research or recipe needs it) and is left out of the curve (`DEEP_PHYSICS`, `--deep` puts it back). Result: the Megastructure's research on ~day 96 (timeline first clear ~91), ~614 active h in all, but the later walls are still economic: single grinds of 5-19 h (Biology Lab, Multicellular Life, Metamaterials, Gravitics) and runs of 23-91 active h. With Deep Physics, Island of Stability (870B at ~51K e/s) is a ~105 h grind in every run. **Later walls gated (P6 F, 2026-12-02):** `wall_gates.py` gates Prokaryotic Cell (`cell_biology`: Growth Media 2), Ecosystem (`ecosystems`: Growth Media 4 + Echo 2; Echo 3 held the plan there 10 runs), Titanium Alloy (`light_alloys`: Furnace Heat 2), Metamaterial (`metamaterials`: Furnace Heat 4 + Precision 1), Graviton Lens (`gravitics`: Precision 3) and Dyson Node (`dyson_engineering`: Precision 5), and reprices 19 later research for ~50 min gaps, iterated with the gated plan (e.g. `ecosystems` 13.7B -> 1.87B, `metamaterials` 709B -> 36.6B, `gravitics` 4.74T -> 183B, `dyson_engineering` 4.74T -> 418B; never below a prerequisite). The later Grid Expansion lines follow their new entry research (Biology 170M, Metallurgy 6B, Engineering 100B, x2 a level; today's costs are in the Grid Expansion row above). The plan is now 42 runs, ~512 active h, the Megastructure's research on ~day 80 (timeline ~91); runs past ATP are 13-24 active h; every later gap is 50-54 min except `base_metals` (68, at `ore_prospecting`'s price). Not hand-tested yet. **Every world earns (r5 PR 3, 2026-12-07):** since 0.6.337 each world reached pays its layout in full while the player is in another (`OtherWorldsIncome`), so the plan's `AllWorlds` input (default 1; 0 = the old one-world model) pays each node by the best recipe of every world so far, each at its own track (Research cols S-X from `progression_curve`'s `best_by_world_before`; Plan col P; `node_seconds` in Python; `r.wr` in the page). It assumes every world runs `Buildings` buildings on its best recipe. Result: runs 1-9 unchanged (Physics only); from run 10 each run is 1.2-1.6x faster in active play; 511 -> 340 active h and ~80 -> ~54 days with ads to the Megastructure's research; ✦ per run and every gate check unchanged (net worth is research-based, walls are shop gates); every node's longest grind now under 55 min (spallation_11 70 -> 36). Two model-only cost levers test winning the days back (inputs `LateCost` and `Reprice`, both off by default; game data unchanged): a flat `LateCost` x1.6 on the 70 nodes earned while 2+ worlds run gets back to ~80 days but pushes 13 runs past the 60 min gap target, because per-node speedups range 1.03x (Ecosystems) to 2.2x (Cells); `Reprice` 1.0 (each node's cost x its own speedup, Research col Z) restores the old pace almost exactly (515 active h, 80.9 days, same gaps) and pays ~3% more ✦. Owner (2026-12-07): wait for beta data before repricing the game; if it is done, col Z is the per-node multiplier to apply.
- **Whole-game re-tier sim (P6 round 2, 2026-12-11):** `scripts/retier_sim.py` + `scripts/retier_engine.js` simulate all four worlds as one run sequence. The model is written once, in JS: Python runs it through node (`--report`, `--scenarios`, `--fit`, `--sens`, `--html`) and the Re-tier Lab page (`docs/balance/retier-lab.html`, template `scripts/retier_lab_template.html`) runs the same file in a Web Worker, so there is no Python/JS parity to keep. Physics to Biology use `prestige_plan.py`'s model (`--check-plan` replays its PLAN on the engine: exact match). Engineering runs research to `ore_prospecting` on entropy, then the crew sim (`crew_sim_engine.js`, crew world at the game's `crew_*` game_config values) plays the money economy to the target; the final run also builds the Dyson Sphere's 5 stages. Instead of the hand-written PLAN, a greedy, gate-aware planner picks each run's target and shop levels. A run stops before a wall gate it can't pass, a delivery stage not yet earned, a new research longer than `WallMin` (75 min), or `MaxRunH` (30 h), with at most `WallRepeats` (3) stops at the same research. It then buys gate levels first, then the shop level with the shortest payback in ✦/day (`PaybackDays` 30). A crew-world gap is the earning wait between research (timers excluded, as for entropy). Levers are per world (research cost x, gate depth x), per block, per research (`nodeCost`), plus prestige inputs and crew params. **Results before round 2:** 53 runs, 677 active h, first clear day 62; Physics to Biology follow the item timeline (Chemistry day 4, Biology day 30), and the crew world is the short part (21 days against the planned 33). 13 runs had a grind over 60 min (`mid_elements` 112, `fusion_ii` 105). Raising research cost always breaks the grind target (x2 gave 71 runs over); gate depth adds days through repeat runs instead. **Applied 2026-12-11 (S3 of the fit, now "today"):** 12 research repriced through `wall_gates.py` REPRICE (each kept at or above its prerequisites; `deuterium_extraction` at CNO Cycle x1.05 for `PhysicsLatticeL2Tests`) and gate depth moved through its GATES: Chemistry 0.5x, Biology 1.5x, Engineering 1.4x (Precision 7 for Dyson Engineering). Result then: 80 runs, 937 active h, first clear day 83.4, every grind under 60 min (worst 59, `fusion_ii` run 1); Chemistry day 3.9, Biology 17.4, Engineering 52.4. Since the Biology spread (2026-12-17, "Content runway"): 61 runs, 839 active h, day 76.8, Engineering 42.9. The planner opens shop tiers where `ShopTiers.Derived` does (tier 3 only after Chemistry's first research), so every snapshot can buy its plan (`PrestigeSnapshotTests`). The before-round-2 result is stored in `docs/balance/retier-lab-before.json` (shown as "Before round 2" in the Lab). **The run plan is now the sim's:** `retier_sim.py --write-plan` writes `scripts/prestige_plan_runs.json`, which `prestige_plan.py` loads as PLAN (replacing the hand-written 42 runs). For that plan `simulate()` reports the sim's hours, gaps, ✦ and days (`model_only=True` gives the entropy-only numbers, which `--check-plan` and `crew_sim.py` use), so `--snapshots` (dev console `prestige snapshot <n>`, `block fresh`) and `prestige_test_plan.py` follow the Lab's runs. After any balance change: `retier_sim.py --write-plan`, then `prestige_plan.py --snapshots`, then `prestige_test_plan.py`. `crew_sim.py` finds its target runs in the plan (`plan_targets`). Known crew_sim edge: at some exact shop-level mixes its chain planner never makes the 2 Plasma Containment Rings Structures needs; the engine re-runs that run without research goods and flags it (`goods_retries`).
- **Chemistry cycles (2026-11-28):** cycle-step recipes are priced by `scripts/chemistry_cycles.py`, not this curve: their products keep their prices, `loop_entropy = node wage x craft x 1.5` (paid per craft on a complete closed loop) and `heat = max(0, wage x craft - value gain)` for new step recipes (paid wherever they run, so a step on its own earns about one wage). Cycle research is `advances_curve: false` + `planned`. See `chemistry-biology.md` "Cycles".
- **Limits:** research cost is a C# `long` (`ResearchSO.costBaseCurrency`, since 2026-11-02); the script refuses a cost over 2^53 (JSON doubles stay exact below it). Prestige ✦ = `log10(netWorth / 5000) × 50`, so the smaller late values give fewer ✦ than the old curve; revisit with the prestige work.
- **Deliberate exceptions** (recipes that do not gain): the tutorial quark→nucleon steps (break even) and the Atom Generator / Manipulator on-ramps for Deuterium, Uranium and Plutonium (bred, since the Plutonium Vein is retired).
- **Molecule recipes use the real formula, one molecule per craft** (H₂O = 2 H + 1 O, NH₃ = 3 H + 1 N, SiO₂ = 1 Si + 2 O, Fe₂O₃ = 2 Fe + 3 O, UF₆ = 1 U + 6 F, CH₄ = 4 H + 1 C). Several were multiples or wrong (water 4 H + 8 O, ammonia 7 N, UF₆ from silicon) until 2026-11-18; each craft time was scaled by new atoms ÷ old atoms to keep its pace per atom, then values re-derived. Pinned in `RecipeTimingTests`. Deliberate simplifications left as they are: Liquid Hydrogen (10 H, a bulk tank, not one H₂), Octane from 4 Ethane (carbon balances, spare H dropped), and the metalworking alloys / Biology polymers (ingredient mixes, not formulas).
- Building placement and upgrade costs were checked against the new rates (0.1–17 minutes of payback at unlock) and left as they are.

## Content runway (g20, 2026-12-17)

`scripts/content_runway.py` puts the prestige plan on a calendar (90 active minutes a day, 5 sessions, half the Entropy Surge ads) and lists each day's first-time goals. Needs openpyxl: `uv run --with openpyxl python scripts/content_runway.py` (`--saver`, `--days`, `--summary`). It writes nothing and is not in CI. Model results, not playtest data. New content = main research finished for the first time, or a delivery stage.

**Biology spread, applied 2026-12-17 (owner).** Biology had two big gates: Growth Media 3 at `cell_biology` and Growth Media 6 + Entropy Echo 3 at `ecosystems`. Now each node has a small one (`wall_gates.py` GATES): Growth Media 1 `cell_biology`, 2 `bio_endosymbiosis`, 3 `multicellular_life`; Assembly Line 5 `bio_animals`; Quantum Yield 4 `bio_land_animals`; Memory Resonance 6 `bio_mammals`; Growth Media 4 + Echo 1 `ecosystems`; Growth Media 5 `bio_early_humans`. Prices did not change then. **Superseded the same day by "Woven worlds" below** for `bio_animals` and later.

| | Before | After |
|---|---|---|
| Longest Biology wait without new content | 23.8 d | 7.4 d |
| Same, for a player who only saves for gates (`--saver`) | 30.8 d | 4.3 d |
| Biology / Engineering length | 34 / 30 d | 25 / 33 d |
| Engineering opens | day 53 | day 44 |
| Dyson Sphere done | day 83.4, 80 runs | day 76.8, 61 runs |
| Days without new content, 1-30 / whole plan | 15 / 64 | 14 / 52 |

**Still open:**
- **Days 1-30 miss the target of a new goal every day.** Now (woven worlds) 11 days have no new research and 8 of those (10, 15, 17, 19, 21, 23, 26, 28) no new shop level either. No gate layout fixed this; the side goals below fill them.
- **Engineering is the emptiest world.** With woven worlds its longest waits are 11.6 (Semiconductors), 7.3 (Gravitics) and 6.0 days (Superconductors) in the engaged plan; a player who saves for gates waits at most 6.5 days up to Gravitics and 10.3 for Dyson Engineering. Don't lower single gates to shorten it: that made the plan longer, because the crew factory is then too weak for the next stage.
- **The Dyson Sphere's five stages finish within about two hours of factory time**, all in the last run.
- **Daily tasks** (settled since): craft 300/1,500 a day, the entropy task scales with the last run, and the daily prestige is optional for the complete-all reward. The weekly prestige task is 3 runs since 2026-12-22 (the plan's weeks: 7, 5, 3, 4).

**Side goals (2026-12-22, owner approved).** Twelve item milestones in `achievements.json` (Progression, `CraftItem` with an item id, `prog_side_*`), one for each day 7 to 28 with no new research. Only active production counts (`ProductionAchievementBridge` and manual crafts; idle and offline time do not), so each amount is the item's best recipe rate x 90 active minutes a day x (target day - unlock day), rounded: a model guess assuming about two buildings of it half the time, to be retuned from beta data. 200 ◆ in all, crystals only (no ✦, so the prestige plan is unchanged). The server pays from the JSON embedded in the Cloud Code module, so a change needs the module redeployed.

| Day | Milestone | Item (unlocked) | Amount | ◆ |
|---|---|---|---|---|
| 7 | Water Works | Water (4.3) | 1,500 | 10 |
| 10 | Sugar Rush | Glucose (8.8) | 200 | 10 |
| 15 | Charged Up | ATP (13.7) | 25 | 15 |
| 17 | Petri Dish | Bacterium (15.8) | 30 | 15 |
| 19 | Inner Workings | Complex Cell (17.7) | 25 | 15 |
| 20 | Colony | Bacterium | 150 | 15 |
| 21 | Powerhouse | Mitochondria (17.7) | 150 | 15 |
| 23 | Fabric of Life | Tissue (21.4) | 10 | 20 |
| 25 | Wriggle Room | Worm (23.3) | 10 | 20 |
| 26 | School's In | Fish (23.3) | 20 | 20 |
| 28 | Inside Story | Organ (21.4) | 50 | 20 |
| 28 | Two Lives | Amphibian (26.5) | 10 | 25 |

Week-long live events (launch schedule l4, #642) cover the rest of the "something every session" goal; side goals cover each player's own walls, which the calendar events cannot.
- **Weekly tournament:** one entry day a week (Friday UTC), open after the Chemistry tutorial (about day 5), and only where `pve.enabled` is on.

## Economy health & risks (re-evaluated 2026-06-28 — read before adding more track)

Findings from the full earning re-evaluation. These are the things most likely to bite as content/progression ("track") is extended.

1. **Prestige multipliers (resolved 2026-11-11).** Assembly Line / Quantum Yield are now live in `ProductionSystem`/`CollectorSystem` and folded into the idle snapshot, and research discounts (Memory Resonance) are charged. The per-node prestige memory discount was removed 2026-11-15 (discounts come from upgrades only). Before this, every run replayed at full price and roughly full time, which made play slow down after the first prestige.

2. **Output scaling paths.** Output scales via prestige-shop `quantum_yield`, world shop tracks and the megastructure `GlobalProductionBonus`, all live in `ProductionSystem`/`CollectorSystem` and folded into the idle snapshot. Managers (the old 2x-8x per-building boost) were retired in C1; to make up part of it, Assembly Line and Quantum Yield went from +10% to +12.5% a level (2026-12-08), which puts a first clear to Dyson Engineering at about 93 days (design target 91; 105 without the re-tune, 54 with managers). Re-check new high-tier balance against these paths only.

3. **Crystal faucet vs sink headroom.** Free faucet ≈ 3,500◆/mo for a completionist (~23 skip-hours) against sinks anchored at 150◆/skip-hour. New crystal sinks are safe to add, but new *faucets* (more achievements/challenges as content grows) compound — keep the completionist monthly total near the ~23 skip-hour target so premium time-skips retain value.

4. **Prestige cadence vs new tiers.** With `prestige_currency_scale = 50`, each ×10 of netWorth yields only ≈ +50✦ (flat, log curve). Adding higher tiers raises the netWorth ceiling but NOT proportionally the ✦ payout, so deep runs can feel ✦-starved relative to deep upgrades (up to 48,000✦). When adding tiers, re-check that first prestige stays ≈1–2h and that ✦ income per run keeps pace with the new sink costs — consider raising `prestige_currency_scale` or adding ✦ faucets rather than letting the gap widen.

**Value readouts and Statistics.** Item price is fixed (`ItemValue.PricePerItem` = `SurplusSale.DemonPrice`); output bonuses (megastructure `OutputMult`) raise quantity, not price, so the readouts scale "per craft" and "per second" but not "worth each". The Statistics panel's **stored in buildings** row is `PlayerProgressData.StoredItemValue` (items in building inputs, craft staging and outputs at the Demon price): a number that keeps climbing points at a bottleneck downstream. Its **automation income** is entropy per second actually earned by automation (Demon sink, belt surplus sales, escaping byproducts) averaged over the last 60 s; "if you go idle" is that rate x `GetEffectiveCollectionRate` (base 20%, + `idle_collection_rate`) x the ad boost (1.5x). `quantum_yield` (`PrestigeData.OutputMultiplier`) is folded into the idle snapshot alongside `prestigeSpeedMultiplier`.

**One crew world (C2a, 2026-12-08):** Metallurgy and Engineering are one world, Engineering. The shop tracks `furnace_heat` (+15% craft speed) and `precision` (+10% output) both belong to it and stack, so a late Engineering building gets both; the model (`prestige_plan.py` world code 4) multiplies them. Their numbers are not rebalanced: **C10 settles them** (and the money economy of C2). The prestige plan's run table is unchanged by the merge (same 42 runs), but `prestige_plan.py` still prices and earns Engineering in entropy; its `--report` on 2026-12-11 gives 578.7 active h, 90.9 days and 23 runs over the 60 min gap. Use `retier_sim.py` (crew world on the crew sim) for whole-game numbers.

## Crew research goods (C5b, 2026-12-08)

A crew research needs goods hauled to the lab as well as its money. The goods are the newest product the research before it unlocked, so every research proves the last chain works. They are the research's existing `deliveries` field (the Physics pack system: same `ResearchDeliveries` progress, same `DeliveriesMet` gate in `CanPurchase`); `scripts/crew_money.py` writes them and `--check` guards them.

| Rule | Value |
|---|---|
| Quantity | `ceil(crew_goods_share 0.1 x money_cost / (item base_sell_value / crew_money_scale))`: the item's base value, no depth bonus (the sim's `goods_qty`) |
| Lab | `crew_lab`, free, 2x2, base building on `site_foundry` at (14, 6) (cells x14-15, y6-7; the dock is x14-16, y3-4); no workers, no recipe, cannot be moved or demolished |
| Wanted | the goods of every crew research that is available (prerequisites owned, not owned, not running) and not fully delivered |
| Auto (default) | haul once money >= `crew_goods_start_at` 0.2 x the research's money cost + 2 x payroll (EngSim `DeliverGoods`) |
| Now / Hold | Now always hauls, Hold never does; run-scoped, saved in `currentRun.crewLabMode` |
| Priority | lab needs are `PrioLab` 0, before building inputs (3), truck orders (4) and surplus (5); sources are building outputs and piles; sphere holds do not apply |
| Surplus | goods a research no longer needs when the transporter arrives are not kept (the pack code ignores extras too) |
| Prestige | the research is run-scoped, so its delivery progress is cleared on prestige (`ResearchDeliveries.ResetCrew`, crew research only); Physics packs keep theirs |

Pay order: goods first, then the player buys the research (money), then the timer runs. The sim starts the timer when both are in; the game keeps the delivery progress as a gate (nothing is spent from it) and charges the money when the player buys, so the time is the same. This differs from the Physics packs only in where the goods go (the lab, not the Demon).

| Research | Money cost | Goods | Quantity |
|---|---|---|---|
| Base Metal Ores (`base_metals`) | $500 (opening; list $58,300) | Hematite (`hematite`) | 8 (formula: 168) |
| Roasting (`roasting`) | $1,000 (opening; list $58,300) | Coal (`coal`), from the base vein | 5 (opening) |
| Steelmaking (`steelmaking`) | $61,700 | Iron Oxide (`iron_oxide`) | 39 |
| Electrolysis (`electrolysis`) | $61,700 | Steel (`steel`) | 8 |
| Light Alloys (`light_alloys`) | $104,000 | Aluminium Ingot (`aluminium_ingot`) | 28 |
| Semiconductors (`semiconductors`) | $260,000 | Titanium Alloy (`titanium_alloy`) | 15 |
| Superconductors (`superconductors`) | $281,000 | Semiconductor Wafer (`semiconductor_wafer`) | 14 |
| Metamaterials (`metamaterials`) | $366,000 | Superconductor (`superconductor`) | 7 |
| Circuitry (`circuitry`) | $973,000 | Metamaterial (`metamaterial`) | 4 |
| Plasma Containment (`containment`) | $973,000 | Quantum Processor (`quantum_processor`) | 2 |
| Orbital Structures (`structures`) | $1,330,000 | Plasma Containment Ring (`plasma_containment_ring`) | 3 |
| Antimatter (`antimatter`) | $1,370,000 | Orbital Frame (`orbital_frame`) | 2 |
| Gravitics (`gravitics`) | $1,830,000 | Antimatter Cell (`antimatter_cell`) | 2 |
| Dyson Engineering (`dyson_engineering`) | $4,180,000 | Graviton Lens (`graviton_lens`) | 2 |

Worked example (the formula; Base Metals and Roasting use the C10b opening values instead): a research costing $58,300. Hematite's base value is 3,480,000 e = $34.80 at `crew_money_scale` 100,000, so 10% of $58,300 = $5,830 buys ceil(5,830 / 34.8) = 168 hematite. On Auto the lab starts asking once money reaches 0.2 x $58,300 + 2 x payroll = $11,660 + 2 x payroll.

## Crew power (C6a, 2026-12-08)

The game shows these numbers in **kW** in the crew world (owner 2026-12-10); the `crew_*_ev*` keys keep their names, 1 eV of the data = 1 kW on screen.

In the crew world power is people and coal: a coal power plant makes eV only while operators stand at it and it holds coal, transporters keep it fed, poles carry the power, and every furnace, mill, forge and fab slows or stops without it. Constants are in `game_config` (`scripts/crew_money.py` `CONFIG`, from the crew sim), the pure rules are `CrewPower`, the spec is `tasks/crew-c6a-power.md`.

| Rule | Value |
|---|---|
| Plant | `coal_power_plant`, 2x2, site role operator, `crew_plant_slots` 3. The first is a free base building on `site_foundry` at (9, 5) (cells x9-10, y5-6: north of the spawn (10,3), south of the veins at y8, clear of the dock x14-16 y3-4 and the lab x14-15 y6-7); it cannot be moved or demolished. More cost `crew_plant_cost` $5,000 and can be moved or demolished like any building |
| Supply | `crew_ev_per_operator` 200 eV x the work units of its arrived, non-striking operators (a level-L operator is L units), and 0 while it holds no coal |
| Draw | only while the building is **working** (staffed, inputs ready or crafting, output has room: Physics' `WorkDemand` rule). Production: 1 = `crew_draw_ev` 100, 2 = `crew_draw_ev_electro` 300 (aluminium ingot), 3 = `crew_draw_ev_antimatter` 500 (antimatter cell); the class is `recipes[].crew_power`, written by `crew_money.py` from the sim's chain. Since 2026-12-10 (owner) every building that works pulls a little: harvesters 25 while mining, the dock 50 while loading a parked truck, the lab 50 while a crew research runs, the quarters 10 always. Upgrades: draw x `1 + crew_draw_level_share 0.5 x (output rate - 1)`, so power grows half as fast as output (Roaster L4 x4 speed draws 250, Metal Harvester L4 x8 draws 112.5) |
| Network | the proximity grid's rules: nodes (plants, `power_pole`) link within the larger of their link radii (6), a node covers a building within its influence radius (5). A network needs a plant. A building covered by two networks joins the one with more supply |
| Ratio | per network `min(1, supply / demand)`. A building's speed is x ratio (`work x ratio`). A production building on no network, or on one with 0 supply, does not run ("no power"); a harvester or the dock works by hand at `crew_hand_ratio` 0.5 at worst (the coal loop can always restart), the lab and quarters only draw. Offline: harvesters, quarters and the dock count toward demand (the lab is idle), the dock's offline loading is not slowed by power |
| Coal | `min(supply, demand) / 100 x crew_coal_use 0.3` coal per minute, taken one unit at a time from the network's plant holding the most. Transporters keep each staffed plant at 10 coal (`PrioCoal` 2: after lab goods, before building inputs); coal comes from harvesters and storage piles |
| Pole | `power_pole`, 1x1, $300 (placeholder), crew world only, influence 5, link 6 (the Physics `power_relay` started there too until #909 cut it to 3/5 at level 1 so its upgrades matter; the pole keeps 5/6 because it has no upgrades), makes no eV |
| Hire | `operator` $15 at level 1 (the C2c table), now hireable |

Worked example: one plant, two level-1 operators at their posts, coal on hand, a Roaster (iron oxide, class 1) and a Rolling Mill (steel, class 1), both working and on the plant's network.
- Supply = 200 x 2 = **400 eV**. Demand = 100 + 100 = **200 eV**. Ratio = min(1, 400 / 200) = **1** (full speed, 200 eV spare).
- Coal = min(400, 200) / 100 x 0.3 = **0.6 coal per minute** (one coal every 100 s). The plant is kept at 10, so a full stock lasts about 17 minutes of this load.
- One operator instead: supply 200, still enough (ratio 1, coal 0.6/min). Add a third class-1 building and the ratio falls to 200 / 300 = 0.67 (each runs at two-thirds speed, coal 0.6/min as supply is the cap).
- Take the coal away and supply is 0, ratio 0: both stop with "no power" until a transporter brings more. An operator on strike or still walking gives 0.

What the sim does differently: it has one shared pool; the game has one pool per network, so a building outside every plant's and pole's reach does not run at all even when another network has spare power.

## Crew construction (C6b, 2026-12-08)

In the crew world a building the player places is a **construction site** until builders finish it. Money is paid on placement as before. Other worlds place instantly.

| Rule | Value |
|---|---|
| Work | `crew_build_work` 30 builder-seconds per site (every crew building the same) |
| Builder | `builder` hireable, $12 at level 1 (the C2c table). Not a post role: idle builders walk to the nearest site |
| Rate | each arrived, non-striking builder removes `dt x WorkMult` (a level-L builder is L units); several add up |
| Nearest | Manhattan distance from the builder to the site's work spot; unreachable sites are skipped |
| Site | no staffing, production, power supply or draw, no haul source or sink, no beds (quarters), no truck bays (dock) |
| Exempt | base buildings (dock, lab, first plant), old-save buildings, and anything placed while the world tutorial runs **before the step flagged `crew_sites`** (the Roaster step, C10a) |
| Move | keeps the remaining work. Demolish: refunds as a building does |

Worked example, a Roaster (30 builder-seconds): one level-1 builder removes 1 a second, so **30 s**. Three level-1 builders remove 3 a second, so **10 s**. One level-3 builder is also 10 s. With no builder hired the site never finishes and the inspector says "Hire a builder".

Tutorial (C10a): placement is instant until the step flagged `crew_sites` (`met_build_roaster`); from it, buildings are sites and the step waits for a finished Roaster (`BuildingBuilt`).

## Crew wear (C6c, 2026-12-08)

Built crew buildings deteriorate, and builders on **Maintain** keep them up. This gives builders lasting work after construction and makes the crew's size matter. Constants are in `game_config` (`scripts/crew_money.py` `CONFIG`, from the crew sim's `wearRate` and `maintainRate`), the pure rules are `CrewWear`, the spec is `tasks/crew-c6c-wear-maintenance.md`.

| Rule | Value |
|---|---|
| Wears | the harvesters (`metal_harvester`), the production buildings (`roaster`, `blast_furnace`, `rolling_mill`, `electrolysis_cell`, `alloy_forge`, `fab`, `assembly_line`, `clean_room`, `antimatter_lab`), the coal plants and the dock (`truck_dock`). Not veins (they are fields), `power_pole`, `storage_pile`, `crew_quarters`, `crew_lab`, or a site. Only once built |
| Condition | 100% new, 0% broken. Drops `crew_wear_rate` **15** %/h x (1 - the research's reduction) while the crew world is live (offline: "Crew offline", never below 50%) |
| Effect | 50% or more: full speed. Below 50%: x condition / 50. At 0: broken, stops. A factor beside staffing and power in `ProductionSystem` and `CollectorSystem`; a plant's supply and the dock's load rate are multiplied by it; a broken building draws no power |
| Builder mode | **Build** (default) or **Maintain**, per worker (Crew panel and the inspector's builder rows) |
| Build | the nearest site (C6b); with no site open it also maintains, so a small crew is never stuck. (EngSim's builders only build; this is the brief's choice, so a one-builder crew has lasting work) |
| Maintain | walks to the **lowest-condition** wearing building with any wear (a Maintain builder; a Build builder with no site open only below 90%; `CrewWear.PickBelow`) (ties to the nearest) and repairs `crew_maintain_rate` **2** %/min x level multiplier while at its entrance and not on strike, up to 100%; then picks again. Two builders don't share a building while another qualifies, but with every worn one taken a second helps the worst. A Maintain builder ignores sites |
| Look | a bar under the craft bar of every building below 90% (none at 90 or above): pale 50-90%, amber below 50%, a full red bar when broken |
| Inspector | "Condition 72%" (or "Broken") in the card header beside the subtitle; a broken building also shows the repair hint in its Crew tab. Build / Maintain is set only in the Crew panel's Builders area (owner 2026-12-10) |

Research (the crew world's Improvement tab, `scripts/crew_money.py` `MAINTENANCE`, no goods, reset on prestige like all crew research): each step costs $5,000 / $8,000 / $20,000 (owner 2026-12-09; `MAINTENANCE_PRICES`, was half the gate's price) and its effect `CrewWearReduction` 0.2 adds up (not compounded).

| Research | Prerequisites | Money cost | Effect |
|---|---|---|---|
| Preventive Maintenance I (`preventive_maintenance_1`) | Base Metals | $5,000 | wear -20% (12 %/h) |
| Preventive Maintenance II (`preventive_maintenance_2`) | Electrolysis, I | $8,000 | wear -40% (9 %/h) |
| Preventive Maintenance III (`preventive_maintenance_3`) | Semiconductors, II | $20,000 | wear -60% (6 %/h) |

**Sizing:** one level-1 builder on Maintain repairs 2 %/min = **120 %/h**, which holds about **8 buildings** at 15 %/h (20 with III at 6 %/h). A level-3 builder is x3.

Worked example, 10 wearing buildings and 1 level-1 builder on Maintain (no walking time):
- Without research the buildings wear 10 x 15 = 150 points an hour and the builder repairs 120, so the crew loses 30 points an hour net. Repairing the lowest first keeps all ten near 90% at first, then they fall together: the first one breaks at about **30 hours**.
- With Preventive Maintenance II they wear 10 x 9 = 90 an hour against 120 repaired: net +30, and the ten sit at about **90%** for ever; nothing breaks. (Even I alone, 10 x 12 = 120, holds them.) Walking between buildings costs real repair time, so a real crew needs more than the sum above.

## Crew heat (C7, 2026-12-08)

Metal leaves the Blast Furnace hot and the Rolling Mill only works it while it is hot, so slow transporters and long walks cost output. Rules in `CrewHeat` (pure, `CrewHeatTests`), the board and `CrewHauler`; constant `crew_heat_seconds` in `game_config`; flags written by `scripts/crew_money.py`. **First guesses, C10 settles them** (the crew sim does not model heat).

| Rule | Value |
|---|---|
| Hot items | `pig_iron`, `copper_cathode` (`items[].crew_hot`). The Rolling Mill's recipes `steel` and `copper_wire` need them hot (`recipes[].crew_hot_input`) |
| Where heat lives | **only on a transporter's load** (`CrewHaul.Heat`, saved as `haulHeat`). A hot item picked up at a **furnace** (a building that makes a hot item) starts with `crew_heat_seconds` **40 s** (24 tiles at 0.6 tiles/s), counting down in real seconds while it is carried. Pile and dock stock is cold. Items in the furnace's output and the mill's input stay hot, so nothing tracks them |
| Arriving cold | a hot-input building **refuses** a hot item whose heat ran out (it counts the loads refused cold, this session). The transporter takes the load on as surplus (the nearest pile with room for all of it, else the dock, the C5a rule); the need stays open. Cold pig iron and copper cathode still sell and fill orders. Any other building takes any load |
| Board | a hot-input need takes sources **only from furnaces**, nearest first. If the source is farther than a level-1 transporter can carry hot (`crew_haul_speed` x `crew_heat_seconds` = 0.6 x 40 = 24 tiles, Manhattan, work spot to work spot) the job is still posted, but flagged "too far to arrive hot" in the Jobs view |
| Speed | a transporter's walk is `crew_haul_speed` x (1 + `crew_walk_bonus_per_level` x (level - 1)) (**C7**: before it was flat; C10a cut the bonus from x level to +25% per level: L2 1.25x, L3 1.5x), so a promoted transporter keeps more of the 40 s |
| Offline (C9) | a hot-input building makes nothing when no working furnace of that item is within `crew_haul_speed` x the walk factor of the transporters' average level (1 + 0.25 per level above 1) x `crew_heat_seconds` (40 s) tiles (centre to centre); the snapshot's limit reads "heat". The analyzer's transport formula still uses the flat `crew_haul_speed` (conservative) |
| Look | a hot load's box glows orange (5 steps) and fades to the item's tint as the heat falls; a hot-input building's inspector shows "Needs hot: Pig Iron" and "Loads refused cold: n" |

Worked example (tiles a transporter can carry a hot load in 40 s, Manhattan, work spot to work spot):
- Level 1: 0.6 tiles/s x 1 x 40 s = **24 tiles**. A mill 20 tiles from its furnace is fed (33 s walk, 7 s of heat left on arrival); one 30 tiles away is posted "too far", and its loads go cold on arrival, are refused, and go to a pile.
- Level 3: 0.6 x 1.5 = 0.9 tiles/s, so 0.9 x 40 = **36 tiles**. A level-3 crew feeds the 30-tile mill (33 s walk, 7 s left) and anything out to 36 tiles.
- Level 5: 0.6 x 2 x 40 = **48 tiles**. Layout and promotion are the answers to the heat; there is no other fix.

## Crew offline (C9, 2026-12-08)

The crew world earns money while the app is closed and while the player is in another world. `CrewIdleAnalyzer` (pure) turns the saved grid and roster into **dollars a second, net of payroll**, once per save like the other worlds' snapshots (`IdleCollectionSnapshot.moneyPerSecond`); the spec is `tasks/crew-c9-offline.md`. No data or config changed: every number is an existing `crew_*` key.

| Rule | Value |
|---|---|
| Production | each built (not a site), staffed, switched-on building crafts at its recipe rate x its level x the work units of its posted, non-striking workers (all counted at their posts) x the speed factor of its condition x its power network's ratio, then x prestige/megastructure/world speed. A harvester is limited by its miners. Consumers split what is made in proportion and run at their scarcest input's share, so the chain is input-limited like the other analyzers |
| Power | `CrewPower.Solve` on the saved plants and poles: a plant makes `crew_ev_per_operator` x its operators' units x its condition factor, and **only while a staffed coal harvester exists** (coal in a plant's buffer is not saved); a building draws if it crafts. Ratio = min(1, supply / demand), 0 off every network. Two passes (draw from the first pass's flows) |
| Transport | carried items a second (every flow to a consumer and every surplus to the dock) are at most `sum of carts` x `crew_haul_speed` / (2 x the mean trip). Cart = round(`crew_cart_capacity` x level units) per non-striking transporter. Trip = flow-weighted Manhattan distance, centre to centre, producer to consumer or to the dock, at least 1 tile. Short: every flow is scaled down by the same share. **No transporters = nothing moves = $0** |
| Trucks | the dock (built) with its loaders: load rate = loaders' units x `crew_load_rate` x the dock's condition factor; bays = `min(4, 1 + loaders / 2)`; order demand = bays x `crew_order_size` / (`crew_truck_turnaround` + `crew_order_size` / load rate) items a second, split evenly over the order items the company makes (a built producer; within `crew_order_span` of the newest unlocked product; sphere parts held excluded). Each item ships `min(its surplus, its share)` at `qty x money_value x (1 + 0.1 x depth)` |
| Surplus | everything the trucks do not take (and any item nobody orders) sells at the spot rate, `crew_vein_price` 0.8 x `money_value`, no premium. Items the Dyson Sphere still needs are never shipped or sold. Stages are not completed offline (C11d): parts made offline count toward the site only when hauled live |
| Payroll | net = gross - (sum of all salaries, strikers included) / `crew_payday_seconds`. **net <= 0: the factory is striking: it earns 0 and owes nothing** (no debt or strike is started by being away; the live payday rules are unchanged) |
| Wear | each wearing building loses max(0, 15 x (1 - research reduction) - its share of the builders' repair) points an hour offline; the share = all maintaining builders' repair (120 an hour per level-1 builder on Maintain, or on Build while no site is open) / the number of wearing buildings. It **never falls below 50% condition** (still full speed) and a building already below 50% stays as it is. Applied on return, to the capped time the payout uses |
| Not offline | research goods are not hauled (research timers do run); no payday, no strikes, no walking, no coal burn, no maintenance walking time |
| Payout | by `IdleCollectionResult.MoneyEarned` through `MoneyWallet.Earn` (held and lifetime): the offline return at the idle collection rate (and the cap, and speed-boost weighting), Time Warp (shop and ad) and Double Offline at the full rate, other-world income once a second at the full rate, the Entropy Surge and entropy ad as 10% of the crew world's lifetime money this run while it is live (owner 2026-12-10). Ad-Free's +20% is **not** applied to money. The daily login reward stays entropy |

Worked example (the C5a one): a hematite harvester (1 miner), a Roaster (iron oxide, 2 hematite -> 1 in 90 s, 1 smelter), the dock with 2 loaders and 3 transporters, only iron oxide ordered.
- Oxide = 1/90 a second = 0.0111. Order price = 209.30 x 1.1 = $230.23, so gross = **$2.558 a second** ($153.5 a minute).
- Payroll = 15 + 25 + 2 x 10 + 3 x 10 = $90 a payday = $1.50 a second. Net = **$1.058 a second**.
- Trucks: 2 loaders load 1 item/s and open 2 bays, so orders could take 2 x 20 / (60 + 20) = 0.5 items/s: far above 0.0111, so the Roaster is the limit. Transport: 3 carts of 3 x 0.6 / (2 x about 7 tiles) = 0.39 items/s against 0.033 carried: no limit.
- Away 8 hours at the 50% idle rate: 8 x 3,600 x 0.5 x 1.058 = **+$15,237**. A Time Warp of 2 hours at the full rate: $7,617.
- Wear: ten wearing buildings and no builder lose 15 points an hour: after 8 hours 100% -> 50%; 20 hours away it is still 50%.

**Parity:** `CrewOfflineTests` runs the example tick by tick for 30 minutes with the real `CrewTrucks.Step` (trucks, bays, loading, turnaround): after a 5-minute warm-up it loads 20 oxide in 30 minutes, gross $2.558/s, net $1.058/s, the snapshot's figures (0% off, test limit 20%). From an empty factory the first 30 minutes make only 18 oxide (180 s to the first one: hematite for 90 s, then the craft), so $2.302/s gross, 10% under, because the snapshot is a steady-state rate. Transporters are free in that run; the analyzer's transport limit is tested separately.

**Choices beyond the brief:** the order pool counts every made order item, so an order item with no surplus (all consumed) still takes its share of trucks, which is conservative; a staffed coal harvester stands in for the plant's coal stock; the money is paid net, but since C10b `lifetimeMoney` (the prestige input) grows by the gross rate offline (`crewGrossPerSecond`), as online.

## Crew assembly and supply (C11c, 2026-12-08)

| Part | Rule |
|---|---|
| Buildings | The Component Fabricator split: `assembly_line` $30,000 (circuit board, plasma containment ring, orbital frame, dyson node), `clean_room` $50,000 (quantum processor, graviton lens), `antimatter_lab` $80,000 (antimatter cell, power class 3 = 500 eV; the rest class 1). Forger role, placeholder looks, building ids 49-51; all wear. Circuitry unlocks the first two, Antimatter the lab |
| Old saves | `CrewAssemblyMigration`: a placed Fabricator (id 10) becomes an Assembly Line at the same cell and rotation when it fits (its recipe is kept only if the line makes it), else it is removed and $30,000 is added to `run.money`. Workers lose the post; the game logs which |
| Supply truck | `CrewSupply`, config `crew_supply_trip` 300 s, `crew_supply_batch` 10, `crew_supply_price` 1.0. Active once the dyson_node recipe is available; sent while dock Ecosystems + waiting <= batch/2; arrives after the trip with min(batch, Biology stock); charged on arrival at count x price x the Ecosystem's money_value (about $10,300 each); waits with no stock, and while money < cost + payroll |
| Where Ecosystems live | Biology's Ecosystems are in the player inventory (global). The truck takes them with `RemoveFromInventory`. Loaders unload them (their loading rate) into the dock's OUTPUT buffer, so spot sales and truck orders (which read the input stock) never touch them; the job board treats a dock's Out as a source and transporters haul them to an Assembly Line making dyson nodes. Ecosystems are never an order item |
| Offline | Supply rate = min(batch/trip = 0.0333/s, Biology stock at save / 43,200 s, the loaders' unload rate); the Dyson Node line is capped by it, the Ecosystems' price comes off the net, and the unloading and hauling take loader and transporter time. Limit label `supply` |
| Worked example | One Assembly Line on dyson nodes needs 1 Ecosystem a node, about $10,300 a node; at the truck's 0.0333 Ecosystems/s it can make at most 1 node per 30 s (2 a minute) while stock lasts, spending about $343 a second on supply |

## Crew megastructure (C11d, 2026-12-08)

In the crew world the Dyson Sphere is built by the crew, not contributed from an inventory (the other worlds are unchanged: Contribute buttons, `MegastructureService.Contribute`). Rules mirror the crew sim's `EngSim` (`SphereNeed`, `OutLimit`, `StageReady`, `MegaSite`) and live in `CrewMegasite` (pure); constants `crew_stage_build_work` 1800 and `crew_out_cap` 20 are in `game_config` (written by `crew_money.py`).

| Part | Rule |
|---|---|
| Site | `megastructure_site`: 4x4, free ($0), placeholder look, crew world only, building id 52. Appears in the build menu once `dyson_engineering` is researched; **one per world** (`one_per_world`: the menu card and `BeginPlacement` refuse a second, a site still being built counts). Built by builders like any building (C6b). Can't be moved or demolished once a stage is up (`CrewMegasite.Locked`, read from `MegastructureService.CompletedStages`; it survives prestige, so a site placed after one is locked at once). It does not wear and has no workers |
| Parts | The site wants the **current** stage's costs, less what it holds and what is on the way, at `PrioSite` 1 (after lab goods 0, before coal 2 and inputs 3; EngSim's numbers). Sources are building outputs and piles, never the dock's order stock; a site under construction wants nothing. Held parts are in `currentRun.crewMegasite` (a building buffer is not saved), not for sale |
| Holds | Parts that **any remaining stage** needs, less what the site holds, are never ordered, loaded, spot-sold or sent as surplus (`CrewMegasite.Hold`, `CrewService.SphereHold`): stage 1 holds Dyson Nodes (10) from the moment `dyson_engineering` is done, and stages 2 and 3 hold Orbital Frames and Graviton Lenses too. A building making a sphere part stops at `crew_out_cap` + the parts still needed (written to its output capacity at the staffing refresh; never below its own capacity) |
| Stage work | With the site built and every part of the current stage on it, builders standing at its entrance, not on strike, remove dt x level of `crew_stage_build_work` (1800 builder-seconds). Order: **construction sites, then the stage, then maintenance**. Build-mode builders do the stage; a **Maintain builder does not** (EngSim has no wear and no Maintain mode, so all its builders build the stage; here Maintain means upkeep only, as it already means "no sites"). A builder on the stage leaves it when a new site appears |
| Complete | At 0 the parts are consumed from the site (anything over the bill stays) and `MegastructureService.CompleteStageFromCrew` finishes the stage through the code path an inventory contribution uses (`TryCompleteStage` then `Settle`: reward and `GlobalProductionBonus`, `megastructureStage` in the save, `OnStageCompleted`, sound, telemetry, panel). The next stage starts at a full 1800 |
| Panel | Crew world: the Megastructure panel lists each part as on site / needed, the stage's progress and "Your crew hauls the parts to the megastructure site."; no Contribute buttons. The site's inspector shows the stage, the parts, the work and the builders on it. The Jobs list has a "Sphere" badge for these needs |
| Offline (C9) | Stages never complete offline; sphere parts made offline stay held and count toward the site only when hauled live |
| Prestige | Completed stages survive (as before). The run's site (parts on it, stage work) is run-scoped: `currentRun.crewMegasite` resets with the grid, so a prestige starts the site empty at a full stage |

Worked example: stage 1 is 10 Dyson Nodes. Builders: 3 at level 1 remove 3 builder-seconds a second, so 1800 / 3 = **600 s** (10 minutes) once the nodes are at the site; level 3 + 1 + 1 would take 360 s. The nodes arrive in four loads of a level-1 cart (3, 3, 3, 1). A building making nodes can stock 20 + the nodes still needed across all stages (85 at the start, so 105), so the Assembly Lines keep working while the site fills.

## Woven worlds (2026-12-17, owner)

The worlds overlap **inside one run**. Physics, Chemistry and Biology share entropy, so their late research interleaves by price. Engineering is paid in money, so its stages wait for an item delivered from another world instead. `scripts/wall_gates.py` is the source (`REPRICE`, `WOVEN`, `WORLD_ITEMS`; `--check` runs in CI); `scripts/world_overlap.py` reports one run's two clocks.

| Engineering stage | Needs, every run |
|---|---|
| `electrolysis` | 10 Copper (Physics) |
| `light_alloys` | 10 Titanium (Physics) |
| `semiconductors` | 10 Hydrochloric Acid (Chemistry) |
| `superconductors` | 1 Reptile (Biology) |
| `metamaterials` | 10 Chromium (Physics) |
| `circuitry` | 1 Mammal (Biology) |
| `containment` | 1 Ecosystem (Biology) |
| `antimatter` | 1 Early Humans (Biology) |
| `dyson_engineering` | 10 Iron (Physics) |

- **Data and code:** `world_deliveries` on the research (`ResearchSO.worldDeliveries`). The item is delivered in its own world (`ResearchDeliveries.CreditWorld`, progress key `<research>|w<itemId>`), counts only once Engineering is open and visible, and resets every prestige with the lab goods. Tests: `WorldItemGateTests`.
- **Engineering opens** from Path to Engineering stage 4, now 2 Mammals (was Early Humans), so most late Physics, Chemistry and Biology research is still ahead when it opens. Biology's lab costs 10.05M (was 95.4M) so later runs start it before ATP. Proteins and Glycoproteins cost 36M; the Biology tutorial grants cover them.
- **Model results (estimates, not playtest data):** engaged: Biology day 12.0, Engineering 28.1, Dyson Sphere 78.3 (64 runs). Casual: Engineering day 57, Sphere 109.5 (64 runs). Last run: Engineering opens at 5.8 h, Iron lands at 14.1 h, Dyson Engineering at 14.8 h.
- **Engineering gates, one level a stage** (`GATES`): Furnace Heat 3 `light_alloys`, 4 `semiconductors`, 5 + Precision 1 `superconductors`, 6 + Precision 2 `metamaterials`; Precision 3 `containment`, 4 `structures`, 5 `antimatter`, 6 `gravitics`, 7 `dyson_engineering`. With Metamaterials as the only gate between Light Alloys and Gravitics, the plan went 22.5 days without new research.
- **While `engineering.enabled` is off** the late entropy research has no Engineering income or goal beside it.
- **Planner note:** `retier_engine.js` plays runs before Engineering opens on full prices (`opening`), then treats WOVEN research as bought beside the crew world.
