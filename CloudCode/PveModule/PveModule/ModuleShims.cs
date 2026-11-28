using System;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Server stand-ins for client types that shared files reference. PremiumShopCalculator (compiled in for
    /// CrystalRules.Price) reads GameClock only in its speed-boost helpers, which the module never calls.
    /// </summary>
    public static class GameClock
    {
        public static DateTime UtcNow => DateTime.UtcNow;
    }
}
