using System.Collections;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Resets a game that is being played when a scheduled <see cref="TesterWipe"/> comes due; closed games reset
    /// in SaveManager's startup reconcile. <see cref="MaintenanceWatcher"/>'s polling keeps the schedule fresh.
    /// Exists only in builds that act on the wipe.
    /// </summary>
    public class TesterWipeWatcher : SingletonMonoBehaviour<TesterWipeWatcher>
    {
        protected override bool PersistAcrossScenes => true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap()
        {
            if (!TesterWipe.Enabled || Instance != null) return;
            new GameObject(nameof(TesterWipeWatcher)).AddComponent<TesterWipeWatcher>();
        }

        protected override void Awake()
        {
            base.Awake();
            if (Instance == this) StartCoroutine(Loop());
        }

        IEnumerator Loop()
        {
            var tick = new WaitForSecondsRealtime(1f);
            while (true)
            {
                yield return tick;
                if (!CanReset() || !TesterWipe.IsDue(SaveManager.Instance.Current)) continue;

                // Ask once more first: the wipe may have been cancelled since the last poll.
                if (FeatureFlagService.Instance != null)
                {
                    var fetch = FeatureFlagService.Instance.FetchAsync();
                    yield return new WaitUntil(() => fetch.IsCompleted);
                }
                if (CanReset() && TesterWipe.IsDue(SaveManager.Instance.Current))
                    yield return SaveManager.Instance.WipeLiveGame();
            }
        }

        static bool CanReset()
        {
            var sm = SaveManager.Instance;
            return sm != null && sm.CloudReconcileDone && !sm.AwaitingSaveChoice && !PrestigeRunReset.ReloadPending
                   && ECSLoadBridge.Instance != null && ECSLoadBridge.Instance.SaveApplied;
        }
    }
}
