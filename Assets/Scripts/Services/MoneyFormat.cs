using System;

namespace MobileIdleBuilder
{
    /// <summary>The one formatter for crew-world money: a <c>$</c> prefix and the usual short number (<see cref="HudText.ShortNumber"/>).</summary>
    public static class MoneyFormat
    {
        public const string Symbol = "$";

        public static string Format(long dollars) => Symbol + HudText.ShortNumber(Math.Max(0L, dollars));

        public static string Format(double dollars) =>
            Format(double.IsNaN(dollars) ? 0L : (long)Math.Round(Math.Min(Math.Max(dollars, 0d), long.MaxValue / 2d)));

        /// <summary>A small amount with cents ("$27.84"), for a tap reward; from $1,000 up it is the usual short number.</summary>
        public static string Cents(double dollars)
        {
            if (double.IsNaN(dollars) || dollars < 0d) dollars = 0d;
            return dollars < 1000d
                ? Symbol + dollars.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                : Format(dollars);
        }
    }
}
