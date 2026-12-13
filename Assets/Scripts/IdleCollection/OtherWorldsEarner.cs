using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Pays a site the player is not in from its idle snapshot at the FULL rate, a slice of time at a time (2026-12-07,
    /// owner: worlds keep earning while the player is online in another world; only time with the app closed takes
    /// the idle collection cut). Pure: <see cref="OtherWorldsIncome"/> drives it once a second and applies the result.
    ///
    /// Slow chains (a Biology organism every few minutes) would never make a whole item in one second, so the parts of
    /// items and of entropy carry over between ticks, per site and chain. A snapshot rebuilt with the same chains keeps
    /// its carry; a changed layout loses at most one item per chain.
    /// </summary>
    public sealed class OtherWorldsEarner
    {
        readonly Dictionary<long, double> _carry = new();

        const int Chain = 0, LifeForm = 1, Entropy = 2;
        static long Key(int site, int kind, int index) => ((long)site << 32) | ((long)kind << 24) | (uint)(index & 0xFFFFFF);

        /// <summary>
        /// What site <paramref name="site"/>'s snapshot makes in <paramref name="seconds"/>: entropy paid at its sinks
        /// (and by escaping byproducts and surplus sales), whole items to the inventory, Demon deliveries and Biology's
        /// life forms. <paramref name="entropyMultiplier"/> scales the entropy before its parts carry over (Ad-Free's
        /// +20%), so a small income keeps its bonus. Never null.
        /// </summary>
        public IdleCollectionResult Tick(IdleCollectionSnapshot snap, int site, double seconds, double entropyMultiplier = 1d)
        {
            var result = new IdleCollectionResult { ElapsedSeconds = (float)seconds, CappedSeconds = (float)seconds };
            if (snap == null || seconds <= 0d) return result;

            double entropy = 0d;
            if (snap.chains != null)
                for (int i = 0; i < snap.chains.Count; i++)
                {
                    var chain = snap.chains[i];
                    if (chain == null || chain.itemsPerSecond <= 0f) continue;
                    double made = chain.itemsPerSecond * seconds;
                    long whole = Take(Key(site, Chain, i), made);
                    if (chain.endsAtEntropySink)
                    {
                        entropy += made * chain.baseSellValue;   // paid smoothly, not only on whole items
                        if (!chain.notDelivered && whole > 0)
                        {
                            result.DemonDelivered.TryGetValue(chain.itemId, out long d);
                            result.DemonDelivered[chain.itemId] = d + whole;
                        }
                    }
                    else if (whole > 0)
                    {
                        result.ItemsEarned.TryGetValue(chain.itemId, out int have);
                        result.ItemsEarned[chain.itemId] = have + (int)whole;
                    }
                }

            if (snap.lifeForms != null)
                for (int i = 0; i < snap.lifeForms.Count; i++)
                {
                    var form = snap.lifeForms[i];
                    if (form == null || form.itemsPerSecond <= 0f) continue;
                    long whole = Take(Key(site, LifeForm, i), form.itemsPerSecond * seconds);
                    if (whole <= 0) continue;
                    result.LifeFormsMade.TryGetValue(form.itemId, out long m);
                    result.LifeFormsMade[form.itemId] = m + whole;
                }

            result.EntropyEarned = Take(Key(site, Entropy, 0), entropy * entropyMultiplier);
            // The crew world's money (C9): a rate already net of payroll, paid smoothly (dollars are not whole items).
            if (snap.moneyPerSecond > 0d)
            {
                result.MoneyEarned = snap.moneyPerSecond * seconds;
                result.MoneyGross  = System.Math.Max(snap.crewGrossPerSecond, snap.moneyPerSecond) * seconds;   // C10b: lifetime counts the gross
            }
            return result;
        }

        /// <summary>Forgets every carried part (a prestige or a new save).</summary>
        public void Reset() => _carry.Clear();

        long Take(long key, double amount)
        {
            _carry.TryGetValue(key, out double carry);
            double total = carry + amount;
            long whole = (long)System.Math.Floor(total + 1e-6);   // ten 1.2s make 12, not 11.999...
            _carry[key] = System.Math.Max(0d, total - whole);
            return whole;
        }
    }
}
