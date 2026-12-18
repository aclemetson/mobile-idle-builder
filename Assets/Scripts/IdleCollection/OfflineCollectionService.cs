using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Calculates what was collected during offline time and applies it to SaveData.
    /// Call CalculateAndApply() once per session open, before ECS loads.
    ///
    /// Idempotent: the idleCollectionApplied field guards against double-application
    /// (e.g. when cloud reconciliation swaps in a newer save and triggers a second load,
    /// or when the background→foreground path and the cold-boot path both fire).
    /// </summary>
    public static class OfflineCollectionService
    {
        /// <summary>
        /// Computes offline earnings from save.idleSnapshot, merges them into save.currentRun,
        /// and returns a result for display. Returns null if there is nothing to show.
        ///
        /// <paramref name="fromTimestamp"/> lets the caller supply the exact "left at" UTC
        /// timestamp (e.g. from PlayerPrefs) instead of relying on save.lastSaved.
        /// Falls back to save.lastSaved when null.
        /// </summary>
        public static IdleCollectionResult CalculateAndApply(
            SaveData save,
            GameConfigSO config,
            PersistentUpgradeService upgrades,
            string fromTimestamp = null)
        {
            if (save == null || config == null)
            {
                GameLogger.Debug($"[Idle] CalculateAndApply skipped — save={save != null} config={config != null}");
                return null;
            }

            // Pay out every unlocked site's snapshot (inactive sites keep producing). The active
            // site's snapshot lives in both idleSnapshot and siteSnapshots[activeSiteIndex]; when
            // siteSnapshots is populated we iterate it exclusively to avoid double-counting.
            // Legacy/single-site saves fall back to the lone idleSnapshot.
            var snapshots = (save.siteSnapshots != null && save.siteSnapshots.Count > 0)
                ? save.siteSnapshots
                : new System.Collections.Generic.List<IdleCollectionSnapshot> { save.idleSnapshot };

            int chainCount = 0;
            foreach (var snap in snapshots)
            {
                chainCount += snap?.chains?.Count ?? 0;
                // The crew world has no chains: its snapshot is money a second and the wear its buildings take (C9).
                if (snap != null && (snap.moneyPerSecond > 0d || (snap.crewWearKeys != null && snap.crewWearKeys.Count > 0))) chainCount++;
            }
            GameLogger.Debug($"[Idle] CalculateAndApply — sites={snapshots.Count} chains={chainCount} lastSaved={save.lastSaved} applied={save.idleCollectionApplied} fromTimestamp={fromTimestamp}");

            // No chains saved across any site — nothing to simulate
            if (chainCount == 0)
            {
                GameLogger.Debug("[Idle] Skipped — no chains in any snapshot");
                return null;
            }

            // fromTimestamp overrides save.lastSaved so background-resume and cold-boot
            // paths both funnel through the same guard/calculation logic.
            string effectiveTimestamp = fromTimestamp ?? save.lastSaved;

            // Already applied for this departure timestamp — guard against double-apply
            if (!string.IsNullOrEmpty(save.idleCollectionApplied) &&
                save.idleCollectionApplied == effectiveTimestamp)
            {
                GameLogger.Debug($"[Idle] Skipped — already applied for timestamp {effectiveTimestamp}");
                return null;
            }

            // Brand-new game / no timestamp recorded yet
            if (string.IsNullOrEmpty(effectiveTimestamp))
            {
                GameLogger.Debug("[Idle] Skipped — no effective timestamp");
                return null;
            }

            if (!TimeStamps.TryParseUtc(effectiveTimestamp, out var saveTime))
            {
                GameLogger.Debug($"[Idle] Skipped — could not parse timestamp '{effectiveTimestamp}'");
                return null;
            }

            var now      = GameClock.UtcNow;
            var departed = ClockGuard.PayFrom(save, saveTime, now);   // later than saveTime only after a clock that ran ahead
            float elapsedSeconds = (float)(now - departed).TotalSeconds;
            GameLogger.Debug($"[Idle] Elapsed={elapsedSeconds:F0}s effectiveTimestamp={effectiveTimestamp}");
            if (elapsedSeconds < 30f)
            {
                GameLogger.Debug($"[Idle] Skipped — elapsed {elapsedSeconds:F0}s < 30s minimum");
                return null;
            }

            float effectiveCap  = GetEffectiveIdleCap(config, upgrades);
            float cappedSeconds = Math.Min(elapsedSeconds, effectiveCap);
            float rate          = GetEffectiveCollectionRate(config, upgrades);

            // Timed boosts count only for the part of the time away they actually covered: a 30 min speed
            // burst pays 2x for 30 min of an 8 h absence, not all 8 h. The snapshot itself is unboosted.
            double weighted = BoostWeightedSeconds(
                cappedSeconds,
                SecondsLeftAt(save.speedBoostExpiryUtc, departed),   PremiumShopCalculator.SpeedBoostMultiplier,
                SecondsLeftAt(save.adsIdleBoostExpiryUtc, departed), AdRewardCalculator.IdleRateBoostMultiplier);
            GameLogger.Debug($"[Idle] Boost-weighted seconds={weighted:F0} of capped={cappedSeconds:F0}");

            var result = ComputePayout(snapshots, (float)weighted, rate);
            result.EntropyEarned = AdFree.ApplyIncome(save, result.EntropyEarned);   // +20% when ad-free (#503)
            result.ElapsedSeconds = elapsedSeconds;
            result.CappedSeconds  = cappedSeconds;
            result.MaxSeconds     = effectiveCap;

            ApplyResultToSave(save, result);
            // Crew buildings wear while you are away, by the time the payout uses (the cap applies), never below 50% (C9).
            ApplyCrewWear(save, snapshots, cappedSeconds / 3600f, result);

            // Stamp the departure timestamp so this exact session cannot be re-applied.
            // Uses effectiveTimestamp (not save.lastSaved) so both the cold-boot and
            // background-resume paths stamp the same key they checked above.
            save.idleCollectionApplied = effectiveTimestamp;
            ClockGuard.RecordPaid(save, departed, cappedSeconds);

            GameLogger.Debug($"[Idle] Result — entropy={result.EntropyEarned} itemTypes={result.ItemsEarned.Count} elapsed={result.ElapsedSeconds:F0}s capped={result.CappedSeconds:F0}s");
            return result;
        }

        /// <summary>
        /// Effective idle cap in seconds: base + upgrade bonus, capped at absolute max.
        /// </summary>
        public static float GetEffectiveIdleCap(GameConfigSO config, PersistentUpgradeService upgrades)
        {
            float bonus = upgrades?.GetEffect(UpgradeEffectType.IdleTimeCap) ?? 0f;
            return Math.Min(config.idleAbsoluteMaxSeconds, config.idleBaseMaxSeconds + bonus);
        }

        /// <summary>
        /// Effective idle collection rate (0..1): base + upgrade bonus, capped at 1.
        /// </summary>
        public static float GetEffectiveCollectionRate(GameConfigSO config, PersistentUpgradeService upgrades)
        {
            float bonus = upgrades?.GetEffect(UpgradeEffectType.IdleCollectionRate) ?? 0f;
            return Math.Min(1f, config.idleBaseCollectionRate + bonus);
        }

        /// <summary>
        /// Multiplier applied to the effective collection rate while a rewarded-ad idle boost is active
        /// (1.5x), else 1. Applied AFTER the base-rate cap so the boost can push offline collection above
        /// the normal ceiling — that is the point of the reward.
        /// </summary>
        public static float GetAdIdleMultiplier(SaveData save)
            => PremiumShopCalculator.IsBoostActive(save?.adsIdleBoostExpiryUtc)
                ? AdRewardCalculator.IdleRateBoostMultiplier : 1f;

        /// <summary>Seconds a boost expiring at <paramref name="expiryIso"/> still had at <paramref name="at"/>; 0 if none.</summary>
        internal static double SecondsLeftAt(string expiryIso, DateTime at)
        {
            if (!BoostLock.TryParseUtc(expiryIso, out var end)) return 0d;
            return Math.Max(0d, (end - at).TotalSeconds);
        }

        /// <summary>
        /// Production-weighted length of the first <paramref name="cappedSeconds"/> after departure: each
        /// second counts <paramref name="speedMult"/> while the speed burst still ran (its first
        /// <paramref name="speedLeft"/> seconds) and <paramref name="idleMult"/> while the idle-rate ad
        /// boost ran (<paramref name="idleLeft"/>), multiplied where both overlap. With no boosts it equals
        /// <paramref name="cappedSeconds"/>.
        /// </summary>
        internal static double BoostWeightedSeconds(double cappedSeconds, double speedLeft, float speedMult,
                                                    double idleLeft, float idleMult)
        {
            if (cappedSeconds <= 0d) return 0d;
            double s = Math.Clamp(speedLeft, 0d, cappedSeconds);
            double i = Math.Clamp(idleLeft,  0d, cappedSeconds);
            double both = Math.Min(s, i);
            double speedOnly = s - both, idleOnly = i - both;
            double none = cappedSeconds - Math.Max(s, i);
            return both * speedMult * idleMult + speedOnly * speedMult + idleOnly * idleMult + none;
        }

        /// <summary>
        /// Computes an instant "Time Warp" payout: what <paramref name="seconds"/> of FULL production
        /// would yield (no idle collection-rate cut and no idle boost: a warp banks real production,
        /// 2026-11-20), from the latest captured snapshots. Does NOT mutate save and applies no elapsed/cap/idempotency guard — the
        /// caller applies the returned result (e.g. to the live ECS world). Returns null when
        /// there is no production to bank.
        /// </summary>
        public static IdleCollectionResult ComputeForDuration(
            SaveData save,
            GameConfigSO config,
            PersistentUpgradeService upgrades,
            float seconds)
        {
            if (save == null || config == null || seconds <= 0f) return null;

            var snapshots = (save.siteSnapshots != null && save.siteSnapshots.Count > 0)
                ? save.siteSnapshots
                : new System.Collections.Generic.List<IdleCollectionSnapshot> { save.idleSnapshot };

            var   result = ComputePayout(snapshots, seconds, 1f);
            result.EntropyEarned = AdFree.ApplyIncome(save, result.EntropyEarned);   // +20% when ad-free (#503)
            result.ElapsedSeconds = seconds;
            result.CappedSeconds  = seconds;
            return result.HasAnyOutput ? result : null;
        }

        /// <summary>
        /// Pure payout calculation: aggregates entropy + items produced over <paramref name="cappedSeconds"/>
        /// at <paramref name="rate"/> across every snapshot's chains. Does not mutate any save state.
        /// </summary>
        private static IdleCollectionResult ComputePayout(
            System.Collections.Generic.IEnumerable<IdleCollectionSnapshot> snapshots,
            float cappedSeconds,
            float rate)
        {
            var result = new IdleCollectionResult();
            foreach (var snap in snapshots)
            {
                // Crew world money (C9): net of payroll already, so no further cut but the collection rate.
                if (snap != null && snap.moneyPerSecond > 0d)
                {
                    result.MoneyEarned += snap.moneyPerSecond * cappedSeconds * rate;
                    // C10b: lifetime money counts the gross, as online does (an older snapshot has none: the net).
                    result.MoneyGross  += System.Math.Max(snap.crewGrossPerSecond, snap.moneyPerSecond) * cappedSeconds * rate;
                }
                if (snap?.lifeForms != null)
                    foreach (var form in snap.lifeForms)
                    {
                        result.LifeFormsMade.TryGetValue(form.itemId, out long made);
                        result.LifeFormsMade[form.itemId] = made + (long)Math.Floor((double)form.itemsPerSecond * cappedSeconds * rate);
                    }
                if (snap?.chains == null) continue;
                foreach (var chain in snap.chains)
                {
                    int wholeItems = (int)Math.Floor(chain.itemsPerSecond * cappedSeconds * rate);
                    if (wholeItems <= 0) continue;

                    if (chain.endsAtEntropySink)
                    {
                        result.EntropyEarned += (long)(wholeItems * chain.baseSellValue);
                        if (!chain.notDelivered) // byproduct entropy and surplus sales pay but deliver nothing
                        {
                            result.DemonDelivered.TryGetValue(chain.itemId, out long delivered);
                            result.DemonDelivered[chain.itemId] = delivered + wholeItems;
                        }
                    }
                    else
                    {
                        result.ItemsEarned.TryGetValue(chain.itemId, out int existing);
                        result.ItemsEarned[chain.itemId] = existing + wholeItems;
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// Applies a computed payout to SaveData.currentRun (entropy + inventory merge) and the world tasks.
        /// Returns how many items counted toward the tasks.
        /// </summary>
        public static long ApplyResultToSave(SaveData save, IdleCollectionResult result)
        {
            if (save?.currentRun == null || result == null) return 0;
            save.currentRun.baseCurrency += result.EntropyEarned;
            AddMoney(save, result.MoneyEarned, result.LifetimeExtra);
            long counted = CreditDemonDeliveries(save, result);
            foreach (var kvp in result.ItemsEarned)
                MergeInventory(save.currentRun, kvp.Key, kvp.Value);
            return counted;
        }

        /// <summary>
        /// Adds crew-world money to the SAVE the way <see cref="MoneyWallet.Earn(ref CrewMoney, double)"/> does to the wallet: held and lifetime
        /// (the prestige input). Only for a save whose ECS is not live; a live ECS takes <see cref="ECSLoadBridge.AddMoney"/> instead (C9).
        /// </summary>
        public static void AddMoney(SaveData save, double amount, double lifetimeExtra = 0d)
        {
            if (save?.currentRun == null || !(amount > 0d)) return;
            save.currentRun.money         += amount;
            save.currentRun.lifetimeMoney += amount + (lifetimeExtra > 0d ? lifetimeExtra : 0d);   // C10b: the gross counts toward lifetime
        }

        /// <summary>
        /// Wears the crew buildings of every site whose snapshot lists wearing buildings (C9): <paramref name="hours"/> of the snapshot's
        /// loss rate, never past 50% condition. Writes the saved grid (cold boot); the result remembers what it did so a resume with
        /// the crew world live can wear the live buildings too.
        /// </summary>
        public static void ApplyCrewWear(SaveData save, List<IdleCollectionSnapshot> snapshots, float hours, IdleCollectionResult result)
        {
            var grids = save?.currentRun?.grids;
            if (grids == null || snapshots == null || hours <= 0f) return;
            for (int i = 0; i < snapshots.Count && i < grids.Count; i++)
            {
                var snap = snapshots[i];
                if (snap == null || snap.crewWearLossPerHour <= 0f || snap.crewWearKeys == null || snap.crewWearKeys.Count == 0) continue;
                int changed = CrewIdleWear.Apply(grids[i]?.buildings, snap.crewWearKeys, snap.crewWearLossPerHour, hours);
                result?.CrewWearOffline.Add(new CrewWearApplied { Site = i, Keys = new List<int>(snap.crewWearKeys), LossPerHour = snap.crewWearLossPerHour, Hours = hours });
                if (changed > 0) GameLogger.Debug($"[Idle] Crew wear: {changed} building(s) on site {i} lost up to {snap.crewWearLossPerHour * hours:F1} points.");
            }
        }

        /// <summary>
        /// Credits what the Demon consumed while away to the world delivery tasks (Chemistry gate), at the same
        /// idle rate as the entropy. Every path that applies an idle result calls this exactly once. Returns how
        /// many items counted.
        /// </summary>
        public static long CreditDemonDeliveries(SaveData save, IdleCollectionResult result)
            => CreditDemonDeliveries(save, result, "idle");

        /// <summary>As above, naming the bonus in the log (#535: "time warp (ad)", "time warp (shop)", ...).
        /// Biology's life forms gain their generations here too.</summary>
        public static long CreditDemonDeliveries(SaveData save, IdleCollectionResult result, string source)
        {
            if (result?.LifeFormsMade != null)
                foreach (var made in result.LifeFormsMade) Evolution.Made(save, made.Key, made.Value);
            return CreditDemonDeliveries(save, result?.DemonDelivered, source);
        }

        /// <summary>
        /// True when an unfinished task set is delivered in the live world, so a bonus should say how many task
        /// items it counted even when that is 0 (#535: a silent 0 cannot be told apart from "not counted").
        /// </summary>
        public static bool TasksActiveHere(SaveData save)
        {
            if (save == null) return false;
            string here = WorldRules.ActiveWorld(save)?.id;
            foreach (var tasks in WorldTasks.All)
                if (tasks != null && WorldTasks.ShownIn(tasks, here) && !WorldTasks.IsComplete(save, tasks)) return true;
            return false;
        }

        /// <summary>
        /// Credits Demon deliveries from any bonus (offline return, Time Warp, Double Offline, Entropy Surge) to
        /// the world delivery tasks. Stages it finishes are queued for <see cref="WorldTaskService"/> to announce,
        /// as live deliveries are. Returns how many items counted toward the tasks.
        /// </summary>
        public static long CreditDemonDeliveries(SaveData save, IDictionary<int, long> deliveries, string source,
                                                 string worldId = null)
        {
            if (save == null || deliveries == null || deliveries.Count == 0) return 0;
            // The sets delivered in the world those deliveries came from: the live world's Demon, or the world named
            // by worldId (a world earning while the player is in another one, OtherWorldsIncome).
            string here = worldId ?? WorldRules.ActiveWorld(save)?.id;
            var finished = new List<WorldTaskStage>();
            long counted = 0;
            foreach (var tasks in WorldTasks.All)
            {
                if (tasks == null || !WorldTasks.ShownIn(tasks, here) || WorldTasks.IsComplete(save, tasks)) continue;
                finished.AddRange(WorldTasks.CreditAll(save, tasks, deliveries, out long c));
                counted += c;
            }
            long packs = ResearchDeliveries.CreditAll(save, ResearchDeliveries.All, ResearchDeliveries.ResearchedIn(save),
                                                      here, deliveries);   // research packs (lattice L5)
            if (packs > 0) GameLogger.Info($"[ResearchDeliveries] {source}: {packs} item(s) counted toward research packs.");
            GameLogger.Info($"[WorldTasks] {source}: {counted} item(s) counted toward the tasks; reached the Demon: " +
                            DescribeDeliveries(deliveries) + ".");
            foreach (var stage in finished)
                GameLogger.Info($"[WorldTasks] Stage '{stage.id}' completed by {source}.");
            return counted;
        }

        /// <summary>"Oxygen 1,200, Neon 0": what a bonus offered the tasks, for the log (#535).</summary>
        internal static string DescribeDeliveries(IDictionary<int, long> deliveries)
        {
            if (deliveries == null || deliveries.Count == 0) return "nothing";
            var parts = new List<string>();
            foreach (var kv in deliveries)
                parts.Add($"{ItemDatabase.GetStatic(kv.Key)?.DisplayName ?? "#" + kv.Key} {kv.Value:N0}");
            return string.Join(", ", parts);
        }

        static List<IdleCollectionSnapshot> Snapshots(SaveData save)
        {
            if (save == null) return new List<IdleCollectionSnapshot>();
            return (save.siteSnapshots != null && save.siteSnapshots.Count > 0)
                ? save.siteSnapshots
                : new List<IdleCollectionSnapshot> { save.idleSnapshot };
        }

        // ── Helpers ──────────────────────────────────────────────────────────────

        private static void MergeInventory(CurrentRunData run, int itemId, int quantity)
        {
            run.inventoryKeys   ??= new System.Collections.Generic.List<string>();
            run.inventoryValues ??= new System.Collections.Generic.List<int>();

            string key = itemId.ToString();
            for (int i = 0; i < run.inventoryKeys.Count; i++)
            {
                if (run.inventoryKeys[i] == key)
                {
                    run.inventoryValues[i] += quantity;
                    return;
                }
            }
            run.inventoryKeys.Add(key);
            run.inventoryValues.Add(quantity);
        }
    }
}
