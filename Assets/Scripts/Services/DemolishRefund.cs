using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// How much entropy removing a building gives back: a fraction of what was spent on it (its
    /// placement plus every speed, storage and input upgrade bought), starting at
    /// <see cref="BaseFraction"/> and raised to 100% by the Salvage Protocols prestige upgrade.
    /// Pure, so the rules are unit-tested; DeconstructController applies them.
    /// </summary>
    public static class DemolishRefund
    {
        public const float BaseFraction = 0.5f;

        /// <summary>Refund fraction for a purchased <see cref="UpgradeEffectType.DemolishRefund"/> bonus, capped at 100%.</summary>
        public static float Fraction(float bonus) => Mathf.Clamp01(BaseFraction + Mathf.Max(0f, bonus));

        /// <summary>
        /// Entropy spent on a building at these levels. Placement is charged with the prestige
        /// cost reduction (as HUDController.OnBuildingPlaced does); upgrades at their listed price.
        /// Levels at or below 1 are the base level and cost nothing.
        /// </summary>
        public static long EntropySpent(BuildingSO so, int speedLevel, int storageLevel, int inputLevel,
                                        float costReduction)
        {
            if (so == null) return 0;
            long spent = EntropyWallet.ReducedCost(so.entropyCost, costReduction);

            if (so.upgradeLevels != null)
                foreach (var u in so.upgradeLevels)
                    if (u.level > 1 && u.level <= speedLevel) spent += u.costBaseCurrency;
            if (so.storageUpgradeLevels != null)
                foreach (var u in so.storageUpgradeLevels)
                    if (u.level > 1 && u.level <= storageLevel) spent += u.costBaseCurrency;
            if (so.inputUpgradeLevels != null)
                foreach (var u in so.inputUpgradeLevels)
                    if (u.level > 1 && u.level <= inputLevel) spent += u.costBaseCurrency;
            return spent;
        }

        /// <summary>
        /// $ spent on a building in the crew world (C2b): its money placement price with the prestige cost reduction, plus
        /// every upgrade bought, each converted from its entropy price (cost / crew_money_scale).
        /// </summary>
        public static long MoneySpent(BuildingSO so, int speedLevel, int storageLevel, int inputLevel, float costReduction)
        {
            if (so == null) return 0;
            long spent = EntropyWallet.ReducedCost(MoneyWallet.PlacementMoney(so), costReduction);
            if (so.upgradeLevels != null)
                foreach (var u in so.upgradeLevels)
                    if (u.level > 1 && u.level <= speedLevel) spent += MoneyWallet.UpgradeMoney(u.costBaseCurrency);
            if (so.storageUpgradeLevels != null)
                foreach (var u in so.storageUpgradeLevels)
                    if (u.level > 1 && u.level <= storageLevel) spent += MoneyWallet.UpgradeMoney(u.costBaseCurrency);
            if (so.inputUpgradeLevels != null)
                foreach (var u in so.inputUpgradeLevels)
                    if (u.level > 1 && u.level <= inputLevel) spent += MoneyWallet.UpgradeMoney(u.costBaseCurrency);
            return spent;
        }

        /// <summary>
        /// What the prestige cost reduction took off this building's placement price: the part of its
        /// list-price value that <c>TotalEntropyDiscounted</c> holds and that removing it takes back out.
        /// </summary>
        public static long PlacementDiscount(BuildingSO so, float costReduction) =>
            so == null ? 0 : EntropyWallet.Discount(EntropyWallet.ReducedCost(so.entropyCost, costReduction), so.entropyCost);

        /// <summary>The refund for <paramref name="spent"/> at <paramref name="fraction"/>, rounded down.</summary>
        public static long Amount(long spent, float fraction) =>
            spent <= 0 ? 0 : (long)System.Math.Floor(spent * (double)Mathf.Clamp01(fraction));

        /// <summary>
        /// True when the building is the grid's only Maxwell's Demon: removing it would leave no way
        /// to earn entropy, so it is protected.
        /// </summary>
        public static bool IsProtected(bool isEntropySink, int entropySinkCount) =>
            isEntropySink && entropySinkCount <= 1;
    }
}
