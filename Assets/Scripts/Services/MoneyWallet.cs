using System;
using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The one place that reads, earns and spends crew-world money ($, C2b), modelled on
    /// <see cref="EntropyWallet"/>. Every crew spend goes through here: <see cref="Spend"/> / <see cref="ChargeUpTo"/>
    /// pick the currency (money while the crew world is live, entropy elsewhere). Never hand-roll <c>Money -=</c>.
    /// The core methods work on a ReadWrite <see cref="CrewMoney"/> query (see <see cref="CreateQuery"/>).
    /// </summary>
    public static class MoneyWallet
    {
        public const float DefaultMoneyScale = 100_000f;   // game_config crew_money_scale (e per $)
        public const float DefaultPrestigeConv = 3000f;    // game_config crew_prestige_conv (e per $ of lifetime money)
        public const int   DefaultSeedGrant = 5000;        // game_config crew_seed_grant ($)

        // ── Config ───────────────────────────────────────────────────────────

        /// <summary>Entropy per $ now (game_config, default 100,000).</summary>
        public static float MoneyScale
        {
            get
            {
                float s = GameBootstrap.Instance?.gameConfig?.crewMoneyScale ?? 0f;
                return s > 0f ? s : DefaultMoneyScale;
            }
        }

        public static float PrestigeConv
        {
            get
            {
                float s = GameBootstrap.Instance?.gameConfig?.crewPrestigeConv ?? 0f;
                return s > 0f ? s : DefaultPrestigeConv;
            }
        }

        public static int SeedGrant
        {
            get
            {
                var cfg = GameBootstrap.Instance?.gameConfig;
                return cfg != null && cfg.crewSeedGrant > 0 ? cfg.crewSeedGrant : DefaultSeedGrant;
            }
        }

        /// <summary>$ for an entropy price: <c>cost_e / scale</c>, whole dollars, at least 1 for a real price.</summary>
        public static long ToMoney(long costEntropy, float scale)
        {
            if (costEntropy <= 0) return 0;
            if (scale <= 0f) scale = DefaultMoneyScale;
            return Math.Max(1L, (long)Math.Round(costEntropy / (double)scale, MidpointRounding.AwayFromZero));
        }

        public static long ToMoney(long costEntropy) => ToMoney(costEntropy, MoneyScale);

        // ── Singleton ────────────────────────────────────────────────────────

        /// <summary>A ReadWrite query on <see cref="CrewMoney"/>; also creates the singleton if it is missing.</summary>
        public static EntityQuery CreateQuery(EntityManager em)
        {
            var q = em.CreateEntityQuery(ComponentType.ReadWrite<CrewMoney>());
            if (q.IsEmpty) em.CreateEntity(typeof(CrewMoney));
            return q;
        }

        /// <summary>Creates the singleton when absent (bridge, WorldRules, systems that may run first).</summary>
        public static void EnsureSingleton(EntityManager em)
        {
            using var q = em.CreateEntityQuery(ComponentType.ReadOnly<CrewMoney>());
            if (q.IsEmpty) em.CreateEntity(typeof(CrewMoney));
        }

        // ── Reading ──────────────────────────────────────────────────────────

        /// <summary>Money held, or 0 when the singleton does not exist.</summary>
        public static double Balance(EntityQuery moneyQuery) =>
            moneyQuery.IsEmpty ? 0d : moneyQuery.GetSingleton<CrewMoney>().Money;

        /// <summary>True while the live world is the crew world.</summary>
        public static bool IsLive(EntityQuery moneyQuery) =>
            !moneyQuery.IsEmpty && moneyQuery.GetSingleton<CrewMoney>().Live != 0;

        /// <summary>The same through an EntityManager (a throwaway query; not for per-frame use).</summary>
        public static bool IsLive(EntityManager em)
        {
            using var q = em.CreateEntityQuery(ComponentType.ReadOnly<CrewMoney>());
            return !q.IsEmpty && q.GetSingleton<CrewMoney>().Live != 0;
        }

        // ── Core: earn and spend $ ───────────────────────────────────────────

        /// <summary>Adds sale proceeds to <c>Money</c> and <c>Lifetime</c>. Zero, negative or NaN amounts are refused.</summary>
        public static bool Earn(EntityQuery moneyQuery, double amount)
        {
            if (moneyQuery.IsEmpty || !(amount > 0d)) return false;
            var m = moneyQuery.GetSingleton<CrewMoney>();
            Earn(ref m, amount);
            moneyQuery.SetSingleton(m);
            return true;
        }

        public static void Earn(ref CrewMoney m, double amount)
        {
            m.Money += amount;
            m.Lifetime += amount;
        }

        /// <summary>
        /// C10b: adds to <c>Lifetime</c> only. The wages the crew was owed while the app was closed: Lifetime (the prestige input)
        /// counts what was earned, as online does, while <c>Money</c> got the net.
        /// </summary>
        public static bool CreditLifetime(EntityQuery moneyQuery, double amount)
        {
            if (moneyQuery.IsEmpty || !(amount > 0d)) return false;
            var m = moneyQuery.GetSingleton<CrewMoney>();
            m.Lifetime += amount;
            moneyQuery.SetSingleton(m);
            return true;
        }

        /// <summary>
        /// Spends exactly <paramref name="amount"/> $ if the player has it. False and no change when short, when the
        /// singleton is missing or when the amount is negative; spending 0 succeeds and changes nothing.
        /// </summary>
        public static bool TrySpend(EntityQuery moneyQuery, double amount)
        {
            if (amount < 0d || double.IsNaN(amount) || moneyQuery.IsEmpty) return false;
            var m = moneyQuery.GetSingleton<CrewMoney>();
            if (amount > 0d && m.Money < amount) return false;
            if (amount == 0d) return true;
            m.Money -= amount;
            m.Spent += amount;
            moneyQuery.SetSingleton(m);
            return true;
        }

        /// <summary>Charges as much of <paramref name="amount"/> as is held (never below 0) and returns what was charged.</summary>
        public static double SpendUpTo(EntityQuery moneyQuery, double amount)
        {
            if (amount <= 0d || double.IsNaN(amount) || moneyQuery.IsEmpty) return 0d;
            var m = moneyQuery.GetSingleton<CrewMoney>();
            double charged = Math.Min(amount, Math.Max(0d, m.Money));
            if (charged <= 0d) return 0d;
            m.Money -= charged;
            m.Spent += charged;
            moneyQuery.SetSingleton(m);
            return charged;
        }

        /// <summary>
        /// Gives money back (a demolish refund): adds <paramref name="refund"/> to <c>Money</c> and takes
        /// <paramref name="spentBack"/> (the whole price of the thing, default = the refund) off <c>Spent</c>. Never
        /// touches Lifetime, so selling by demolishing can't raise net worth. Zero or negative amounts do nothing.
        /// </summary>
        public static bool Refund(EntityQuery moneyQuery, double refund, double spentBack = -1d)
        {
            if (moneyQuery.IsEmpty || double.IsNaN(refund) || refund < 0d) return false;
            if (spentBack < 0d) spentBack = refund;
            if (refund == 0d && spentBack == 0d) return false;
            var m = moneyQuery.GetSingleton<CrewMoney>();
            m.Money += refund;
            m.Spent = Math.Max(0d, m.Spent - spentBack);
            moneyQuery.SetSingleton(m);
            return true;
        }

        // ── Prices in $ ──────────────────────────────────────────────────────

        /// <summary>A building's placement price in $: its <c>moneyCost</c> (the sim's table), else its entropy price converted.</summary>
        public static long PlacementMoney(BuildingSO so) =>
            so == null ? 0L : so.moneyCost > 0 ? so.moneyCost : ToMoney(so.entropyCost);

        /// <summary>An upgrade or field price in $ (entropy price / crew_money_scale).</summary>
        public static long UpgradeMoney(long costEntropy) => ToMoney(costEntropy);

        // ── Save ─────────────────────────────────────────────────────────────

        /// <summary>Loads the run's saved money into <paramref name="m"/> (an old save without the fields loads 0). Leaves <c>Live</c> alone.</summary>
        public static void ApplySave(CurrentRunData run, ref CrewMoney m)
        {
            m.Money    = run != null ? Math.Max(0d, run.money) : 0d;
            m.Lifetime = run != null ? Math.Max(0d, run.lifetimeMoney) : 0d;
            m.Spent    = run != null ? Math.Max(0d, run.moneySpent) : 0d;
            m.Seeded   = (byte)(run != null && run.crewSeeded ? 1 : 0);
            m.NetWorthPerDollar = PrestigeConv;
        }

        /// <summary>Writes the live money into the run's save fields (ECSLoadBridge.FlushToSave).</summary>
        public static void WriteSave(in CrewMoney m, CurrentRunData run)
        {
            if (run == null) return;
            run.money         = m.Money;
            run.lifetimeMoney = m.Lifetime;
            run.moneySpent    = m.Spent;
            run.crewSeeded    = m.Seeded != 0;
        }

        // ── Seed grant ───────────────────────────────────────────────────────

        /// <summary>
        /// Once per run, the first time the crew world is live: adds <paramref name="grant"/> $ to Money only (not
        /// Lifetime) and sets <c>Seeded</c>. Returns true when it was given.
        /// </summary>
        public static bool TrySeed(ref CrewMoney m, double grant)
        {
            if (m.Live == 0 || m.Seeded != 0 || grant <= 0d) return false;
            m.Money += grant;
            m.Seeded = 1;
            return true;
        }

        // ── Net worth ────────────────────────────────────────────────────────

        /// <summary>What lifetime money adds to net worth: <c>Lifetime x NetWorthPerDollar</c> (held and spent are not added again).</summary>
        public static double NetWorthValue(in CrewMoney m) =>
            NetWorthSystem.CrewValue(m.Lifetime, m.NetWorthPerDollar);

        // ── Choosing the currency ────────────────────────────────────────────

        /// <summary>
        /// The single spend path for anything that costs entropy in the other worlds. While the crew world is live (or
        /// <paramref name="forceMoney"/>) it charges money: <paramref name="moneyCost"/> $ when given (&gt;= 0), else
        /// <see cref="ToMoney(long)"/> of <paramref name="costEntropy"/>. Otherwise it charges entropy
        /// (<see cref="EntropyWallet.TrySpend"/> with <paramref name="listPriceEntropy"/>). All-or-nothing.
        /// </summary>
        public static bool Spend(EntityQuery progressQuery, EntityQuery moneyQuery, long costEntropy,
                                 long listPriceEntropy = 0, double moneyCost = -1d, bool forceMoney = false)
        {
            if (forceMoney || IsLive(moneyQuery))
                return TrySpend(moneyQuery, moneyCost >= 0d ? moneyCost : ToMoney(costEntropy));
            return EntropyWallet.TrySpend(progressQuery, costEntropy, listPriceEntropy);
        }

        /// <summary>As <see cref="Spend"/> but clamped to what is held, for charges made after the thing was granted. Returns the amount charged in the currency used.</summary>
        public static double ChargeUpTo(EntityQuery progressQuery, EntityQuery moneyQuery, long costEntropy,
                                        long listPriceEntropy = 0, double moneyCost = -1d, bool forceMoney = false)
        {
            if (forceMoney || IsLive(moneyQuery))
                return SpendUpTo(moneyQuery, moneyCost >= 0d ? moneyCost : ToMoney(costEntropy));
            return EntropyWallet.SpendUpTo(progressQuery, costEntropy, listPriceEntropy);
        }

        /// <summary>The balance in the currency <see cref="Spend"/> would use (for "can I afford it" checks and greyed buttons).</summary>
        public static double SpendableBalance(EntityQuery progressQuery, EntityQuery moneyQuery, bool forceMoney = false) =>
            forceMoney || IsLive(moneyQuery) ? Balance(moneyQuery) : EntropyWallet.Balance(progressQuery);
    }
}
