using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The small card an empty crew slot's Assign button opens (owner 2026-12-10): every worker of the building's role
    /// that is not already on it, each with what it does now ("Idle", "Metal Harvester 2"). Tapping one posts it to the
    /// building, moving it off any other post. Idle workers come first.
    ///
    /// HUDController calls <see cref="Init"/> with the HUD root; it is a centred modal like <see cref="ConfirmPrompt"/>
    /// and shares its back-button layer.
    /// </summary>
    public static class CrewAssignPicker
    {
        static VisualElement s_root;
        static Label         s_title;
        static Label         s_empty;
        static ScrollView    s_list;
        static Button        s_cancel;
        static Action        s_onAssigned;
        static readonly object s_modalOwner = new();

        public static bool IsOpen { get; private set; }

        public static void Init(VisualElement hudRoot)
        {
            s_root = hudRoot?.Q("crew-picker");
            if (s_root == null) return;
            s_title  = s_root.Q<Label>("crew-picker__title");
            s_empty  = s_root.Q<Label>("crew-picker__empty");
            s_list   = s_root.Q<ScrollView>("crew-picker__list");
            s_cancel = s_root.Q<Button>("crew-picker__cancel");
            if (s_cancel != null) s_cancel.clicked += Close;
            s_root.Q("crew-picker__backdrop")?.RegisterCallback<ClickEvent>(_ => Close());
            Close();
        }

        /// <summary>
        /// The workers that can fill a slot on <paramref name="posKey"/>: its role, not already posted there. Idle ones
        /// first, then the highest level, then the oldest.
        /// </summary>
        internal static List<CrewWorkerSaveData> Candidates(IReadOnlyList<CrewWorkerSaveData> roster, string role, int posKey)
        {
            var list = new List<CrewWorkerSaveData>();
            if (roster == null || string.IsNullOrEmpty(role)) return list;
            foreach (var w in roster)
                if (w != null && w.role == role && w.postPosKey != posKey) list.Add(w);
            list.Sort((a, b) =>
            {
                bool ai = a.postPosKey < 0, bi = b.postPosKey < 0;
                if (ai != bi) return ai ? -1 : 1;
                if (a.level != b.level) return b.level.CompareTo(a.level);
                return a.id.CompareTo(b.id);
            });
            return list;
        }

        /// <summary>Opens the picker for a slot on the building at <paramref name="posKey"/> that needs <paramref name="role"/>.</summary>
        public static void Show(string role, int posKey, Action onAssigned)
        {
            var crew = CrewService.Instance;
            if (s_root == null || crew == null || string.IsNullOrEmpty(role)) return;
            s_onAssigned = onAssigned;
            if (s_title != null) s_title.text = Loc.Ui("Assign a {0}", CrewText.RoleName(role).ToLowerInvariant());

            s_list?.Clear();
            var candidates = Candidates(crew.Roster, role, posKey);
            HUDController.SetElementVisible(s_empty, candidates.Count == 0);
            if (s_empty != null) s_empty.text = Loc.Ui("No one to assign. Hire one from this slot.");
            foreach (var w in candidates)
            {
                var row = new Button();
                row.AddToClassList("crew-picker__row");
                var name = new Label(CrewText.RoleName(w.role) + " " + CrewText.LevelText(w.level));
                name.AddToClassList("crew-picker__name");
                string where = w.postPosKey >= 0 ? crew.NumberedNameAt(w.postPosKey) : null;
                var status = new Label(CrewText.WorkStatus(where, w.postPosKey, w.striking));
                status.AddToClassList("crew-picker__status");
                if (w.postPosKey < 0) status.AddToClassList("crew-picker__status--idle");
                row.Add(name);
                row.Add(status);
                s_list?.Add(row);
                int id = w.id;
                ListTapRouter.Register(s_list, row, () => Pick(id, posKey));
            }

            IsOpen = true;
            HUDController.SetElementVisible(s_root, true);
            UIInputBlocker.SetModal(s_modalOwner, true);
        }

        static void Pick(int id, int posKey)
        {
            var crew = CrewService.Instance;
            var done = s_onAssigned;
            Close();
            if (crew == null) return;
            var r = crew.Assign(id, posKey);
            if (r != CrewResult.Ok) InventoryPopupController.NotifyWarning(CrewText.Reason(r));
            else SaveManager.Instance?.SaveLocal();
            done?.Invoke();
        }

        public static void Close()
        {
            IsOpen = false;
            s_onAssigned = null;
            if (s_root == null) return;
            s_list?.Clear();
            HUDController.SetElementVisible(s_root, false);
            UIInputBlocker.SetModal(s_modalOwner, false);
        }
    }
}
