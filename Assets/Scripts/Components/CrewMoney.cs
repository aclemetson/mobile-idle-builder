using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The crew world's money ($, C2b). A singleton beside <see cref="PlayerProgressData"/>; run-scoped like
    /// entropy (saved in <c>CurrentRunData</c>, reset by prestige). Read and written through
    /// <see cref="MoneyWallet"/>, never by hand. Created on demand by <see cref="MoneyWallet.EnsureSingleton"/>.
    /// </summary>
    public struct CrewMoney : IComponentData
    {
        public double Money;     // $ held
        public double Lifetime;  // $ earned this run (the prestige input; the seed grant is not counted)
        public double Spent;     // $ spent this run
        public byte   Live;      // 1 while the live world is the crew world (WorldRules.Apply)
        public byte   Seeded;    // 1 once this run's seed grant was given
        /// <summary>Net worth (entropy) per $ of lifetime money (game_config crew_prestige_conv); 0 = the default.</summary>
        public float  NetWorthPerDollar;
    }
}
