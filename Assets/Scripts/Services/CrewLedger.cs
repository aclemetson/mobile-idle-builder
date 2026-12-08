using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The crew world's net income (C2d), as pure code: money earned in each payday window against the payroll paid at its
    /// end, averaged over the last <see cref="Windows"/> paydays and shown per minute. Run-scoped and in memory only (it
    /// starts again on load and on prestige). <see cref="CrewService"/> feeds it the lifetime money each frame and closes a
    /// window at every payday.
    /// </summary>
    public sealed class CrewLedger
    {
        public const int Windows = 5;

        readonly List<double> _net = new();   // earned - paid, one per closed payday, oldest first
        double _earned;                        // earned since the last payday
        double _lastLifetime = -1d;            // -1 = no baseline yet

        /// <summary>Paydays recorded so far (at most <see cref="Windows"/> are kept).</summary>
        public int Paydays => _net.Count;

        /// <summary>Money earned since the last payday.</summary>
        public double EarnedThisWindow => _earned;

        /// <summary>Starts again (a new run, a load).</summary>
        public void Reset()
        {
            _net.Clear();
            _earned = 0d;
            _lastLifetime = -1d;
        }

        /// <summary>Takes the lifetime money now: a rise since the last call is money earned in this window. The first call only sets the baseline.</summary>
        public void Observe(double lifetime)
        {
            if (_lastLifetime >= 0d && lifetime > _lastLifetime) _earned += lifetime - _lastLifetime;
            _lastLifetime = lifetime;
        }

        /// <summary>Closes the window: records <c>earned - payrollPaid</c> and starts the next one.</summary>
        public void ClosePayday(double payrollPaid)
        {
            _net.Add(_earned - payrollPaid);
            _earned = 0d;
            while (_net.Count > Windows) _net.RemoveAt(0);
        }

        /// <summary>The average net (earned - payroll) of the recorded paydays, per minute. 0 before the first payday.</summary>
        public double NetPerMinute(float paydaySeconds)
        {
            if (_net.Count == 0 || paydaySeconds <= 0f) return 0d;
            double sum = 0d;
            foreach (var n in _net) sum += n;
            return sum / (_net.Count * (double)paydaySeconds) * 60d;
        }
    }
}
