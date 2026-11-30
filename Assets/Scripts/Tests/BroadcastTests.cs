using System;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// #661: the dev broadcast shows once per broadcast.id (ordered UTC timestamp), never when blank or expired,
    /// and only on a build at least as new as broadcast.minVersion. The notice queue shows notices in order.
    /// </summary>
    public class BroadcastTests
    {
        static readonly DateTime Now = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

        static bool Show(string id = "20261130T1000Z", string message = "Hello testers", string until = null,
                         string minVersion = null, string app = "0.6.200", string seen = null)
            => Broadcast.ShouldShow(id, message, until, minVersion, app, seen, Now);

        [Test] public void NewIdShows_ForNewPlayerToo() => Assert.IsTrue(Show(seen: null));
        [Test] public void NewerIdShows() => Assert.IsTrue(Show(seen: "20261129T1530Z"));
        [Test] public void SameIdHides() => Assert.IsFalse(Show(seen: "20261130T1000Z"));
        [Test] public void OlderIdHides() => Assert.IsFalse(Show(seen: "20261201T0000Z"));
        [Test] public void BlankIdHides() => Assert.IsFalse(Show(id: " "));
        [Test] public void BlankMessageHides() => Assert.IsFalse(Show(message: ""));
        [Test] public void ExpiredHides() => Assert.IsFalse(Show(until: "2026-11-30T11:00:00Z"));
        [Test] public void NotYetExpiredShows() => Assert.IsTrue(Show(until: "2026-11-30T13:00:00Z"));
        [Test] public void UnparseableExpiryIgnored() => Assert.IsTrue(Show(until: "soon"));
        [Test] public void OlderBuildHides() => Assert.IsFalse(Show(minVersion: "0.6.201"));
        [Test] public void SameOrNewerBuildShows() => Assert.IsTrue(Show(minVersion: "0.6.200"));
        [Test] public void BlankTitleUsesDefault() => Assert.AreEqual(Broadcast.DefaultTitle, Broadcast.Title(""));

        [Test]
        public void NoticeQueue_ShowsInOrder_AndRunsDismissCallbacks()
        {
            var q = new NoticeQueue();
            int dismissedA = 0, dismissedB = 0;
            Assert.IsTrue(q.Enqueue(new NoticeQueue.Notice("A", "a", false, () => dismissedA++)));
            Assert.IsFalse(q.Enqueue(new NoticeQueue.Notice("B", "b", true, () => dismissedB++)));
            Assert.AreEqual("A", q.Current.Value.Title);

            var next = q.Dismiss();
            Assert.AreEqual("B", next.Value.Title);
            Assert.AreEqual(1, dismissedA);
            Assert.AreEqual(0, dismissedB);

            Assert.IsNull(q.Dismiss());
            Assert.AreEqual(1, dismissedB);
            Assert.IsNull(q.Current);
            Assert.IsTrue(q.Enqueue(new NoticeQueue.Notice("C", "c", false, null)));   // empty queue displays at once
        }
    }
}
