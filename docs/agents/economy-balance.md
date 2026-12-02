# Economy & Balance

**Scope:** Currencies, formulas, progression gates, and where authoritative numbers live. Use these numbers; do NOT derive your own. For specific item / recipe / building / cost values not listed, look up `Assets/Data/game_data.json` — the single source of truth that the editor importer turns into ScriptableObjects. Never duplicate that dataset here. (`docs/gameplay_loop_data.js` / `docs/gameplay-loop.html` are a human-only visual reference and may lag behind `game_data.json` — do not treat them as authoritative.)

> Verified against: `b3defb5`, 2026-06-28; prestige multipliers live + research discounts + Entropy Surge 2026-11-11; net worth at list price + stored items 2026-11-19; speed burst as factory clock + one boost at a time 2026-11-19 (surge exempt 2026-11-24); item stars 2026-11-23; research tracks + timers 2026-12-01. If code contradicts this doc, trust the code and update this doc.

> Item pacing across worlds (as built and the proposed restructure, with calendar days): `docs/item-timeline.html` / `scripts/item_timeline.py` (see `chemistry-biology.md`).

## Currencies

| Currency | Earned | Spent | Storage |
|---|---|---|---|
| **Entropy (e)** — base | Entropy sink consumes items; starting 250/run (`game_config.starting_entropy`) | research, building placement | `PlayerProgressData.BaseCurrency` |
| **Strings** (tournament currency, #500) | PvE tournament rewards: every band of every league (`game_config.pve.leagues[].rewards[].strings`; Bronze 5 for finishing up to Champion 300 for 1st) | **tournament track** (`TournamentTrack`, Shop tab of the tournament panel, levels in `SaveData.pveTrack`): Star Resonance +2% value per star per level (5 lv, 20 → 320; `ItemStars.BonusPerStar` = 0.2 + it), Lucky Draw +1 star per reward (3 lv, 50/150/400), Surge Luck +5% surge crystal chance (3 lv, 30/90/270; `AdRewardCalculator.SurgeCrystalChance`), Harmonics +10% Strings per reward (3 lv, 40/120/360); **cosmetics** (`PveCosmetics`, shared with the module): 6 leaderboard name colours (25 each), 6 titles (40 each), 3 belt themes (100 each) | `SaveData.pveStrings` (survives prestige and Ascension) |
| **Prestige currency (✦)** | on prestige: `floor(max(0, log10(netWorth / 5000) × 50))` (`PrestigeSystem.cs:46`; base/scale from `game_config`), modified by Entropy Echo (+5%/lvl) and Stellar Engine megastructure (×2); also achievements, login calendar, and crystal conversion | 12 prestige-shop upgrades (`PersistentUpgradeService.cs:48`, ≈5→5,400✦) + 8 managers (hire + star tiers, 10→4,000✦) | `PrestigeData.PrestigeCurrency` |
| **Crystals (◆)** — premium | achievements (2–200◆), Daily achievements/login calendar, Crystal Drop ad (25◆/day), IAP packs | premium shop: speed boosts, entropy, prestige currency, time warp, research skip | `SaveData.paidCurrency`; with `economy.enabled` the balance is the Cloud Save `crystal_ledger.balance` and the field is a display cache (`docs/agents/tasks/feature-economy-crystals.md`) |

**Server-held Crystals (`economy.enabled`, 2026-11-28; Cloud Save, not UGS Economy, which closed to new projects):** grants and spends go through Cloud Code (`CloudCode/PveModule/PveModule/Crystals.cs`), which prices spends from the same `PremiumShopCalculator` tables and pays grants by `CrystalRules.DecideGrant`: achievements once per period, the login calendar once per UTC day, Cyclotron bonus 5◆ up to 6/day, Crystal Drop 25◆ 1/day, Entropy Surge crystal roll 10◆ up to 24/day. Changing a price, reward or cap means changing it in `CrystalRules`/the tables AND redeploying the module (a test keeps the client constants equal).

IAP packs (`IAPService.CrystalAmounts`): 600◆ ($0.99), 3,200◆ ($4.99), 7,500◆ ($9.99), 20,000◆ ($19.99) — consumables via Unity IAP / Google Play.

**Crystal value anchor:** $1 ≈ 4 hours of progress at the player's current stage ⇒ **150◆ = 1 "skip-hour"**. Crystals buy *time*, not raw power; the non-time sinks (entropy, prestige currency) grant a **% of the current build** so their dollar value self-scales with progress. Premium-shop sink tiers (`PremiumShopCalculator.cs`):
- **Speed burst** (2× factory clock, online and offline): 30 min 75◆ / 2 h 270◆ / 8 h 950◆ / 24 h 2,500◆.
- **One boost at a time** (`BoostLock`, 2026-11-19): while any timed boost runs (speed burst, +50% Idle, Cyclotron Kick), every other shop bonus and ad reward is locked. Crystal packs, the research skip, Double Offline and the Entropy Surge stay available (the surge pays a share of net worth, so it stacks with any boost, 2026-11-24).
- **Entropy** (% of net worth, floored): 10% 300◆ / 25% 650◆ / 50% 1,200◆ / 100% 2,000◆.
- **Prestige currency** (flat ✦ grant — it persists across runs, so it is permanent power, not a time-skip): 50✦ 500◆ / 150✦ 900◆ / 500✦ 1,900◆ / 1,500✦ 3,600◆.
- **Time Warp** (instant offline collection, no wait): 2 h 350◆ / 8 h 1,300◆ / 24 h 3,500◆. Reuses `OfflineCollectionService.ComputeForDuration` (refresh snapshot via `SaveLocal`, pay out FULL production for the window, not the idle collection rate or idle boost (2026-11-20), apply to live ECS via `ECSLoadBridge.AddEntropy`/`AddInventoryItems`). Items reaching the Demon in that window count toward the Chemistry world tasks.

**Crystal faucet (free income):** 28-day login calendar (~750◆/cycle), 8 Daily achievements worth 45◆/day together (login 3, craft 50 4, craft 200 6, place 3 5, research 1 6, spend 500 5, prestige 8, Day Well Spent 8), weekly/monthly achievements, one-time progression. The separate 3-a-day challenges (15◆ each) were merged into the Daily achievements on 2026-11-20; the Daily tab keeps their ~45◆/day. Daily achievements count from the start; Weekly/Monthly/Progress unlock with the first prestige. Tuned (Balanced stance) so a completionist earns ~3,500◆/mo (~23 skip-hr). **PvE tournaments (weekly, 2026-11-23):** reward bands in `game_config.pve` pay crystals + item stars per rank: Bronze 150/100/60/30/10◆ (1st / top 3 / top 10 / top 25% / everyone), scaled x1.5 Silver, x2 Gold, x2.5 Platinum, x3 Diamond, x4 Champion (Champion 1st = 600◆ + 20★). A Bronze player winning every week adds ~600◆/month (~17% on top of the completionist faucet); first-pass values, watch them against the ~23 skip-hour target below.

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

**Prestige currency (✦)**
| Direction | Source/Sink | Amount | Owner |
|---|---|---|---|
| faucet | prestige run | `floor(log10(netWorth/5000)×50)` | `PrestigeSystem.cs` |
| faucet (mod) | Entropy Echo upgrade | +5%/lvl on the above | `PersistentUpgradeService.cs` |
| faucet (mod) | Stellar Engine (megastructure stage 5) | ×2 on the above | `MegastructureService.GetPrestigeGainBonus` |
| faucet | achievements / 28-day login calendar | per-reward (small) | `AchievementService.cs` / `DailyEventService.cs` |
| faucet (paid) | crystal → ✦ conversion (premium shop) | 50/150/500/1,500✦ for 500/900/1,900/3,600◆ | `PremiumShopCalculator.cs:36` |
| sink | 12 prestige-shop upgrades | ≈5 → 5,400✦ | `PersistentUpgradeService.cs` |
| sink | hire 8 managers + star tiers (max 5★) | 10 → 4,000✦ | `ManagerService.cs` / `game_data.json` |

**Crystals (◆)**
| Direction | Source/Sink | Amount | Owner |
|---|---|---|---|
| faucet | achievements (daily/weekly/monthly/progression) | 2–200◆ | `AchievementService.cs` |
| faucet | 28-day login calendar | ~750◆/cycle | `DailyEventService.cs` |
| faucet | Daily achievements | 45◆/day for all 8 | `Assets/Data/achievements/daily_*.asset` |
| faucet | Crystal Drop rewarded ad | 25◆, cap 1/day | `AdRewardCalculator.cs` |
| faucet (paid) | IAP packs | 600 / 3,200 / 7,500 / 20,000◆ | `IAPService.cs` |
| sink | speed boost / entropy / time warp | see premium-shop tiers above | `PremiumShopCalculator.cs` |
| sink | prestige-currency conversion | 500–3,600◆ | `PremiumShopCalculator.cs:36` |
| sink | research skip | `max(1, ceil(remaining/3600×150))◆` | `PremiumShopCalculator.CalcResearchSkipCost` |

**Entropy (e)** — faucets: entropy-sink buildings / collectors (core loop), Entropy Surge & Double/Idle ads, Entropy Headstart upgrade, premium-shop entropy grant. Sinks: research, building placement (`base_cost × mult^(n-1)`), field purchases (×10 each, see Core formulas), multi-grid site unlocks (250,000e+), **World unlocks** (each world's `unlock_cost` is 0 — the gate is a research node, see `chemistry-biology.md`). Research gate ladder (first-pass): **Chemistry** `chemistry_lab` 150K → `reaction_engineering` 500K → `organic_chemistry` 2M → `biochem_precursors` 5M; **Biology** `biology_lab` 10M → `cell_biology` 50M → `multicellular_life` 250M → `ecosystems` 1B. Chem/Bio balance is **first-pass** — the real re-tier is Phase 6 (which must also lift the heavy-physics/Megastructure 50M endgame above Biology's 50M–1B, and re-check the flat-log ✦ payout against the ~1B net-worth ceiling).

**Belt speed tiers (2026-11-12, global research, DSP style):** a belt carries `belt_items_per_tile` (2) x belt speed items/s. Transportation I (`transportation_1`, Foundations, 81,600; follows Automation I since 2026-11-24) adds `ConveyorSpeed` +1.0 (x2, 4/s: Lv3 runs full); Transportation II (`transportation_2`, last in Foundations, 1,090,000, off-curve) adds +2.0 (x4, 8/s: Lv4). Without them Lv3/Lv4 upgrades stay buyable, and the inspector's speed-upgrade row warns "Belts carry 2/s; Lv3 needs 4/s. Research Transportation I." (`BeltCapacity`, busiest input or output vs belt).

**Ignition production ratios (2026-11-11, Dyson Sphere Program style; editor: https://claude.ai/artifact/KMM9xMKKnGiCgY3WFwAoEs):** craft times up to Carbon are matched to their suppliers, so with belts at 2 items/s every line runs full and the ratios hold at every level (all four buildings double speed per level). Proton / Neutron **2 s** (one Lv1 Harvester feeds one Lv1 Combiner on its 2-quark input), Hydrogen 2 s (1 Combiner : 1 Atom Generator), Deuterium **2 s** (1 proton + 1 neutron Combiner : 1 Atom Generator), Helium-4 4 s, D + D fusion **4 s** (1 Deuterium Atom Generator : 1 reactor), 4H fusion **4 s** (2 Hydrogen Atom Generators : 1 reactor), triple-alpha Carbon 6 s (2 helium reactors : 1 Carbon reactor). Pinned in `IgnitionRebalanceTests` / `RecipeTimingTests`.

**5 s nucleons (#645, r1 option B, 2026-12-01; `scripts/nucleon_pacing.py`):** the whole chain above slowed x2.5 and its prices rose x2.5, so entropy per second, the tutorial's 45-60 min and every research and building cost keep their timing while fewer, more valuable items ride the belts. Times now: Proton / Neutron / Hydrogen / Deuterium **5 s**, both helium fusions **10 s**, assembled Helium-4 **20 s**, Carbon **15 s**. Owner rule (2026-12-02): hydrogen and deuterium take the same time, and two deuterium plus one D+D fusion (5 + 5 + 10 s) take as long as assembling a helium from nucleons. The D+D route then wins on entropy: its escaping gamma pays 5 a helium (+12%), and it makes helium twice as fast per Atom Generator because the reactor does the last step. Hydrogen spent 2026-12-01 at 10 s / 15 entropy before this rule replaced it. Hand crafting runs at `base_craft_time`; the runtime never reads `manual_craft_time`. Prices: quarks and electron **2.5**, proton / neutron **7.5**, hydrogen **12.5**, deuterium **10**, helium-4 **40** (37.5 until its assembly went to 20 s: inputs 35 + 0.25 e/s x 20 s; the p-p chain `fuse_helium` keeps 2 gammas and nets +6), carbon **400**. Field collectors run at the building's level rate divided by their recipe's `collector_seconds` (unset = 1 s): the quark, electron and neutron collects and the Nucleon Harvester's take **2.5 s**, so a Lv1 Harvester makes 0.4 quarks/s and still feeds one Lv1 Combiner exactly; Uranium and every other world's mines stay at 1 s. Field tap cooldowns: quark and lepton **2 s**, neutron **5 s**. They rose x2.5 to 3.75 s, 3.75 s and 5 s, then the owner set quark and lepton taps to 2 s on 2026-12-01 (`nucleon_pacing.py` `TUNED_FIELDS` / `TUNED_RECIPES` / `TUNED_ITEMS`; `--check` verifies them and the H = D and D-route = helium rule). Later items made from these (the fusion ladder, neutron capture, Spallation, the Atom Generator's heavy atoms) kept their craft time and value added: each rose by its inputs' rise (Oxygen 351 -> 614, Nitrogen 313 -> 561, Silicon 1,400 -> 1,730, Iron 333k -> 334k), so no recipe sells below its inputs. Research costs did not move. Do not run `rebalance_curve.py --apply` to "catch up": its earning-rate proxy reads Oxygen's higher price as income and would double Nucleon Harvesting (236k -> 492k). Byproduct particles (neutrino, gamma) kept their price, so the slower fusions shed a little byproduct entropy. Maxwell's Demon (and the Calorimeter) now carry fractions of entropy between frames (`EntropySinkSystem`), so a 2.5 item, or one raised by Appraisal, pays in full. The 14 recipes this changed are marked `"opening_chain": true` in game_data (`RecipeSO.openingChain`), and that flag is what the Ignition Drive prestige track speeds up.

## Core formulas

- **Net worth** (`NetWorthSystem`, 2026-11-19): entropy held + every purchase this run at its **list price** (buildings, upgrades, research, unlocks; discounts from the prestige cost reduction and Memory Resonance are added back through `TotalEntropyDiscounted`) + inventory at `baseSellValue` + items waiting inside buildings at the Demon price (no timed boosts). Prestige ✦, the prestige wall, the Entropy Surge ad and the entropy shop packs all read it.
- **Item stars** (PvE phase 2, 2026-11-23, `ItemStars`): tournament rewards put stars on random discovered items (inputs and outputs of known recipes); each star adds **+20%** of the item's base price, additively (5 stars = x2, 10 = x3). Permanent: they survive prestige and Ascension. Applied to every runtime price: Demon/Calorimeter payout, surplus sales and stored-item value (`SurplusSale.DemonPrice`), inventory net worth, offline chains and the Demon panel. Not to escaping byproduct entropy (baked into ECS). So stars raise income and net worth together, which means past stars count toward tournament scores (by design, like Idle Planet Miner).
- **Prestige wall** (when prestige unlocks): `netWorth ≥ prestige_base_value × prestige_wall_multiplier` = 5,000 × 10 = **50,000e net worth**.
- **Field purchase (Field Synthesis, 250e after Automation I)**: extra fields bought from the Build menu cost `purchase_cost_base × purchase_cost_multiplier^n`, n = purchases of that field this run (reset on prestige). Quark fields sell as a pair at 300e → 900e → 2,700e → 8,100e…; a lepton field 200e → 600e → 1,800e…. Both ×3, lowered from ×10 on 2026-11-11 so a second hydrogen line (quarks and its electrons) is reachable soon after a prestige. The growth is still exponential so fields never become a repeatable income lever. Prestige `CostReduction` does not apply. Owner: `FieldPurchaseService`.
- **Building purchase scaling**: `base_cost × multiplier^(n-1)`, n = same-type buildings already placed; multiplier 1.5 (T1), 1.4 (T2), 1.3 (T3+) (`game_config.building_purchase_multiplier_*`).
- **Power (proximity grid, single shared eV pool)**: a consumer runs only if within a generator's `InfluenceRadius`; global `Draw` (Σ connected consumers' `DrawEV × manager PowerDiscount`) vs `Supply` (Σ generator output eV) gives `ratio = min(1, Supply/Draw)` — connected buildings craft at `ratio` speed (brownout), disconnected at 0. Generator (Basic Generator) scales **50 → 100 → 200 → 400 eV**, radius **3 → 4 → 5 → 6** tiles by level. Per-building draw eV (L1, `base_power_cost_ev`, scales with speed level): SFC 10, Atom Generator 20, Isotopic Manipulator 25, Radioactive Containment 30, Molecular Synthesizer 50, Materials Forge 100, Component Fabricator 200. (v1 uses static per-level draw; the old `power_cost_is_dynamic` mass/neutron formulas are superseded and out of scope. Harvester, Maxwell's Demon, Basic Generator draw nothing.)
- **Idle/offline**: collects `idleBaseCollectionRate = 20%` of active output, max `idleBaseMaxSeconds = 30 min` base (cut from 2h on 2026-11-16 to bring players back to collect), hard cap 12h (`GameConfigSO.cs:34-40`); both raisable by prestige-shop upgrades (`IdleCollectionRate`, `IdleTimeCap`).
- **Speed burst (premium / Production Surge ad)**: live, `FactoryClockSystem` runs production, harvesters and belts at 2× (`FactoryClock.Rate`). Offline, the idle snapshot is unboosted and `OfflineCollectionService` counts the part of the absence the burst covered twice (`BoostWeightedSeconds`): a 30 min burst over 8 h away pays 8.5 h, not 16 h.

## Progression phases & research gates (distilled from `game_data.json`)

Tutorial = phases ①–⑥ (steps 0–50, ends after first prestige). Post-tutorial roadmap:

| Phase | Gate (research → entropy cost) | Economy landmark |
|---|---|---|
| ⑦ Run 2 ramp | repeat discounts: Recombination I 75e, Hydrogen Synth 38e, Automation I 13e | H loop ~4–8 e/sec |
| ⑧ Nucleosynthesis | `atomic_assembly` → 500e (375e discounted) | Atom Generator makes He-4 (15e) only (Deuterium comes at ⑧b) |
| ⑧b Deuterium → Fusion | `deuterium_synthesis` 1,200e → `fusion_i` 4,000e (tutorial end) | D 4e; 2D→He (15e) + γ 5e escape bonus; 3He→C 160e. Everything below is **generated** (see "Derived economy") |
| Chemistry gate (2026-11-19) | Physics before the gate: `light_elements` 224k, `transportation_2` 911k, `fusion_ii` 1.58M, `mid_elements` 2.26M (H to Si, no molecules). Then five **Demon delivery stages** (`world_tasks`, one per run, survive prestige) open Chemistry: `chemistry_lab` 1.12M → `molecular_synthesis` 2.67M | O 625, Si 2.72k; water/ammonia now Chemistry molecules |
| Past the gate | `fusion_iii` 5.37M, `explosive_burning` 6.45M, `transition_metals` 7.93M; `heavy_elements` 2.32M → `radioactive_isotopes` 3.2M → `fission_i` 6.52M (all `required_world: world_chemistry`) | **Fe 18.1k**, U 46.5k (Uranium now arrives after the gate, so it prices later) |
| Actinide / capture branch (reordered 2026-11-15 so every recipe's inputs exist when it unlocks) | `slow_neutron_capture` 12.4M → `heavy_transition_metals` 14.9M → `rapid_neutron_capture` 17.9M → `lanthanides_and_heavy_metals` 23.8M → `exotic_metals` 36.3M → `precious_metals` 48.4M → `transuranic_elements` 222M → `superheavy_synthesis` 316M | Sm 35.5k, Eu 49.3k, Re 182k, Ir 234k, Pt 273k, **Au 312k**, Hg 328k |
| Chemistry / Materials | `advanced_molecules` 46M, `materials_science` 63.9M | Water 2.04k, Carbon Fiber 628k, Steel 1.06M, Ti Alloy 1.29M; world mines paced to the wage |
| ⑭ Component Engineering | 451M | Quantum Processor 18.6M, Antimatter Cell 54.3M, Plasma Ring 67M |
| ⑮ Megastructure Theory / Biology | 652M; `biology_lab` 610M → `ecosystems` 3.44B (last node, ~128h) | Dyson Node 185M, Orbital Frame 392M, Graviton Lens 915M; Ecosystem 46.9B |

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
| Grid Expansion I-IV, other worlds (P6, 2026-12-02) | 4 each | same rings; ids `grid_expansion_<world>_<n>`, tagged with the world, after its entry research (Chemistry `chemistry_lab`, Biology `biology_lab`, Metallurgy `ore_prospecting`, Engineering `circuitry`) | 200k / 1.1B / 13B / 640B (just over the entry research) | x4 / x2 / x2 / x2 | same |

**Mine pacing (P6, 2026-12-02):** a field collector makes one item per `collector_seconds` (1 s when unset). `scripts/mine_pacing.py` sets it to `base_craft_time` on every field mine in every world (Uranium 60 s; Chemistry H2/O2 4 s, graphite/N2 6 s, sulfur/phosphorus/salts 20 s; Biology organics 20-299 s; Metallurgy ores 45-120 s), so a collector earns what the model prices (value = wage x craft); before, they ran 4-299x fast. The opening particles already ran at their 2.5 s. The Metallurgy and Engineering delivery stages (`more_world_tasks`) had been sized for 1 s mines (minutes each); they are resized to about 3 h of five mines (protein/carbohydrate/lipid 55/55/40, prokaryotic cells 10, tissue/organ 2/1, steel 130, titanium alloy/carbon fiber 85/85; superconductor/metamaterial 30/5 unchanged). The last Metallurgy stage stays one Ecosystem, about 20 h of five mines (the Biology capstone; stage progress survives prestige). `--check` (CI Balance Checks) exits 1 if a mine or a stage drifts.

Gas Compression (Chemistry, one node) is also an improvement at 15 min. Appraisal multiplies the starred price (stars add to the base price), so it reaches the Demon, Calorimeter, surplus sales, net worth, the idle snapshot and the ECS price table; escaping byproduct entropy stays unboosted. Its prestige effect is mild: ✦ = 50 x log10(net worth / 5000), so x2 value adds about 15 ✦ a run. Every world's map starts on the 14x14 and grows only with its own line (the Chemistry tutorial layout and its starting Calorimeter moved 3 tiles east into it, Calorimeter at (12,9), `scripts/chemistry_layout_shift.py`); buildings and belts already outside it keep working. Capacity levels 5 and 6 (output buffer x5, input x4, price x4 a level) were added to buildings that reach level 4, stopping where the price would pass the C# `int` the upgrade structs use (Tissue Culture and Bioreactor already pass it at levels 3-4: a known bug).

**Skip cost (crystals):** `max(1, ceil(remaining_seconds / 3600 × 150))◆` — the documented 150◆/skip-hour anchor against time remaining (`PremiumShopCalculator.CalcResearchSkipCost`). Early research skips cost only 1–2◆; the deepest 4h research costs ~600◆ at full timer. Spent against `SaveData.paidCurrency` in `ResearchService.SkipActive()`.

**Reduction:** the **Research Overdrive** prestige upgrade (`ResearchSpeed` effect) cuts timer length 5%/level up to −75% (15 levels since #641, `ResearchService.MaxTimerCut`); applied at research start via `ResearchService.EffectiveDurationSeconds` (a later purchase does not retroactively shorten an in-flight timer).

**Logistics gates (per-building capacity upgrades are research-gated).** Each building has three per-building upgrade tracks bought with entropy in the inspector: speed (`upgrade_levels`), output capacity (`storage_upgrade_levels`), and input capacity (`input_upgrade_levels`). Speed is always available; both capacity tracks appear once Surplus Containment is purchased (gate checked in `HUDBuildingInspectorSubController` via `ResearchService.IsUnlocked`):

| Logistics research | Branch | Prereq | Cost | Unlocks |
|---|---|---|---|---|
| `surplus_containment` | Engineering | `automation_i` | 110,000e (`cost_multiplier` 2: twice its curve position) | Output **and** Input Capacity upgrades. Feedstock Buffers (input capacity) was merged in 2026-11-19; saves that owned or were researching it get Surplus Containment (`ResearchService.MergedResearch`). |

## Prestige shop (core permanent upgrades — `PersistentUpgradeService.cs:48-130`)

All bought with prestige currency (✦); costs roughly double per level (≈5 → 5,400✦ range). The core upgrade ids (world tracks below) (no others exist — there is no "Decay Mastery"):

**Shop tiers (#645).** Every `UpgradeDef` has a `tier`. A tier's rows show locked, with what opens them, until the player first gets there: 1 at the start; 2 at the Oxygen wall (all of `cno_cycle`'s prerequisites researched); 3 when Chemistry unlocks; 4 at `iron_convergence`; 5 at `ecosystems`; 6 at the first Ascension (no upgrades yet, kept for post-launch tracks). `ShopTiers` works it out. The highest tier reached is kept in `SaveData.prestigeShopTier`, so prestige doesn't close it again. Older saves start at the highest tier of anything they already own. Tier 0 is hidden: Expanded Vault and Turnkey Builder, until f4 makes their effects work. Tier 2 holds Quantum Yield, Overdrive, Free Research, Parallel Labs, Salvage and Surplus Brokerage. Tier 3 holds Entropy Echo, Fission Yield, Neutron Economy, Spring Pressure and Catalysis. Tier 4 is Growth Media; tier 5 is Furnace Heat and Precision. Tier 1 holds everything else.

| id | Name | Effect | Levels |
|---|---|---|---|
| `ignition_drive` | Ignition Drive | +25% craft **and** harvest speed on the opening chain only (recipes with `opening_chain` in game_data: quarks to Carbon, the ones `nucleon_pacing.py` slowed x2.5). 5 / 10 / 20 / 40✦ (75✦ in all); the first prestige buys levels 1-2 (x1.5) and the next one finishes it (x2, nucleons at 2.5 s). `OpeningChainSpeed` is turned into a per-recipe `RecipeSpeedBonus` table by `RecipeSpeedTable`, which both production systems read by `RecipeID`; the idle snapshot, belt priming and the inspector use `RecipeSpeedTable.For` (#645) | 4 |
| `entropy_headstart` | Entropy Headstart | +250e starting entropy / run | per-lvl |
| `memory_resonance` | Memory Resonance | −5% research cost (live: `ResearchService.EffectiveCost`; −50% at max, under `ResearchCost.MaxDiscount` 90%) | 10 |
| `assembly_line` | Assembly Line | +10% craft speed | 20 |
| `expanded_vault` | Expanded Vault | +20 inventory slots | per-lvl |
| `field_cooldown` | Quick Hands | −5% field tap cooldown (max −50%) | per-lvl |
| `quantum_yield` | Quantum Yield | +10% recipe output | 20 |
| `efficient_layouts` | Efficient Layouts | −5% building cost (max −30%) | per-lvl |
| `turnkey_builder` | Turnkey Builder | +1 pre-placed Harvester / run | per-lvl |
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

Content marked `"planned": true` in `game_data.json` (items, recipes, research, blocks) is priced by `scripts/economy_plan.py`, the model the Item Timeline page shows (https://claude.ai/artifact/68WpPYX6DBZiXku4sES1Dd), and `rebalance_curve.py` leaves it alone (it treats planned research as off-curve and planned items as already priced). Phase 1 covers Physics from `light_elements` to `iron_convergence`; phase 2 the life-chemistry chain from `chemistry_lab` to `energy_currency`; phase 3 Biology and Metallurgy; phase 4 Engineering and Deep Physics. Only the utility nodes (belts, extraction, surplus containment, nucleon harvesting) are still priced by the derived curve above. The long game is Ascension: see `chemistry-biology.md` and `AscensionRules`.

- **Wage on time, not research count:** wage(H) = 20 x 2^((H - 1) / 10) entropy per building-second at active hour H (2 active hours a day). Value = (inputs + wage x craft) / output quantity, as before.
- **Research** = 5 buildings x wage x (1.15 ^ walls cleared) x the active seconds since the previous unlock in any world (one wallet). Walls (`walls` in the plan) are where the timeline makes the player prestige several times at one spot; the 1.15 per wall is what the prestige shop's tracks are assumed to add.
- **Plan and game stay in step (2026-12-02):** `python scripts/economy_plan.py --check` prices the plan and fails when any item differs from `game_data.json` by more than 2%; CI runs it with `nucleon_pacing.py --check` (PR Tests, Balance Checks). The opening rows (`p_ignition`) carry the game's hand-tuned values as `builtValue` and `craft`, so a change to the opening (like the x2.5 nucleons, Helium 20 s / 40) must also go into `docs/balance/item-timeline-plan.json`, or re-running `apply_item_timeline.py` would put the old prices back.
- **Smoothing:** costs along the planned chain are pooled (pool adjacent violators) so a node never costs less than its prerequisite; a wall becomes a stretch of dear research.
- `progression_curve.py --report` has no prestige-upgrade model, so planned blocks read about 1.15^walls slower than their `target_hours`; that is expected.
- **World tracks** in the prestige shop: `UpgradeEffectType.WorldCraftSpeed` / `WorldOutput` with `UpgradeDef.world` (Physics: Fission Yield +15% output, Neutron Economy +10% speed). `WorldRules` writes them onto the `ActiveWorldRules` singleton (`SpeedMult`, `OutputMult`) on every world load and after a purchase; `ProductionSystem`, `CollectorSystem`, the idle snapshot and the inspector apply them. Quantum Yield now has 10 levels.

## Managers (prestige-currency sink — `game_data.json` `managers`, `ManagerService.cs`)

Hireable crew; each grants ONE passive bonus to ONE assigned building. Hired managers + assignments + star levels all survive prestige (`SaveData.managerStars`). Star upgrades (max 5★) spend prestige currency; the *star-scaled* value is what gets baked/read (single accessor `ManagerService.EffectiveBonusValue`). Bonus types: CraftSpeed (×ProductionSpeed, crafters only — collectors ignore it), OutputQuantity (×recipe output, floored), PowerDiscount (multiplier on eV draw kept, e.g. 0.8 = −20%; live in `PowerGridSystem`).

| Manager | Bonus | Base → 5★ value | Hire ✦ | Star costs ✦ (★1–★5) |
|---|---|---|---|---|
| Tinker | CraftSpeed | 1.25× → 2.05× | 10 | 0, 20, 30, 40, 50 |
| Stoker | PowerDiscount | 0.8 → 0.4 | 10 | 0, 20, 30, 40, 50 |
| Packrat | OutputQuantity | 2.0× → 6.0× | 25 | 0, 50, 75, 100, 125 |
| Overclocker | CraftSpeed | 1.5× → 2.3× | 40 | 0, 80, 120, 160, 200 |
| Conductor | PowerDiscount | 0.6 → 0.2 | 60 | 0, 120, 180, 240, 300 |
| Duplicator | OutputQuantity | 3.0× → 7.0× | 150 | 0, 300, 450, 600, 750 |
| Chronomancer | CraftSpeed | 2.0× → 2.8× | 300 | 0, 600, 900, 1200, 1500 |
| Demiurge | OutputQuantity | 4.0× → 8.0× | 800 | 0, 1600, 2400, 3200, 4000 |

Managers are the **primary prestige sink** alongside the prestige shop — note OutputQuantity managers ARE live in `ProductionSystem`/`CollectorSystem` (unlike the prestige-shop output upgrade), so they are the real driver of output scaling.

## Megastructure (Dyson Sphere — meta layer above prestige, `MegastructureService.cs`)

Endgame project gated by `megastructure_theory` research (phase ⑮). 5 stages, each consuming tier-5 components and granting a permanent stacking reward; completed stages + partial contributions survive prestige (`SaveData.megastructureStage`/`megastructureContrib*`). Reward wiring: Output/Speed bonuses push into the `GlobalProductionBonus` ECS singleton (read **live** by ProductionSystem/CollectorSystem + folded into idle); the prestige-gain bonus is read directly by `PrestigeSystem` via `GetPrestigeGainBonus()`.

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
- **Cost multiplier:** a research may set `"cost_multiplier"` (default 1) to cost that many times its curve position, for a node that unlocks more than its position assumes (Surplus Containment, 2 since 2026-11-19: output and input capacity). The extra sits on top of the block budget, like an off-curve node, and unlock order uses the cost before the multiplier (`progression_curve.py`), so the node stays where it is instead of being pushed later and priced again.
- **Research blocks (game phases):** `research_blocks` in `game_data.json`; every research names its `block`. Each block has `target_hours`, the time a player running 5 buildings should spend clearing it. Current plan (2026-11-19 Chemistry gate): Ignition (tutorial, 1h, costs kept), Foundations 1.4h (models 2.7h; lowered when molecular_synthesis and heavy_elements left it, so early prices stayed close), Stellar Forge 4h (fusion_ii, mid_elements: the end of Physics before the gate), First Chemistry 2h (chemistry_lab, molecular_synthesis), Deep Burning 8h (fusion_iii, explosive_burning, transition_metals), Actinide Frontier 20h (now with heavy_elements), Chemistry World 20h, Synthetic Frontier 30h, Biology World 40h. Unlock order runs block by block, cheapest first inside one.
- **Research costs:** each block's budget is spread over its research, each node 1.2× the one before (or the block's own `ramp`: Foundations uses 1.7 so the first nodes after `fusion_i` cost 6.4k, 11k, 18.6k, 31.6k instead of 52k+, 2026-11-14), and `cost = share (building-minutes) × 60 × best rate before the node`; a node never costs less than 1.05× its dearest prerequisite. Edit blocks and targets in the research tree editor (`docs/research-tree.html`, https://claude.ai/artifact/CF6rEtx6GunCJMeGqaRgg9), apply with `scripts/apply_research_tree.py`, then re-run the rebalance. `docs/progression-curve.html` shows target vs model per block.
- **Prestige pacing (Physics):** `docs/balance/prestige-pacing.xlsx`, generated by `python scripts/prestige_plan.py` from the same curve. 8 runs clear Physics (~36 active hours, the blocks' target) only if research discounts (Memory Resonance) and Assembly Line / Quantum Yield are applied live; as shipped neither is, so every run replays at full price (~84 active hours). Removing the per-node memory discount (2026-11-15) took the plan's 8 runs from ~41 to ~45 active hours (runs 2-8 each +0.1 to +0.9 h). It also models the proposed timed Entropy Surge ad (minutes of income, 15 min cooldown) against today's 10%-of-net-worth Entropy Boost. **Since r1 (2026-12-01)** the plan is 9 runs over the first three Item Timeline walls: Oxygen (prestige after `light_elements`, runs 1-3), Sodium (after `cno_cycle`, runs 4-6) and Silicon (after `fusion_ii`, runs 7-9, then Chemistry opens). It takes about 12.4 active hours and 2.6 days with ads (regenerated 2026-12-02 for Helium 20 s / 40 and Hydrogen 5 s / 12.5). It reads the curve through `progression_curve.analyse`, leaves out improvement-track research (optional, #641), and uses the current Physics block ids. It models Ignition Drive (Plan col AJ): +25% a level on nodes whose best earner is an `opening_chain` recipe (Research col L, nodes 1-10). Run 1 earns about 103 ✦ at the x2.5 prices, enough to max Ignition Drive at once. That halves run 2 (2.2 to 1.1 active h), and without it the Silicon wall comes on day 3.6 instead of 2.6. The longest gap is Stellar Forge in run 7, at 70 min (GapTarget 60).
- **Chemistry cycles (2026-11-28):** cycle-step recipes are priced by `scripts/chemistry_cycles.py`, not this curve: their products keep their prices, `loop_entropy = node wage x craft x 1.5` (paid per craft on a complete closed loop) and `heat = max(0, wage x craft - value gain)` for new step recipes (paid wherever they run, so a step on its own earns about one wage). Cycle research is `advances_curve: false` + `planned`. See `chemistry-biology.md` "Cycles".
- **Limits:** research cost is a C# `long` (`ResearchSO.costBaseCurrency`, since 2026-11-02); the script refuses a cost over 2^53 (JSON doubles stay exact below it). Prestige ✦ = `log10(netWorth / 5000) × 50`, so the smaller late values give fewer ✦ than the old curve; revisit with the prestige work.
- **Deliberate exceptions** (recipes that do not gain): the tutorial quark→nucleon steps (break even) and the Atom Generator / Manipulator on-ramps for Deuterium, Uranium and Plutonium.
- **Molecule recipes use the real formula, one molecule per craft** (H₂O = 2 H + 1 O, NH₃ = 3 H + 1 N, SiO₂ = 1 Si + 2 O, Fe₂O₃ = 2 Fe + 3 O, UF₆ = 1 U + 6 F, CH₄ = 4 H + 1 C). Several were multiples or wrong (water 4 H + 8 O, ammonia 7 N, UF₆ from silicon) until 2026-11-18; each craft time was scaled by new atoms ÷ old atoms to keep its pace per atom, then values re-derived. Pinned in `RecipeTimingTests`. Deliberate simplifications left as they are: Liquid Hydrogen (10 H, a bulk tank, not one H₂), Octane from 4 Ethane (carbon balances, spare H dropped), and the Materials Forge alloys / Biology polymers (ingredient mixes, not formulas).
- Building placement and upgrade costs were checked against the new rates (0.1–17 minutes of payback at unlock) and left as they are.

## Economy health & risks (re-evaluated 2026-06-28 — read before adding more track)

Findings from the full earning re-evaluation. These are the things most likely to bite as content/progression ("track") is extended.

1. **Prestige multipliers (resolved 2026-11-11).** Assembly Line / Quantum Yield are now live in `ProductionSystem`/`CollectorSystem` and folded into the idle snapshot, and research discounts (Memory Resonance) are charged. The per-node prestige memory discount was removed 2026-11-15 (discounts come from upgrades only). Before this, every run replayed at full price and roughly full time, which made play slow down after the first prestige.

2. **Two parallel output-scaling paths.** Output now scales via (a) prestige-shop `quantum_yield` (idle/display only) and (b) OutputQuantity managers + megastructure (live). When authoring new high-tier balance, anchor expected output to the **manager + megastructure** path, not the prestige-shop path, or live-vs-idle income will diverge.

3. **Crystal faucet vs sink headroom.** Free faucet ≈ 3,500◆/mo for a completionist (~23 skip-hours) against sinks anchored at 150◆/skip-hour. New crystal sinks are safe to add, but new *faucets* (more achievements/challenges as content grows) compound — keep the completionist monthly total near the ~23 skip-hour target so premium time-skips retain value.

4. **Prestige cadence vs new tiers.** With `prestige_scale = 50`, each ×10 of netWorth yields only ≈ +50✦ (flat, log curve). Adding higher tiers raises the netWorth ceiling but NOT proportionally the ✦ payout, so deep runs can feel ✦-starved relative to the cost of late managers (Demiurge 800✦ hire + 4,000✦/star) and deep upgrades (≈5,400✦). When adding tiers, re-check that first prestige stays ≈1–2h and that ✦ income per run keeps pace with the new sink costs — consider raising `prestige_scale` or adding ✦ faucets rather than letting the gap widen.

5. **Manager star costs are the biggest ✦ sink and are flat-authored.** Star costs live as explicit `star_costs[]` arrays in `game_data.json` (not a formula), so new managers must have their tables hand-tuned. Keep them on the same rough curve (hire cost → ★ costs scaling ~×1.5–2 per star) to avoid outliers.

**Value readouts and Statistics.** Item price is fixed (`ItemValue.PricePerItem` = `SurplusSale.DemonPrice`); output bonuses (managers, megastructure `OutputMult`) raise quantity, not price, so the readouts scale "per craft" and "per second" but not "worth each". The Statistics panel's **stored in buildings** row is `PlayerProgressData.StoredItemValue` (items in building inputs, craft staging and outputs at the Demon price): a number that keeps climbing points at a bottleneck downstream. Its **automation income** is entropy per second actually earned by automation (Demon sink, belt surplus sales, escaping byproducts) averaged over the last 60 s; "if you go idle" is that rate x `GetEffectiveCollectionRate` (base 20%, + `idle_collection_rate`) x the ad boost (1.5x). `quantum_yield` (`PrestigeData.OutputMultiplier`) is folded into the idle snapshot alongside `prestigeSpeedMultiplier`.
