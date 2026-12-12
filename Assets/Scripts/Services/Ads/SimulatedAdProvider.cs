using System;
using System.Threading.Tasks;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Ad provider for <c>ads.mode = simulated</c> (dev and QA builds only). Never touches an ad network: a "watch"
    /// opens a full-screen card (<see cref="SimulatedAdOverlayController"/>) that counts down like a real rewarded
    /// ad. Watched to the end = reward; closed early = none. AdService grants through its normal path, so caps,
    /// cooldowns, saving and telemetry behave as with a real ad.
    /// </summary>
    public class SimulatedAdProvider : IAdProvider
    {
        /// <summary>Shows the card. The UI sets this: (seconds, callback called with true when watched to the end).</summary>
        public static Action<int, Action<bool>> Presenter { get; set; }

        readonly int _seconds;

        public SimulatedAdProvider(int seconds) => _seconds = seconds;

        /// <summary>Only while there is a card to show it on, as a real ad is only ready once loaded.</summary>
        public bool IsRewardedReady => Presenter != null;

        public Task InitializeAsync()
        {
            GameLogger.Info($"[Ads] Simulated ads: a {_seconds}s countdown instead of real ads (ads.mode).");
            return Task.CompletedTask;
        }

        public void LoadRewarded() { }

        public void ShowRewarded(Action<bool> onClosed)
        {
            var presenter = Presenter;
            if (presenter == null)
            {
                GameLogger.Info("[Ads] Simulated ad: no card available, so no reward.");
                onClosed?.Invoke(false);
                return;
            }

            bool closed = false;
            presenter(_seconds, earned =>
            {
                if (closed) return;   // the callback fires exactly once
                closed = true;
                GameLogger.Info($"[Ads] Simulated ad closed, earned={earned}.");
                onClosed?.Invoke(earned);
            });
        }

        public void LaunchTestSuite() =>
            GameLogger.Info("[Ads] Test Suite is not available with simulated ads. Set ads.mode to real to use it.");
    }

    /// <summary>The countdown of a simulated ad. Pure, so tests cover it without a HUD.</summary>
    public sealed class SimulatedAdTimer
    {
        /// <summary>
        /// Most one tick can count. The first frame after the app returns from the background carries the whole
        /// absence as its delta; a real ad does not play on while the app is away, so neither does this.
        /// </summary>
        public const float MaxTick = 0.25f;

        float _left;

        public SimulatedAdTimer(int seconds)
        {
            Duration = Math.Max(1, seconds);
            _left = Duration;
        }

        public int  Duration { get; }
        public bool Paused   { get; set; }
        public bool Finished => _left <= 0f;

        /// <summary>Whole seconds left, rounded up: shows the full length first and 0 only when finished.</summary>
        public int SecondsLeft => (int)Math.Ceiling(_left);

        /// <summary>0 at the start, 1 when finished.</summary>
        public float Progress => 1f - _left / Duration;

        public void Tick(float deltaSeconds)
        {
            if (Paused || Finished || deltaSeconds <= 0f) return;
            _left = Math.Max(0f, _left - Math.Min(deltaSeconds, MaxTick));
        }
    }
}
