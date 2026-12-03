using System;
using System.Globalization;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Scheduled tester reset: which saves are due, and the warning's local time.</summary>
    public class TesterWipeTests
    {
        const string At = "2026-12-05T18:00:00Z";
        static readonly DateTime Before = new DateTime(2026, 12, 5, 17, 59, 0, DateTimeKind.Utc);
        static readonly DateTime After  = new DateTime(2026, 12, 5, 18, 1, 0, DateTimeKind.Utc);

        [Test] public void NotDueBeforeTheTime() => Assert.IsFalse(TesterWipe.IsDue(At, null, Before));
        [Test] public void OldSaveWithoutStampIsDue() => Assert.IsTrue(TesterWipe.IsDue(At, null, After));
        [Test] public void SaveCreatedBeforeIsDue() => Assert.IsTrue(TesterWipe.IsDue(At, "2026-12-04T00:00:00.0000000Z", After));
        [Test] public void SaveCreatedAfterIsKept() => Assert.IsFalse(TesterWipe.IsDue(At, "2026-12-05T18:00:30.0000000Z", After));
        [Test] public void NothingScheduledOrCancelled() => Assert.IsFalse(TesterWipe.IsDue("", null, After));
        [Test] public void UnreadableScheduleNeverWipes() => Assert.IsFalse(TesterWipe.IsDue("soon", null, After));

        [Test]
        public void EditorNeverWipes()
        {
            TesterWipe.AtUtcOverrideForTests = "2020-01-01T00:00:00Z";
            try { Assert.IsFalse(TesterWipe.IsDue(new SaveData())); }
            finally { TesterWipe.AtUtcOverrideForTests = null; }
        }

        [Test]
        public void MessageTimesShowInTheLocalZone()
        {
            var zone = TimeZoneInfo.CreateCustomTimeZone("t", TimeSpan.FromHours(-5), "t", "t");
            Assert.AreEqual("Resets at Sat, Dec 5, 1:00 PM (your time).",
                Broadcast.LocalizeTimes("Resets at [2026-12-05 18:00 UTC].", zone, CultureInfo.InvariantCulture));
            Assert.AreEqual("[note] [2026-99-05 18:00 UTC]",
                Broadcast.LocalizeTimes("[note] [2026-99-05 18:00 UTC]", zone, CultureInfo.InvariantCulture));
        }

        [Test]
        public void EmptiedLedger_HasNoBalance_AndNeverMigratesAgain()
        {
            var old = new CrystalLedger { balance = 500, loginIndex = 4 };
            old.orders.Add("order-1");
            var l = CrystalRules.Emptied(old, At);
            Assert.AreEqual(0, l.balance);
            Assert.IsTrue(l.migrated);
            Assert.AreEqual(-1, l.loginIndex);
            CollectionAssert.AreEqual(new[] { "order-1" }, l.orders);
            Assert.IsNull(CrystalRules.Emptied(null, At));
        }
    }
}
