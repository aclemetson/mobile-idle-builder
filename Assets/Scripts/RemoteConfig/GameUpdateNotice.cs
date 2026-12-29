using System;
using System.Globalization;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Pure decision seam for the game-data update notice. Kept free of MonoBehaviour/UGS so the
    /// gate logic is unit-testable (see GameUpdateNoticeTests) the same way <see cref="MaintenanceGate"/>
    /// isolates its formatting. The remote stamp comes from <c>gamedata.updatedUtc</c>; the saved
    /// marker is <c>SaveData.lastSeenGameDataUtc</c>.
    /// </summary>
    public static class GameUpdateNotice
    {
        /// <summary>
        /// True only when <paramref name="remoteUpdatedUtc"/> is a valid UTC datetime AND it is newer
        /// than <paramref name="lastSeenUtc"/> (or the player has never acknowledged any stamp).
        /// Any blank/unparseable input fails closed (returns false) and never throws — a fetch failure
        /// stays silent. A <paramref name="newPlayer"/> (first run not finished) never sees it: they have no
        /// old numbers to compare with, and the card covered the Architect's first line (g10 playtest).
        /// </summary>
        public static bool ShouldShow(string remoteUpdatedUtc, string lastSeenUtc, bool newPlayer = false)
        {
            if (newPlayer)
                return false; // nothing changed for someone who has never played the old values
            if (!TryParseUtc(remoteUpdatedUtc, out var remote))
                return false; // no valid published stamp => nothing to announce

            if (!TryParseUtc(lastSeenUtc, out var seen))
                return true;  // never acknowledged anything => show on first valid stamp

            return remote > seen;
        }

        /// <summary>
        /// The notice is about a data pack (<c>gamedata.noticePack</c>, #766): true once that pack is the one running,
        /// so the card never tells a player about numbers they are not playing yet. A blank notice pack (an overrides
        /// change) is ready at once. A build the pack is not for never runs it, so it never shows that card.
        /// </summary>
        public static bool PackReady(string noticePackSha, string activePackSha)
        {
            if (string.IsNullOrWhiteSpace(noticePackSha)) return true;
            return !string.IsNullOrEmpty(activePackSha) &&
                   string.Equals(noticePackSha.Trim(), activePackSha, StringComparison.OrdinalIgnoreCase);
        }

        static bool TryParseUtc(string iso, out DateTime utc)
        {
            utc = default;
            if (string.IsNullOrWhiteSpace(iso))
                return false;

            return DateTime.TryParse(iso, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out utc);
        }
    }
}
