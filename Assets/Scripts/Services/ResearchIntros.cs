using System.Collections.Generic;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Research intro dialogues (Physics lattice L6, 2026-12-05): a research with <see cref="ResearchSO.introDialogueId"/>
    /// plays that dialogue once per save, the first time it is researched, when no other dialogue is on screen and the
    /// tutorial is not running. Seen ids live in <see cref="SaveData.researchIntrosSeen"/> (survives prestige).
    /// A save from before the intros existed counts what it has already researched as seen (<see cref="Migrate"/>),
    /// so an old save is not handed a pile of intros for things it already knows.
    /// </summary>
    public static class ResearchIntros
    {
        public const int Version = 1;

        /// <summary>One-time start point: research already done when intros arrived needs no intro.</summary>
        public static void Migrate(SaveData save, IEnumerable<ResearchSO> research)
        {
            if (save == null || save.researchIntroVersion >= Version) return;
            save.researchIntroVersion = Version;
            save.researchIntrosSeen ??= new List<string>();
            if (research == null || save.unlockedResearch == null) return;
            foreach (var r in research)
                if (HasIntro(r) && save.unlockedResearch.Contains(r.id) && !save.researchIntrosSeen.Contains(r.id))
                    save.researchIntrosSeen.Add(r.id);
        }

        public static bool HasIntro(ResearchSO r) => r != null && !string.IsNullOrEmpty(r.introDialogueId);

        /// <summary>The first researched node whose intro has not played yet, or null.</summary>
        public static ResearchSO Next(SaveData save, IEnumerable<ResearchSO> research)
        {
            if (save?.unlockedResearch == null || research == null) return null;
            foreach (var r in research)
                if (HasIntro(r) && save.unlockedResearch.Contains(r.id) &&
                    (save.researchIntrosSeen == null || !save.researchIntrosSeen.Contains(r.id)))
                    return r;
            return null;
        }

        public static void MarkSeen(SaveData save, ResearchSO r)
        {
            if (save == null || r == null) return;
            save.researchIntrosSeen ??= new List<string>();
            if (!save.researchIntrosSeen.Contains(r.id)) save.researchIntrosSeen.Add(r.id);
        }
    }

    /// <summary>Plays <see cref="ResearchIntros"/> in the running game.</summary>
    public class ResearchIntroService : SingletonMonoBehaviour<ResearchIntroService>
    {
        protected override bool PersistAcrossScenes => true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Instance != null) return;
            new GameObject(nameof(ResearchIntroService)).AddComponent<ResearchIntroService>();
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

            var save = SaveManager.Instance?.Current;
            var bridge = ECSLoadBridge.Instance;
            if (save == null || bridge == null || !bridge.IsLoaded || !bridge.SaveApplied) return;
            var all = ResearchService.Instance?.AllResearch;
            if (all == null) return;

            ResearchIntros.Migrate(save, all);
            var next = ResearchIntros.Next(save, all);
            if (next == null || TutorialRunning()) return;

            _dialogue ??= FindAnyObjectByType<DialogueController>();
            if (_dialogue == null || _dialogue.IsPlaying) return;
            _db ??= Resources.Load<DialogueDatabaseSO>("DialogueDatabase");
            var dialogue = _db != null ? _db.Get(next.introDialogueId) : null;

            ResearchIntros.MarkSeen(save, next);   // also when the dialogue is missing, so a bad id never loops
            SaveManager.Instance.SaveLocal();
            if (dialogue == null)
            {
                GameLogger.Warning($"[ResearchIntros] {next.id}: dialogue '{next.introDialogueId}' not found.");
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
