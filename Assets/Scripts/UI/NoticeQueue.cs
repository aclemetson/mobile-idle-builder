using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// FIFO of one-shot notices for <see cref="GameUpdateNoticeSubController"/> (#661), so What's new, the
    /// game-data notice and a dev broadcast on the same launch show one after another instead of overwriting.
    /// Pure (no UI) so the ordering is unit-tested.
    /// </summary>
    public class NoticeQueue
    {
        public readonly struct Notice
        {
            public readonly string Title;
            public readonly string Message;
            public readonly bool   LeftAligned;
            public readonly Action OnDismiss;

            public Notice(string title, string message, bool leftAligned, Action onDismiss)
            {
                Title = title; Message = message; LeftAligned = leftAligned; OnDismiss = onDismiss;
            }
        }

        readonly Queue<Notice> _pending = new Queue<Notice>();
        Notice? _current;

        public Notice? Current => _current;
        public int PendingCount => _pending.Count;

        /// <summary>Queues a notice. Returns true when it became current (the caller should display it).</summary>
        public bool Enqueue(Notice notice)
        {
            if (_current.HasValue) { _pending.Enqueue(notice); return false; }
            _current = notice;
            return true;
        }

        /// <summary>
        /// Dismisses the current notice (running its OnDismiss) and returns the next one to display, or null
        /// when the queue is empty.
        /// </summary>
        public Notice? Dismiss()
        {
            var done = _current;
            _current = _pending.Count > 0 ? _pending.Dequeue() : (Notice?)null;
            done?.OnDismiss?.Invoke();
            return _current;
        }
    }
}
