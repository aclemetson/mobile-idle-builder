using System;
using System.Globalization;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Sounds for changes that have many sources, read from the save instead of hooked at each one: crystals
    /// arriving (achievement claims, daily rewards, tournaments, the Cyclotron, purchases) and a timed boost
    /// running out (speed burst, ad idle boost, Cyclotron boost). Lives on <see cref="SfxService"/>'s GameObject.
    /// A new save (load, cloud swap, prestige reload) only resets the baseline: nothing plays for it.
    /// </summary>
    public class SfxWatchers : MonoBehaviour
    {
        const float CheckEvery = 0.5f;

        SaveData _save;
        long     _crystals;
        bool     _boosted;
        float    _next;

        void Update()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + CheckEvery;

            var bridge = ECSLoadBridge.Instance;
            var save   = bridge != null && bridge.IsLoaded ? SaveManager.Instance?.Current : null;
            if (save == null) { _save = null; return; }

            bool boosted = AnyBoost(save, GameClock.UtcNow);
            if (!ReferenceEquals(save, _save))
            {
                _save = save; _crystals = save.paidCurrency; _boosted = boosted;
                return;
            }

            if (save.paidCurrency > _crystals) Sfx.Play(SfxId.Crystals);
            _crystals = save.paidCurrency;

            if (BoostEnded(_boosted, boosted)) Sfx.Play(SfxId.AdBoostOff);
            _boosted = boosted;
        }

        /// <summary>True on the check where the last running boost has just run out. Pure.</summary>
        internal static bool BoostEnded(bool before, bool now) => before && !now;

        /// <summary>True while any timed boost runs. Pure over the save.</summary>
        internal static bool AnyBoost(SaveData save, DateTime nowUtc) =>
            Running(save.speedBoostExpiryUtc, nowUtc) || Running(save.adsIdleBoostExpiryUtc, nowUtc)
            || Running(save.cyclotronBoostExpiryUtc, nowUtc);

        static bool Running(string expiryUtc, DateTime nowUtc) =>
            !string.IsNullOrEmpty(expiryUtc)
            && DateTime.TryParse(expiryUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var end)
            && end.ToUniversalTime() > nowUtc;
    }
}
