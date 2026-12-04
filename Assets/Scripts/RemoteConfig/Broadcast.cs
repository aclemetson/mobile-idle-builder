using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Dev broadcast message (#661): a free-form notice shown once when the app opens, driven by Remote Config
    /// (<c>broadcast.id</c> / <c>broadcast.title</c> / <c>broadcast.message</c>, optional <c>broadcast.untilUtc</c>
    /// and <c>broadcast.minVersion</c>). The dev-broadcast workflow writes them to the UGS development environment
    /// only, so production builds never see them.
    ///
    /// Each player keeps one marker, <c>SaveData.lastSeenBroadcastId</c>. Ids are UTC timestamps
    /// (<c>20261129T1530Z</c>) so they only increase: a message shows when its id sorts after the marker, and
    /// publishing a new one makes it unread for everyone. Unlike What's new, brand-new players see it too.
    /// Pure so the rules are unit-tested; HudChromeSubController.MaybeShowGameUpdateNotice wires it to the modal.
    /// </summary>
    public static class Broadcast
    {
        public static string DefaultTitle => Loc.Ui("Message from the developer");

        public static bool ShouldShow(string id, string message, string untilUtc, string minVersion,
                                      string appVersion, string lastSeenId, DateTime nowUtc)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(message)) return false;
            if (!IsNewer(id, lastSeenId)) return false;
            if (IsExpired(untilUtc, nowUtc)) return false;
            if (!string.IsNullOrWhiteSpace(minVersion) && AppUpdateCheck.TryParse(minVersion, out var min))
            {
                if (!AppUpdateCheck.TryParse(appVersion, out var installed) || installed < min) return false;
            }
            return true;
        }

        /// <summary>Ordinal compare: fixed-width UTC timestamps sort chronologically as strings.</summary>
        public static bool IsNewer(string id, string lastSeenId) =>
            string.IsNullOrWhiteSpace(lastSeenId) ||
            string.CompareOrdinal(id.Trim(), lastSeenId.Trim()) > 0;

        /// <summary>Blank or unparseable expiry => never expires.</summary>
        public static bool IsExpired(string untilUtc, DateTime nowUtc)
        {
            if (string.IsNullOrWhiteSpace(untilUtc)) return false;
            if (!DateTime.TryParse(untilUtc.Trim(), CultureInfo.InvariantCulture,
                                   DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var until))
                return false;
            return nowUtc >= until;
        }

        static readonly Regex UtcTime = new(@"\[(\d{4}-\d{2}-\d{2} \d{2}:\d{2}) UTC\]", RegexOptions.Compiled);

        /// <summary>
        /// Message text with every <c>[2026-12-05 18:00 UTC]</c> shown as the player's local time.
        /// Builds from before this show the bracketed UTC time as written.
        /// </summary>
        public static string LocalizeTimes(string message, TimeZoneInfo zone = null, CultureInfo culture = null) =>
            UtcTime.Replace(message ?? "", m =>
                DateTime.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture,
                                       DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc)
                    ? TimeZoneInfo.ConvertTimeFromUtc(utc, zone ?? TimeZoneInfo.Local)
                          .ToString(Loc.Ui("ddd, MMM d, h:mm tt"), culture ?? (Loc.Language == Loc.English ? CultureInfo.InvariantCulture : Loc.Culture))
                      + " " + Loc.Ui("(your time)")
                    : m.Value);

        public static string Title(string title) =>
            string.IsNullOrWhiteSpace(title) ? DefaultTitle : title.Trim();
    }
}
