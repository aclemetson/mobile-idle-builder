using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Worlds keep earning while the player is in another one (2026-12-07, owner). Only the world the player is in runs
    /// live; every other site with a layout is paid from its idle snapshot at the FULL rate, once a second, while the
    /// game is open and loaded. Time with the app closed is still paid on return by <see cref="OfflineCollectionService"/>
    /// at the idle collection rate (Update does not run while paused, and a frame's time is capped, so the two never
    /// overlap).
    ///
    /// Entropy and inventory items go to the live ECS world as they are made. Demon deliveries count toward the tasks of
    /// the world that made them, and Biology's life forms gain their generations; both are handed over every
    /// <see cref="CreditEverySeconds"/> (and when the app pauses) so the task log is not written every second.
    /// The speed burst runs every world faster, as it does the live one; the Cyclotron Kick is the live world's only.
    /// </summary>
    public sealed class OtherWorldsIncome : MonoBehaviour
    {
        public static OtherWorldsIncome Instance { get; private set; }

        const float TickSeconds        = 1f;
        const float CreditEverySeconds = 30f;

        readonly OtherWorldsEarner _earner = new();
        readonly Dictionary<string, Dictionary<int, long>> _deliveries = new();
        readonly Dictionary<int, long> _lifeForms = new();
        float _pending, _sinceCredit;

        WorldDatabaseSO _worlds;
        SiteDatabaseSO  _sites;

        /// <summary>Entropy paid since the game started, for tests and the dev console.</summary>
        public long EntropyPaid { get; private set; }

        /// <summary>Crew-world money ($) paid since the game started while the player was in another world (C9).</summary>
        public double MoneyPaid { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create() => DontDestroyOnLoad(new GameObject(nameof(OtherWorldsIncome), typeof(OtherWorldsIncome)));

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
        }

        void OnEnable()
        {
            // A script reload while playing clears statics but keeps this object.
            if (Instance == null) Instance = this;
        }

        void OnDestroy() { if (Instance == this) Instance = null; }

        void OnApplicationPause(bool paused) { if (paused) CreditTasks(); }
        void OnApplicationQuit() => CreditTasks();

        void Update()
        {
            var bridge = ECSLoadBridge.Instance;
            var save   = SaveManager.Instance?.Current;
            if (bridge == null || !bridge.IsLoaded || save?.currentRun == null) { _pending = 0f; return; }

            // Time.deltaTime is capped by maximumDeltaTime, so the first frame after a pause adds a fraction of a second.
            _pending     += Time.deltaTime * PremiumShopCalculator.GetSpeedBoostMultiplier(save.speedBoostExpiryUtc);
            _sinceCredit += Time.deltaTime;
            if (_pending >= TickSeconds)
            {
                Pay(save, bridge, _pending);
                _pending = 0f;
            }
            if (_sinceCredit >= CreditEverySeconds) CreditTasks();
        }

        void Pay(SaveData save, ECSLoadBridge bridge, float seconds)
        {
            var snaps = save.siteSnapshots;
            if (snaps == null || snaps.Count == 0) return;
            int active = save.currentRun.activeSiteIndex;
            double mult = AdFree.IncomeMultiplier(save);

            long entropy = 0;
            double money = 0d;
            double lifetimeExtra = 0d;
            Dictionary<int, int> items = null;
            for (int site = 0; site < snaps.Count; site++)
            {
                if (site == active || snaps[site]?.chains == null) continue;
                var r = _earner.Tick(snaps[site], site, seconds, mult);
                entropy += r.EntropyEarned;
                money   += r.MoneyEarned;
                lifetimeExtra += r.LifetimeExtra;   // C10b: lifetime money counts the gross

                foreach (var kv in r.ItemsEarned)
                {
                    items ??= new Dictionary<int, int>();
                    items.TryGetValue(kv.Key, out int have);
                    items[kv.Key] = have + kv.Value;
                }
                if (r.DemonDelivered.Count > 0)
                {
                    string world = WorldIdOf(site);
                    if (!_deliveries.TryGetValue(world ?? "", out var into))
                        _deliveries[world ?? ""] = into = new Dictionary<int, long>();
                    foreach (var kv in r.DemonDelivered)
                    {
                        into.TryGetValue(kv.Key, out long d);
                        into[kv.Key] = d + kv.Value;
                    }
                }
                foreach (var kv in r.LifeFormsMade)
                {
                    _lifeForms.TryGetValue(kv.Key, out long m);
                    _lifeForms[kv.Key] = m + kv.Value;
                }
            }

            if (entropy > 0)
            {
                bridge.AddEntropy(entropy);
                EntropyPaid += entropy;
            }
            if (money > 0d)
            {
                bridge.AddMoney(money, lifetimeExtra);   // crew world (C9): the crew factory keeps earning while you are in another world
                MoneyPaid += money;
            }
            if (items != null) bridge.AddInventoryItems(items);
        }

        /// <summary>Hands the deliveries and life forms made since the last call to the world tasks and Evolution.</summary>
        void CreditTasks()
        {
            _sinceCredit = 0f;
            var save = SaveManager.Instance?.Current;
            if (save == null) return;
            foreach (var kv in _deliveries)
                if (kv.Value.Count > 0)
                    OfflineCollectionService.CreditDemonDeliveries(save, kv.Value, "other world",
                                                                   string.IsNullOrEmpty(kv.Key) ? null : kv.Key);
            _deliveries.Clear();
            foreach (var kv in _lifeForms) Evolution.Made(save, kv.Key, kv.Value);
            _lifeForms.Clear();
        }

        string WorldIdOf(int site)
        {
            _worlds ??= Resources.Load<WorldDatabaseSO>("WorldDatabase");
            _sites  ??= Resources.Load<SiteDatabaseSO>("SiteDatabase");
            int w = WorldLayout.WorldIndexForSiteIndex(_worlds, _sites, site);
            return _worlds?.allWorlds != null && w >= 0 && w < _worlds.allWorlds.Length ? _worlds.allWorlds[w]?.id : null;
        }

        /// <summary>
        /// Entropy a second the worlds the player is not in are paying right now (full rate, speed burst and Ad-Free
        /// included). 0 before the game is loaded.
        /// </summary>
        public static double RatePerSecond(SaveData save)
        {
            if (save?.siteSnapshots == null || save.currentRun == null) return 0d;
            double rate = 0d;
            for (int site = 0; site < save.siteSnapshots.Count; site++)
                if (site != save.currentRun.activeSiteIndex) rate += WorldStats.LayoutRate(save.siteSnapshots[site]);
            return rate * AdFree.IncomeMultiplier(save)
                        * PremiumShopCalculator.GetSpeedBoostMultiplier(save.speedBoostExpiryUtc);
        }
    }
}
