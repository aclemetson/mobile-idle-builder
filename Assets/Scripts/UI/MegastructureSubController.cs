using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Populates and manages the Megastructure panel (Dyson Sphere endgame project).
    /// Sits as a component alongside HUDController on the same GameObject.
    ///
    /// Shows the current stage's bill of materials with per-item progress + contribute buttons, the
    /// already-completed stages and their active rewards, and a "complete" state once all stages are done.
    /// All state and mutation goes through <see cref="MegastructureService"/>.
    /// </summary>
    [RequireComponent(typeof(HUDController))]
    public class MegastructureSubController : MonoBehaviour
    {
        private VisualElement _panel;
        private Label         _progressLabel;
        private ScrollView    _list;
        private HUDController _hud;
        private bool          _subscribed;

        public void Init(VisualElement root, HUDController hud)
        {
            _hud           = hud;
            _panel         = root.Q("megastructure-panel");
            _progressLabel = root.Q<Label>("megastructure-progress");
            _list          = root.Q<ScrollView>("megastructure-list");
        }

        void OnDisable()
        {
            if (_subscribed && MegastructureService.Instance != null)
                MegastructureService.Instance.OnChanged -= Refresh;
            _subscribed = false;
        }

        /// <summary>Rebuilds the panel contents with current state.</summary>
        public void Refresh()
        {
            if (_list == null) return;
            _list.Clear();

            var svc = MegastructureService.Instance;
            if (svc == null || svc.Data == null)
            {
                if (_progressLabel != null) _progressLabel.text = Loc.Ui("Unavailable");
                _list.Add(new Label(Loc.Ui("Megastructure data not available.")));
                return;
            }

            // Subscribe lazily so the panel live-refreshes while open (e.g. items finish crafting onto belts).
            if (!_subscribed) { svc.OnChanged += Refresh; _subscribed = true; }

            int total = svc.Data.stages?.Length ?? 0;
            if (_progressLabel != null)
                _progressLabel.text = Loc.Ui("Stage {0} / {1}", Mathf.Min(svc.CompletedStages, total), total);

            // Completed stages first (read-only summary of granted rewards).
            for (int i = 0; i < svc.CompletedStages && i < total; i++)
            {
                var done = svc.Data.stages[i];
                var row = new VisualElement();
                row.AddToClassList("upgrade-row");
                row.AddToClassList("upgrade-row--maxed");

                var header = new Label(done.DisplayName);
                header.AddToClassList("upgrade-row-name");
                row.Add(GlyphIcon.TitleRow(GlyphIcon.Kind.Check, header));

                var reward = new Label(RewardText(done));
                reward.AddToClassList("upgrade-row-desc");
                row.Add(reward);

                _list.Add(row);
            }

            var stage = svc.CurrentStage;
            if (stage == null)
            {
                var complete = new Label(Loc.Ui("The Dyson Sphere is complete. All stage rewards are active."));
                complete.AddToClassList("recipe-name");
                complete.style.whiteSpace = WhiteSpace.Normal; // wrap so the full sentence fits the panel
                _list.Add(complete);
            }
            else BuildCurrentStage(svc, stage);

            BuildAscension(svc);
        }

        // ── Ascension and Expansion (Item Timeline phase 4, AscensionRules) ──────────────────────
        float _confirmUntil;

        private void BuildAscension(MegastructureService svc)
        {
            var save = SaveManager.Instance?.Current;
            if (save == null) return;
            var container = new VisualElement();
            container.AddToClassList("upgrade-row");

            var title = new Label(Loc.Ui("Ascension"));
            title.AddToClassList("upgrade-row-name");
            container.Add(title);

            int level = save.megastructureExpansion;
            var info = new Label(Loc.Ui("Megastructure material: {0:N0}   " +
                                 "Expansion level {1} (+{2}% output)   " +
                                 "Ascensions: {3}", save.megastructureMaterial, level, Mathf.RoundToInt(AscensionRules.ExpansionBonus(level) * 100f), save.ascensionCount));
            info.AddToClassList("upgrade-row-desc");
            info.style.whiteSpace = WhiteSpace.Normal;
            container.Add(info);

            var footer = new VisualElement();
            footer.AddToClassList("upgrade-row-footer");
            footer.style.flexWrap = Wrap.Wrap;   // two long buttons

            long cost = AscensionRules.ExpansionCost(level);
            var expand = new Button { text = Loc.Ui("Expand ({0:N0} material)", cost) };
            expand.AddToClassList("craft-btn");
            expand.SetEnabled(save.megastructureMaterial >= cost);
            expand.clicked += () => { svc.BuyExpansion(); Refresh(); };
            footer.Add(expand);

            var db = Resources.Load<ResearchDatabaseSO>("ResearchDatabase");
            var ids = new System.Collections.Generic.List<string>();
            if (db?.allResearch != null) foreach (var r in db.allResearch) if (r != null) ids.Add(r.id);
            bool ready = AscensionRules.IsAvailable(save, ids);
            bool confirming = Time.unscaledTime < _confirmUntil;
            var ascend = new Button
            {
                text = !ready ? Loc.Ui("Ascend (unlock every research first)")
                     : confirming ? Loc.Ui("Tap again: Ascend for {0:N0} material", AscensionRules.MaterialFor(save.ascensionCount))
                     : Loc.Ui("Ascend (+{0:N0} material)", AscensionRules.MaterialFor(save.ascensionCount))
            };
            ascend.AddToClassList("craft-btn");
            ascend.SetEnabled(ready);
            ascend.clicked += () =>
            {
                if (Time.unscaledTime < _confirmUntil) { _confirmUntil = 0f; _hud?.RequestAscension(); return; }
                _confirmUntil = Time.unscaledTime + 4f;   // a second tap within 4 s confirms
                Refresh();
            };
            footer.Add(ascend);
            container.Add(footer);

            var note = new Label(Loc.Ui("Ascending resets everything but the prestige shop and the megastructure: " +
                                 "the worlds lock again and the Higgs Bosons you hold are spent."));
            note.AddToClassList("upgrade-row-desc");
            note.style.whiteSpace = WhiteSpace.Normal;
            container.Add(note);
            _list.Add(container);
        }

        private void BuildCurrentStage(MegastructureService svc, MegastructureStage stage)
        {
            var container = new VisualElement();
            container.AddToClassList("upgrade-row");

            var title = new Label(stage.DisplayName);
            title.AddToClassList("upgrade-row-name");
            container.Add(title);

            var reward = new Label(Loc.Ui("Reward: {0}", RewardText(stage)));
            reward.AddToClassList("upgrade-row-desc");
            container.Add(reward);

            // C11d: in the crew world nothing is contributed from an inventory: the crew hauls the parts to the megastructure site and builds the stage.
            var crew = CrewService.Instance;
            if (crew != null && crew.IsLive)
            {
                BuildCrewStage(container, crew);
                _list.Add(container);
                return;
            }

            int items = stage.costItems?.Length ?? 0;
            for (int i = 0; i < items; i++)
            {
                var item = stage.costItems[i];
                if (item == null) continue;
                int need        = (i < stage.costQuantities.Length) ? stage.costQuantities[i] : 0;
                int contributed = svc.GetContributed(item.itemId);
                int have        = svc.InventoryCount(item.itemId);
                int remaining   = Mathf.Max(0, need - contributed);

                var itemRow = new VisualElement();
                itemRow.AddToClassList("megastructure-item-row");

                var nameLabel = new Label(Loc.Ui("{0}  {1} / {2}  (have {3})", item.DisplayName, contributed, need, have));
                nameLabel.AddToClassList("upgrade-row-desc");
                itemRow.Add(nameLabel);

                // Progress bar (C#-built, same classes as the achievement progress bars).
                var bar = new VisualElement();
                bar.AddToClassList("ach-progress-bar");
                var fill = new VisualElement();
                fill.AddToClassList("ach-progress-fill");
                float ratio = need > 0 ? Mathf.Clamp01((float)contributed / need) : 1f;
                fill.style.width = new StyleLength(new Length(ratio * 100f, LengthUnit.Percent));
                bar.Add(fill);
                itemRow.Add(bar);

                if (remaining > 0)
                {
                    var btnRow = new VisualElement();
                    btnRow.AddToClassList("upgrade-row-footer");

                    int capturedId = item.itemId;

                    var oneBtn = new Button { text = Loc.Ui("Contribute 1") };
                    oneBtn.AddToClassList("craft-btn");
                    oneBtn.SetEnabled(have >= 1);
                    oneBtn.clicked += () => Contribute(capturedId, 1);
                    btnRow.Add(oneBtn);

                    var allBtn = new Button { text = Loc.Ui("Contribute all") };
                    allBtn.AddToClassList("craft-btn");
                    allBtn.SetEnabled(have >= 1);
                    allBtn.clicked += () => ContributeAll(capturedId);
                    btnRow.Add(allBtn);

                    itemRow.Add(btnRow);
                }

                container.Add(itemRow);
            }

            _list.Add(container);
        }

        // The crew world's stage: each part on site against what it needs, the stage's build progress and the hauling line.
        private void BuildCrewStage(VisualElement container, CrewService crew)
        {
            var hint = new Label(CrewText.MegaHauled);
            hint.AddToClassList("upgrade-row-desc");
            hint.style.whiteSpace = WhiteSpace.Normal;
            container.Add(hint);

            if (!crew.TryGetMegasite(out var m)) return;
            foreach (var part in m.Parts)
            {
                var itemRow = new VisualElement();
                itemRow.AddToClassList("megastructure-item-row");
                var nameLabel = new Label(CrewText.MegaPartText(part.Name, part.Held, part.Need));
                nameLabel.AddToClassList("upgrade-row-desc");
                itemRow.Add(nameLabel);
                itemRow.Add(ProgressBar(part.Need > 0 ? Mathf.Clamp01((float)part.Held / part.Need) : 1f));
                container.Add(itemRow);
            }

            var work = new VisualElement();
            work.AddToClassList("megastructure-item-row");
            string line = !m.SiteBuilt ? CrewText.MegaNeedsSite : m.Ready ? CrewText.MegaWorkText(m.Percent) : CrewText.MegaWaitingForParts;
            var workLabel = new Label(line);
            workLabel.AddToClassList("upgrade-row-desc");
            workLabel.style.whiteSpace = WhiteSpace.Normal;
            work.Add(workLabel);
            if (m.Ready) work.Add(ProgressBar(CrewMegasite.Fraction(crew.Config, m.WorkLeft)));
            container.Add(work);
        }

        private static VisualElement ProgressBar(float ratio)
        {
            var bar = new VisualElement();
            bar.AddToClassList("ach-progress-bar");
            var fill = new VisualElement();
            fill.AddToClassList("ach-progress-fill");
            fill.style.width = new StyleLength(new Length(Mathf.Clamp01(ratio) * 100f, LengthUnit.Percent));
            bar.Add(fill);
            return bar;
        }

        // The crew's hauling and building change the panel without MegastructureService firing: refresh it now and then while it is open.
        float  _nextLive;
        string _liveShown;

        void Update()
        {
            if (_panel == null || _list == null || Time.unscaledTime < _nextLive) return;
            _nextLive = Time.unscaledTime + 1.5f;
            var crew = CrewService.Instance;
            if (crew == null || !crew.IsLive || _panel.resolvedStyle.display == DisplayStyle.None || !_panel.visible) return;
            string key = LiveKey(crew);
            if (key == _liveShown) return;   // a rebuild under a finger would drop the tap
            _liveShown = key;
            var offset = _list.scrollOffset;
            Refresh();
            _list.scrollOffset = offset;
        }

        // What the panel shows in the crew world, as text: the parts on site, the stage's work and the Ascension block.
        private string LiveKey(CrewService crew)
        {
            var sb   = new StringBuilder(Loc.Language);
            var save = SaveManager.Instance?.Current;
            if (save != null)
                sb.Append('|').Append(save.megastructureMaterial).Append('|').Append(save.megastructureExpansion).Append('|').Append(save.ascensionCount)
                  .Append('|').Append(save.unlockedResearch?.Count ?? 0);
            sb.Append('|').Append(MegastructureService.Instance?.CompletedStages ?? -1).Append('|').Append(Time.unscaledTime < _confirmUntil ? 'c' : '-');
            if (!crew.TryGetMegasite(out var m)) return sb.ToString();
            foreach (var part in m.Parts) sb.Append('|').Append(part.Held).Append('/').Append(part.Need);
            return sb.Append('|').Append(m.SiteBuilt).Append(m.Ready).Append(m.Percent).ToString();
        }

        private void Contribute(int itemId, int qty)
        {
            MegastructureService.Instance?.Contribute(itemId, qty);
            Refresh(); // OnChanged also fires, but refresh immediately for responsiveness
        }

        private void ContributeAll(int itemId)
        {
            MegastructureService.Instance?.ContributeAll(itemId);
            Refresh();
        }

        private static string RewardText(MegastructureStage stage)
        {
            int pct = Mathf.RoundToInt(stage.rewardValue * 100f);
            return stage.rewardType switch
            {
                MegastructureRewardType.OutputMultiplier       => Loc.Ui("+{0}% global output", pct),
                MegastructureRewardType.SpeedMultiplier        => Loc.Ui("+{0}% global craft speed", pct),
                MegastructureRewardType.PrestigeGainMultiplier => Loc.Ui("+{0}% Higgs Boson gain", pct),
                _ => ""
            };
        }
    }
}
