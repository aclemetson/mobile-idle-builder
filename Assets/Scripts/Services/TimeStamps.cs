using System;
using System.Globalization;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Reads the ISO 8601 round-trip ("o") stamps the game stores. Always the invariant culture: with the device's
    /// culture, a region that uses another calendar can misread a stamp the game wrote itself (#971).
    /// Also compiled into the Cloud Code module (PveModule.csproj), so it uses no Unity types.
    /// </summary>
    public static class TimeStamps
    {
        /// <summary>False for null, empty or garbage. A stamp without a zone counts as UTC, as everything we store is.</summary>
        public static bool TryParseUtc(string iso, out DateTime utc)
        {
            utc = default;
            if (string.IsNullOrEmpty(iso)) return false;
            // RoundtripKind keeps the "Z" as DateTimeKind.Utc. It must not be combined with AdjustToUniversal (that
            // throws), so a stamp with an offset is converted afterwards.
            if (!DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t)) return false;
            utc = t.Kind == DateTimeKind.Local ? t.ToUniversalTime() : DateTime.SpecifyKind(t, DateTimeKind.Utc);
            return true;
        }
    }
}
