using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>Plays the <see cref="CrewHints"/> in the running game: polls the crew world once a second and shows the next due hint's dialogue.</summary>
    public class CrewHintService : SingletonMonoBehaviour<CrewHintService>
    {
        protected override bool PersistAcrossScenes => true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Instance != null) return;
            new GameObject(nameof(CrewHintService)).AddComponent<CrewHintService>();
        }

        const float CheckInterval = 1f;
        float _timer;
        DialogueController _dialogue;
        DialogueDatabaseSO _db;
        EntityQuery _tutorialQuery;
        bool _queryReady;

        void Update()
        {
            _timer -= Time.unscaledDeltaTime;
            if (_timer > 0f) return;
            _timer = CheckInterval;

            var crew = CrewService.Instance;
            var save = SaveManager.Instance?.Current;
            var bridge = ECSLoadBridge.Instance;
            if (crew == null || save == null || bridge == null || !bridge.IsLoaded || !bridge.SaveApplied) return;
            if (CrewHints.AllSeen(save)) return;   // C10c: nothing left to show, so no scans of the live world every second
            bool live = crew.IsLive;
            if (!live || TutorialRunning()) return;

            string next = CrewHints.Next(save, crew.HintSignals(), tutorialRunning: false, crewLive: true);
            if (next == null) return;

            _dialogue ??= FindAnyObjectByType<DialogueController>();
            if (_dialogue == null || _dialogue.IsPlaying) return;
            _db ??= Resources.Load<DialogueDatabaseSO>("DialogueDatabase");
            var dialogue = _db != null ? _db.Get(next) : null;

            CrewHints.MarkSeen(save, next);   // also when the dialogue is missing, so a bad id never loops
            SaveManager.Instance.SaveLocal();
            if (dialogue == null)
            {
                GameLogger.Warning($"[CrewHints] dialogue '{next}' not found.");
                return;
            }
            _dialogue.PlayDialogue(dialogue);
        }

        bool TutorialRunning()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return true;
            if (!_queryReady)
            {
                _tutorialQuery = world.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<TutorialStateData>());
                _queryReady = true;
            }
            return !_tutorialQuery.IsEmpty && _tutorialQuery.GetSingleton<TutorialStateData>().IsActive;
        }
    }
}
